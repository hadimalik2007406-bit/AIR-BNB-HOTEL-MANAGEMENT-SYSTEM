using System.Data;
using Npgsql;
using Solene.Models;

namespace Solene.Data;

public sealed record LaundryRequestView(LaundryRequest Request, string BookingRef, string RoomName, string GuestName, string GuestEmail);
public sealed record CleaningRequestView(CleaningRequest Request, string BookingRef, string RoomName, string GuestName, string GuestEmail);
public sealed record FoodOrderView(FoodOrder Order, string BookingRef, string RoomName, string GuestName, string GuestEmail);

public interface IHospitalityRepository
{
    Task<int> CreateLaundryAsync(LaundryRequest req);
    Task<IReadOnlyList<LaundryRequestView>> ListLaundryByUserAsync(int userId);
    Task<IReadOnlyList<LaundryRequestView>> ListAllLaundryAsync();
    Task<LaundryRequestView?> GetLaundryByIdAsync(int id);
    Task UpdateLaundryStatusAsync(int id, ServiceRequestStatus status, DateTime updatedAtUtc);

    Task<int> CreateCleaningAsync(CleaningRequest req);
    Task<IReadOnlyList<CleaningRequestView>> ListCleaningByUserAsync(int userId);
    Task<IReadOnlyList<CleaningRequestView>> ListAllCleaningAsync();
    Task<CleaningRequestView?> GetCleaningByIdAsync(int id);
    Task UpdateCleaningStatusAsync(int id, ServiceRequestStatus status, DateTime updatedAtUtc);

    Task<IReadOnlyList<MenuItem>> ListMenuItemsAsync(bool availableOnly);
    Task<MenuItem?> GetMenuItemByIdAsync(int id);
    Task<int> CreateMenuItemAsync(MenuItem item);
    Task UpdateMenuAvailabilityAsync(int id, MenuAvailability status);

    Task<int> CreateFoodOrderAsync(FoodOrder order);
    Task<IReadOnlyList<FoodOrderView>> ListFoodOrdersByUserAsync(int userId);
    Task<IReadOnlyList<FoodOrderView>> ListAllFoodOrdersAsync();
    Task<FoodOrderView?> GetFoodOrderByIdAsync(int id);
    Task UpdateFoodOrderStatusAsync(int id, FoodOrderStatus status, DateTime updatedAtUtc);
}

public sealed class SqlHospitalityRepository : SqlRepositoryBase, IHospitalityRepository
{
    public SqlHospitalityRepository(IConfiguration config) : base(config) { }

    private static SqlParameter DateParam(string name, DateOnly d) =>
        new(name, SqlDbType.Date) { Value = d.ToDateTime(TimeOnly.MinValue) };

    /* ---------------- LaundryRequests ---------------- */
    public async Task<int> CreateLaundryAsync(LaundryRequest req)
    {
        await using var conn = await OpenAsync();
        await using var cmd = new SqlCommand(
            @"INSERT INTO LaundryRequests (BookingId, UserId, RequestDate, Details, RequestStatus, CreatedAt)
              VALUES (@bid, @uid, @dt, @det, @st, @ca) RETURNING Id", conn);
        cmd.Parameters.Add(new SqlParameter("@bid", SqlDbType.Int) { Value = req.BookingId });
        cmd.Parameters.Add(new SqlParameter("@uid", SqlDbType.Int) { Value = req.UserId });
        cmd.Parameters.Add(DateParam("@dt", req.RequestDate));
        cmd.Parameters.Add(new SqlParameter("@det", SqlDbType.NVarChar, 600) { Value = req.Details });
        cmd.Parameters.Add(new SqlParameter("@st", SqlDbType.NVarChar, 20) { Value = req.RequestStatus.ToString() });
        cmd.Parameters.Add(new SqlParameter("@ca", SqlDbType.DateTime2) { Value = req.CreatedAtUtc });
        return (int)(await cmd.ExecuteScalarAsync())!;
    }

    private const string LaundrySelect = @"
        SELECT l.Id, l.BookingId, l.UserId, l.RequestDate, l.Details, l.RequestStatus, l.CreatedAt, l.UpdatedAt,
               r.RoomName, u.FullName, u.Email
        FROM LaundryRequests l
        JOIN Bookings b ON b.Id = l.BookingId
        JOIN Rooms r ON r.Id = b.RoomId
        JOIN Users u ON u.Id = l.UserId ";

    public Task<IReadOnlyList<LaundryRequestView>> ListLaundryByUserAsync(int userId) =>
        QueryLaundryAsync(LaundrySelect + "WHERE l.UserId = @uid ORDER BY l.CreatedAt DESC, l.Id DESC",
            new SqlParameter("@uid", SqlDbType.Int) { Value = userId });

    public Task<IReadOnlyList<LaundryRequestView>> ListAllLaundryAsync() =>
        QueryLaundryAsync(LaundrySelect + "ORDER BY CASE WHEN l.RequestStatus = 'Pending' THEN 0 WHEN l.RequestStatus = 'InProgress' THEN 1 ELSE 2 END, l.CreatedAt DESC, l.Id DESC");

    public async Task<LaundryRequestView?> GetLaundryByIdAsync(int id) =>
        (await QueryLaundryAsync(LaundrySelect + "WHERE l.Id = @id", new SqlParameter("@id", SqlDbType.Int) { Value = id })).FirstOrDefault();

    private async Task<IReadOnlyList<LaundryRequestView>> QueryLaundryAsync(string sql, params SqlParameter[] ps)
    {
        await using var conn = await OpenAsync();
        await using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.AddRange(ps);
        var list = new List<LaundryRequestView>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            var req = LaundryRequest.Rehydrate(
                r.GetInt32(0), r.GetInt32(1), r.GetInt32(2),
                DateOnly.FromDateTime(r.GetDateTime(3)), r.GetString(4),
                Enum.Parse<ServiceRequestStatus>(r.GetString(5)),
                r.GetDateTime(6), r.IsDBNull(7) ? null : r.GetDateTime(7));
            list.Add(new LaundryRequestView(req, $"SL-{req.BookingId}", r.GetString(8), r.GetString(9), r.GetString(10)));
        }
        return list;
    }

