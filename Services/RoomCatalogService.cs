using Solene.Data;
using Solene.Models;

namespace Solene.Services;

// API shapes (what the browser receives). Kept separate from the domain classes so the database can change freely.
public sealed record RoomCardDto(int Id, string Name, int TypeId, string Type, string City, string Area, string Location,
    decimal Price, int MaxGuests, string Status, string? Cover);
public sealed record RoomImageDto(int Id, string Url, string? Caption, int SortOrder, bool IsPrimary);
public sealed record RoomImageInputDto(string Url, string? Caption, bool IsPrimary = false);
public sealed record UpsertRoomDto(string Name, int TypeId, string City, string Area, string Description,
    decimal Price, int MaxGuests, IReadOnlyList<string>? Amenities, AvailabilityStatus Status, IReadOnlyList<RoomImageInputDto>? Images = null);
public sealed record RoomDetailDto(int Id, string Name, int TypeId, string Type, string TypeDescription, string City, string Area,
    string Location, string Description, decimal Price, int MaxGuests, string Status, IReadOnlyList<string> Amenities,
    IReadOnlyList<RoomImageDto> Images);
public sealed record RoomSearchResult(int Count, IReadOnlyList<RoomCardDto> Rooms);

public interface IRoomCatalog
{
    Task<RoomSearchResult> SearchAsync(string? location, int? typeId, decimal? maxPrice, string? status, string? sort);
    Task<RoomDetailDto> GetAsync(int id);
    Task<RoomFilterOptions> GetFiltersAsync();
    Task<InventorySummary> GetSummaryAsync();
    Task<RoomCardDto> SetAvailabilityAsync(int id, AvailabilityStatus status);
    Task<RoomDetailDto> CreateRoomAsync(UpsertRoomDto dto);
    Task<RoomDetailDto> UpdateRoomAsync(int id, UpsertRoomDto dto);
    Task<RoomDetailDto> AddImageAsync(int roomId, RoomImageInputDto dto);
    Task<RoomDetailDto> SetPrimaryImageAsync(int roomId, int imageId);
    Task<RoomDetailDto> DeleteImageAsync(int roomId, int imageId);
}

public sealed class RoomCatalogService : IRoomCatalog
{
    private static readonly HashSet<string> Sorts = new() { "featured", "price_asc", "price_desc" };
    private readonly IRoomRepository _rooms;
    public RoomCatalogService(IRoomRepository rooms) => _rooms = rooms;

