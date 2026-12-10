using System;
using System.IO;

namespace UnderMine.Core.Game;

/// <summary>
/// Resolves a manifest-relative path so it can never escape the instance directory.
/// A malicious/compromised manifest must not be able to write or delete files outside the game
/// folder (e.g. "../../important.txt" or an absolute path).
/// </summary>
public static class PathSafety
{
    public static string ResolveUnderRoot(string root, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(root))
            throw new ArgumentException("Root directory is empty.", nameof(root));

        if (string.IsNullOrWhiteSpace(relativePath))
            throw new ArgumentException("Relative path is empty.", nameof(relativePath));

        var normalized = relativePath
            .Replace('/', Path.DirectorySeparatorChar)
            .Replace('\\', Path.DirectorySeparatorChar);

        if (Path.IsPathRooted(normalized))
            throw new InvalidOperationException($"Manifest path must be relative: '{relativePath}'.");

        var rootFull = Path.GetFullPath(root);
        var rootWithSeparator = rootFull.TrimEnd(
            Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        var fullPath = Path.GetFullPath(Path.Combine(rootWithSeparator, normalized));
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        if (!fullPath.StartsWith(rootWithSeparator, comparison) &&
            !string.Equals(fullPath, rootFull, comparison))
        {
            throw new InvalidOperationException(
                $"Manifest path escapes the instance directory: '{relativePath}'.");
        }

        return fullPath;
    }
}
