using System.Globalization;
using Solene.Data;
using Solene.Models;

namespace Solene.Services;

public sealed record ActiveStayDto(int BookingId, string Reference, int RoomId, string RoomName, string Location,
    string CheckIn, string CheckOut, string Phase);

public sealed record LaundryRequestDto(int Id, string Reference, int BookingId, string BookingRef, string RoomName,
    string GuestName, string GuestEmail, string RequestDate, string Details, string Status, string? NextStatus,
    bool CanCancel, DateTime CreatedAtUtc, DateTime? UpdatedAtUtc);

public sealed record CleaningRequestDto(int Id, string Reference, int BookingId, string BookingRef, string RoomName,
    string GuestName, string GuestEmail, string PreferredDateTime, string? Notes, string Status, string? NextStatus,
    bool CanCancel, DateTime CreatedAtUtc, DateTime? UpdatedAtUtc);

public sealed record MenuItemDto(int Id, string ItemName, string Description, decimal Price, string Category,
    string AvailabilityStatus, bool IsAvailable);

public sealed record FoodOrderItemDto(int Id, int MenuItemId, string ItemName, string Category,
    int Quantity, decimal UnitPrice, decimal Subtotal);

public sealed record FoodOrderDto(int Id, string Reference, int BookingId, string BookingRef, string RoomName,
    string GuestName, string GuestEmail, DateTime OrderDateTimeUtc, string DeliveryRoom, decimal TotalAmount,
    string Status, string? NextStatus, bool CanCancel, string? Notes, DateTime? UpdatedAtUtc,
    IReadOnlyList<FoodOrderItemDto> Items);

public sealed record GuestServicesOverviewDto(
    IReadOnlyList<ActiveStayDto> ActiveBookings,
    IReadOnlyList<LaundryRequestDto> LaundryRequests,
    IReadOnlyList<CleaningRequestDto> CleaningRequests,
    IReadOnlyList<MenuItemDto> MenuItems,
    IReadOnlyList<FoodOrderDto> FoodOrders);

public sealed record AdminServicesOverviewDto(
    IReadOnlyList<LaundryRequestDto> LaundryRequests,
    IReadOnlyList<CleaningRequestDto> CleaningRequests,
    IReadOnlyList<FoodOrderDto> FoodOrders);

public sealed record CreateLaundryDto(int BookingId, string RequestDate, string Details);
public sealed record CreateCleaningDto(int BookingId, string PreferredDateTime, string? Notes);
public sealed record OrderLineInputDto(int MenuItemId, int Quantity);
public sealed record CreateFoodOrderDto(int BookingId, IReadOnlyList<OrderLineInputDto> Items, string? Notes);
public sealed record CreateMenuItemDto(string ItemName, string Description, decimal Price, string Category, bool Available = true);
public sealed record UpdateServiceStatusDto(string? Status, bool Advance = false);

public interface IHospitalityService
{
    Task<GuestServicesOverviewDto> GetCustomerOverviewAsync(int userId);
    Task<LaundryRequestDto> CreateLaundryAsync(int userId, CreateLaundryDto dto);
    Task<LaundryRequestDto> CancelLaundryAsync(int userId, int id);
    Task<CleaningRequestDto> CreateCleaningAsync(int userId, CreateCleaningDto dto);
    Task<CleaningRequestDto> CancelCleaningAsync(int userId, int id);
    Task<IReadOnlyList<MenuItemDto>> ListMenuAsync(bool availableOnly);
    Task<FoodOrderDto> CreateFoodOrderAsync(int userId, CreateFoodOrderDto dto);
    Task<FoodOrderDto> CancelFoodOrderAsync(int userId, int id);

    Task<AdminServicesOverviewDto> GetAdminOverviewAsync();
    Task<LaundryRequestDto> UpdateLaundryStatusAdminAsync(int id, UpdateServiceStatusDto dto);
    Task<CleaningRequestDto> UpdateCleaningStatusAdminAsync(int id, UpdateServiceStatusDto dto);
    Task<FoodOrderDto> UpdateFoodOrderStatusAdminAsync(int id, UpdateServiceStatusDto dto);
    Task<MenuItemDto> ToggleMenuAvailabilityAsync(int id);
    Task<MenuItemDto> CreateMenuItemAsync(CreateMenuItemDto dto);
}

