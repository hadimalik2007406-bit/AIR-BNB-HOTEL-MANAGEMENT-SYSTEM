using System.Globalization;
using Solene.Data;
using Solene.Models;

namespace Solene.Services;

// What the browser receives / sends.
public sealed record PaymentDto(string Status, string Method, decimal Amount, string? TransactionRef, DateTime? PaidAtUtc, DateTime? RefundedAtUtc);
public sealed record BookingDto(int Id, string Reference, int RoomId, string RoomName, string Location, string? Cover,
    string CheckIn, string CheckOut, int Nights, int Guests, decimal PricePerNight, decimal Total,
    string Status, string Phase, bool CanCancel, string? CancelNote, PaymentDto Payment, DateTime CreatedAtUtc);
public sealed record AvailabilityDto(bool Valid, bool Available, int Nights, decimal PricePerNight, decimal Total, string? Message);
public sealed record BlockedRangeDto(string CheckIn, string CheckOut);
public sealed record CreateBookingDto(int RoomId, string CheckIn, string CheckOut, int Guests, PaymentMethod Method);
public sealed record AdminBookingDto(int Id, string Reference, int RoomId, string RoomName, string Location,
    string GuestName, string GuestEmail, string? GuestPhone,
    string CheckIn, string CheckOut, int Nights, int Guests, decimal Total,
    string Status, string Phase, PaymentDto Payment, DateTime CreatedAtUtc);

public interface IBookingService
{
    Task<AvailabilityDto> CheckAsync(int roomId, string? checkIn, string? checkOut);
    Task<IReadOnlyList<BlockedRangeDto>> BlockedAsync(int roomId);
    Task<BookingDto> CreateAsync(int userId, CreateBookingDto dto);
    Task<IReadOnlyList<BookingDto>> ListMineAsync(int userId);
    Task<BookingDto> CancelAsync(int userId, int bookingId);
    Task<IReadOnlyList<AdminBookingDto>> ListAllAdminAsync();
    Task<AdminBookingDto> ApproveAdminAsync(int bookingId);
    Task<AdminBookingDto> CancelAdminAsync(int bookingId);
}

public sealed class BookingService : IBookingService
{
    private readonly IBookingRepository _bookings;
    private readonly IRoomRepository _rooms;
    private readonly TimeProvider _clock;

    public BookingService(IBookingRepository bookings, IRoomRepository rooms, TimeProvider clock) =>
        (_bookings, _rooms, _clock) = (bookings, rooms, clock);

