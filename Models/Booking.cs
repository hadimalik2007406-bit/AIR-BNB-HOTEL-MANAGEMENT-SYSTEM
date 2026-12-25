using Solene.Services;

namespace Solene.Models;

public enum BookingStatus { Pending, Confirmed, Cancelled }
public enum BookingPhase { Pending, Upcoming, InStay, Completed, Cancelled }
public enum PaymentStatus { Pending, Paid, Refunded }
public enum PaymentMethod { Card, PayAtProperty }

/// <summary>A business-rule violation (bad dates, overlap, too many guests...). Message is safe to show to the guest.</summary>
public sealed class BookingException : ApiException
{
    public BookingException(string message, int status = 400) : base(message, status) { }
}

/// <summary>
/// Value object: a stay from CheckIn (inclusive) to CheckOut (exclusive). The guest leaves on CheckOut morning,
/// so one stay may end the day another begins. All date validation lives here, in one place.
/// </summary>
public readonly struct StayPeriod
{
    public const int MaxNights = 30;
    public DateOnly CheckIn { get; }
    public DateOnly CheckOut { get; }
    private StayPeriod(DateOnly checkIn, DateOnly checkOut) { CheckIn = checkIn; CheckOut = checkOut; }

    public int Nights => CheckOut.DayNumber - CheckIn.DayNumber;

    /// <summary>For NEW bookings: enforces order, no past check-in, and the maximum length.</summary>
    public static StayPeriod Create(DateOnly checkIn, DateOnly checkOut, DateOnly today)
    {
        var stay = Rehydrate(checkIn, checkOut);
        if (checkIn < today) throw new BookingException("Check-in can't be in the past. Pick today or a later date.");
        if (stay.Nights > MaxNights) throw new BookingException($"You can book at most {MaxNights} nights at a time.");
        return stay;
    }

    /// <summary>For rows already in the database: only the order is checked.</summary>
    public static StayPeriod Rehydrate(DateOnly checkIn, DateOnly checkOut) =>
        checkOut > checkIn ? new StayPeriod(checkIn, checkOut)
                           : throw new BookingException("Check-out must be at least one day after check-in.");

    /// <summary>Half-open interval overlap: [in, out) intersects [in, out).</summary>
    public bool Overlaps(StayPeriod other) => CheckIn < other.CheckOut && CheckOut > other.CheckIn;
}

/// <summary>The money side of a booking. Status moves Pending -> Paid -> Refunded and never backwards.</summary>
public sealed class Payment
{
    public int Id { get; private set; }
    public int BookingId { get; private set; }
    public decimal Amount { get; private set; }
    public PaymentMethod Method { get; private set; }
    public PaymentStatus Status { get; private set; }
    public DateTime? PaidAtUtc { get; private set; }
    public DateTime? RefundedAtUtc { get; private set; }
    public string? TransactionRef { get; private set; }

    public static Payment ForNewBooking(decimal amount, PaymentMethod method)
    {
        if (amount <= 0) throw new BookingException("The payment amount must be greater than zero.");
        var p = new Payment { Amount = amount, Method = method, Status = PaymentStatus.Pending };
        if (method == PaymentMethod.Card) p.MarkPaid();   // demo: card payments succeed instantly
        return p;
    }

    public void MarkPaid()
    {
        if (Status != PaymentStatus.Pending) throw new BookingException($"A {Status} payment can't be marked as paid.", 409);
        Status = PaymentStatus.Paid; PaidAtUtc = DateTime.UtcNow;
        TransactionRef ??= "TXN-" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
    }

    public void Refund()
    {
        if (Status != PaymentStatus.Paid) throw new BookingException("Only a paid payment can be refunded.", 409);
        Status = PaymentStatus.Refunded; RefundedAtUtc = DateTime.UtcNow;
    }

    public static Payment Rehydrate(int id, int bookingId, decimal amount, PaymentMethod method, PaymentStatus status,
        DateTime? paidAt, DateTime? refundedAt, string? txn) => new()
        { Id = id, BookingId = bookingId, Amount = amount, Method = method, Status = status, PaidAtUtc = paidAt, RefundedAtUtc = refundedAt, TransactionRef = txn };
}

