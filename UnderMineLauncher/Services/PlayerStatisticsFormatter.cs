using System;
using System.Globalization;

namespace UnderMine.Services;

/// <summary>
/// Formats the aggregated profile statistics returned by the API for the Russian UI.
/// All methods are pure so they can be covered without an Avalonia application instance.
/// </summary>
public static class PlayerStatisticsFormatter
{
    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("ru-RU");

    public static string FormatPlayTime(long totalSeconds)
    {
        if (totalSeconds <= 0)
            return "0 мин";

        if (totalSeconds < 60)
            return $"{totalSeconds} сек";

        var totalMinutes = totalSeconds / 60;
        if (totalMinutes < 60)
            return $"{totalMinutes} мин";

        var hours = totalMinutes / 60;
        var minutes = totalMinutes % 60;
        if (hours < 24)
            return minutes > 0 ? $"{hours} ч {minutes} мин" : $"{hours} ч";

        var days = hours / 24;
        var remainingHours = hours % 24;
        return remainingHours > 0 ? $"{days} д {remainingHours} ч" : $"{days} д";
    }

    public static string FormatPlayTimeMinutes(long totalMinutes)
    {
        if (totalMinutes <= 0)
            return "0 мин";

        // Avoid overflowing when a legacy value is unexpectedly huge.
        return totalMinutes > long.MaxValue / 60
            ? FormatPlayTime(long.MaxValue)
            : FormatPlayTime(totalMinutes * 60);
    }

    public static string FormatDistance(long meters)
    {
        if (meters <= 0)
            return "0 км";

        var kilometers = meters / 1000m;
        if (kilometers < 10m)
            return $"{kilometers.ToString("0.00", Culture)} км";

        if (kilometers < 1000m)
            return $"{kilometers.ToString("0.0", Culture)} км";

        return $"{kilometers.ToString("N0", Culture)} км";
    }

    public static string FormatCount(long value) =>
        Math.Max(0, value).ToString("N0", Culture);

    /// <summary>
    /// Converts the vanilla damage counters (tenths of a health point) to health points.
    /// </summary>
    public static string FormatDamage(long tenthsOfHealthPoint)
    {
        var healthPoints = Math.Max(0, tenthsOfHealthPoint) / 10m;
        var format = healthPoints == decimal.Truncate(healthPoints) ? "N0" : "N1";
        return $"{healthPoints.ToString(format, Culture)} HP";
    }
}
