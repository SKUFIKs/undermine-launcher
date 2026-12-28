using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace UnderMine.Core.Network;

/// <summary>
/// Helpers for the Telegram deep link returned by the API. The API returns
/// <c>https://t.me/&lt;bot&gt;?start=link_&lt;token&gt;</c>; the launcher can open the app
/// through <c>tg://</c> or show a command that the player can paste into the bot manually.
/// </summary>
public static class TelegramLink
{
    private const int MaxStartPayloadLength = 256;

    private static readonly HashSet<string> AllowedHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "t.me",
        "www.t.me",
        "telegram.me",
        "www.telegram.me",
        "telegram.dog",
        "www.telegram.dog"
    };

    private static readonly Regex BotPath = new(
        @"^/([A-Za-z0-9_]{3,64})/?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static string? GetStartPayload(string? botLink)
    {
        var uri = ParseTelegramUri(botLink);
        return uri == null ? null : GetStartPayload(uri);
    }

    public static string? GetStartPayload(Uri uri)
    {
        if (!IsAllowedTelegramUri(uri))
            return null;

        var query = uri.Query;
        if (string.IsNullOrEmpty(query))
            return null;

        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = part.IndexOf('=');
            if (separator <= 0)
                continue;

            var key = part[..separator];
            if (!string.Equals(key, "start", StringComparison.OrdinalIgnoreCase))
                continue;

            var payload = Uri.UnescapeDataString(part[(separator + 1)..]);
            return IsSafeStartPayload(payload) ? payload : null;
        }

        return null;
    }

    /// <summary>
    /// Returns a validated HTTPS link to a Telegram bot, or null for any other URI.
    /// Keeping the payload on Telegram-owned hosts prevents the API response from
    /// turning the QR code into an open redirect.
    /// </summary>
    public static string? GetSafeWebLink(string? botLink)
    {
        var uri = ParseTelegramUri(botLink);
        return uri?.AbsoluteUri;
    }

    /// <summary>Builds a <c>tg://resolve</c> link that opens the Telegram application.</summary>
    public static string? BuildAppLink(string? botLink)
    {
        var uri = ParseTelegramUri(botLink);
        if (uri == null)
            return null;

        var botName = GetBotName(uri);
        if (botName == null)
            return null;

        var payload = GetStartPayload(uri);
        return string.IsNullOrWhiteSpace(payload)
            ? $"tg://resolve?domain={Uri.EscapeDataString(botName)}"
            : $"tg://resolve?domain={Uri.EscapeDataString(botName)}&start={Uri.EscapeDataString(payload)}";
    }

    /// <summary>Command a player can paste into the bot when the browser link does not work.</summary>
    public static string? BuildManualCommand(string? botLink)
    {
        var payload = GetStartPayload(botLink);
        return string.IsNullOrWhiteSpace(payload) ? null : $"/start {payload}";
    }

    public static string FormatBotName(string? botLink)
    {
        var uri = ParseTelegramUri(botLink);
        var name = uri == null ? null : GetBotName(uri);
        if (name != null)
            return $"Бот: @{name}";

        return botLink ?? string.Empty;
    }

    private static Uri? ParseTelegramUri(string? botLink)
    {
        if (string.IsNullOrWhiteSpace(botLink))
            return null;

        if (!Uri.TryCreate(botLink.Trim(), UriKind.Absolute, out var uri))
            return null;

        return IsAllowedTelegramUri(uri) ? uri : null;
    }

    private static bool IsAllowedTelegramUri(Uri uri)
    {
        return string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
               && string.IsNullOrEmpty(uri.UserInfo)
               && uri.IsDefaultPort
               && AllowedHosts.Contains(uri.Host)
               && GetBotName(uri) != null;
    }

    private static string? GetBotName(Uri uri)
    {
        var match = BotPath.Match(uri.AbsolutePath);
        return match.Success ? match.Groups[1].Value : null;
    }

    private static bool IsSafeStartPayload(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload) || payload.Length > MaxStartPayloadLength)
            return false;

        foreach (var c in payload)
        {
            if (char.IsControl(c))
                return false;
        }

        return true;
    }
}