public sealed class HospitalityService : IHospitalityService
{
    private readonly IHospitalityRepository _repo;
    private readonly IBookingRepository _bookings;
    private readonly TimeProvider _clock;

    public HospitalityService(IHospitalityRepository repo, IBookingRepository bookings, TimeProvider clock) =>
        (_repo, _bookings, _clock) = (repo, bookings, clock);

    private DateTime NowLocal => _clock.GetLocalNow().DateTime;
    private DateOnly Today => DateOnly.FromDateTime(NowLocal);

    private async Task<BookingView> RequireActiveBookingAsync(int userId, int bookingId)
    {
        var view = await _bookings.GetForUserAsync(bookingId, userId)
            ?? throw new HospitalityException("Booking not found.", 404);
        if (!view.Booking.IsActiveForServices(Today))
            throw new HospitalityException("Guest services are only available for confirmed active or upcoming bookings.", 409);
        return view;
    }

    public async Task<GuestServicesOverviewDto> GetCustomerOverviewAsync(int userId)
    {
        var today = Today;
        var bookings = (await _bookings.ListByUserAsync(userId))
            .Where(b => b.Booking.IsActiveForServices(today))
            .OrderBy(b => b.Booking.Stay.CheckIn)
            .Select(b => new ActiveStayDto(
                b.Booking.Id, b.Booking.Reference, b.Booking.RoomId, b.RoomName, b.Location,
                b.Booking.Stay.CheckIn.ToString("yyyy-MM-dd"), b.Booking.Stay.CheckOut.ToString("yyyy-MM-dd"),
                b.Booking.PhaseOn(today).ToString()))
            .ToList();

        var laundry = (await _repo.ListLaundryByUserAsync(userId)).Select(ToDto).ToList();
        var cleaning = (await _repo.ListCleaningByUserAsync(userId)).Select(ToDto).ToList();
        var menu = (await _repo.ListMenuItemsAsync(availableOnly: false)).Select(ToDto).ToList();
        var orders = (await _repo.ListFoodOrdersByUserAsync(userId)).Select(ToDto).ToList();

        return new GuestServicesOverviewDto(bookings, laundry, cleaning, menu, orders);
    }

    public async Task<LaundryRequestDto> CreateLaundryAsync(int userId, CreateLaundryDto dto)
    {
        var booking = await RequireActiveBookingAsync(userId, dto.BookingId);
        if (!DateOnly.TryParseExact(dto.RequestDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var reqDate))
            throw new HospitalityException("Choose a valid laundry pickup date.");
        if (reqDate > booking.Booking.Stay.CheckOut)
            throw new HospitalityException($"Pickup date must be on or before your check-out ({booking.Booking.Stay.CheckOut:yyyy-MM-dd}).");

        var entity = LaundryRequest.Create(dto.BookingId, userId, reqDate, dto.Details, Today);
        var id = await _repo.CreateLaundryAsync(entity);
        return ToDto((await _repo.GetLaundryByIdAsync(id))!);
    }

    public async Task<LaundryRequestDto> CancelLaundryAsync(int userId, int id)
    {
        var view = await _repo.GetLaundryByIdAsync(id) ?? throw new HospitalityException("Laundry request not found.", 404);
        view.Request.CancelByGuest(userId);
        await _repo.UpdateLaundryStatusAsync(id, view.Request.RequestStatus, view.Request.UpdatedAtUtc!.Value);
        return ToDto((await _repo.GetLaundryByIdAsync(id))!);
    }

    public async Task<CleaningRequestDto> CreateCleaningAsync(int userId, CreateCleaningDto dto)
    {
        var booking = await RequireActiveBookingAsync(userId, dto.BookingId);
        if (!DateTime.TryParse(dto.PreferredDateTime, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var pref))
            throw new HospitalityException("Choose a valid preferred date and time for room cleaning.");
        var prefDate = DateOnly.FromDateTime(pref);
        if (prefDate > booking.Booking.Stay.CheckOut)
            throw new HospitalityException($"Preferred cleaning date must be on or before check-out ({booking.Booking.Stay.CheckOut:yyyy-MM-dd}).");

        var entity = CleaningRequest.Create(dto.BookingId, userId, pref, dto.Notes, NowLocal);
        var id = await _repo.CreateCleaningAsync(entity);
        return ToDto((await _repo.GetCleaningByIdAsync(id))!);
    }

