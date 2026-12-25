using System.Data;
using Npgsql;
using Solene.Models;
using Solene.Services;

namespace Solene.Data;

/// <summary>A booking plus the room facts needed to display it.</summary>
public sealed record BookingView(Booking Booking, string RoomName, string Location, string? Cover);

/// <summary>A booking plus guest & room facts for the Admin Control Panel.</summary>
public sealed record AdminBookingView(Booking Booking, string RoomName, string Location, string GuestName, string GuestEmail, string? GuestPhone);

public interface IBookingRepository
{
    Task<IReadOnlyList<StayPeriod>> GetBlockedAsync(int roomId, DateOnly today);
    Task<int> CreateAsync(Booking booking);
    Task<IReadOnlyList<BookingView>> ListByUserAsync(int userId);
    Task<BookingView?> GetForUserAsync(int bookingId, int userId);
    Task CancelAsync(int bookingId, int userId, DateOnly today);
    Task<IReadOnlyList<AdminBookingView>> ListAllAdminAsync();
    Task<AdminBookingView?> GetAdminAsync(int bookingId);
    Task ApproveAdminAsync(int bookingId);
    Task CancelAdminAsync(int bookingId);
}

public sealed class SqlBookingRepository : SqlRepositoryBase, IBookingRepository
{
    public SqlBookingRepository(IConfiguration config) : base(config) { }

    private static SqlParameter DateParam(string name, DateOnly d) =>
        new(name, SqlDbType.Date) { Value = d.ToDateTime(TimeOnly.MinValue) };

