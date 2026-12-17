using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using UnderMine.Core.Game;
using UnderMine.Models;
using Xunit;

namespace UnderMine.Tests
{
    /// <summary>
    /// Verifies that a build manifest is turned into a correct, fully-substituted launch command.
    /// </summary>
    public class ProcessLauncherTests : IDisposable
    {
        private readonly string _gameDir;
        private readonly ProcessLauncher _launcher = new(NullLogger<ProcessLauncher>.Instance);

        public ProcessLauncherTests()
        {
            _gameDir = Path.Combine(Path.GetTempPath(), "undermine-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(_gameDir, "versions", "1.21.1"));
            Directory.CreateDirectory(Path.Combine(_gameDir, "libraries", "com", "example"));
            Directory.CreateDirectory(Path.Combine(_gameDir, "assets", "indexes"));

            File.WriteAllText(Path.Combine(_gameDir, "versions", "1.21.1", "1.21.1.jar"), "jar");
            File.WriteAllText(Path.Combine(_gameDir, "libraries", "com", "example", "lib-1.0.jar"), "lib");
            File.WriteAllText(Path.Combine(_gameDir, "libraries", "com", "example", "natives-1.0-natives-windows.jar"), "nat");
            File.WriteAllText(Path.Combine(_gameDir, "libraries", "com", "example", "natives-1.0-natives-linux.jar"), "nat");
            File.WriteAllText(Path.Combine(_gameDir, "assets", "indexes", "1.21.1.json"), "{}");
        }

        public void Dispose()
        {
            try { Directory.Delete(_gameDir, true); } catch { /* best effort */ }
        }

        private static BuildManifest FabricManifest() => new()
        {
            BuildId = "test",
            DisplayName = "Fabulously Optimized",
            GameVersion = "1.21.1",
            LoaderType = "fabric",
            LoaderVersion = "0.19.3",
            JavaVersion = 21,
            MainClass = "net.fabricmc.loader.impl.launch.knot.KnotClient",
            JvmArgs = new List<string> { "-XX:+UseG1GC", "-DFabricMcEmu=net.minecraft.client.main.Main" },
            GameArgs = new List<string>
            {
                "--username", "${username}",
                "--version", "${version}",
                "--gameDir", "${gameDir}",
                "--assetIndex", "${assetIndex}",
                "--uuid", "${uuid}"
            },
            Files = new List<ManifestFile>
            {
                new() { Path = "assets/indexes/1.21.1.json", Size = 2, Sha256 = "", Policy = "FORCE_SYNC", Url = "http://example" }
            }
        };

        [Fact]
        public void BuildProcess_UsesSettingsAndSubstitutesPlaceholders()
        {
            var info = _launcher.BuildProcess(
                FabricManifest(), _gameDir, @"C:\java\bin\java.exe", "Steve", "uuid-1", "token-1", maxMemoryMb: 8192);

            Assert.Equal(@"C:\java\bin\java.exe", info.FileName);
            Assert.Equal(_gameDir, info.WorkingDirectory);

            var args = info.ArgumentList.ToList();
            Assert.Contains("-Xmx8192M", args);
            Assert.Contains($"-Djava.library.path={Path.Combine(_gameDir, "natives")}", args);
            Assert.Contains("net.fabricmc.loader.impl.launch.knot.KnotClient", args);
            Assert.Contains("Steve", args);          // ${username}
            Assert.DoesNotContain("token-1", args);
            Assert.Contains("uuid-1", args);          // ${uuid}
            Assert.Contains("1.21.1", args);          // ${assetIndex} resolved from the shipped index file

            // No unresolved placeholder may reach the JVM.
            Assert.DoesNotContain(args, a => a.Contains("${", StringComparison.Ordinal));
        }

        [Fact]
        public void BuildProcess_PassesTokenToTheGameEnvironment()
        {
            var info = _launcher.BuildProcess(FabricManifest(), _gameDir, "java", "Steve", "uuid-1", "token-1");

            Assert.True(info.Environment.TryGetValue("UNDERMINE_AUTH_TOKEN", out var token));
            Assert.Equal("token-1", token);
        }

        [Fact]
        public void BuildProcess_ReplacesLegacyAccessTokenPlaceholdersWithDummyValue()
        {
            var gameManifest = FabricManifest();
            gameManifest.GameArgs.Add("--accessToken");
            gameManifest.GameArgs.Add("${accessToken}");
            gameManifest.GameArgs.Add("--authSession");
            gameManifest.GameArgs.Add("token:${auth_session}:${uuid}");
            gameManifest.JvmArgs.Add("-Dtoken=${auth_access_token}");

            var info = _launcher.BuildProcess(
                gameManifest, _gameDir, "java", "Steve", "uuid-1", "token-1");
            var args = info.ArgumentList.ToList();

            Assert.DoesNotContain("token-1", args);
            Assert.Contains("--accessToken", args);
            Assert.Contains("0", args);
            Assert.Contains("token:0:uuid-1", args);
            Assert.Contains("-Dtoken=0", args);
            Assert.Equal("token-1", info.Environment["UNDERMINE_AUTH_TOKEN"]);
        }

        [Fact]
        public void BuildProcess_PassesApiUrlAndDeviceIdToTheGameEnvironment()
        {
            var info = _launcher.BuildProcess(
                FabricManifest(), _gameDir, "java", "Steve", "uuid-1", "token-1",
                apiBaseUrl: "https://api.example.com/", deviceId: "device-hash");

            Assert.Equal("https://api.example.com", info.Environment["UNDERMINE_API_URL"]);
            Assert.Equal("device-hash", info.Environment["UNDERMINE_DEVICE_ID"]);
        }

        [Fact]
        public void BuildProcess_PassesServerTrustMetadataToTheGameEnvironment()
        {
            var selected = new ServerList(
                "7",
                "UnderMine Create",
                "1.21.1",
                "fabric",
                "127.0.0.1:25565",
                new ServerConfig("0.19.3", "selected-key", "selected-fp"));
            var cachedSelected = selected with { Config = new ServerConfig("0.19.3") };
            var other = new ServerList(
                "8",
                "Other",
                "1.21.1",
                "neoforge",
                "127.0.0.1:25566",
                new ServerConfig("21.1.248"),
                "other-key",
                "other-fp");

            var info = _launcher.BuildProcess(
                FabricManifest(),
                _gameDir,
                "java",
                "Steve",
                "uuid-1",
                "token-1",
                apiBaseUrl: "https://api.example.com/",
                serverId: "7",
                trustedServers: new[] { cachedSelected, other },
                selectedServer: selected,
                serverAssertionEndpoint: "/api/v1.0/auth/server-assertion");

            Assert.Equal("7", info.Environment["UNDERMINE_SERVER_ID"]);
            Assert.Equal(
                "/api/v1.0/auth/server-assertion",
                info.Environment["UNDERMINE_SERVER_ASSERTION_ENDPOINT"]);
            Assert.Equal("selected-key", info.Environment["UNDERMINE_SERVER_PUBLIC_KEY"]);
            Assert.Equal("selected-fp", info.Environment["UNDERMINE_SERVER_KEY_FINGERPRINT"]);
            Assert.Equal("token-1", info.Environment["UNDERMINE_AUTH_TOKEN"]);

            var trustJson = info.Environment["UNDERMINE_TRUSTED_SERVERS"];
            Assert.DoesNotContain("token-1", trustJson);

            using var document = JsonDocument.Parse(trustJson);
            var entries = document.RootElement.EnumerateArray().ToList();
            Assert.Equal(2, entries.Count);

            var selectedJson = entries.Single(entry => entry.GetProperty("serverId").GetString() == "7");
            Assert.Equal("selected-key", selectedJson.GetProperty("serverPublicKey").GetString());
            Assert.Equal("selected-fp", selectedJson.GetProperty("serverKeyFingerprint").GetString());

            var otherJson = entries.Single(entry => entry.GetProperty("serverId").GetString() == "8");
            Assert.Equal("other-key", otherJson.GetProperty("serverPublicKey").GetString());
            Assert.Equal("other-fp", otherJson.GetProperty("serverKeyFingerprint").GetString());
        }

        [Fact]
        public void BuildProcess_PassesManifestServerIdentityAndOmitsEmptyTrustList()
        {
            var manifest = FabricManifest();
            manifest.ServerPublicKey = "manifest-key";
            manifest.ServerKeyFingerprint = "manifest-fp";

            var info = _launcher.BuildProcess(
                manifest,
                _gameDir,
                "java",
                "Steve",
                "uuid-1",
                "token-1",
                serverId: "42");

            Assert.Equal("42", info.Environment["UNDERMINE_SERVER_ID"]);
            Assert.Equal("manifest-key", info.Environment["UNDERMINE_SERVER_PUBLIC_KEY"]);
            Assert.Equal("manifest-fp", info.Environment["UNDERMINE_SERVER_KEY_FINGERPRINT"]);

            using var document = JsonDocument.Parse(info.Environment["UNDERMINE_TRUSTED_SERVERS"]);
            var entry = Assert.Single(document.RootElement.EnumerateArray());
            Assert.Equal("42", entry.GetProperty("serverId").GetString());

            var noIdentity = _launcher.BuildProcess(
                FabricManifest(),
                _gameDir,
                "java",
                "Steve",
                "uuid-1",
                "token-1",
                serverId: "7",
                trustedServers: new[]
                {
                    new ServerList("7", "Plain", "1.21.1", "fabric", "127.0.0.1:25565", null)
                });

            Assert.Equal("7", noIdentity.Environment["UNDERMINE_SERVER_ID"]);
            Assert.False(noIdentity.Environment.ContainsKey("UNDERMINE_TRUSTED_SERVERS"));
            Assert.False(noIdentity.Environment.ContainsKey("UNDERMINE_SERVER_PUBLIC_KEY"));
            Assert.False(noIdentity.Environment.ContainsKey("UNDERMINE_SERVER_KEY_FINGERPRINT"));
        }

        [Fact]
        public void BuildProcess_ClasspathHasVersionJarAndLibrariesButNoNatives()
        {
            var info = _launcher.BuildProcess(FabricManifest(), _gameDir, "java", "Steve", "u", "t");
            var args = info.ArgumentList.ToList();

            var cpIndex = args.IndexOf("-cp");
            Assert.True(cpIndex >= 0, "A -cp argument is expected");
            var classpath = args[cpIndex + 1];

            Assert.Contains(Path.Combine(_gameDir, "versions", "1.21.1", "1.21.1.jar"), classpath);
            Assert.Contains(Path.Combine(_gameDir, "libraries", "com", "example", "lib-1.0.jar"), classpath);
            Assert.DoesNotContain("-natives-", classpath);
        }

        [Fact]
        public void BuildProcess_DoesNotDuplicateClasspathWhenManifestProvidesIt()
        {
            var manifest = FabricManifest();
            manifest.JvmArgs = new List<string> { "-cp", "${classpath}" };

            var info = _launcher.BuildProcess(manifest, _gameDir, "java", "Steve", "u", "t");
            var args = info.ArgumentList.ToList();

            Assert.Single(args.Where(a => a == "-cp"));
            Assert.DoesNotContain(args, a => a.Contains("${", StringComparison.Ordinal));
        }
    }
}