    public async Task UpdateLaundryStatusAsync(int id, ServiceRequestStatus status, DateTime updatedAtUtc)
    {
        await using var conn = await OpenAsync();
        await using var cmd = new SqlCommand(
            "UPDATE LaundryRequests SET RequestStatus = @st, UpdatedAt = @ua WHERE Id = @id", conn);
        cmd.Parameters.Add(new SqlParameter("@st", SqlDbType.NVarChar, 20) { Value = status.ToString() });
        cmd.Parameters.Add(new SqlParameter("@ua", SqlDbType.DateTime2) { Value = updatedAtUtc });
        cmd.Parameters.Add(new SqlParameter("@id", SqlDbType.Int) { Value = id });
        await cmd.ExecuteNonQueryAsync();
    }

    /* ---------------- CleaningRequests ---------------- */
    public async Task<int> CreateCleaningAsync(CleaningRequest req)
    {
        await using var conn = await OpenAsync();
        await using var cmd = new SqlCommand(
            @"INSERT INTO CleaningRequests (BookingId, UserId, PreferredDateTime, Notes, RequestStatus, CreatedAt)
              VALUES (@bid, @uid, @pdt, @notes, @st, @ca) RETURNING Id", conn);
        cmd.Parameters.Add(new SqlParameter("@bid", SqlDbType.Int) { Value = req.BookingId });
        cmd.Parameters.Add(new SqlParameter("@uid", SqlDbType.Int) { Value = req.UserId });
        cmd.Parameters.Add(new SqlParameter("@pdt", SqlDbType.DateTime2) { Value = req.PreferredDateTime });
        cmd.Parameters.Add(new SqlParameter("@notes", SqlDbType.NVarChar, 500) { Value = (object?)req.Notes ?? DBNull.Value });
        cmd.Parameters.Add(new SqlParameter("@st", SqlDbType.NVarChar, 20) { Value = req.RequestStatus.ToString() });
        cmd.Parameters.Add(new SqlParameter("@ca", SqlDbType.DateTime2) { Value = req.CreatedAtUtc });
        return (int)(await cmd.ExecuteScalarAsync())!;
    }

    private const string CleaningSelect = @"
        SELECT c.Id, c.BookingId, c.UserId, c.PreferredDateTime, c.Notes, c.RequestStatus, c.CreatedAt, c.UpdatedAt,
               r.RoomName, u.FullName, u.Email
        FROM CleaningRequests c
        JOIN Bookings b ON b.Id = c.BookingId
        JOIN Rooms r ON r.Id = b.RoomId
        JOIN Users u ON u.Id = c.UserId ";

    public Task<IReadOnlyList<CleaningRequestView>> ListCleaningByUserAsync(int userId) =>
        QueryCleaningAsync(CleaningSelect + "WHERE c.UserId = @uid ORDER BY c.CreatedAt DESC, c.Id DESC",
            new SqlParameter("@uid", SqlDbType.Int) { Value = userId });

    public Task<IReadOnlyList<CleaningRequestView>> ListAllCleaningAsync() =>
        QueryCleaningAsync(CleaningSelect + "ORDER BY CASE WHEN c.RequestStatus = 'Pending' THEN 0 WHEN c.RequestStatus = 'InProgress' THEN 1 ELSE 2 END, c.PreferredDateTime ASC, c.Id DESC");

    public async Task<CleaningRequestView?> GetCleaningByIdAsync(int id) =>
        (await QueryCleaningAsync(CleaningSelect + "WHERE c.Id = @id", new SqlParameter("@id", SqlDbType.Int) { Value = id })).FirstOrDefault();

    private async Task<IReadOnlyList<CleaningRequestView>> QueryCleaningAsync(string sql, params SqlParameter[] ps)
    {
        await using var conn = await OpenAsync();
        await using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.AddRange(ps);
        var list = new List<CleaningRequestView>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            var req = CleaningRequest.Rehydrate(
                r.GetInt32(0), r.GetInt32(1), r.GetInt32(2),
                r.GetDateTime(3), r.IsDBNull(4) ? null : r.GetString(4),
                Enum.Parse<ServiceRequestStatus>(r.GetString(5)),
                r.GetDateTime(6), r.IsDBNull(7) ? null : r.GetDateTime(7));
            list.Add(new CleaningRequestView(req, $"SL-{req.BookingId}", r.GetString(8), r.GetString(9), r.GetString(10)));
        }
        return list;
    }

