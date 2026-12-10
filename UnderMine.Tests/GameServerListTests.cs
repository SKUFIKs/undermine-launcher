using System;
using System.IO;
using UnderMine.Core.Game;
using Xunit;

namespace UnderMine.Tests;

public class GameServerListTests : IDisposable
{
    // A servers.dat written by Minecraft 1.21: one server (192.168.10.220:49153).
    private const string GameWrittenServersDat =
        "0A0000090007736572766572730A0000000101000668696464656E00080002697000143139322E3136382E31302E3232303A34393135330800046E616D6500104D696E656372616674205365727665720000";

    private readonly string _instancePath;

    public GameServerListTests()
    {
        _instancePath = Path.Combine(Path.GetTempPath(), "undermine-servers-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_instancePath);
    }

    public void Dispose()
    {
        try { Directory.Delete(_instancePath, true); } catch { /* best effort */ }
    }

    private string ServersPath => Path.Combine(_instancePath, GameServerList.FileName);

    [Fact]
    public void EnsureServer_CreatesMissingFile()
    {
        Assert.True(GameServerList.EnsureServer(_instancePath, "TestServer", "127.0.0.2"));

        var server = Assert.Single(GameServerList.ReadServers(_instancePath));
        Assert.Equal("TestServer", server.Name);
        Assert.Equal("127.0.0.2", server.Address);
    }

    [Fact]
    public void EnsureServer_PreservesEntryWrittenByTheGame()
    {
        File.WriteAllBytes(ServersPath, Convert.FromHexString(GameWrittenServersDat));

        Assert.True(GameServerList.EnsureServer(_instancePath, "TestServer", "127.0.0.2"));

        var servers = GameServerList.ReadServers(_instancePath);
        Assert.Equal(2, servers.Count);
        Assert.Contains(servers, s => s.Name == "Minecraft Server" && s.Address == "192.168.10.220:49153");
        Assert.Contains(servers, s => s.Name == "TestServer" && s.Address == "127.0.0.2");
    }

    [Fact]
    public void EnsureServer_RepeatedLaunch_DoesNotDuplicate()
    {
        Assert.True(GameServerList.EnsureServer(_instancePath, "TestServer", "127.0.0.2"));
        Assert.True(GameServerList.EnsureServer(_instancePath, "TestServer", "127.0.0.2"));

        var server = Assert.Single(GameServerList.ReadServers(_instancePath));
        Assert.Equal("TestServer", server.Name);
        Assert.Equal("127.0.0.2", server.Address);
    }

    [Fact]
    public void EnsureServer_UpdatesAddressWhenServerNameMatches()
    {
        Assert.True(GameServerList.EnsureServer(_instancePath, "TestServer", "10.0.0.1:25565"));
        Assert.True(GameServerList.EnsureServer(_instancePath, "TestServer", "10.0.0.9:25565"));

        var server = Assert.Single(GameServerList.ReadServers(_instancePath));
        Assert.Equal("TestServer", server.Name);
        Assert.Equal("10.0.0.9:25565", server.Address);
    }

    [Fact]
    public void EnsureServer_UpdatesNameWhenAddressMatches()
    {
        Assert.True(GameServerList.EnsureServer(_instancePath, "OldName", "10.0.0.1:25565"));
        Assert.True(GameServerList.EnsureServer(_instancePath, "NewName", "10.0.0.1:25565"));

        var server = Assert.Single(GameServerList.ReadServers(_instancePath));
        Assert.Equal("NewName", server.Name);
        Assert.Equal("10.0.0.1:25565", server.Address);
    }

    [Fact]
    public void EnsureServer_RecoversFromCorruptFile()
    {
        File.WriteAllBytes(ServersPath, new byte[] { 1, 2, 3, 4 });

        Assert.True(GameServerList.EnsureServer(_instancePath, "TestServer", "127.0.0.2"));

        Assert.True(File.Exists(ServersPath + ".bak"));
        var server = Assert.Single(GameServerList.ReadServers(_instancePath));
        Assert.Equal("TestServer", server.Name);
    }

    [Theory]
    [InlineData("", "127.0.0.2")]
    [InlineData("TestServer", "")]
    public void EnsureServer_RejectsEmptyArguments(string name, string address)
    {
        Assert.False(GameServerList.EnsureServer(_instancePath, name, address));
        Assert.False(File.Exists(ServersPath));
    }

    [Fact]
    public void ReadServers_MissingFile_ReturnsEmpty()
    {
        Assert.Empty(GameServerList.ReadServers(_instancePath));
    }
}