    public async Task<CleaningRequestDto> CancelCleaningAsync(int userId, int id)
    {
        var view = await _repo.GetCleaningByIdAsync(id) ?? throw new HospitalityException("Cleaning request not found.", 404);
        view.Request.CancelByGuest(userId);
        await _repo.UpdateCleaningStatusAsync(id, view.Request.RequestStatus, view.Request.UpdatedAtUtc!.Value);
        return ToDto((await _repo.GetCleaningByIdAsync(id))!);
    }

    public async Task<IReadOnlyList<MenuItemDto>> ListMenuAsync(bool availableOnly) =>
        (await _repo.ListMenuItemsAsync(availableOnly)).Select(ToDto).ToList();

    public async Task<FoodOrderDto> CreateFoodOrderAsync(int userId, CreateFoodOrderDto dto)
    {
        var booking = await RequireActiveBookingAsync(userId, dto.BookingId);
        if (dto.Items is null || dto.Items.Count == 0)
            throw new HospitalityException("Add at least one item to your food order.");

        // Combine duplicate menu item lines cleanly so subtotals and quantities stay accurate.
        var grouped = dto.Items
            .GroupBy(i => i.MenuItemId)
            .Select(g => (MenuItemId: g.Key, Quantity: g.Sum(x => x.Quantity)))
            .Where(x => x.Quantity > 0)
            .ToList();
        if (grouped.Count == 0)
            throw new HospitalityException("Select at least one item with quantity 1 or more.");

        var menuById = (await _repo.ListMenuItemsAsync(availableOnly: false)).ToDictionary(m => m.Id);
        var lines = new List<FoodOrderItem>();
        foreach (var g in grouped)
        {
            if (!menuById.TryGetValue(g.MenuItemId, out var menuItem))
                throw new HospitalityException("One of the selected menu items no longer exists.", 404);
            lines.Add(FoodOrderItem.Create(menuItem, g.Quantity));
        }

        var order = FoodOrder.Create(dto.BookingId, userId, booking.RoomName, lines, dto.Notes);
        var id = await _repo.CreateFoodOrderAsync(order);
        return ToDto((await _repo.GetFoodOrderByIdAsync(id))!);
    }

    public async Task<FoodOrderDto> CancelFoodOrderAsync(int userId, int id)
    {
        var view = await _repo.GetFoodOrderByIdAsync(id) ?? throw new HospitalityException("Food order not found.", 404);
        view.Order.CancelByGuest(userId);
        await _repo.UpdateFoodOrderStatusAsync(id, view.Order.OrderStatus, view.Order.UpdatedAtUtc!.Value);
        return ToDto((await _repo.GetFoodOrderByIdAsync(id))!);
    }

    /* ---------------- Admin Control Panel (FR-10) ---------------- */
    public async Task<AdminServicesOverviewDto> GetAdminOverviewAsync()
    {
        var laundry = (await _repo.ListAllLaundryAsync()).Select(ToDto).ToList();
        var cleaning = (await _repo.ListAllCleaningAsync()).Select(ToDto).ToList();
        var orders = (await _repo.ListAllFoodOrdersAsync()).Select(ToDto).ToList();
        return new AdminServicesOverviewDto(laundry, cleaning, orders);
    }

    public async Task<LaundryRequestDto> UpdateLaundryStatusAdminAsync(int id, UpdateServiceStatusDto dto)
    {
        var view = await _repo.GetLaundryByIdAsync(id) ?? throw new HospitalityException("Laundry request not found.", 404);
        ApplyRequestTransition(view.Request, dto);
        await _repo.UpdateLaundryStatusAsync(id, view.Request.RequestStatus, view.Request.UpdatedAtUtc ?? DateTime.UtcNow);
        return ToDto((await _repo.GetLaundryByIdAsync(id))!);
    }

    public async Task<CleaningRequestDto> UpdateCleaningStatusAdminAsync(int id, UpdateServiceStatusDto dto)
    {
        var view = await _repo.GetCleaningByIdAsync(id) ?? throw new HospitalityException("Cleaning request not found.", 404);
        ApplyRequestTransition(view.Request, dto);
        await _repo.UpdateCleaningStatusAsync(id, view.Request.RequestStatus, view.Request.UpdatedAtUtc ?? DateTime.UtcNow);
        return ToDto((await _repo.GetCleaningByIdAsync(id))!);
    }

