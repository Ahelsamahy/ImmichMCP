using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;
using ImmichMCP.Client;
using ImmichMCP.Models.Common;
using ImmichMCP.Models.Assets;
using ImmichMCP.Models.Search;
using static ImmichMCP.Utils.ParsingHelpers;

namespace ImmichMCP.Tools;

/// <summary>
/// MCP tools for search operations.
/// </summary>
[McpServerToolType]
public static class SearchTools
{
    private const string PersonNamesDescription =
        "Filter by person NAMES (comma-separated, e.g. 'Alice,Bob'); resolved to person IDs. " +
        "Assets must contain ALL listed people. Can be combined with person_ids.";

    [McpServerTool(Name = "immich_search_metadata")]
    [Description("Search assets by metadata filters (dates, type, person, album, tag, location, camera, description, file name). " +
                 "All filters combine with AND, e.g. person_names + type=VIDEO + taken_after. Results include local_path " +
                 "(when LOCAL_PATH_MAP is set), file size, width/height, description and people names.")]
    public static async Task<string> MetadataSearch(
        ImmichClient client,
        [Description("Page number (default: 1)")] int page = 1,
        [Description("Page size (default: 25, max: 100)")] int size = 25,
        [Description("Asset type: IMAGE, VIDEO, or ALL")] string? type = null,
        [Description("Filter by favorite status")] bool? isFavorite = null,
        [Description("Filter by archived status")] bool? isArchived = null,
        [Description("Filter by trashed status")] bool? isTrashed = null,
        [Description("Filter assets taken after this date (YYYY-MM-DD)")] string? takenAfter = null,
        [Description("Filter assets taken before this date (YYYY-MM-DD)")] string? takenBefore = null,
        [Description("Filter by city")] string? city = null,
        [Description("Filter by state/province")] string? state = null,
        [Description("Filter by country")] string? country = null,
        [Description("Filter by camera make")] string? make = null,
        [Description("Filter by camera model")] string? model = null,
        [Description("Filter by lens model")] string? lensModel = null,
        [Description("Filter by person IDs (comma-separated UUIDs)")] string? personIds = null,
        [Description(PersonNamesDescription)] string? personNames = null,
        [Description("Filter by album IDs (comma-separated UUIDs)")] string? albumIds = null,
        [Description("Filter by tag IDs (comma-separated UUIDs)")] string? tagIds = null,
        [Description("Filter by star rating (1-5)")] int? rating = null,
        [Description("Only assets that are in no album")] bool? isNotInAlbum = null,
        [Description("Filter by description text (the asset's caption, e.g. notes from an XMP sidecar)")] string? description = null,
        [Description("Filter by original file name (partial match)")] string? originalFileName = null,
        [Description("Sort order: asc or desc")] string? order = null)
    {
        size = ClampPageSize(size, 100);
        page = Math.Max(page, 1);

        var (resolvedPersonIds, personError) = await ResolvePersonIdsAsync(client, personIds, personNames).ConfigureAwait(false);
        if (personError != null)
        {
            return personError;
        }

        var request = new MetadataSearchRequest
        {
            Page = page,
            Size = size,
            Type = NormalizeType(type),
            IsFavorite = isFavorite,
            Visibility = VisibilityFromArchived(isArchived),
            WithDeleted = isTrashed == true ? true : null,
            TrashedAfter = isTrashed == true ? DateTime.UnixEpoch : null,
            TakenAfter = ParseDate(takenAfter),
            TakenBefore = ParseDate(takenBefore),
            City = city,
            State = state,
            Country = country,
            Make = make,
            Model = model,
            LensModel = lensModel,
            PersonIds = resolvedPersonIds,
            AlbumIds = ParseStringArray(albumIds),
            TagIds = ParseStringArray(tagIds),
            Rating = rating,
            IsNotInAlbum = isNotInAlbum,
            Description = description,
            OriginalFileName = originalFileName,
            Order = order,
            WithExif = true,
            WithPeople = true
        };

        var result = await client.SearchMetadataAsync(request).ConfigureAwait(false);
        return SearchResponse(client, result, page, size);
    }