    // Pending and confirmed stays that haven't ended yet. Cancelled bookings never appear, which is how cancelling "releases" dates.
    public async Task<IReadOnlyList<StayPeriod>> GetBlockedAsync(int roomId, DateOnly today)
    {
        await using var conn = await OpenAsync();
        await using var cmd = new SqlCommand(
            @"SELECT CheckIn, CheckOut FROM Bookings
              WHERE RoomId = @RoomId AND Status IN ('Pending','Confirmed') AND CheckOut > @Today
              ORDER BY CheckIn", conn);
        cmd.Parameters.Add(new SqlParameter("@RoomId", SqlDbType.Int) { Value = roomId });
        cmd.Parameters.Add(DateParam("@Today", today));
        var list = new List<StayPeriod>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
            list.Add(StayPeriod.Rehydrate(DateOnly.FromDateTime(r.GetDateTime(0)), DateOnly.FromDateTime(r.GetDateTime(1))));
        return list;
    }

    // The stored procedure locks the room row, re-checks overlap and inserts booking + payment in ONE transaction.
    public async Task<int> CreateAsync(Booking b)
    {
        await using var conn = await OpenAsync();
        await using var cmd = new SqlCommand("SELECT usp_CreateBooking(@UserId, @RoomId, @CheckIn, @CheckOut, @Guests, @Method)", conn);
        cmd.Parameters.Add(new SqlParameter("@UserId", SqlDbType.Int) { Value = b.UserId });
        cmd.Parameters.Add(new SqlParameter("@RoomId", SqlDbType.Int) { Value = b.RoomId });
        cmd.Parameters.Add(DateParam("@CheckIn", b.Stay.CheckIn));
        cmd.Parameters.Add(DateParam("@CheckOut", b.Stay.CheckOut));
        cmd.Parameters.Add(new SqlParameter("@Guests", SqlDbType.Int) { Value = b.Guests });
        cmd.Parameters.Add(new SqlParameter("@Method", SqlDbType.NVarChar, 20) { Value = b.Payment.Method.ToString() });
        try { return Convert.ToInt32(await cmd.ExecuteScalarAsync()); }
        catch (PostgresException ex) when (ex.Code() is >= 50001 and <= 50005)
        {
            throw new BookingException(ex.MessageText, ex.Code() is 50001 or 50002 ? 409 : 400);
        }
    }

    private const string Select = @"
        SELECT b.Id, b.UserId, b.RoomId, b.CheckIn, b.CheckOut, b.Guests, b.PricePerNight, b.Status, b.CreatedAt, b.CancelledAt,
               p.Id, p.Amount, p.Method, p.Status, p.PaidAt, p.RefundedAt, p.TransactionRef,
               r.RoomName, r.Area, r.City, cover.ImageUrl
        FROM Bookings b
        JOIN Payments p ON p.BookingId = b.Id
        JOIN Rooms r ON r.Id = b.RoomId
        LEFT JOIN LATERAL (SELECT i.ImageUrl FROM RoomImages i WHERE i.RoomId = b.RoomId ORDER BY i.IsPrimary DESC, i.SortOrder LIMIT 1) cover ON true
        WHERE b.UserId = @UserId ";

    public async Task<IReadOnlyList<BookingView>> ListByUserAsync(int userId) => await QueryAsync(Select + "ORDER BY b.CheckIn DESC", userId, null);

    public async Task<BookingView?> GetForUserAsync(int bookingId, int userId) => (await QueryAsync(Select + "AND b.Id = @Id", userId, bookingId)).FirstOrDefault();

    private async Task<IReadOnlyList<BookingView>> QueryAsync(string sql, int userId, int? bookingId)
    {
        await using var conn = await OpenAsync();
        await using var cmd = new SqlCommand(sql, conn);   // always parameterised
        cmd.Parameters.Add(new SqlParameter("@UserId", SqlDbType.Int) { Value = userId });
        if (bookingId is not null) cmd.Parameters.Add(new SqlParameter("@Id", SqlDbType.Int) { Value = bookingId });
        var list = new List<BookingView>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            var payment = Payment.Rehydrate(r.GetInt32(10), r.GetInt32(0), r.GetDecimal(11),
                Enum.Parse<PaymentMethod>(r.GetString(12)), Enum.Parse<PaymentStatus>(r.GetString(13)),
                r.IsDBNull(14) ? null : r.GetDateTime(14), r.IsDBNull(15) ? null : r.GetDateTime(15), r.IsDBNull(16) ? null : r.GetString(16));
            var booking = Booking.Rehydrate(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2),
                StayPeriod.Rehydrate(DateOnly.FromDateTime(r.GetDateTime(3)), DateOnly.FromDateTime(r.GetDateTime(4))),
                r.GetInt32(5), r.GetDecimal(6), Enum.Parse<BookingStatus>(r.GetString(7)), r.GetDateTime(8),
                r.IsDBNull(9) ? null : r.GetDateTime(9), payment);
            list.Add(new BookingView(booking, r.GetString(17), $"{r.GetString(18)}, {r.GetString(19)}", r.IsDBNull(20) ? null : r.GetString(20)));
        }
        return list;
    }

    public async Task CancelAsync(int bookingId, int userId, DateOnly today)
    {
        await using var conn = await OpenAsync();
        await using var cmd = new SqlCommand("SELECT usp_CancelBooking(@BookingId, @UserId, @Today)", conn);
        cmd.Parameters.Add(new SqlParameter("@BookingId", SqlDbType.Int) { Value = bookingId });
        cmd.Parameters.Add(new SqlParameter("@UserId", SqlDbType.Int) { Value = userId });
        cmd.Parameters.Add(DateParam("@Today", today));
        try { await cmd.ExecuteScalarAsync(); }
        catch (PostgresException ex) when (ex.Code() is >= 50011 and <= 50013)
        {
            throw new BookingException(ex.MessageText, ex.Code() == 50011 ? 404 : 409);
        }
    }

    private const string AdminSelect = @"
        SELECT b.Id, b.UserId, b.RoomId, b.CheckIn, b.CheckOut, b.Guests, b.PricePerNight, b.Status, b.CreatedAt, b.CancelledAt,
               p.Id, p.Amount, p.Method, p.Status, p.PaidAt, p.RefundedAt, p.TransactionRef,
               r.RoomName, r.Area, r.City, u.FullName, u.Email, u.Phone
        FROM Bookings b
        JOIN Payments p ON p.BookingId = b.Id
        JOIN Rooms r ON r.Id = b.RoomId
        JOIN Users u ON u.Id = b.UserId ";

    public Task<IReadOnlyList<AdminBookingView>> ListAllAdminAsync() =>
        QueryAdminAsync(AdminSelect + "ORDER BY CASE WHEN b.Status = 'Pending' THEN 0 WHEN b.Status = 'Confirmed' THEN 1 ELSE 2 END, b.CheckIn DESC", null);

    public async Task<AdminBookingView?> GetAdminAsync(int bookingId) =>
        (await QueryAdminAsync(AdminSelect + "WHERE b.Id = @Id", bookingId)).FirstOrDefault();

    private async Task<IReadOnlyList<AdminBookingView>> QueryAdminAsync(string sql, int? bookingId)
    {
        await using var conn = await OpenAsync();
        await using var cmd = new SqlCommand(sql, conn);
        if (bookingId is not null) cmd.Parameters.Add(new SqlParameter("@Id", SqlDbType.Int) { Value = bookingId });
        var list = new List<AdminBookingView>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            var payment = Payment.Rehydrate(r.GetInt32(10), r.GetInt32(0), r.GetDecimal(11),
                Enum.Parse<PaymentMethod>(r.GetString(12)), Enum.Parse<PaymentStatus>(r.GetString(13)),
                r.IsDBNull(14) ? null : r.GetDateTime(14), r.IsDBNull(15) ? null : r.GetDateTime(15), r.IsDBNull(16) ? null : r.GetString(16));
            var booking = Booking.Rehydrate(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2),
                StayPeriod.Rehydrate(DateOnly.FromDateTime(r.GetDateTime(3)), DateOnly.FromDateTime(r.GetDateTime(4))),
                r.GetInt32(5), r.GetDecimal(6), Enum.Parse<BookingStatus>(r.GetString(7)), r.GetDateTime(8),
                r.IsDBNull(9) ? null : r.GetDateTime(9), payment);
            list.Add(new AdminBookingView(booking, r.GetString(17), $"{r.GetString(18)}, {r.GetString(19)}",
                r.GetString(20), r.GetString(21), r.IsDBNull(22) ? null : r.GetString(22)));
        }
        return list;
    }

    public async Task ApproveAdminAsync(int bookingId)
    {
        await using var conn = await OpenAsync();
        await using var cmd = new SqlCommand("SELECT usp_ApproveBooking(@BookingId)", conn);
        cmd.Parameters.Add(new SqlParameter("@BookingId", SqlDbType.Int) { Value = bookingId });
        try { await cmd.ExecuteScalarAsync(); }
        catch (PostgresException ex) when (ex.Code() is >= 50021 and <= 50024)
        {
            throw new BookingException(ex.MessageText, ex.Code() == 50021 ? 404 : 409);
        }
    }

    public async Task CancelAdminAsync(int bookingId)
    {
        await using var conn = await OpenAsync();
        await using var cmd = new SqlCommand("SELECT usp_AdminCancelBooking(@BookingId)", conn);
        cmd.Parameters.Add(new SqlParameter("@BookingId", SqlDbType.Int) { Value = bookingId });
        try { await cmd.ExecuteScalarAsync(); }
        catch (PostgresException ex) when (ex.Code() is 50021 or 50025)
        {
            throw new BookingException(ex.MessageText, ex.Code() == 50021 ? 404 : 409);
        }
    }
}