    public async Task UpdateCleaningStatusAsync(int id, ServiceRequestStatus status, DateTime updatedAtUtc)
    {
        await using var conn = await OpenAsync();
        await using var cmd = new SqlCommand(
            "UPDATE CleaningRequests SET RequestStatus = @st, UpdatedAt = @ua WHERE Id = @id", conn);
        cmd.Parameters.Add(new SqlParameter("@st", SqlDbType.NVarChar, 20) { Value = status.ToString() });
        cmd.Parameters.Add(new SqlParameter("@ua", SqlDbType.DateTime2) { Value = updatedAtUtc });
        cmd.Parameters.Add(new SqlParameter("@id", SqlDbType.Int) { Value = id });
        await cmd.ExecuteNonQueryAsync();
    }

    /* ---------------- MenuItems ---------------- */
    public async Task<IReadOnlyList<MenuItem>> ListMenuItemsAsync(bool availableOnly)
    {
        await using var conn = await OpenAsync();
        var sql = @"SELECT Id, ItemName, Description, Price, Category, AvailabilityStatus, CreatedAt
                    FROM MenuItems " +
                  (availableOnly ? "WHERE AvailabilityStatus = 'Available' " : "") +
                  "ORDER BY Category, ItemName";
        await using var cmd = new SqlCommand(sql, conn);
        var list = new List<MenuItem>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
            list.Add(MenuItem.Rehydrate(
                r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetDecimal(3),
                r.GetString(4), Enum.Parse<MenuAvailability>(r.GetString(5)), r.GetDateTime(6)));
        return list;
    }

