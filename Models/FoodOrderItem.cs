namespace Solene.Models;

/// <summary>FR-09: Junction line item linking a FoodOrder to a MenuItem with computed subtotal.</summary>
public sealed class FoodOrderItem
{
    public const int MaxQuantityPerLine = 50;

    public int Id { get; private set; }
    public int FoodOrderId { get; private set; }
    public int MenuItemId { get; private set; }
    public string ItemName { get; private set; } = "";
    public string Category { get; private set; } = "";
    public int Quantity { get; private set; }
    public decimal UnitPrice { get; private set; }

    public decimal Subtotal => decimal.Round(Quantity * UnitPrice, 2);

    private FoodOrderItem() { }

    public static FoodOrderItem Create(MenuItem item, int quantity)
    {
        if (!item.IsAvailable)
            throw new HospitalityException($"'{item.ItemName}' is currently unavailable.", 409);
        if (quantity < 1 || quantity > MaxQuantityPerLine)
            throw new HospitalityException($"Quantity for '{item.ItemName}' must be between 1 and {MaxQuantityPerLine}.");
        if (item.Price <= 0)
            throw new HospitalityException($"'{item.ItemName}' has an invalid price.");

        return new FoodOrderItem
        {
            MenuItemId = item.Id,
            ItemName = item.ItemName,
            Category = item.Category,
            Quantity = quantity,
            UnitPrice = item.Price
        };
    }

    public static FoodOrderItem Rehydrate(int id, int foodOrderId, int menuItemId, string itemName, string category,
        int quantity, decimal unitPrice) => new()
    {
        Id = id,
        FoodOrderId = foodOrderId,
        MenuItemId = menuItemId,
        ItemName = itemName,
        Category = category,
        Quantity = quantity,
        UnitPrice = unitPrice
    };
}
