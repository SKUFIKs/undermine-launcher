using System;

namespace UnderMine.Core.Network;

/// <summary>
/// Helpers for the Telegram deep link returned by the API. The API returns
/// <c>https://t.me/&lt;bot&gt;?start=link_&lt;token&gt;</c>; the launcher can open the app
/// through <c>tg://</c> or show a command that the player can paste into the bot manually.
/// </summary>
public static class TelegramLink
{
    public static string? GetStartPayload(string? botLink)
    {
        if (string.IsNullOrWhiteSpace(botLink) ||
            !Uri.TryCreate(botLink, UriKind.Absolute, out var uri))
        {
            return null;
        }

        return GetStartPayload(uri);
    }

    public static string? GetStartPayload(Uri uri)
    {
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

            return Uri.UnescapeDataString(part[(separator + 1)..]);
        }

        return null;
    }

    /// <summary>Builds a <c>tg://resolve</c> link that opens the Telegram application.</summary>
    public static string? BuildAppLink(string? botLink)
    {
        if (string.IsNullOrWhiteSpace(botLink) ||
            !Uri.TryCreate(botLink, UriKind.Absolute, out var uri))
        {
            return null;
        }

        var botName = uri.AbsolutePath.Trim('/');
        if (string.IsNullOrWhiteSpace(botName))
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
        if (Uri.TryCreate(botLink, UriKind.Absolute, out var uri))
        {
            var name = uri.AbsolutePath.Trim('/');
            if (!string.IsNullOrWhiteSpace(name))
                return $"Бот: @{name}";
        }

        return botLink ?? string.Empty;
    }
}
