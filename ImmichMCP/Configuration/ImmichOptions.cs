namespace ImmichMCP.Configuration;

/// <summary>
/// Configuration options for connecting to the Immich API.
/// </summary>
public class ImmichOptions
{
    /// <summary>
    /// Base URL of the Immich instance (e.g., https://photos.example.com).
    /// </summary>
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>
    /// API key for authentication.
    /// </summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Maximum page size for paginated requests.
    /// </summary>
    public int MaxPageSize { get; set; } = 100;

    /// <summary>
    /// Download mode: "url" returns URLs, "base64" returns encoded content.
    /// </summary>
    public string DownloadMode { get; set; } = "url";

    /// <summary>
    /// Maximum asset size (in bytes) returned inline when DownloadMode is "base64".
    /// </summary>
    public long MaxInlineDownloadBytes { get; set; } = 25 * 1024 * 1024;

    /// <summary>
    /// Maps Immich's server-side <c>originalPath</c> prefixes to paths the MCP client can open
    /// (e.g. "/data/library" to an SMB/NFS mount of the same library). Longest prefix wins.
    /// Set with LOCAL_PATH_MAP="/data/library=/Volumes/photos/library;/other=/mnt/other".
    /// </summary>
    public List<KeyValuePair<string, string>> LocalPathMap { get; set; } = [];

    /// <summary>
    /// Folders immich_assets_download_to_path may write into. Empty disables the tool.
    /// Set with DOWNLOAD_DIRS="/Users/me/Downloads;/Users/me/projects". In Docker, bind-mount
    /// each folder at the same path inside the container.
    /// </summary>
    public List<string> DownloadDirs { get; set; } = [];
}
