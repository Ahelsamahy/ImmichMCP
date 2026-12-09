namespace ImmichMCP.Utils;

/// <summary>
/// Helpers for turning Immich server paths into client paths, and for checking that a
/// download target stays inside the configured folders.
/// </summary>
public static class LocalPaths
{
    /// <summary>
    /// Parses "serverPrefix=localPrefix;serverPrefix2=localPrefix2". Entries without '=' are ignored.
    /// Sorted longest server prefix first so the most specific mapping wins.
    /// </summary>
    public static List<KeyValuePair<string, string>> ParsePathMap(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return [];
        }

        return input
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(entry => entry.Split('=', 2, StringSplitOptions.TrimEntries))
            .Where(parts => parts.Length == 2 && parts[0].Length > 0 && parts[1].Length > 0)
            .Select(parts => new KeyValuePair<string, string>(parts[0].TrimEnd('/'), parts[1].TrimEnd('/')))
            .OrderByDescending(pair => pair.Key.Length)
            .ToList();
    }

    /// <summary>
    /// Parses a ';'-separated list of absolute folders. Relative entries are ignored.
    /// </summary>
    public static List<string> ParseDirList(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return [];
        }

        return input
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(Path.IsPathRooted)
            .Select(dir => Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir)))
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Maps an Immich originalPath to the client's path, or null when no mapping matches.
    /// Only whole path segments match: "/data/library" maps "/data/library/x" but not "/data/library2/x".
    /// </summary>
    public static string? MapToLocal(string? originalPath, IReadOnlyList<KeyValuePair<string, string>> map)
    {
        if (string.IsNullOrEmpty(originalPath) || map.Count == 0)
        {
            return null;
        }

        foreach (var (serverPrefix, localPrefix) in map)
        {
            if (originalPath.Length > serverPrefix.Length
                && originalPath.StartsWith(serverPrefix, StringComparison.Ordinal)
                && originalPath[serverPrefix.Length] == '/')
            {
                return localPrefix + originalPath[serverPrefix.Length..];
            }
        }

        return null;
    }

    /// <summary>
    /// Resolves <paramref name="directory"/> and returns it when it is one of, or inside one of,
    /// <paramref name="allowedRoots"/>; otherwise null. ".." segments are resolved before the check.
    /// </summary>
    public static string? ResolveAllowedDirectory(string directory, IReadOnlyList<string> allowedRoots)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Path.IsPathRooted(directory))
        {
            return null;
        }

        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        foreach (var root in allowedRoots)
        {
            if (string.Equals(full, root, StringComparison.Ordinal)
                || full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                return full;
            }
        }

        return null;
    }

    /// <summary>
    /// Returns a safe file name (no directory parts), or null when nothing usable is left.
    /// </summary>
    public static string? SafeFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return null;
        }

        var name = Path.GetFileName(fileName.Replace('\\', '/'));
        if (name is "" or "." or "..")
        {
            return null;
        }

        return name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ? null : name;
    }
}