    public async Task<MenuItem?> GetMenuItemByIdAsync(int id)
    {
        await using var conn = await OpenAsync();
        await using var cmd = new SqlCommand(
            @"SELECT Id, ItemName, Description, Price, Category, AvailabilityStatus, CreatedAt
              FROM MenuItems WHERE Id = @id", conn);
        cmd.Parameters.Add(new SqlParameter("@id", SqlDbType.Int) { Value = id });
        await using var r = await cmd.ExecuteReaderAsync();
        if (!await r.ReadAsync()) return null;
        return MenuItem.Rehydrate(
            r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetDecimal(3),
            r.GetString(4), Enum.Parse<MenuAvailability>(r.GetString(5)), r.GetDateTime(6));
    }

    public async Task<int> CreateMenuItemAsync(MenuItem item)
    {
        await using var conn = await OpenAsync();
        await using var cmd = new SqlCommand(
            @"INSERT INTO MenuItems (ItemName, Description, Price, Category, AvailabilityStatus, CreatedAt)
              VALUES (@n, @d, @p, @c, @av, @ca) RETURNING Id", conn);
        cmd.Parameters.Add(new SqlParameter("@n", SqlDbType.NVarChar, 120) { Value = item.ItemName });
        cmd.Parameters.Add(new SqlParameter("@d", SqlDbType.NVarChar, 400) { Value = item.Description });
        cmd.Parameters.Add(new SqlParameter("@p", SqlDbType.Decimal) { Precision = 10, Scale = 2, Value = item.Price });
        cmd.Parameters.Add(new SqlParameter("@c", SqlDbType.NVarChar, 50) { Value = item.Category });
        cmd.Parameters.Add(new SqlParameter("@av", SqlDbType.NVarChar, 20) { Value = item.AvailabilityStatus.ToString() });
        cmd.Parameters.Add(new SqlParameter("@ca", SqlDbType.DateTime2) { Value = item.CreatedAtUtc });
        return (int)(await cmd.ExecuteScalarAsync())!;
    }

    public async Task UpdateMenuAvailabilityAsync(int id, MenuAvailability status)
    {
        await using var conn = await OpenAsync();
        await using var cmd = new SqlCommand("UPDATE MenuItems SET AvailabilityStatus = @st WHERE Id = @id", conn);
        cmd.Parameters.Add(new SqlParameter("@st", SqlDbType.NVarChar, 20) { Value = status.ToString() });
        cmd.Parameters.Add(new SqlParameter("@id", SqlDbType.Int) { Value = id });
        await cmd.ExecuteNonQueryAsync();
    }

    /* ---------------- FoodOrders & FoodOrderItems ---------------- */
    public async Task<int> CreateFoodOrderAsync(FoodOrder order)
    {
        await using var conn = await OpenAsync();
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync();
        try
        {
            int orderId;
            await using (var cmd = new SqlCommand(
                @"INSERT INTO FoodOrders (BookingId, UserId, OrderDateTime, DeliveryRoom, TotalAmount, OrderStatus, Notes)
                  VALUES (@bid, @uid, @odt, @room, @tot, @st, @notes) RETURNING Id", conn, tx))
            {
                cmd.Parameters.Add(new SqlParameter("@bid", SqlDbType.Int) { Value = order.BookingId });
                cmd.Parameters.Add(new SqlParameter("@uid", SqlDbType.Int) { Value = order.UserId });
                cmd.Parameters.Add(new SqlParameter("@odt", SqlDbType.DateTime2) { Value = order.OrderDateTimeUtc });
                cmd.Parameters.Add(new SqlParameter("@room", SqlDbType.NVarChar, 120) { Value = order.DeliveryRoom });
                cmd.Parameters.Add(new SqlParameter("@tot", SqlDbType.Decimal) { Precision = 12, Scale = 2, Value = order.TotalAmount });
                cmd.Parameters.Add(new SqlParameter("@st", SqlDbType.NVarChar, 30) { Value = order.OrderStatus.ToDbValue() });
                cmd.Parameters.Add(new SqlParameter("@notes", SqlDbType.NVarChar, 400) { Value = (object?)order.Notes ?? DBNull.Value });
                orderId = (int)(await cmd.ExecuteScalarAsync())!;
            }

            foreach (var item in order.Items)
            {
                await using var icmd = new SqlCommand(
                    @"INSERT INTO FoodOrderItems (FoodOrderId, MenuItemId, Quantity, UnitPrice, Subtotal)
                      VALUES (@oid, @mid, @qty, @up, @sub)", conn, tx);
                icmd.Parameters.Add(new SqlParameter("@oid", SqlDbType.Int) { Value = orderId });
                icmd.Parameters.Add(new SqlParameter("@mid", SqlDbType.Int) { Value = item.MenuItemId });
                icmd.Parameters.Add(new SqlParameter("@qty", SqlDbType.Int) { Value = item.Quantity });
                icmd.Parameters.Add(new SqlParameter("@up", SqlDbType.Decimal) { Precision = 10, Scale = 2, Value = item.UnitPrice });
                icmd.Parameters.Add(new SqlParameter("@sub", SqlDbType.Decimal) { Precision = 12, Scale = 2, Value = item.Subtotal });
                await icmd.ExecuteNonQueryAsync();
            }

            await tx.CommitAsync();
            return orderId;
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }
    }

    private const string FoodOrderSelect = @"
        SELECT o.Id, o.BookingId, o.UserId, o.OrderDateTime, o.DeliveryRoom, o.OrderStatus, o.Notes, o.UpdatedAt,
               r.RoomName, u.FullName, u.Email
        FROM FoodOrders o
        JOIN Bookings b ON b.Id = o.BookingId
        JOIN Rooms r ON r.Id = b.RoomId
        JOIN Users u ON u.Id = o.UserId ";

    public Task<IReadOnlyList<FoodOrderView>> ListFoodOrdersByUserAsync(int userId) =>
        QueryFoodOrdersAsync(FoodOrderSelect + "WHERE o.UserId = @uid ORDER BY o.OrderDateTime DESC, o.Id DESC",
            new SqlParameter("@uid", SqlDbType.Int) { Value = userId });

    public Task<IReadOnlyList<FoodOrderView>> ListAllFoodOrdersAsync() =>
        QueryFoodOrdersAsync(FoodOrderSelect +
            "ORDER BY CASE o.OrderStatus WHEN 'Pending' THEN 0 WHEN 'Preparing' THEN 1 WHEN 'Out for Delivery' THEN 2 ELSE 3 END, o.OrderDateTime DESC, o.Id DESC");

    public async Task<FoodOrderView?> GetFoodOrderByIdAsync(int id) =>
        (await QueryFoodOrdersAsync(FoodOrderSelect + "WHERE o.Id = @id", new SqlParameter("@id", SqlDbType.Int) { Value = id })).FirstOrDefault();

    private async Task<IReadOnlyList<FoodOrderView>> QueryFoodOrdersAsync(string sql, params SqlParameter[] ps)
    {
        await using var conn = await OpenAsync();
        var headers = new List<(int Id, int BookingId, int UserId, DateTime OrderDate, string DeliveryRoom,
            FoodOrderStatus Status, string? Notes, DateTime? UpdatedAt, string RoomName, string GuestName, string GuestEmail)>();

        await using (var cmd = new SqlCommand(sql, conn))
        {
            cmd.Parameters.AddRange(ps);
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
                headers.Add((
                    r.GetInt32(0), r.GetInt32(1), r.GetInt32(2), r.GetDateTime(3), r.GetString(4),
                    FoodOrderStatusExtensions.ParseDbValue(r.GetString(5)),
                    r.IsDBNull(6) ? null : r.GetString(6),
                    r.IsDBNull(7) ? null : r.GetDateTime(7),
                    r.GetString(8), r.GetString(9), r.GetString(10)));
        }

        if (headers.Count == 0) return Array.Empty<FoodOrderView>();

        var ids = headers.Select(h => h.Id).ToList();
        var itemSql = $@"
            SELECT i.Id, i.FoodOrderId, i.MenuItemId, m.ItemName, m.Category, i.Quantity, i.UnitPrice
            FROM FoodOrderItems i
            JOIN MenuItems m ON m.Id = i.MenuItemId
            WHERE i.FoodOrderId IN ({string.Join(",", ids.Select((_, idx) => $"@oid{idx}"))})
            ORDER BY i.Id";

        var itemsByOrder = new Dictionary<int, List<FoodOrderItem>>();
        await using (var icmd = new SqlCommand(itemSql, conn))
        {
            for (var idx = 0; idx < ids.Count; idx++)
                icmd.Parameters.Add(new SqlParameter($"@oid{idx}", SqlDbType.Int) { Value = ids[idx] });
            await using var ir = await icmd.ExecuteReaderAsync();
            while (await ir.ReadAsync())
            {
                var item = FoodOrderItem.Rehydrate(
                    ir.GetInt32(0), ir.GetInt32(1), ir.GetInt32(2),
                    ir.GetString(3), ir.GetString(4), ir.GetInt32(5), ir.GetDecimal(6));
                if (!itemsByOrder.TryGetValue(item.FoodOrderId, out var bucket))
                    itemsByOrder[item.FoodOrderId] = bucket = new List<FoodOrderItem>();
                bucket.Add(item);
            }
        }

        return headers.Select(h =>
        {
            var items = itemsByOrder.TryGetValue(h.Id, out var bucket) ? bucket : new List<FoodOrderItem>();
            var order = FoodOrder.Rehydrate(h.Id, h.BookingId, h.UserId, h.OrderDate, h.DeliveryRoom, h.Status, h.Notes, h.UpdatedAt, items);
            return new FoodOrderView(order, $"SL-{h.BookingId}", h.RoomName, h.GuestName, h.GuestEmail);
        }).ToList();
    }

    public async Task UpdateFoodOrderStatusAsync(int id, FoodOrderStatus status, DateTime updatedAtUtc)
    {
        await using var conn = await OpenAsync();
        await using var cmd = new SqlCommand(
            "UPDATE FoodOrders SET OrderStatus = @st, UpdatedAt = @ua WHERE Id = @id", conn);
        cmd.Parameters.Add(new SqlParameter("@st", SqlDbType.NVarChar, 30) { Value = status.ToDbValue() });
        cmd.Parameters.Add(new SqlParameter("@ua", SqlDbType.DateTime2) { Value = updatedAtUtc });
        cmd.Parameters.Add(new SqlParameter("@id", SqlDbType.Int) { Value = id });
        await cmd.ExecuteNonQueryAsync();
    }
}
