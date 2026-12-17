using System;
using System.IO;
using System.Text;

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
        var rootWithSeparator = EndsWithDirectorySeparator(rootFull)
            ? rootFull
            : rootFull + Path.DirectorySeparatorChar;
        var rootForCompare = rootFull.TrimEnd(
            Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        var fullPath = Path.GetFullPath(Path.Combine(rootWithSeparator, normalized));
        var fullForCompare = fullPath.TrimEnd(
            Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        // Require a strict descendant: the root directory itself is not a file path.
        if (!fullPath.StartsWith(rootWithSeparator, comparison) ||
            string.Equals(fullForCompare, rootForCompare, comparison))
        {
            throw new InvalidOperationException(
                $"Manifest path escapes the instance directory: '{relativePath}'.");
        }

        return fullPath;
    }

    /// <summary>
    /// Produces a single portable folder segment from a server display name.
    /// Path separators, dot-only names, reserved device names, and trailing dots/spaces
    /// are removed so the result can never traverse above the instances directory.
    /// </summary>
    public static string SanitizeFolderName(string? name)
    {
        const string fallback = "server";
        if (string.IsNullOrWhiteSpace(name))
            return fallback;

        var invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(name.Length);
        foreach (var ch in name)
        {
            var unsafeChar = ch is '/' or '\\' or ':' || char.IsControl(ch) ||
                             Array.IndexOf(invalid, ch) >= 0;
            builder.Append(unsafeChar ? '_' : ch);
        }

        var cleaned = builder.ToString().Trim().TrimEnd('.', ' ');
        if (cleaned.Length == 0 || cleaned is "." or "..")
            return fallback;

        if (IsReservedWindowsDeviceName(cleaned))
            cleaned = "_" + cleaned;

        return cleaned;
    }

    /// <summary>
    /// Resolves a single child name directly beneath <paramref name="root"/> and verifies
    /// the parent relationship after normalization.
    /// </summary>
    public static string ResolveChildUnderRoot(string root, string childName)
    {
        if (string.IsNullOrWhiteSpace(root))
            throw new ArgumentException("Root directory is empty.", nameof(root));

        if (string.IsNullOrWhiteSpace(childName))
            throw new ArgumentException("Child name is empty.", nameof(childName));

        if (childName is "." or "..")
            throw new InvalidOperationException($"Child name must not be a dot segment: '{childName}'.");

        if (Path.IsPathRooted(childName) ||
            childName.IndexOfAny(new[] { '/', '\\', Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }) >= 0)
        {
            throw new InvalidOperationException($"Child name must not contain path separators: '{childName}'.");
        }

        if (childName.EndsWith(".", StringComparison.Ordinal) || char.IsWhiteSpace(childName[^1]))
            throw new InvalidOperationException($"Child name must not end with a dot or whitespace: '{childName}'.");

        var rootFull = Path.GetFullPath(root);
        var rootWithSeparator = EndsWithDirectorySeparator(rootFull)
            ? rootFull
            : rootFull + Path.DirectorySeparatorChar;
        var rootForCompare = rootFull.TrimEnd(
            Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        var candidate = Path.GetFullPath(Path.Combine(rootWithSeparator, childName));
        var parent = Path.GetDirectoryName(candidate)?.TrimEnd(
            Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        if (!candidate.StartsWith(rootWithSeparator, comparison) ||
            !string.Equals(parent, rootForCompare, comparison))
        {
            throw new InvalidOperationException(
                $"Child path escapes its parent directory: '{childName}'.");
        }

        return candidate;
    }

    private static bool EndsWithDirectorySeparator(string path)
        => path.EndsWith(Path.DirectorySeparatorChar) ||
           path.EndsWith(Path.AltDirectorySeparatorChar);

    private static bool IsReservedWindowsDeviceName(string name)
    {
        var baseName = name.Split('.')[0].ToUpperInvariant();
        if (baseName is "CON" or "PRN" or "AUX" or "NUL")
            return true;

        return baseName.Length == 4 &&
               (baseName.StartsWith("COM", StringComparison.Ordinal) ||
                baseName.StartsWith("LPT", StringComparison.Ordinal)) &&
               baseName[3] is >= '1' and <= '9';
    }
}
