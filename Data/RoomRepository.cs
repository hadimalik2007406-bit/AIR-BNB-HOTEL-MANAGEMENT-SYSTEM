using System.Data;
using Npgsql;
using Solene.Models;

namespace Solene.Data;

public interface IRoomRepository
{
    Task<IReadOnlyList<Room>> SearchAsync(RoomSearchCriteria criteria);
    Task<Room?> GetByIdAsync(int id);
    Task<RoomFilterOptions> GetFilterOptionsAsync();
    Task<InventorySummary> GetSummaryAsync();
    Task<bool> SetAvailabilityAsync(int id, AvailabilityStatus status);
    Task<int> CreateRoomAsync(string roomName, int roomTypeId, string city, string area, string description,
        decimal pricePerNight, int maxGuests, string? amenities, AvailabilityStatus status, IReadOnlyList<(string Url, string? Caption, bool IsPrimary)> images);
    Task<bool> UpdateRoomAsync(int id, string roomName, int roomTypeId, string city, string area, string description,
        decimal pricePerNight, int maxGuests, string? amenities, AvailabilityStatus status);
    Task<RoomImage> AddImageAsync(int roomId, string imageUrl, string? caption, bool isPrimary);
    Task SetPrimaryImageAsync(int roomId, int imageId);
    Task<bool> DeleteImageAsync(int roomId, int imageId);
}

public sealed class SqlRoomRepository : SqlRepositoryBase, IRoomRepository
{
    public SqlRoomRepository(IConfiguration config) : base(config) { }

