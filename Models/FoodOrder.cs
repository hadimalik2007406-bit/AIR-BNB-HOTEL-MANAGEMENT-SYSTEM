namespace Solene.Models;

/// <summary>FR-09 / FR-10: Room-delivery food order aggregating FoodOrderItem lines and enforcing order status progression.</summary>
public sealed class FoodOrder
{
    private readonly List<FoodOrderItem> _items = new();

    public int Id { get; private set; }
    public string Reference => $"FO-{Id}";
    public int BookingId { get; private set; }
    public int UserId { get; private set; }
    public DateTime OrderDateTimeUtc { get; private set; }
    public string DeliveryRoom { get; private set; } = "";
    public FoodOrderStatus OrderStatus { get; private set; }
    public string? Notes { get; private set; }
    public DateTime? UpdatedAtUtc { get; private set; }
    public IReadOnlyList<FoodOrderItem> Items => _items;

    public decimal TotalAmount => decimal.Round(_items.Sum(i => i.Subtotal), 2);

    public FoodOrderStatus? NextStatus => OrderStatus switch
    {
        FoodOrderStatus.Pending => FoodOrderStatus.Preparing,
        FoodOrderStatus.Preparing => FoodOrderStatus.OutForDelivery,
        FoodOrderStatus.OutForDelivery => FoodOrderStatus.Delivered,
        _ => null
    };

    public bool CanCancelByGuest => OrderStatus == FoodOrderStatus.Pending;

    private FoodOrder() { }

    public static FoodOrder Create(int bookingId, int userId, string deliveryRoom, IEnumerable<FoodOrderItem> items, string? notes)
    {
        if (bookingId <= 0) throw new HospitalityException("Choose an active booking.");
        var room = (deliveryRoom ?? "").Trim();
        if (room.Length < 2 || room.Length > 120) throw new HospitalityException("Delivery room is required.");
        var cleanNotes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        if (cleanNotes is { Length: > 400 }) throw new HospitalityException("Delivery notes must be 400 characters or fewer.");

        var itemList = items?.ToList() ?? new List<FoodOrderItem>();
        if (itemList.Count == 0) throw new HospitalityException("Add at least one menu item to place an order.");

        var order = new FoodOrder
        {
            BookingId = bookingId,
            UserId = userId,
            OrderDateTimeUtc = DateTime.UtcNow,
            DeliveryRoom = room,
            OrderStatus = FoodOrderStatus.Pending,
            Notes = cleanNotes
        };
        order._items.AddRange(itemList);
        return order;
    }

    public void AdvanceStatus()
    {
        var next = NextStatus ?? throw new HospitalityException($"Food order {Reference} is already {OrderStatus.ToDisplayLabel()}.", 409);
        TransitionTo(next);
    }

    public void TransitionTo(FoodOrderStatus target)
    {
        if (!Enum.IsDefined(target)) throw new HospitalityException("Invalid food order status.");
        if (OrderStatus is FoodOrderStatus.Delivered or FoodOrderStatus.Cancelled)
            throw new HospitalityException($"Food order {Reference} is already {OrderStatus.ToDisplayLabel()}.", 409);
        if (target == OrderStatus) return;

        var valid = (OrderStatus, target) switch
        {
            (FoodOrderStatus.Pending, FoodOrderStatus.Preparing) => true,
            (FoodOrderStatus.Pending, FoodOrderStatus.OutForDelivery) => true,
            (FoodOrderStatus.Pending, FoodOrderStatus.Delivered) => true,
            (FoodOrderStatus.Pending, FoodOrderStatus.Cancelled) => true,
            (FoodOrderStatus.Preparing, FoodOrderStatus.OutForDelivery) => true,
            (FoodOrderStatus.Preparing, FoodOrderStatus.Delivered) => true,
            (FoodOrderStatus.Preparing, FoodOrderStatus.Cancelled) => true,
            (FoodOrderStatus.OutForDelivery, FoodOrderStatus.Delivered) => true,
            (FoodOrderStatus.OutForDelivery, FoodOrderStatus.Cancelled) => true,
            _ => false
        };
        if (!valid)
            throw new HospitalityException($"Cannot move food order from {OrderStatus.ToDisplayLabel()} to {target.ToDisplayLabel()}.", 409);

        OrderStatus = target;
        UpdatedAtUtc = DateTime.UtcNow;
    }

    public void CancelByGuest(int userId)
    {
        if (UserId != userId) throw new HospitalityException("Food order not found.", 404);
        if (!CanCancelByGuest)
            throw new HospitalityException("Only pending food orders can be cancelled before preparation starts.", 409);
        TransitionTo(FoodOrderStatus.Cancelled);
    }

    public static FoodOrder Rehydrate(int id, int bookingId, int userId, DateTime orderDateTimeUtc, string deliveryRoom,
        FoodOrderStatus status, string? notes, DateTime? updatedAtUtc, IEnumerable<FoodOrderItem> items)
    {
        var order = new FoodOrder
        {
            Id = id,
            BookingId = bookingId,
            UserId = userId,
            OrderDateTimeUtc = orderDateTimeUtc,
            DeliveryRoom = deliveryRoom,
            OrderStatus = status,
            Notes = notes,
            UpdatedAtUtc = updatedAtUtc
        };
        order._items.AddRange(items);
        return order;
    }
}
