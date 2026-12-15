using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace UnderMine.Core.Game
{
    /// <summary>Result of applying the server name to the FancyMenu window title.</summary>
    public enum WindowTitleOutcome
    {
        /// <summary>FancyMenu is not installed in this instance, nothing to change.</summary>
        NotApplicable,
        /// <summary>The instance already has its own custom window title; leave it alone.</summary>
        PreservedExistingTitle,
        /// <summary>The window title property was written with the server name.</summary>
        Applied,
        /// <summary>The config file could not be read or written.</summary>
        Failed
    }

    /// <summary>
    /// FancyMenu replaces the Minecraft window title with the value of
    /// <c>custom_window_title</c> in <c>config/fancymenu/options.txt</c>. Builds such as
    /// Tfcraft ship that property with the modpack name, while other builds leave it empty and
    /// the window falls back to the generic "Minecraft*" title. The launcher fills the empty
    /// value with the server display name so the game window - and game detection tools that
    /// read its title - show which server/build is running. A non-empty custom title configured
    /// by the build or the player is never overwritten.
    /// </summary>
    public static class WindowTitleSettings
    {
        public const string OptionsRelativePath = "config/fancymenu/options.txt";

        private const string WindowSection = "##[window]";
        private const string TitleKey = "custom_window_title";
        private const int MaxTitleLength = 128;

        private static readonly Regex TitleLineRegex = new(
            @"^(\s*)S:" + TitleKey + @"\s*=\s*'(.*)';\s*$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex SectionRegex = new(
            @"^\s*##?\[(?<name>[^\]]+)\]\s*$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly UTF8Encoding Utf8NoBom = new(false);

        /// <summary>
        /// Writes <paramref name="serverDisplayName"/> into the FancyMenu window title when the
        /// instance uses FancyMenu and has no custom title yet.
        /// </summary>
        public static WindowTitleOutcome Apply(string instancePath, string? serverDisplayName)
        {
            if (string.IsNullOrWhiteSpace(instancePath))
                return WindowTitleOutcome.NotApplicable;

            var title = NormalizeTitle(serverDisplayName);
            if (title.Length == 0)
                return WindowTitleOutcome.NotApplicable;

            var optionsPath = Path.Combine(
                instancePath,
                "config",
                "fancymenu",
                "options.txt");

            if (!File.Exists(optionsPath) && !HasFancyMenuMod(instancePath))
                return WindowTitleOutcome.NotApplicable;

            try
            {
                var existing = File.Exists(optionsPath)
                    ? File.ReadAllText(optionsPath, Encoding.UTF8)
                    : null;

                var updated = UpsertTitle(existing, title);
                if (updated == null)
                    return WindowTitleOutcome.PreservedExistingTitle;

                var directory = Path.GetDirectoryName(optionsPath);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);

                File.WriteAllText(optionsPath, updated, Utf8NoBom);
                return WindowTitleOutcome.Applied;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                return WindowTitleOutcome.Failed;
            }
        }

        /// <summary>
        /// Returns the updated config content or <c>null</c> when the file already contains a
        /// non-empty custom title that must be preserved.
        /// </summary>
        internal static string? UpsertTitle(string? content, string title)
        {
            var newline = content != null && content.Contains("\r\n", StringComparison.Ordinal)
                ? "\r\n"
                : "\n";
            var entry = $"S:{TitleKey} = '{title}';";

            if (string.IsNullOrEmpty(content))
                return WindowSection + newline + newline + entry + newline;

            var hasTrailingNewline = content.EndsWith("\n", StringComparison.Ordinal);
            var lines = content.Replace("\r\n", "\n", StringComparison.Ordinal)
                .Split('\n')
                .ToList();

            // Drop the empty element produced by a trailing newline; it is restored on join.
            if (lines.Count > 0 && lines[^1].Length == 0 && hasTrailingNewline)
                lines.RemoveAt(lines.Count - 1);

            for (var i = 0; i < lines.Count; i++)
            {
                var match = TitleLineRegex.Match(lines[i]);
                if (!match.Success)
                    continue;

                var currentValue = match.Groups[2].Value;
                if (!string.IsNullOrWhiteSpace(currentValue))
                    return null;

                lines[i] = match.Groups[1].Value + entry;
                return string.Join(newline, lines) + (hasTrailingNewline ? newline : string.Empty);
            }

            // Property is missing: add it to the [window] section, or append the section.
            var windowIndex = -1;
            for (var i = 0; i < lines.Count; i++)
            {
                var section = SectionRegex.Match(lines[i]);
                if (section.Success &&
                    string.Equals(section.Groups["name"].Value, "window", StringComparison.OrdinalIgnoreCase))
                {
                    windowIndex = i;
                    break;
                }
            }

            if (windowIndex >= 0)
            {
                var insertAt = lines.Count;
                for (var i = windowIndex + 1; i < lines.Count; i++)
                {
                    if (SectionRegex.IsMatch(lines[i]))
                    {
                        insertAt = i;
                        break;
                    }
                }

                while (insertAt > windowIndex + 1 && lines[insertAt - 1].Length == 0)
                    insertAt--;

                lines.Insert(insertAt, entry);
                return string.Join(newline, lines) + (hasTrailingNewline ? newline : string.Empty);
            }

            var builder = new StringBuilder(content);
            if (!content.EndsWith("\n", StringComparison.Ordinal))
                builder.Append(newline);
            if (!content.EndsWith(newline + newline, StringComparison.Ordinal) &&
                !content.EndsWith("\n\n", StringComparison.Ordinal))
            {
                builder.Append(newline);
            }

            builder.Append(WindowSection).Append(newline)
                .Append(newline)
                .Append(entry).Append(newline);
            return builder.ToString();
        }

        /// <summary>
        /// Window titles cannot contain control characters or line breaks (they would corrupt the
        /// single-line Konkrete config entry). Collapse whitespace and cap the length.
        /// </summary>
        public static string NormalizeTitle(string? title)
        {
            if (string.IsNullOrWhiteSpace(title))
                return string.Empty;

            var builder = new StringBuilder(title.Length);
            var lastWasWhitespace = false;

            foreach (var c in title.Trim())
            {
                if (char.IsControl(c) || char.IsWhiteSpace(c))
                {
                    if (!lastWasWhitespace)
                        builder.Append(' ');
                    lastWasWhitespace = true;
                    continue;
                }

                builder.Append(c);
                lastWasWhitespace = false;
            }

            var normalized = builder.ToString().Trim();
            if (normalized.Length > MaxTitleLength)
                normalized = normalized[..MaxTitleLength].TrimEnd();
            return normalized;
        }

        private static bool HasFancyMenuMod(string instancePath)
        {
            try
            {
                var modsDirectory = Path.Combine(instancePath, "mods");
                if (!Directory.Exists(modsDirectory))
                    return false;

                return Directory.EnumerateFiles(modsDirectory, "*.jar", SearchOption.TopDirectoryOnly)
                    .Any(path => Path.GetFileName(path)
                        .Contains("fancymenu", StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}
