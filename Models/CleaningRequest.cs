namespace Solene.Models;

/// <summary>FR-08: Guest room cleaning schedule request linked to an active booking.</summary>
public sealed class CleaningRequest : GuestServiceRequest
{
    public DateTime PreferredDateTime { get; private set; }
    public string? Notes { get; private set; }

    public override string ServiceTypeName => "Cleaning Request";
    public override string ReferencePrefix => "CL";

    private CleaningRequest() { }

    public static CleaningRequest Create(int bookingId, int userId, DateTime preferredDateTime, string? notes, DateTime nowLocal)
    {
        if (bookingId <= 0) throw new HospitalityException("Choose an active booking.");
        if (preferredDateTime < nowLocal.AddMinutes(-5))
            throw new HospitalityException("Preferred cleaning date and time cannot be in the past.");

        var cleanNotes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        if (cleanNotes is { Length: > 500 })
            throw new HospitalityException("Cleaning notes must be 500 characters or fewer.");

        return new CleaningRequest
        {
            BookingId = bookingId,
            UserId = userId,
            PreferredDateTime = preferredDateTime,
            Notes = cleanNotes,
            RequestStatus = ServiceRequestStatus.Pending,
            CreatedAtUtc = DateTime.UtcNow
        };
    }

    public static CleaningRequest Rehydrate(int id, int bookingId, int userId, DateTime preferredDateTime, string? notes,
        ServiceRequestStatus status, DateTime createdAtUtc, DateTime? updatedAtUtc) => new()
    {
        Id = id,
        BookingId = bookingId,
        UserId = userId,
        PreferredDateTime = preferredDateTime,
        Notes = notes,
        RequestStatus = status,
        CreatedAtUtc = createdAtUtc,
        UpdatedAtUtc = updatedAtUtc
    };
}
