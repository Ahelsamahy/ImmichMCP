using System.ComponentModel;
using System.Text.Json;
using ImmichMCP.Client;
using ImmichMCP.Models.Assets;
using ImmichMCP.Models.Common;
using ModelContextProtocol.Server;
using static ImmichMCP.Utils.ParsingHelpers;

namespace ImmichMCP.Tools;

/// <summary>
/// MCP tools for rotating photos with Immich's non-destructive edits (the original file is not changed).
/// </summary>
[McpServerToolType]
public static class AssetEditTools
{
    [McpServerTool(Name = "immich_assets_rotate")]
    [Description("Rotate photo(s) clockwise from how they look now. The original file is not changed, and other edits (crop, mirror) are kept. Calling it again turns the photo again. Videos, live photos, GIFs, SVGs and panoramas are skipped because Immich cannot edit them. Returns a preview unless confirm=true. Immich redraws thumbnails in the background, so the change can take a while to show.")]
    public static async Task<string> Rotate(
        ImmichClient client,
        [Description("Asset IDs (comma-separated UUIDs)")] string assetIds,
        [Description("Degrees clockwise: 90, 180 or 270")] int angle,
        [Description("Must be true to rotate; otherwise only a preview is returned")] bool confirm = false)
    {
        if (angle is not (90 or 180 or 270))
        {
            return JsonSerializer.Serialize(McpErrorResponse.Create(
                ErrorCodes.Validation,
                "angle must be 90, 180 or 270 (degrees clockwise)",
                meta: new McpMeta { ImmichBaseUrl = client.BaseUrl }));
        }

        return await ChangeRotation(client, assetIds, confirm, edits => AddRotation(edits, angle)).ConfigureAwait(false);
    }

    [McpServerTool(Name = "immich_assets_rotate_undo")]
    [Description("Remove the rotation edit from photo(s), so they show at their original orientation again. Other edits (crop, mirror) are kept. Returns a preview unless confirm=true.")]
    public static async Task<string> UndoRotation(
        ImmichClient client,
        [Description("Asset IDs (comma-separated UUIDs)")] string assetIds,
        [Description("Must be true to undo; otherwise only a preview is returned")] bool confirm = false)
    {
        return await ChangeRotation(
            client,
            assetIds,
            confirm,
            edits => edits.Exists(IsRotation) ? edits.Where(e => !IsRotation(e)).ToList() : null).ConfigureAwait(false);
    }

    /// <summary>
    /// Applies <paramref name="change"/> to each asset's edits. One asset failing does not stop the others,
    /// because the caller must know which photos were already turned before trying again.
    /// </summary>
    /// <param name="change">Returns the new edits, or null when the photo has no rotation to change.</param>
    private static async Task<string> ChangeRotation(
        ImmichClient client, string assetIds, bool confirm, Func<List<AssetEdit>, List<AssetEdit>?> change)
    {
        if (RequireIds(assetIds, client.BaseUrl, "asset IDs", out var ids) is { } idsError)
        {
            return idsError;
        }

        var assets = new List<object>();
        var skipped = new List<object>();
        var failed = new List<object>();

        foreach (var id in ids.Distinct())
        {
            try
            {
                var asset = await client.GetAssetAsync(id).ConfigureAwait(false);
                if (asset == null)
                {
                    failed.Add(new { id, reason = "Asset not found" });
                    continue;
                }

                if (UnsupportedReason(asset) is { } reason)
                {
                    skipped.Add(new { id, original_file_name = asset.OriginalFileName, reason });
                    continue;
                }

                var before = await client.GetAssetEditsAsync(id).ConfigureAwait(false);
                var after = change(before);
                if (after == null)
                {
                    skipped.Add(new { id, original_file_name = asset.OriginalFileName, reason = "The photo is not rotated" });
                    continue;
                }

                if (confirm)
                {
                    await client.SetAssetEditsAsync(id, after).ConfigureAwait(false);
                }

                assets.Add(new
                {
                    id,
                    original_file_name = asset.OriginalFileName,
                    rotation_before = RotationOf(before),
                    rotation_after = RotationOf(after)
                });
            }
            catch (Exception ex) when (ex is ImmichApiException or HttpRequestException or TaskCanceledException)
            {
                failed.Add(new { id, reason = ex.Message });
            }
        }

        var meta = new McpMeta { ImmichBaseUrl = client.BaseUrl };

        if (failed.Count > 0 && assets.Count == 0)
        {
            return JsonSerializer.Serialize(McpErrorResponse.Create(
                ErrorCodes.UpstreamError, "No photo could be changed", new { failed, skipped }, meta));
        }

        return JsonSerializer.Serialize(McpResponse<object>.Success(
            new
            {
                executed = confirm,
                message = confirm
                    ? $"Changed {assets.Count} photo(s)."
                    : $"Preview: {assets.Count} photo(s) would change. Set confirm=true to apply.",
                assets,
                skipped,
                failed
            },
            meta));
    }

    /// <summary>
    /// Turns the photo clockwise from how it looks now. Immich allows one rotation per asset and applies edits
    /// in order, so the turn is merged into an existing rotation. Each mirror applied after that rotation
    /// flips its direction.
    /// </summary>
    private static List<AssetEdit> AddRotation(List<AssetEdit> edits, int angle)
    {
        var index = edits.FindIndex(IsRotation);
        if (index < 0)
        {
            return [.. edits, RotationEdit(angle)];
        }

        var mirrorsAfter = edits.Skip(index + 1).Count(e => e.Action == "mirror");
        var turn = mirrorsAfter % 2 == 0 ? angle : 360 - angle;
        var total = (RotationOf(edits) + turn) % 360;

        var result = edits.ToList();
        if (total == 0)
        {
            result.RemoveAt(index);
        }
        else
        {
            result[index] = RotationEdit(total);
        }

        return result;
    }

    private static bool IsRotation(AssetEdit edit) => edit.Action == "rotate";

    private static int RotationOf(List<AssetEdit> edits) =>
        edits.Find(IsRotation)?.Parameters.GetProperty("angle").GetInt32() ?? 0;

    private static AssetEdit RotationEdit(int angle) => new()
    {
        Action = "rotate",
        Parameters = JsonSerializer.SerializeToElement(new { angle })
    };

    /// <summary>
    /// Same rules as Immich's own edit check, so a preview already tells what cannot be rotated.
    /// </summary>
    private static string? UnsupportedReason(Asset asset)
    {
        if (!asset.Type.Equals("IMAGE", StringComparison.OrdinalIgnoreCase))
            return $"Immich can only edit images, and this is a {asset.Type.ToLowerInvariant()}";

        if (asset.LivePhotoVideoId != null)
            return "Immich cannot edit a live photo";

        if (asset.OriginalPath.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
            return "Immich cannot edit a GIF";

        if (asset.OriginalPath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
            return "Immich cannot edit an SVG";

        if (asset.ExifInfo?.ProjectionType == "EQUIRECTANGULAR"
            || asset.OriginalFileName.EndsWith(".insp", StringComparison.OrdinalIgnoreCase))
            return "Immich cannot edit a panorama";

        return null;
    }
}