    public async Task<IReadOnlyList<Room>> SearchAsync(RoomSearchCriteria c)
    {
        await using var conn = await OpenAsync();
        await using var cmd = new SqlCommand("SELECT * FROM usp_SearchRooms(@Location, @RoomTypeId, @MaxPrice, @Status, @Sort)", conn);
        cmd.Parameters.Add(new SqlParameter("@Location", SqlDbType.NVarChar, 120) { Value = (object?)c.Location ?? DBNull.Value });
        cmd.Parameters.Add(new SqlParameter("@RoomTypeId", SqlDbType.Int) { Value = (object?)c.RoomTypeId ?? DBNull.Value });
        cmd.Parameters.Add(new SqlParameter("@MaxPrice", SqlDbType.Decimal) { Precision = 10, Scale = 2, Value = (object?)c.MaxPrice ?? DBNull.Value });
        cmd.Parameters.Add(new SqlParameter("@Status", SqlDbType.NVarChar, 20) { Value = c.Status is null ? DBNull.Value : c.Status.ToString() });
        cmd.Parameters.Add(new SqlParameter("@Sort", SqlDbType.NVarChar, 20) { Value = c.Sort });

        var rooms = new List<Room>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            var id = r.GetInt32(0);
            rooms.Add(new Room
            {
                Id = id, RoomName = r.GetString(1),
                Type = new RoomType { Id = r.GetInt32(2), Name = r.GetString(3) },
                City = r.GetString(4), Area = r.GetString(5),
                PricePerNight = r.GetDecimal(6), MaxGuests = r.GetInt16(7),
                Status = Enum.Parse<AvailabilityStatus>(r.GetString(8)),
                Images = r.IsDBNull(9) ? Array.Empty<RoomImage>()
                    : new[] { new RoomImage { RoomId = id, ImageUrl = r.GetString(9), IsPrimary = true } }
            });
        }
        return rooms;
    }

    public async Task<Room?> GetByIdAsync(int id)
    {
        await using var conn = await OpenAsync();
        Room? room;
        await using (var cmd = new SqlCommand(
            @"SELECT r.Id, r.RoomName, r.RoomTypeId, t.Name, t.Description, r.City, r.Area, r.Description,
                     r.PricePerNight, r.MaxGuests, r.Amenities, r.AvailabilityStatus
              FROM Rooms r JOIN RoomTypes t ON t.Id = r.RoomTypeId WHERE r.Id = @id", conn))
        {
            cmd.Parameters.AddWithValue("@id", id);
            await using var r = await cmd.ExecuteReaderAsync();
            if (!await r.ReadAsync()) return null;
            room = new Room
            {
                Id = r.GetInt32(0), RoomName = r.GetString(1),
                Type = new RoomType { Id = r.GetInt32(2), Name = r.GetString(3), Description = r.GetString(4) },
                City = r.GetString(5), Area = r.GetString(6), Description = r.GetString(7),
                PricePerNight = r.GetDecimal(8), MaxGuests = r.GetInt16(9),
                Amenities = Room.ParseAmenities(r.IsDBNull(10) ? null : r.GetString(10)),
                Status = Enum.Parse<AvailabilityStatus>(r.GetString(11))
            };
        }

        var images = new List<RoomImage>();
        await using (var cmd = new SqlCommand(
            @"SELECT Id, RoomId, ImageUrl, Caption, SortOrder, IsPrimary FROM RoomImages
              WHERE RoomId = @id ORDER BY IsPrimary DESC, SortOrder, Id", conn))
        {
            cmd.Parameters.AddWithValue("@id", id);
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
                images.Add(new RoomImage
                {
                    Id = r.GetInt32(0), RoomId = r.GetInt32(1), ImageUrl = r.GetString(2),
                    Caption = r.IsDBNull(3) ? null : r.GetString(3), SortOrder = r.GetInt32(4), IsPrimary = r.GetBoolean(5)
                });
        }
        return new Room
        {
            Id = room.Id, RoomName = room.RoomName, Type = room.Type, City = room.City, Area = room.Area,
            Description = room.Description, PricePerNight = room.PricePerNight, MaxGuests = room.MaxGuests,
            Amenities = room.Amenities, Status = room.Status, Images = images
        };
    }

    public async Task<RoomFilterOptions> GetFilterOptionsAsync()
    {
        await using var conn = await OpenAsync();
        var types = new List<RoomType>();
        await using (var cmd = new SqlCommand("SELECT Id, Name, Description FROM RoomTypes ORDER BY Id", conn))
        await using (var r = await cmd.ExecuteReaderAsync())
            while (await r.ReadAsync()) types.Add(new RoomType { Id = r.GetInt32(0), Name = r.GetString(1), Description = r.GetString(2) });

        var places = new List<LocationOption>();
        await using (var cmd = new SqlCommand("SELECT City, Area, COUNT(*)::int FROM Rooms GROUP BY City, Area ORDER BY City, Area", conn))
        await using (var r = await cmd.ExecuteReaderAsync())
            while (await r.ReadAsync()) places.Add(new LocationOption(r.GetString(0), r.GetString(1), r.GetInt32(2)));

        decimal min = 0, max = 0;
        await using (var cmd = new SqlCommand("SELECT MIN(PricePerNight), MAX(PricePerNight) FROM Rooms", conn))
        await using (var r = await cmd.ExecuteReaderAsync())
            if (await r.ReadAsync() && !r.IsDBNull(0)) { min = r.GetDecimal(0); max = r.GetDecimal(1); }

        return new RoomFilterOptions(types, places, min, max);
    }

    public async Task<InventorySummary> GetSummaryAsync()
    {
        await using var conn = await OpenAsync();
        int total = 0, avail = 0, booked = 0, maint = 0; decimal avg = 0;
        await using (var cmd = new SqlCommand(
            @"SELECT COUNT(*)::int,
                     COALESCE(SUM(CASE WHEN AvailabilityStatus = 'Available'   THEN 1 ELSE 0 END), 0)::int,
                     COALESCE(SUM(CASE WHEN AvailabilityStatus = 'Booked'      THEN 1 ELSE 0 END), 0)::int,
                     COALESCE(SUM(CASE WHEN AvailabilityStatus = 'Maintenance' THEN 1 ELSE 0 END), 0)::int,
                     COALESCE(AVG(PricePerNight), 0)
              FROM Rooms", conn))
        await using (var r = await cmd.ExecuteReaderAsync())
            if (await r.ReadAsync()) { total = r.GetInt32(0); avail = r.GetInt32(1); booked = r.GetInt32(2); maint = r.GetInt32(3); avg = r.GetDecimal(4); }

        var byType = new List<TypeCount>();
        await using (var cmd = new SqlCommand(
            @"SELECT t.Name, COUNT(r.Id)::int FROM RoomTypes t LEFT JOIN Rooms r ON r.RoomTypeId = t.Id
              GROUP BY t.Id, t.Name ORDER BY t.Id", conn))
        await using (var r = await cmd.ExecuteReaderAsync())
            while (await r.ReadAsync()) byType.Add(new TypeCount(r.GetString(0), r.GetInt32(1)));

        return new InventorySummary(total, avail, booked, maint, avg, byType);
    }

    public async Task<bool> SetAvailabilityAsync(int id, AvailabilityStatus status)
    {
        await using var conn = await OpenAsync();
        await using var cmd = new SqlCommand("UPDATE Rooms SET AvailabilityStatus = @s WHERE Id = @id", conn);
        cmd.Parameters.AddWithValue("@s", status.ToString());
        cmd.Parameters.AddWithValue("@id", id);
        return await cmd.ExecuteNonQueryAsync() > 0;
    }

    public async Task<int> CreateRoomAsync(string roomName, int roomTypeId, string city, string area, string description,
        decimal pricePerNight, int maxGuests, string? amenities, AvailabilityStatus status,
        IReadOnlyList<(string Url, string? Caption, bool IsPrimary)> images)
    {
        await using var conn = await OpenAsync();
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync();
        try
        {
            int roomId;
            await using (var cmd = new SqlCommand(
                @"INSERT INTO Rooms (RoomName, RoomTypeId, City, Area, Description, PricePerNight, MaxGuests, Amenities, AvailabilityStatus)
                  VALUES (@n, @t, @c, @a, @d, @p, @g, @am, @s) RETURNING Id", conn, tx))
            {
                cmd.Parameters.AddWithValue("@n", roomName);
                cmd.Parameters.AddWithValue("@t", roomTypeId);
                cmd.Parameters.AddWithValue("@c", city);
                cmd.Parameters.AddWithValue("@a", area);
                cmd.Parameters.AddWithValue("@d", description);
                cmd.Parameters.Add(new SqlParameter("@p", SqlDbType.Decimal) { Precision = 10, Scale = 2, Value = pricePerNight });
                cmd.Parameters.Add(new SqlParameter("@g", SqlDbType.TinyInt) { Value = (short)maxGuests });
                cmd.Parameters.AddWithValue("@am", (object?)amenities ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@s", status.ToString());
                roomId = (int)(await cmd.ExecuteScalarAsync())!;
            }

            var hasPrimary = images.Any(i => i.IsPrimary);
            for (var i = 0; i < images.Count; i++)
            {
                var img = images[i];
                var isPrim = img.IsPrimary || (!hasPrimary && i == 0);
                await using var icmd = new SqlCommand(
                    @"INSERT INTO RoomImages (RoomId, ImageUrl, Caption, SortOrder, IsPrimary)
                      VALUES (@rid, @u, @cap, @so, @prim)", conn, tx);
                icmd.Parameters.AddWithValue("@rid", roomId);
                icmd.Parameters.AddWithValue("@u", img.Url);
                icmd.Parameters.AddWithValue("@cap", (object?)img.Caption ?? DBNull.Value);
                icmd.Parameters.AddWithValue("@so", i + 1);
                icmd.Parameters.AddWithValue("@prim", isPrim);
                await icmd.ExecuteNonQueryAsync();
            }

            await tx.CommitAsync();
            return roomId;
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }
    }

    public async Task<bool> UpdateRoomAsync(int id, string roomName, int roomTypeId, string city, string area, string description,
        decimal pricePerNight, int maxGuests, string? amenities, AvailabilityStatus status)
    {
        await using var conn = await OpenAsync();
        await using var cmd = new SqlCommand(
            @"UPDATE Rooms
              SET RoomName = @n, RoomTypeId = @t, City = @c, Area = @a, Description = @d,
                  PricePerNight = @p, MaxGuests = @g, Amenities = @am, AvailabilityStatus = @s
              WHERE Id = @id", conn);
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@n", roomName);
        cmd.Parameters.AddWithValue("@t", roomTypeId);
        cmd.Parameters.AddWithValue("@c", city);
        cmd.Parameters.AddWithValue("@a", area);
        cmd.Parameters.AddWithValue("@d", description);
        cmd.Parameters.Add(new SqlParameter("@p", SqlDbType.Decimal) { Precision = 10, Scale = 2, Value = pricePerNight });
        cmd.Parameters.Add(new SqlParameter("@g", SqlDbType.TinyInt) { Value = (short)maxGuests });
        cmd.Parameters.AddWithValue("@am", (object?)amenities ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@s", status.ToString());
        return await cmd.ExecuteNonQueryAsync() > 0;
    }

    public async Task<RoomImage> AddImageAsync(int roomId, string imageUrl, string? caption, bool isPrimary)
    {
        await using var conn = await OpenAsync();
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync();
        try
        {
            int nextOrder;
            int existingCount;
            await using (var q = new SqlCommand("SELECT COALESCE(MAX(SortOrder), 0) + 1, COUNT(1)::int FROM RoomImages WHERE RoomId = @rid", conn, tx))
            {
                q.Parameters.AddWithValue("@rid", roomId);
                await using var r = await q.ExecuteReaderAsync();
                await r.ReadAsync();
                nextOrder = r.GetInt32(0);
                existingCount = r.GetInt32(1);
            }

            var makePrimary = isPrimary || existingCount == 0;
            if (makePrimary)
            {
                await using var clr = new SqlCommand("UPDATE RoomImages SET IsPrimary = false WHERE RoomId = @rid AND IsPrimary", conn, tx);
                clr.Parameters.AddWithValue("@rid", roomId);
                await clr.ExecuteNonQueryAsync();
            }

            int imageId;
            await using (var ins = new SqlCommand(
                @"INSERT INTO RoomImages (RoomId, ImageUrl, Caption, SortOrder, IsPrimary)
                  VALUES (@rid, @u, @cap, @so, @prim) RETURNING Id", conn, tx))
            {
                ins.Parameters.AddWithValue("@rid", roomId);
                ins.Parameters.AddWithValue("@u", imageUrl);
                ins.Parameters.AddWithValue("@cap", (object?)caption ?? DBNull.Value);
                ins.Parameters.AddWithValue("@so", nextOrder);
                ins.Parameters.AddWithValue("@prim", makePrimary);
                imageId = (int)(await ins.ExecuteScalarAsync())!;
            }

            await tx.CommitAsync();
            return new RoomImage { Id = imageId, RoomId = roomId, ImageUrl = imageUrl, Caption = caption, SortOrder = nextOrder, IsPrimary = makePrimary };
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }
    }

    public async Task SetPrimaryImageAsync(int roomId, int imageId)
    {
        await using var conn = await OpenAsync();
        await using var cmd = new SqlCommand("SELECT usp_SetPrimaryRoomImage(@RoomId, @ImageId)", conn);
        cmd.Parameters.Add(new SqlParameter("@RoomId", SqlDbType.Int) { Value = roomId });
        cmd.Parameters.Add(new SqlParameter("@ImageId", SqlDbType.Int) { Value = imageId });
        await cmd.ExecuteScalarAsync();
    }

    public async Task<bool> DeleteImageAsync(int roomId, int imageId)
    {
        await using var conn = await OpenAsync();
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync();
        try
        {
            bool wasPrimary = false;
            await using (var chk = new SqlCommand("SELECT IsPrimary FROM RoomImages WHERE Id = @id AND RoomId = @rid", conn, tx))
            {
                chk.Parameters.AddWithValue("@id", imageId);
                chk.Parameters.AddWithValue("@rid", roomId);
                var val = await chk.ExecuteScalarAsync();
                if (val is null) { await tx.RollbackAsync(); return false; }
                wasPrimary = (bool)val;
            }

            await using (var del = new SqlCommand("DELETE FROM RoomImages WHERE Id = @id AND RoomId = @rid", conn, tx))
            {
                del.Parameters.AddWithValue("@id", imageId);
                del.Parameters.AddWithValue("@rid", roomId);
                await del.ExecuteNonQueryAsync();
            }

            if (wasPrimary)
            {
                await using var promo = new SqlCommand(
                    @"UPDATE RoomImages SET IsPrimary = true
                      WHERE Id = (SELECT Id FROM RoomImages WHERE RoomId = @rid ORDER BY SortOrder, Id LIMIT 1)", conn, tx);
                promo.Parameters.AddWithValue("@rid", roomId);
                await promo.ExecuteNonQueryAsync();
            }

            await tx.CommitAsync();
            return true;
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }
    }
}