    public async Task<RoomSearchResult> SearchAsync(string? location, int? typeId, decimal? maxPrice, string? status, string? sort)
    {
        location = string.IsNullOrWhiteSpace(location) ? null : location.Trim();
        if (location is { Length: > 120 }) throw new ApiException("Location is too long.");
        if (maxPrice is <= 0) throw new ApiException("Maximum price must be greater than zero.");
        sort = string.IsNullOrWhiteSpace(sort) ? "featured" : sort.Trim().ToLowerInvariant();
        if (!Sorts.Contains(sort)) throw new ApiException("Unknown sort order.");

        AvailabilityStatus? st = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<AvailabilityStatus>(status, true, out var parsed) || !Enum.IsDefined(parsed))
                throw new ApiException("Unknown availability status.");
            st = parsed;
        }

        var found = await _rooms.SearchAsync(new RoomSearchCriteria(location, typeId, maxPrice, st, sort));
        return new RoomSearchResult(found.Count, found.Select(ToCard).ToList());
    }

    public async Task<RoomDetailDto> GetAsync(int id)
    {
        var r = await _rooms.GetByIdAsync(id) ?? throw new ApiException("This room doesn't exist or was removed.", 404);
        return new RoomDetailDto(r.Id, r.RoomName, r.Type.Id, r.Type.Name, r.Type.Description, r.City, r.Area, r.Location,
            r.Description, r.PricePerNight, r.MaxGuests, r.Status.ToString(), r.Amenities,
            r.Images.OrderBy(i => i.IsPrimary ? 0 : 1).ThenBy(i => i.SortOrder)
                .Select(i => new RoomImageDto(i.Id, i.ImageUrl, i.Caption, i.SortOrder, i.IsPrimary)).ToList());
    }

    public Task<RoomFilterOptions> GetFiltersAsync() => _rooms.GetFilterOptionsAsync();
    public Task<InventorySummary> GetSummaryAsync() => _rooms.GetSummaryAsync();

    public async Task<RoomCardDto> SetAvailabilityAsync(int id, AvailabilityStatus status)
    {
        if (!Enum.IsDefined(status)) throw new ApiException("Unknown availability status.");
        if (!await _rooms.SetAvailabilityAsync(id, status)) throw new ApiException("This room doesn't exist or was removed.", 404);
        var all = await _rooms.SearchAsync(new RoomSearchCriteria());
        return ToCard(all.First(r => r.Id == id));
    }

    public async Task<RoomDetailDto> CreateRoomAsync(UpsertRoomDto dto)
    {
        var (name, city, area, desc, amenities) = await ValidateRoomInputAsync(dto);
        var imgs = ValidateImages(dto.Images);
        var id = await _rooms.CreateRoomAsync(name, dto.TypeId, city, area, desc, decimal.Round(dto.Price, 2), dto.MaxGuests, amenities, dto.Status, imgs);
        return await GetAsync(id);
    }

    public async Task<RoomDetailDto> UpdateRoomAsync(int id, UpsertRoomDto dto)
    {
        var (name, city, area, desc, amenities) = await ValidateRoomInputAsync(dto);
        if (!await _rooms.UpdateRoomAsync(id, name, dto.TypeId, city, area, desc, decimal.Round(dto.Price, 2), dto.MaxGuests, amenities, dto.Status))
            throw new ApiException("This room doesn't exist or was removed.", 404);
        return await GetAsync(id);
    }

    public async Task<RoomDetailDto> AddImageAsync(int roomId, RoomImageInputDto dto)
    {
        _ = await _rooms.GetByIdAsync(roomId) ?? throw new ApiException("This room doesn't exist or was removed.", 404);
        var (url, caption) = ValidateSingleImage(dto.Url, dto.Caption);
        await _rooms.AddImageAsync(roomId, url, caption, dto.IsPrimary);
        return await GetAsync(roomId);
    }

    public async Task<RoomDetailDto> SetPrimaryImageAsync(int roomId, int imageId)
    {
        _ = await _rooms.GetByIdAsync(roomId) ?? throw new ApiException("This room doesn't exist or was removed.", 404);
        try { await _rooms.SetPrimaryImageAsync(roomId, imageId); }
        catch (Npgsql.PostgresException ex) when (ex.Code() == 50031) { throw new ApiException(ex.MessageText, 404); }
        return await GetAsync(roomId);
    }

    public async Task<RoomDetailDto> DeleteImageAsync(int roomId, int imageId)
    {
        if (!await _rooms.DeleteImageAsync(roomId, imageId))
            throw new ApiException("Room image not found.", 404);
        return await GetAsync(roomId);
    }

    private async Task<(string Name, string City, string Area, string Desc, string? Amenities)> ValidateRoomInputAsync(UpsertRoomDto d)
    {
        var name = (d.Name ?? "").Trim();
        var city = (d.City ?? "").Trim();
        var area = (d.Area ?? "").Trim();
        var desc = (d.Description ?? "").Trim();
        if (name.Length < 3 || name.Length > 120) throw new ApiException("Room name must be between 3 and 120 characters.");
        if (city.Length < 2 || city.Length > 60) throw new ApiException("City must be between 2 and 60 characters.");
        if (area.Length < 2 || area.Length > 80) throw new ApiException("Area must be between 2 and 80 characters.");
        if (desc.Length < 10 || desc.Length > 1000) throw new ApiException("Description must be between 10 and 1000 characters.");
        if (d.Price <= 0) throw new ApiException("Price per night must be greater than zero.");
        if (d.MaxGuests is < 1 or > 12) throw new ApiException("Max guests must be between 1 and 12.");
        if (!Enum.IsDefined(d.Status)) throw new ApiException("Unknown availability status.");

        var filters = await _rooms.GetFilterOptionsAsync();
        if (!filters.Types.Any(t => t.Id == d.TypeId)) throw new ApiException("Select a valid room type.");

        var amList = (d.Amenities ?? Array.Empty<string>())
            .Select(a => a.Trim()).Where(a => !string.IsNullOrEmpty(a)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var amCsv = amList.Count == 0 ? null : string.Join(",", amList);
        if (amCsv is { Length: > 400 }) throw new ApiException("Amenities list is too long.");
        return (name, city, area, desc, amCsv);
    }

    private static (string Url, string? Caption) ValidateSingleImage(string? rawUrl, string? rawCaption)
    {
        var url = (rawUrl ?? "").Trim();
        if (string.IsNullOrEmpty(url) || url.Length > 400) throw new ApiException("Provide a valid image path or URL (max 400 characters).");
        if (!url.StartsWith("/img/", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            throw new ApiException("Image URL must start with /img/, https://, or http://.");
        var caption = string.IsNullOrWhiteSpace(rawCaption) ? null : rawCaption.Trim();
        if (caption is { Length: > 120 }) throw new ApiException("Image caption must be 120 characters or fewer.");
        return (url, caption);
    }

    private static IReadOnlyList<(string Url, string? Caption, bool IsPrimary)> ValidateImages(IReadOnlyList<RoomImageInputDto>? images)
    {
        if (images is null || images.Count == 0) return Array.Empty<(string, string?, bool)>();
        var list = new List<(string, string?, bool)>();
        foreach (var img in images)
        {
            var (url, caption) = ValidateSingleImage(img.Url, img.Caption);
            list.Add((url, caption, img.IsPrimary));
        }
        return list;
    }

    private static RoomCardDto ToCard(Room r) => new(r.Id, r.RoomName, r.Type.Id, r.Type.Name, r.City, r.Area, r.Location,
        r.PricePerNight, r.MaxGuests, r.Status.ToString(), r.Cover?.ImageUrl);
}