    private static void ApplyRequestTransition(GuestServiceRequest req, UpdateServiceStatusDto dto)
    {
        if (dto.Advance || string.IsNullOrWhiteSpace(dto.Status))
        {
            req.AdvanceStatus();
            return;
        }
        if (!Enum.TryParse<ServiceRequestStatus>(dto.Status, ignoreCase: true, out var target) || !Enum.IsDefined(target))
            throw new HospitalityException("Invalid service status.");
        req.TransitionTo(target);
    }

    public async Task<FoodOrderDto> UpdateFoodOrderStatusAdminAsync(int id, UpdateServiceStatusDto dto)
    {
        var view = await _repo.GetFoodOrderByIdAsync(id) ?? throw new HospitalityException("Food order not found.", 404);
        if (dto.Advance || string.IsNullOrWhiteSpace(dto.Status))
            view.Order.AdvanceStatus();
        else
            view.Order.TransitionTo(FoodOrderStatusExtensions.ParseDbValue(dto.Status.Trim()));

        await _repo.UpdateFoodOrderStatusAsync(id, view.Order.OrderStatus, view.Order.UpdatedAtUtc ?? DateTime.UtcNow);
        return ToDto((await _repo.GetFoodOrderByIdAsync(id))!);
    }

    public async Task<MenuItemDto> ToggleMenuAvailabilityAsync(int id)
    {
        var item = await _repo.GetMenuItemByIdAsync(id) ?? throw new HospitalityException("Menu item not found.", 404);
        var next = item.ToggleAvailability();
        await _repo.UpdateMenuAvailabilityAsync(id, next);
        return ToDto(item);
    }

    public async Task<MenuItemDto> CreateMenuItemAsync(CreateMenuItemDto dto)
    {
        var item = MenuItem.Create(dto.ItemName, dto.Description, dto.Price, dto.Category,
            dto.Available ? MenuAvailability.Available : MenuAvailability.Unavailable);
        var id = await _repo.CreateMenuItemAsync(item);
        return ToDto((await _repo.GetMenuItemByIdAsync(id))!);
    }

    /* ---------------- DTO Mappers ---------------- */
    private static LaundryRequestDto ToDto(LaundryRequestView v) => new(
        v.Request.Id, v.Request.Reference, v.Request.BookingId, v.BookingRef, v.RoomName,
        v.GuestName, v.GuestEmail, v.Request.RequestDate.ToString("yyyy-MM-dd"),
        v.Request.Details, v.Request.RequestStatus.ToString(), v.Request.NextStatus?.ToString(),
        v.Request.CanCancelByGuest, v.Request.CreatedAtUtc, v.Request.UpdatedAtUtc);

    private static CleaningRequestDto ToDto(CleaningRequestView v) => new(
        v.Request.Id, v.Request.Reference, v.Request.BookingId, v.BookingRef, v.RoomName,
        v.GuestName, v.GuestEmail, v.Request.PreferredDateTime.ToString("yyyy-MM-ddTHH:mm"),
        v.Request.Notes, v.Request.RequestStatus.ToString(), v.Request.NextStatus?.ToString(),
        v.Request.CanCancelByGuest, v.Request.CreatedAtUtc, v.Request.UpdatedAtUtc);

    private static MenuItemDto ToDto(MenuItem m) => new(
        m.Id, m.ItemName, m.Description, m.Price, m.Category, m.AvailabilityStatus.ToString(), m.IsAvailable);

    private static FoodOrderDto ToDto(FoodOrderView v) => new(
        v.Order.Id, v.Order.Reference, v.Order.BookingId, v.BookingRef, v.RoomName,
        v.GuestName, v.GuestEmail, v.Order.OrderDateTimeUtc, v.Order.DeliveryRoom,
        v.Order.TotalAmount, v.Order.OrderStatus.ToDisplayLabel(),
        v.Order.NextStatus?.ToDisplayLabel(), v.Order.CanCancelByGuest,
        v.Order.Notes, v.Order.UpdatedAtUtc,
        v.Order.Items.Select(i => new FoodOrderItemDto(i.Id, i.MenuItemId, i.ItemName, i.Category, i.Quantity, i.UnitPrice, i.Subtotal)).ToList());
}