    private DateOnly Today => DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);

    private static DateOnly ParseDate(string? s, string label) =>
        DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d : throw new BookingException($"Choose a {label} date.");

    private static string Fmt(DateOnly d) => d.ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    private async Task<Room> RoomAsync(int id) => await _rooms.GetByIdAsync(id) ?? throw new BookingException("Room not found.", 404);

    // Live check used by the date pickers. Rule problems come back as Valid=false (not an exception) so the UI can show them inline.
    public async Task<AvailabilityDto> CheckAsync(int roomId, string? checkIn, string? checkOut)
    {
        var room = await RoomAsync(roomId);
        StayPeriod stay;
        try { stay = StayPeriod.Create(ParseDate(checkIn, "check-in"), ParseDate(checkOut, "check-out"), Today); }
        catch (BookingException ex) { return new AvailabilityDto(false, false, 0, room.PricePerNight, 0, ex.Message); }

        var total = Booking.CalculateTotal(room.PricePerNight, stay.Nights);
        if (!room.IsBookable)
            return new AvailabilityDto(true, false, stay.Nights, room.PricePerNight, total, "This room isn't open for booking right now.");

        var clash = (await _bookings.GetBlockedAsync(roomId, Today)).Where(b => b.Overlaps(stay)).Cast<StayPeriod?>().FirstOrDefault();
        return clash is { } c
            ? new AvailabilityDto(true, false, stay.Nights, room.PricePerNight, total,
                $"These dates overlap an existing reservation ({Fmt(c.CheckIn)} to {Fmt(c.CheckOut)}). Please choose different dates.")
            : new AvailabilityDto(true, true, stay.Nights, room.PricePerNight, total, null);
    }

    public async Task<IReadOnlyList<BlockedRangeDto>> BlockedAsync(int roomId) =>
        (await _bookings.GetBlockedAsync(roomId, Today))
            .Select(s => new BlockedRangeDto(s.CheckIn.ToString("yyyy-MM-dd"), s.CheckOut.ToString("yyyy-MM-dd"))).ToList();

    public async Task<BookingDto> CreateAsync(int userId, CreateBookingDto d)
    {
        var room = await RoomAsync(d.RoomId);
        var stay = StayPeriod.Create(ParseDate(d.CheckIn, "check-in"), ParseDate(d.CheckOut, "check-out"), Today);
        var booking = Booking.Create(userId, room, stay, d.Guests, d.Method);   // domain validation: status, guests, tariff

        // Friendly pre-check. The stored procedure repeats it inside a locked transaction, so two guests clicking
        // "Reserve" at the same moment can never both win.
        if ((await _bookings.GetBlockedAsync(room.Id, Today)).Any(b => b.Overlaps(stay)))
            throw new BookingException("These dates were just taken. Please choose different dates.", 409);

        var id = await _bookings.CreateAsync(booking);
        return ToDto((await _bookings.GetForUserAsync(id, userId))!);
    }

    public async Task<IReadOnlyList<BookingDto>> ListMineAsync(int userId) =>
        (await _bookings.ListByUserAsync(userId)).Select(ToDto).ToList();

    public async Task<BookingDto> CancelAsync(int userId, int bookingId)
    {
        var view = await _bookings.GetForUserAsync(bookingId, userId) ?? throw new BookingException("Reservation not found.", 404);
        view.Booking.Cancel(Today);                                   // domain rules (also marks the payment refunded in memory)
        await _bookings.CancelAsync(bookingId, userId, Today);        // one SQL transaction: booking -> Cancelled, payment -> Refunded
        return ToDto((await _bookings.GetForUserAsync(bookingId, userId))!);
    }

    public async Task<IReadOnlyList<AdminBookingDto>> ListAllAdminAsync() =>
        (await _bookings.ListAllAdminAsync()).Select(ToAdminDto).ToList();

    public async Task<AdminBookingDto> ApproveAdminAsync(int bookingId)
    {
        var view = await _bookings.GetAdminAsync(bookingId) ?? throw new BookingException("Booking not found.", 404);
        view.Booking.Approve();
        await _bookings.ApproveAdminAsync(bookingId);
        return ToAdminDto((await _bookings.GetAdminAsync(bookingId))!);
    }

    public async Task<AdminBookingDto> CancelAdminAsync(int bookingId)
    {
        var view = await _bookings.GetAdminAsync(bookingId) ?? throw new BookingException("Booking not found.", 404);
        view.Booking.AdminCancel();
        await _bookings.CancelAdminAsync(bookingId);
        return ToAdminDto((await _bookings.GetAdminAsync(bookingId))!);
    }

    private AdminBookingDto ToAdminDto(AdminBookingView v)
    {
        var b = v.Booking; var p = b.Payment;
        return new AdminBookingDto(b.Id, b.Reference, b.RoomId, v.RoomName, v.Location, v.GuestName, v.GuestEmail, v.GuestPhone,
            b.Stay.CheckIn.ToString("yyyy-MM-dd"), b.Stay.CheckOut.ToString("yyyy-MM-dd"), b.Nights, b.Guests, b.Total,
            b.Status.ToString(), b.PhaseOn(Today).ToString(),
            new PaymentDto(p.Status.ToString(), p.Method.ToString(), p.Amount, p.TransactionRef, p.PaidAtUtc, p.RefundedAtUtc), b.CreatedAtUtc);
    }

    private BookingDto ToDto(BookingView v)
    {
        var b = v.Booking; var p = b.Payment; var today = Today;
        var can = b.CanCancel(today, out var why);
        return new BookingDto(b.Id, b.Reference, b.RoomId, v.RoomName, v.Location, v.Cover,
            b.Stay.CheckIn.ToString("yyyy-MM-dd"), b.Stay.CheckOut.ToString("yyyy-MM-dd"), b.Nights, b.Guests, b.PricePerNight, b.Total,
            b.Status.ToString(), b.PhaseOn(today).ToString(), can, why,
            new PaymentDto(p.Status.ToString(), p.Method.ToString(), p.Amount, p.TransactionRef, p.PaidAtUtc, p.RefundedAtUtc), b.CreatedAtUtc);
    }
}
