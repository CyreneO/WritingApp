using System.IO;

namespace LocalWriter;

internal static class ExportDirectory
{
    internal static string? Resolve(string? choice)
    {
        if (choice is null || !Path.IsPathFullyQualified(choice))
            return null;
        try
        {
            string path = Path.GetFullPath(choice);
            string? root = Path.GetPathRoot(path);
            if (root is not { Length: 3 } || root[1] != ':' || new DriveInfo(root).DriveType == DriveType.Network)
                return null;
            // Avoid resolving a local-looking directory through a network junction.
            for (string? current = path; current is not null && current != root; current = Path.GetDirectoryName(current))
            {
                var info = new DirectoryInfo(current);
                if (!info.Exists || (info.Attributes & FileAttributes.ReparsePoint) != 0)
                    return null;
            }
            using var probe = new FileStream(Path.Combine(path, $".localwriter-{Guid.NewGuid():N}.tmp"),
                FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }
}
