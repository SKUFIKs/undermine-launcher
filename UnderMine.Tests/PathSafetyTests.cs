using System;
using System.IO;
using UnderMine.Core.Game;
using Xunit;

namespace UnderMine.Tests;

public class PathSafetyTests
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "undermine-path-tests");

    [Fact]
    public void NormalRelativePath_IsUnderRoot()
    {
        var resolved = PathSafety.ResolveUnderRoot(_root, "mods/example.jar");

        Assert.StartsWith(Path.GetFullPath(_root), resolved, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith(Path.Combine("mods", "example.jar"), resolved, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("../evil.txt")]
    [InlineData("..\\evil.txt")]
    [InlineData("mods/../../evil.txt")]
    [InlineData("/etc/passwd")]
    public void EscapingOrAbsolutePaths_AreRejected(string relativePath)
    {
        Assert.Throws<InvalidOperationException>(() =>
            PathSafety.ResolveUnderRoot(_root, relativePath));
    }

    [Fact]
    public void DotDotThatStaysInsideRoot_IsAllowed()
    {
        var resolved = PathSafety.ResolveUnderRoot(_root, "mods/../config/settings.json");

        Assert.Contains(Path.Combine("config", "settings.json"), resolved);
    }

    [Fact]
    public void EmptyPath_IsRejected()
    {
        Assert.Throws<ArgumentException>(() => PathSafety.ResolveUnderRoot(_root, ""));
        Assert.Throws<ArgumentException>(() => PathSafety.ResolveUnderRoot(_root, "   "));
    }
}

public class PruneProtectionTests
{
    [Theory]
    [InlineData("config/mymod.cfg")]
    [InlineData("defaultconfigs/mymod.cfg")]
    [InlineData("shaderpacks/custom.zip")]
    [InlineData("resourcepacks/custom.zip")]
    [InlineData("tacz/custom_gun_pack/data.json")]
    [InlineData("fancymenu_data/layouts/main.txt")]
    [InlineData("xaero/waypoints.txt")]
    [InlineData("patchouli_data.json")]
    [InlineData("gtceu/ore_veins.json")]
    public void UserContentInBuildManagedDirectories_IsProtected(string path)
    {
        Assert.True(ClientSyncService.IsProtected(path));
    }

    [Theory]
    [InlineData("mods/example.jar")]
    [InlineData("libraries/example.jar")]
    [InlineData("assets/example")]
    [InlineData("versions/1.20.1/1.20.1.jar")]
    public void BuildManagedFiles_AreNotProtected(string path)
    {
        Assert.False(ClientSyncService.IsProtected(path));
    }

    [Fact]
    public void LauncherSyncCache_IsProtectedFromPruning()
    {
        Assert.True(ClientSyncService.IsProtected(SyncHashCache.RelativePath));
    }

    [Theory]
    [InlineData("config/fzzy_config/keybinds.toml")]
    [InlineData("config/defaultoptions/keybindings.txt")]
    [InlineData("config/do_a_barrel_roll-client.json")]
    [InlineData("config\\fzzy_config\\keybinds.toml")]
    public void PlayerConfigs_AreDownloadOnce(string path)
    {
        Assert.True(ClientSyncService.IsUserConfigPath(path));
    }

    [Theory]
    [InlineData("mods/example.jar")]
    [InlineData("shaderpacks/custom.zip")]
    [InlineData("options.txt")]
    [InlineData("defaultconfigs/example.toml")]
    public void NonConfigFiles_AreNotTreatedAsUserConfigs(string path)
    {
        Assert.False(ClientSyncService.IsUserConfigPath(path));
    }
}
