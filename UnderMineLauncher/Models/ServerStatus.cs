using System;
using System.ComponentModel;
using System.Globalization;

namespace UnderMine.Models;

/// <summary>
/// Public server status returned by <c>GET /api/v1.0/servers/status</c>. The API stores the
/// latest Server List Ping result and optional Prometheus exporter metrics; a missing
/// <see cref="LastCheckedAt"/> means the server has not been pinged yet.
/// </summary>
public record ServerStatus(
    long ServerId,
    string ServerName,
    string Address,
    bool IsOnline,
    int? PlayersOnline,
    int? PlayersMax,
    string? VersionName,
    string? Motd,
    int? LatencyMs,
    long? LastCheckedAt,
    long? LastSuccessAt,
    string? LastError,
    bool MetricsConfigured,
    double? Tps,
    double? Mspt,
    long? UptimeSeconds,
    long? ApiUptimeSeconds,
    long? OnlineSince,
    long? MetricsCheckedAt,
    long? MetricsLastSuccessAt,
    string? MetricsError)
{
    public bool HasStatus => LastCheckedAt.HasValue;
}

/// <summary>
/// Bindable row for the server picker: pairs the immutable server list entry with its latest
/// status and exposes ready-to-display Russian labels. Status updates raise a single
/// "all properties changed" notification, so the periodic refresh can update rows in place.
/// </summary>
public sealed class ServerListItem : INotifyPropertyChanged
{
    private ServerStatus? _status;

    public ServerListItem(ServerList server, ServerStatus? status = null)
    {
        Server = server ?? throw new ArgumentNullException(nameof(server));
        _status = status;
    }

    public ServerList Server { get; }

    public ServerStatus? Status
    {
        get => _status;
        set
        {
            if (ReferenceEquals(_status, value))
                return;

            _status = value;
            OnPropertyChanged(string.Empty);
        }
    }

    public string Id => Server.Id;
    public string ServerName => Server.ServerName;
    public string GameVersion => Server.GameVersion;
    public string LoaderType => Server.LoaderType;
    public string IPAddress => Server.IPAddress;

    public bool IsOnline => Status?.IsOnline == true;

    public bool IsOffline => Status is { LastCheckedAt: not null, IsOnline: false };

    public bool IsUnknown => Status?.LastCheckedAt is null;

    public string StatusText => IsUnknown ? "Нет данных" : IsOnline ? "Онлайн" : "Офлайн";

    public string PlayersText
    {
        get
        {
            var status = Status;
            if (status is not { IsOnline: true, PlayersOnline: int online })
                return "—";

            return status.PlayersMax is int max ? $"{online}/{max}" : online.ToString();
        }
    }

    public string PingText =>
        Status is { IsOnline: true, LatencyMs: int latency } ? $"{latency} мс" : "—";

    public string TpsText =>
        Status is { IsOnline: true, Tps: double tps }
            ? tps.ToString("0.0", CultureInfo.InvariantCulture)
            : "—";

    public string UptimeText => FormatUptime(Status?.ApiUptimeSeconds ?? Status?.UptimeSeconds);

    public string LastCheckedText => FormatLastChecked(Status?.LastCheckedAt);

    public string ErrorText => IsOffline && !string.IsNullOrWhiteSpace(Status?.LastError)
        ? Status!.LastError!
        : string.Empty;

    public bool HasError => ErrorText.Length > 0;

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged(string? propertyName)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    private static string FormatUptime(long? seconds)
    {
        if (seconds is not long total || total <= 0)
            return "—";

        var span = TimeSpan.FromSeconds(total);

        if (span.TotalDays >= 1)
            return $"{(int)span.TotalDays} д {span.Hours} ч";
        if (span.TotalHours >= 1)
            return $"{(int)span.TotalHours} ч {span.Minutes} мин";

        return $"{Math.Max(1, span.Minutes)} мин";
    }

    private static string FormatLastChecked(long? unixSeconds)
    {
        if (unixSeconds is not long value)
            return "—";

        var age = DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeSeconds(value);

        if (age.TotalSeconds < 60)
            return "только что";
        if (age.TotalMinutes < 60)
            return $"{(int)age.TotalMinutes} мин назад";
        if (age.TotalHours < 24)
            return $"{(int)age.TotalHours} ч назад";

        return $"{(int)age.TotalDays} д назад";
    }
}