    [McpServerTool(Name = "immich_search_smart")]
    [Description("ML-based semantic search using CLIP, e.g. 'sunset at the beach'. CLIP always returns a ranked list, " +
                 "so later results get loose: narrow it with type, dates, person_names, album_ids or tag_ids, and keep " +
                 "the page size small. Results do not include people names (use immich_search_metadata for that).")]
    public static async Task<string> SmartSearch(
        ImmichClient client,
        [Description("Natural language search query")] string query,
        [Description("Page number (default: 1)")] int page = 1,
        [Description("Page size (default: 25, max: 100)")] int size = 25,
        [Description("Asset type: IMAGE, VIDEO, or ALL")] string? type = null,
        [Description("Filter by favorite status")] bool? isFavorite = null,
        [Description("Filter by archived status")] bool? isArchived = null,
        [Description("Filter assets taken after this date (YYYY-MM-DD)")] string? takenAfter = null,
        [Description("Filter assets taken before this date (YYYY-MM-DD)")] string? takenBefore = null,
        [Description("Filter by city")] string? city = null,
        [Description("Filter by state/province")] string? state = null,
        [Description("Filter by country")] string? country = null,
        [Description("Filter by camera make")] string? make = null,
        [Description("Filter by camera model")] string? model = null,
        [Description("Filter by person IDs (comma-separated UUIDs)")] string? personIds = null,
        [Description(PersonNamesDescription)] string? personNames = null,
        [Description("Filter by album IDs (comma-separated UUIDs)")] string? albumIds = null,
        [Description("Filter by tag IDs (comma-separated UUIDs)")] string? tagIds = null,
        [Description("Filter by star rating (1-5)")] int? rating = null)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            var errorResponse = McpErrorResponse.Create(
                ErrorCodes.Validation,
                "Search query is required",
                meta: new McpMeta { ImmichBaseUrl = client.BaseUrl }
            );
            return JsonSerializer.Serialize(errorResponse);
        }

        size = ClampPageSize(size, 100);
        page = Math.Max(page, 1);

        var (resolvedPersonIds, personError) = await ResolvePersonIdsAsync(client, personIds, personNames).ConfigureAwait(false);
        if (personError != null)
        {
            return personError;
        }

        var request = new SmartSearchRequest
        {
            Query = query,
            Page = page,
            Size = size,
            Type = NormalizeType(type),
            IsFavorite = isFavorite,
            Visibility = VisibilityFromArchived(isArchived),
            TakenAfter = ParseDate(takenAfter),
            TakenBefore = ParseDate(takenBefore),
            City = city,
            State = state,
            Country = country,
            Make = make,
            Model = model,
            PersonIds = resolvedPersonIds,
            AlbumIds = ParseStringArray(albumIds),
            TagIds = ParseStringArray(tagIds),
            Rating = rating,
            WithExif = true
        };

        var result = await client.SearchSmartAsync(request).ConfigureAwait(false);
        return SearchResponse(client, result, page, size);
    }

    [McpServerTool(Name = "immich_search_ocr")]
    [Description("OCR search: find assets by text recognised inside images (signs, documents, receipts, screenshots). Requires Immich 2.2+ with OCR enabled on the ML container.")]
    public static async Task<string> OcrSearch(
        ImmichClient client,
        [Description("Text to search for inside images (case-insensitive substring/full-text match against the OCR index)")] string text,
        [Description("Page number (default: 1)")] int page = 1,
        [Description("Page size (default: 25, max: 100)")] int size = 25,
        [Description("Asset type: IMAGE, VIDEO, or ALL")] string? type = null,
        [Description("Filter by favorite status")] bool? isFavorite = null,
        [Description("Filter by archived status")] bool? isArchived = null,
        [Description("Filter assets taken after this date (YYYY-MM-DD)")] string? takenAfter = null,
        [Description("Filter assets taken before this date (YYYY-MM-DD)")] string? takenBefore = null,
        [Description("Filter by city")] string? city = null,
        [Description("Filter by state/province")] string? state = null,
        [Description("Filter by country")] string? country = null,
        [Description("Filter by camera make")] string? make = null,
        [Description("Filter by camera model")] string? model = null,
        [Description("Filter by person IDs (comma-separated UUIDs)")] string? personIds = null,
        [Description(PersonNamesDescription)] string? personNames = null,
        [Description("Filter by album IDs (comma-separated UUIDs)")] string? albumIds = null,
        [Description("Filter by tag IDs (comma-separated UUIDs)")] string? tagIds = null)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            var errorResponse = McpErrorResponse.Create(
                ErrorCodes.Validation,
                "OCR search text is required",
                meta: new McpMeta { ImmichBaseUrl = client.BaseUrl }
            );
            return JsonSerializer.Serialize(errorResponse);
        }

        size = ClampPageSize(size, 100);
        page = Math.Max(page, 1);

        var (resolvedPersonIds, personError) = await ResolvePersonIdsAsync(client, personIds, personNames).ConfigureAwait(false);
        if (personError != null)
        {
            return personError;
        }

        var request = new MetadataSearchRequest
        {
            Ocr = text,
            Page = page,
            Size = size,
            Type = NormalizeType(type),
            IsFavorite = isFavorite,
            Visibility = VisibilityFromArchived(isArchived),
            TakenAfter = ParseDate(takenAfter),
            TakenBefore = ParseDate(takenBefore),
            City = city,
            State = state,
            Country = country,
            Make = make,
            Model = model,
            PersonIds = resolvedPersonIds,
            AlbumIds = ParseStringArray(albumIds),
            TagIds = ParseStringArray(tagIds),
            WithExif = true,
            WithPeople = true
        };

        var result = await client.SearchMetadataAsync(request).ConfigureAwait(false);
        return SearchResponse(client, result, page, size);
    }

    [McpServerTool(Name = "immich_search_explore")]
    [Description("Get explore/discovery data showing popular places, things, and people from your library.")]
    public static async Task<string> Explore(ImmichClient client)
    {
        var exploreData = await client.SearchExploreAsync().ConfigureAwait(false);

        if (exploreData == null)
        {
            var errorResponse = McpErrorResponse.Create(
                ErrorCodes.UpstreamError,
                "Failed to retrieve explore data",
                meta: new McpMeta { ImmichBaseUrl = client.BaseUrl }
            );
            return JsonSerializer.Serialize(errorResponse);
        }

        var response = McpResponse<List<ExploreData>>.Success(
            exploreData,
            new McpMeta { ImmichBaseUrl = client.BaseUrl }
        );
        return JsonSerializer.Serialize(response);
    }

    /// <summary>
    /// Builds the standard asset-search response. Immich's search "total" is the number of items in
    /// this page, not the number of matches, so it is reported as count, with has_more from nextPage.
    /// </summary>
    internal static string SearchResponse(ImmichClient client, SearchAssetResult<Asset> result, int page, int size)
    {
        var summaries = result.Items.Select(asset => AssetSummary.FromAsset(asset, client.LocalPathMap)).ToList();

        var response = McpResponse<object>.Success(
            summaries,
            new McpMeta
            {
                Page = page,
                PageSize = size,
                Count = summaries.Count,
                HasMore = !string.IsNullOrEmpty(result.NextPage),
                Next = result.NextPage,
                ImmichBaseUrl = client.BaseUrl
            }
        );
        return JsonSerializer.Serialize(response);
    }

    /// <summary>
    /// Merges person IDs with IDs resolved from person names. An exact (case-insensitive) name match
    /// wins; otherwise the name must match exactly one person. Returns a serialized error when a name
    /// matches nobody or is ambiguous.
    /// </summary>
    internal static async Task<(string[]? Ids, string? Error)> ResolvePersonIdsAsync(
        ImmichClient client,
        string? personIds,
        string? personNames)
    {
        var ids = new List<string>(ParseStringArray(personIds) ?? []);

        foreach (var name in ParseStringArray(personNames) ?? [])
        {
            var matches = await client.SearchPeopleByNameAsync(name).ConfigureAwait(false);
            var exact = matches.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

            if (exact != null)
            {
                ids.Add(exact.Id);
                continue;
            }

            if (matches.Count == 1)
            {
                ids.Add(matches[0].Id);
                continue;
            }

            var message = matches.Count == 0
                ? $"No person named '{name}' found."
                : $"Person name '{name}' matches several people; use the full name or person_ids.";
            return (null, JsonSerializer.Serialize(McpErrorResponse.Create(
                ErrorCodes.Validation,
                message,
                details: new
                {
                    name,
                    candidates = matches.Take(10).Select(p => new { id = p.Id, name = p.Name })
                },
                meta: new McpMeta { ImmichBaseUrl = client.BaseUrl })));
        }

        return (ids.Count > 0 ? ids.Distinct(StringComparer.Ordinal).ToArray() : null, null);
    }

    private static string? NormalizeType(string? type)
    {
        var upper = type?.Trim().ToUpperInvariant();
        return upper is null or "" or "ALL" ? null : upper;
    }
}
