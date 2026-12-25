namespace Solene.Models;

/// <summary>FR-07: Guest laundry pickup and pressing request linked to an active booking.</summary>
public sealed class LaundryRequest : GuestServiceRequest
{
    public DateOnly RequestDate { get; private set; }
    public string Details { get; private set; } = "";

    public override string ServiceTypeName => "Laundry Request";
    public override string ReferencePrefix => "LR";

    private LaundryRequest() { }

    public static LaundryRequest Create(int bookingId, int userId, DateOnly requestDate, string details, DateOnly today)
    {
        if (bookingId <= 0) throw new HospitalityException("Choose an active booking.");
        var cleanDetails = (details ?? "").Trim();
        if (cleanDetails.Length < 3) throw new HospitalityException("Describe the laundry items or care instructions (at least 3 characters).");
        if (cleanDetails.Length > 600) throw new HospitalityException("Laundry details must be 600 characters or fewer.");
        if (requestDate < today) throw new HospitalityException("Laundry pickup date cannot be in the past.");

        return new LaundryRequest
        {
            BookingId = bookingId,
            UserId = userId,
            RequestDate = requestDate,
            Details = cleanDetails,
            RequestStatus = ServiceRequestStatus.Pending,
            CreatedAtUtc = DateTime.UtcNow
        };
    }

    public static LaundryRequest Rehydrate(int id, int bookingId, int userId, DateOnly requestDate, string details,
        ServiceRequestStatus status, DateTime createdAtUtc, DateTime? updatedAtUtc) => new()
    {
        Id = id,
        BookingId = bookingId,
        UserId = userId,
        RequestDate = requestDate,
        Details = details,
        RequestStatus = status,
        CreatedAtUtc = createdAtUtc,
        UpdatedAtUtc = updatedAtUtc
    };
}
