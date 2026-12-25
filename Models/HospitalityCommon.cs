using Solene.Services;

namespace Solene.Models;

public enum ServiceRequestStatus { Pending, InProgress, Completed, Cancelled }

public enum MenuAvailability { Available, Unavailable }

public enum FoodOrderStatus { Pending, Preparing, OutForDelivery, Delivered, Cancelled }

public sealed class HospitalityException : ApiException
{
    public HospitalityException(string message, int status = 400) : base(message, status) { }
}

public static class FoodOrderStatusExtensions
{
    public static string ToDbValue(this FoodOrderStatus status) => status switch
    {
        FoodOrderStatus.OutForDelivery => "Out for Delivery",
        _ => status.ToString()
    };

    public static string ToDisplayLabel(this FoodOrderStatus status) => status switch
    {
        FoodOrderStatus.OutForDelivery => "Out for Delivery",
        _ => status.ToString()
    };

    public static FoodOrderStatus ParseDbValue(string value) => value switch
    {
        "Out for Delivery" => FoodOrderStatus.OutForDelivery,
        _ when Enum.TryParse<FoodOrderStatus>(value, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed) => parsed,
        _ => throw new HospitalityException($"Unknown food order status '{value}'.")
    };
}

/// <summary>
/// Abstract base class for in-stay guest service requests (LaundryRequest, CleaningRequest).
/// Encapsulates shared identity, status lifecycle, and polymorphic reference formatting.
/// </summary>
public abstract class GuestServiceRequest
{
    public int Id { get; protected set; }
    public int BookingId { get; protected set; }
    public int UserId { get; protected set; }
    public ServiceRequestStatus RequestStatus { get; protected set; }
    public DateTime CreatedAtUtc { get; protected set; }
    public DateTime? UpdatedAtUtc { get; protected set; }

    public abstract string ServiceTypeName { get; }
    public abstract string ReferencePrefix { get; }
    public string Reference => $"{ReferencePrefix}-{Id}";

    public ServiceRequestStatus? NextStatus => RequestStatus switch
    {
        ServiceRequestStatus.Pending => ServiceRequestStatus.InProgress,
        ServiceRequestStatus.InProgress => ServiceRequestStatus.Completed,
        _ => null
    };

    public bool CanCancelByGuest => RequestStatus == ServiceRequestStatus.Pending;

    public void AdvanceStatus()
    {
        var next = NextStatus ?? throw new HospitalityException($"{ServiceTypeName} {Reference} is already {RequestStatus} and cannot advance further.", 409);
        TransitionTo(next);
    }

    public void TransitionTo(ServiceRequestStatus target)
    {
        if (!Enum.IsDefined(target)) throw new HospitalityException("Invalid service request status.");
        if (RequestStatus is ServiceRequestStatus.Completed or ServiceRequestStatus.Cancelled)
            throw new HospitalityException($"{ServiceTypeName} {Reference} is already {RequestStatus}.", 409);
        if (target == RequestStatus) return;

        var valid = (RequestStatus, target) switch
        {
            (ServiceRequestStatus.Pending, ServiceRequestStatus.InProgress) => true,
            (ServiceRequestStatus.Pending, ServiceRequestStatus.Completed) => true,
            (ServiceRequestStatus.Pending, ServiceRequestStatus.Cancelled) => true,
            (ServiceRequestStatus.InProgress, ServiceRequestStatus.Completed) => true,
            (ServiceRequestStatus.InProgress, ServiceRequestStatus.Cancelled) => true,
            _ => false
        };
        if (!valid)
            throw new HospitalityException($"Cannot move {ServiceTypeName} from {RequestStatus} to {target}.", 409);

        RequestStatus = target;
        UpdatedAtUtc = DateTime.UtcNow;
    }

    public void CancelByGuest(int userId)
    {
        if (UserId != userId) throw new HospitalityException("Service request not found.", 404);
        if (!CanCancelByGuest)
            throw new HospitalityException("Only pending requests can be cancelled by the guest.", 409);
        TransitionTo(ServiceRequestStatus.Cancelled);
    }
}
