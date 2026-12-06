using System.Collections.Generic;
using System.Text.Json;
using UnderMine.Models;
using Xunit;

namespace UnderMine.Tests;

public class ServerStatusTests
{
    private const string ApiJson = """
        [
          {
            "serverId": 7,
            "serverName": "UnderMine",
            "address": "play.example.com:25565",
            "isOnline": true,
            "playersOnline": 12,
            "playersMax": 100,
            "versionName": "1.21.1",
            "motd": "Welcome",
            "latencyMs": 23,
            "lastCheckedAt": 1765000000,
            "lastSuccessAt": 1765000000,
            "lastError": null,
            "metricsConfigured": true,
            "tps": 19.94,
            "mspt": 12.3,
            "uptimeSeconds": 7200,
            "apiUptimeSeconds": 3600,
            "onlineSince": 1764996400,
            "metricsCheckedAt": 1765000000,
            "metricsLastSuccessAt": 1765000000,
            "metricsError": null
          }
        ]
        """;

    private static readonly ServerList Server = new(
        "7", "UnderMine", "1.21.1", "Fabric", "play.example.com:25565", null);

    private static ServerStatus OnlineStatus() => new(
        ServerId: 7,
        ServerName: "UnderMine",
        Address: "play.example.com:25565",
        IsOnline: true,
        PlayersOnline: 12,
        PlayersMax: 100,
        VersionName: "1.21.1",
        Motd: "Welcome",
        LatencyMs: 23,
        LastCheckedAt: 1765000000,
        LastSuccessAt: 1765000000,
        LastError: null,
        MetricsConfigured: true,
        Tps: 19.94,
        Mspt: 12.3,
        UptimeSeconds: 7200,
        ApiUptimeSeconds: 3600,
        OnlineSince: 1764996400,
        MetricsCheckedAt: 1765000000,
        MetricsLastSuccessAt: 1765000000,
        MetricsError: null);

    [Fact]
    public void DeserializesApiResponse()
    {
        var statuses = JsonSerializer.Deserialize<List<ServerStatus>>(
            ApiJson, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        var status = Assert.Single(statuses!);
        Assert.Equal(7, status.ServerId);
        Assert.True(status.IsOnline);
        Assert.Equal(12, status.PlayersOnline);
        Assert.Equal(100, status.PlayersMax);
        Assert.Equal(23, status.LatencyMs);
        Assert.True(status.MetricsConfigured);
        Assert.Equal(19.94, status.Tps);
        Assert.True(status.HasStatus);
    }

    [Fact]
    public void OnlineItemFormatsStatus()
    {
        var item = new ServerListItem(Server, OnlineStatus());

        Assert.True(item.IsOnline);
        Assert.False(item.IsOffline);
        Assert.False(item.IsUnknown);
        Assert.Equal("Онлайн", item.StatusText);
        Assert.Equal("12/100", item.PlayersText);
        Assert.Equal("23 мс", item.PingText);
        Assert.Equal("19.9", item.TpsText);
        Assert.Equal("1 ч 0 мин", item.UptimeText);
        Assert.False(item.HasError);
    }

    [Fact]
    public void OfflineItemShowsError()
    {
        var item = new ServerListItem(Server, OnlineStatus() with
        {
            IsOnline = false,
            PlayersOnline = null,
            PlayersMax = null,
            LatencyMs = null,
            LastSuccessAt = null,
            LastError = "Connection refused",
            Tps = null,
            Mspt = null,
            UptimeSeconds = null,
            ApiUptimeSeconds = null,
            OnlineSince = null
        });

        Assert.True(item.IsOffline);
        Assert.False(item.IsOnline);
        Assert.Equal("Офлайн", item.StatusText);
        Assert.Equal("—", item.PlayersText);
        Assert.Equal("—", item.PingText);
        Assert.Equal("Connection refused", item.ErrorText);
        Assert.True(item.HasError);
    }

    [Fact]
    public void MissingStatusIsUnknown()
    {
        var item = new ServerListItem(Server);

        Assert.True(item.IsUnknown);
        Assert.False(item.IsOnline);
        Assert.False(item.IsOffline);
        Assert.Equal("Нет данных", item.StatusText);
        Assert.Equal("—", item.PlayersText);
    }

    [Fact]
    public void StatusUpdateNotifiesBindings()
    {
        var item = new ServerListItem(Server);
        var changedProperties = new List<string>();
        item.PropertyChanged += (_, e) => changedProperties.Add(e.PropertyName ?? string.Empty);

        item.Status = OnlineStatus();

        Assert.Contains(string.Empty, changedProperties);
        Assert.True(item.IsOnline);
        Assert.Equal("12/100", item.PlayersText);
    }
}
