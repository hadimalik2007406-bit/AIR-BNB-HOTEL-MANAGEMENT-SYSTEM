namespace Solene.Models;

/// <summary>FR-09 / FR-10: A food or beverage item available for room delivery.</summary>
public sealed class MenuItem
{
    public int Id { get; private set; }
    public string ItemName { get; private set; } = "";
    public string Description { get; private set; } = "";
    public decimal Price { get; private set; }
    public string Category { get; private set; } = "";
    public MenuAvailability AvailabilityStatus { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    public bool IsAvailable => AvailabilityStatus == MenuAvailability.Available;

    private MenuItem() { }

    public static MenuItem Create(string itemName, string description, decimal price, string category, MenuAvailability status = MenuAvailability.Available)
    {
        var name = (itemName ?? "").Trim();
        var desc = (description ?? "").Trim();
        var cat = (category ?? "").Trim();

        if (name.Length < 2 || name.Length > 120) throw new HospitalityException("Item name must be between 2 and 120 characters.");
        if (desc.Length < 4 || desc.Length > 400) throw new HospitalityException("Description must be between 4 and 400 characters.");
        if (price <= 0) throw new HospitalityException("Menu item price must be greater than zero.");
        if (cat.Length < 2 || cat.Length > 50) throw new HospitalityException("Category must be between 2 and 50 characters.");
        if (!Enum.IsDefined(status)) throw new HospitalityException("Invalid availability status.");

        return new MenuItem
        {
            ItemName = name,
            Description = desc,
            Price = decimal.Round(price, 2),
            Category = cat,
            AvailabilityStatus = status,
            CreatedAtUtc = DateTime.UtcNow
        };
    }

    public MenuAvailability ToggleAvailability()
    {
        AvailabilityStatus = AvailabilityStatus == MenuAvailability.Available
            ? MenuAvailability.Unavailable
            : MenuAvailability.Available;
        return AvailabilityStatus;
    }

    public void SetAvailability(MenuAvailability status)
    {
        if (!Enum.IsDefined(status)) throw new HospitalityException("Invalid availability status.");
        AvailabilityStatus = status;
    }

    public static MenuItem Rehydrate(int id, string itemName, string description, decimal price, string category,
        MenuAvailability status, DateTime createdAtUtc) => new()
    {
        Id = id,
        ItemName = itemName,
        Description = description,
        Price = price,
        Category = category,
        AvailabilityStatus = status,
        CreatedAtUtc = createdAtUtc
    };
}