/// <summary>A guest's reservation of one room for one stay. Owns its Payment and decides whether it can be cancelled.</summary>
public sealed class Booking
{
    public int Id { get; private set; }
    public string Reference => $"SL-{Id}";
    public int UserId { get; private set; }
    public int RoomId { get; private set; }
    public StayPeriod Stay { get; private set; }
    public int Guests { get; private set; }
    public decimal PricePerNight { get; private set; }
    public BookingStatus Status { get; private set; }
    public Payment Payment { get; private set; } = null!;
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? CancelledAtUtc { get; private set; }

    public int Nights => Stay.Nights;
    public decimal Total => CalculateTotal(PricePerNight, Nights);

    /// <summary>Tariff rule: nights x price per night.</summary>
    public static decimal CalculateTotal(decimal pricePerNight, int nights)
    {
        if (pricePerNight <= 0) throw new BookingException("This room has no valid price.");
        if (nights < 1) throw new BookingException("A stay needs at least one night.");
        return decimal.Round(pricePerNight * nights, 2);
    }

    public static Booking Create(int userId, Room room, StayPeriod stay, int guests, PaymentMethod method)
    {
        if (!room.IsBookable) throw new BookingException("This room isn't open for booking right now.", 409);
        if (guests < 1) throw new BookingException("At least one guest is required.");
        if (guests > room.MaxGuests) throw new BookingException($"This room sleeps up to {room.MaxGuests} {(room.MaxGuests == 1 ? "guest" : "guests")}.");
        return new Booking
        {
            UserId = userId, RoomId = room.Id, Stay = stay, Guests = guests, PricePerNight = room.PricePerNight,
            Status = method == PaymentMethod.Card ? BookingStatus.Confirmed : BookingStatus.Pending,
            CreatedAtUtc = DateTime.UtcNow,
            Payment = Payment.ForNewBooking(CalculateTotal(room.PricePerNight, stay.Nights), method)
        };
    }

    /// <summary>Pending and confirmed stays block a room. A cancelled booking releases its dates.</summary>
    public bool Blocks(StayPeriod other) => Status != BookingStatus.Cancelled && Stay.Overlaps(other);

    public bool IsActiveForServices(DateOnly today) => Status == BookingStatus.Confirmed && Stay.CheckOut > today;

    public BookingPhase PhaseOn(DateOnly today) =>
        Status == BookingStatus.Cancelled ? BookingPhase.Cancelled
        : Status == BookingStatus.Pending ? BookingPhase.Pending
        : today < Stay.CheckIn ? BookingPhase.Upcoming
        : today < Stay.CheckOut ? BookingPhase.InStay
        : BookingPhase.Completed;

    public void Approve()
    {
        if (Status == BookingStatus.Confirmed) throw new BookingException("This booking is already confirmed.", 409);
        if (Status == BookingStatus.Cancelled) throw new BookingException("Cancelled bookings cannot be approved.", 409);
        Status = BookingStatus.Confirmed;
    }

    public void AdminCancel()
    {
        if (Status == BookingStatus.Cancelled) throw new BookingException("This booking is already cancelled.", 409);
        Status = BookingStatus.Cancelled; CancelledAtUtc = DateTime.UtcNow;
        if (Payment.Status == PaymentStatus.Paid) Payment.Refund();
    }

    public bool CanCancel(DateOnly today, out string? reason)
    {
        reason = Status == BookingStatus.Cancelled ? "This reservation is already cancelled."
               : today >= Stay.CheckIn ? "Stays that have started or finished can't be cancelled online."
               : null;
        return reason is null;
    }

    public void Cancel(DateOnly today)
    {
        if (!CanCancel(today, out var reason)) throw new BookingException(reason!, 409);
        Status = BookingStatus.Cancelled; CancelledAtUtc = DateTime.UtcNow;
        if (Payment.Status == PaymentStatus.Paid) Payment.Refund();   // paid money goes back; unpaid stays unpaid
    }

    public static Booking Rehydrate(int id, int userId, int roomId, StayPeriod stay, int guests, decimal price,
        BookingStatus status, DateTime createdAt, DateTime? cancelledAt, Payment payment) => new()
        { Id = id, UserId = userId, RoomId = roomId, Stay = stay, Guests = guests, PricePerNight = price, Status = status,
          CreatedAtUtc = createdAt, CancelledAtUtc = cancelledAt, Payment = payment };
}
