namespace Solene.Models;

public enum AvailabilityStatus { Available, Booked, Maintenance }

/// <summary>Category of room: Single, Double, Twin, Deluxe, Suite or Shared.</summary>
public sealed class RoomType
{
    public int Id { get; init; }
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
}

/// <summary>One photo in a room's gallery. Url is a path under wwwroot or a full https:// address.</summary>
public sealed class RoomImage
{
    public int Id { get; init; }
    public int RoomId { get; init; }
    public string ImageUrl { get; init; } = "";
    public string? Caption { get; init; }
    public int SortOrder { get; init; }
    public bool IsPrimary { get; init; }
}

public sealed class Room
{
    public int Id { get; init; }
    public string RoomName { get; init; } = "";
    public RoomType Type { get; init; } = new();
    public string City { get; init; } = "";
    public string Area { get; init; } = "";
    public string Description { get; init; } = "";
    public decimal PricePerNight { get; init; }
    public int MaxGuests { get; init; }
    public AvailabilityStatus Status { get; init; }
    public IReadOnlyList<string> Amenities { get; init; } = Array.Empty<string>();
    public IReadOnlyList<RoomImage> Images { get; init; } = Array.Empty<RoomImage>();

    public string Location => $"{Area}, {City}";
    public bool IsBookable => Status == AvailabilityStatus.Available;

    /// <summary>The primary image, or the first one if none is flagged.</summary>
    public RoomImage? Cover => Images.FirstOrDefault(i => i.IsPrimary) ?? Images.OrderBy(i => i.SortOrder).FirstOrDefault();

    public static IReadOnlyList<string> ParseAmenities(string? csv) =>
        string.IsNullOrWhiteSpace(csv)
            ? Array.Empty<string>()
            : csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

/// <summary>What the customer typed into the filter bar. Null means "do not filter".</summary>
public sealed record RoomSearchCriteria(
    string? Location = null, int? RoomTypeId = null, decimal? MaxPrice = null,
    AvailabilityStatus? Status = null, string Sort = "featured");

public sealed record LocationOption(string City, string Area, int Rooms);
public sealed record RoomFilterOptions(IReadOnlyList<RoomType> Types, IReadOnlyList<LocationOption> Locations, decimal MinPrice, decimal MaxPrice);
public sealed record TypeCount(string Type, int Rooms);
public sealed record InventorySummary(int Total, int Available, int Booked, int Maintenance, decimal AvgPrice, IReadOnlyList<TypeCount> ByType);
