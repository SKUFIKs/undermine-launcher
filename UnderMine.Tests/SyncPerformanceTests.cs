using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using UnderMine.Core.Game;
using UnderMine.Models;
using UnderMine.Services;
using Xunit;

namespace UnderMine.Tests
{
    public class SyncPerformanceTests : IDisposable
    {
        private readonly string _root;
        private readonly string _gameDir;

        public SyncPerformanceTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "undermine-sync-perf-" + Guid.NewGuid().ToString("N"));
            _gameDir = Path.Combine(_root, "game");
            Directory.CreateDirectory(_gameDir);
        }

        public void Dispose()
        {
            try { Directory.Delete(_root, true); } catch { /* best effort */ }
        }

        private static string Sha256Hex(byte[] bytes)
            => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

        private ManifestFile AddLocalFile(string relativePath, string content, bool inManifest = true)
        {
            var fullPath = PathSafety.ResolveUnderRoot(_gameDir, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            var bytes = Encoding.UTF8.GetBytes(content);
            File.WriteAllBytes(fullPath, bytes);

            return new ManifestFile
            {
                Path = relativePath,
                Size = bytes.Length,
                Sha256 = Sha256Hex(bytes),
                Policy = SyncPolicy.ForceSync,
                Url = "http://127.0.0.1:1/" + relativePath
            };
        }

        [Fact]
        public async Task SyncAsync_ChecksManySmallFilesInParallel_AndWritesHashCache()
        {
            var manifest = new BuildManifest
            {
                BuildId = "perf",
                DisplayName = "Perf",
                Files = { AddLocalFile("mods/a.jar", "alpha") }
            };

            // Lots of tiny files in an unknown/protected tree (like kubejs) plus a few
            // build-managed files. They are all present locally, so no HTTP is touched.
            for (var i = 0; i < 120; i++)
            {
                manifest.Files.Add(AddLocalFile($"kubejs/scripts/s{i:000}.js", $"console.log({i});"));
            }

            using var reporter = new ProgressService(NullLogger<ProgressService>.Instance);
            var service = new ClientSyncService(reporter, NullLogger<ClientSyncService>.Instance);

            var result = await service.SyncAsync(manifest, _gameDir);

            Assert.True(result.Success);
            Assert.Equal(0, result.DownloadedFiles);
            Assert.Equal(0, result.PrunedFiles);

            var cachePath = SyncHashCache.GetPath(_gameDir);
            Assert.True(File.Exists(cachePath));

            var cache = SyncHashCache.Load(_gameDir);
            Assert.Equal(manifest.Files.Count, cache.Count);

            var info = new FileInfo(Path.Combine(_gameDir, "mods", "a.jar"));
            Assert.True(cache.TryGet("mods/a.jar", info.Length, info.LastWriteTimeUtc.Ticks, out var cachedHash));
            Assert.Equal(manifest.Files[0].Sha256, cachedHash);
            Assert.True(cache.IsUpToDate("kubejs/scripts/s000.js",
                new FileInfo(Path.Combine(_gameDir, "kubejs", "scripts", "s000.js")).Length,
                new FileInfo(Path.Combine(_gameDir, "kubejs", "scripts", "s000.js")).LastWriteTimeUtc.Ticks,
                manifest.Files[1].Sha256));
        }

        [Fact]
        public async Task SyncAsync_DownloadsIndividualFilesInParallel()
        {
            const int fileCount = 6;
            const string content = "parallel download payload";
            var bytes = Encoding.UTF8.GetBytes(content);
            var sha = Sha256Hex(bytes);

            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            using var serverCts = new CancellationTokenSource();

            var active = 0;
            var maxActive = 0;
            var served = 0;
            var syncRoot = new object();

            var serverTask = Task.Run(async () =>
            {
                var connections = new List<Task>();
                try
                {
                    while (!serverCts.IsCancellationRequested)
                    {
                        var client = await listener.AcceptTcpClientAsync(serverCts.Token);
                        connections.Add(Task.Run(async () =>
                        {
                            using (client)
                            await using (var stream = client.GetStream())
                            {
                                var buffer = new byte[4096];
                                var requestRead = await stream.ReadAsync(buffer, serverCts.Token);
                                Assert.True(requestRead > 0);

                                var nowActive = Interlocked.Increment(ref active);
                                lock (syncRoot)
                                {
                                    if (nowActive > maxActive) maxActive = nowActive;
                                }

                                try
                                {
                                    await Task.Delay(150, serverCts.Token);
                                    var header = Encoding.ASCII.GetBytes(
                                        $"HTTP/1.1 200 OK\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n");
                                    await stream.WriteAsync(header, serverCts.Token);
                                    await stream.WriteAsync(bytes, serverCts.Token);
                                    await stream.FlushAsync(serverCts.Token);
                                    Interlocked.Increment(ref served);
                                }
                                finally
                                {
                                    Interlocked.Decrement(ref active);
                                }
                            }
                        }));
                    }
                }
                catch (OperationCanceledException)
                {
                    // Test finished.
                }

                try { await Task.WhenAll(connections); } catch { /* server shutdown */ }
            });

            try
            {
                var baseUrl = $"http://127.0.0.1:{port}";
                var manifest = new BuildManifest
                {
                    BuildId = "parallel",
                    DisplayName = "Parallel"
                };

                for (var i = 0; i < fileCount; i++)
                {
                    manifest.Files.Add(new ManifestFile
                    {
                        Path = $"mods/parallel-{i}.jar",
                        Size = bytes.Length,
                        Sha256 = sha,
                        Policy = SyncPolicy.ForceSync,
                        Url = $"{baseUrl}/parallel-{i}.jar"
                    });
                }

                using var reporter = new ProgressService(NullLogger<ProgressService>.Instance);
                var service = new ClientSyncService(reporter, NullLogger<ClientSyncService>.Instance);

                var result = await service.SyncAsync(manifest, _gameDir);

                Assert.True(result.Success);
                Assert.Equal(fileCount, result.DownloadedFiles);
                Assert.Equal(fileCount, served);
                Assert.True(maxActive >= 2, $"Expected parallel downloads, max concurrent was {maxActive}.");

                for (var i = 0; i < fileCount; i++)
                {
                    Assert.Equal(
                        content,
                        await File.ReadAllTextAsync(Path.Combine(_gameDir, "mods", $"parallel-{i}.jar")));
                }
            }
            finally
            {
                serverCts.Cancel();
                listener.Stop();
                try { await serverTask; } catch { /* server shutdown */ }
            }
        }

        [Fact]
        public async Task SyncAsync_PrunesOnlyBuildManagedRoots_AndRemovesEmptyDirectories()
        {
            AddLocalFile("mods/old.jar", "old");
            AddLocalFile("mods/obsolete/deep/old.jar", "old");
            AddLocalFile("assets/old.txt", "old");
            AddLocalFile("kubejs/user.js", "user");
            AddLocalFile("saves/world/level.dat", "world");
            AddLocalFile("config/user.cfg", "cfg");
            AddLocalFile("unknown/data.json", "data");

            var manifest = new BuildManifest
            {
                BuildId = "prune",
                DisplayName = "Prune"
            };

            using var reporter = new ProgressService(NullLogger<ProgressService>.Instance);
            var service = new ClientSyncService(reporter, NullLogger<ClientSyncService>.Instance);

            var result = await service.SyncAsync(manifest, _gameDir);

            Assert.True(result.Success);
            Assert.Equal(3, result.PrunedFiles);
            Assert.False(File.Exists(Path.Combine(_gameDir, "mods", "old.jar")));
            Assert.False(File.Exists(Path.Combine(_gameDir, "mods", "obsolete", "deep", "old.jar")));
            Assert.False(Directory.Exists(Path.Combine(_gameDir, "mods", "obsolete")));
            Assert.False(File.Exists(Path.Combine(_gameDir, "assets", "old.txt")));
            Assert.True(File.Exists(Path.Combine(_gameDir, "kubejs", "user.js")));
            Assert.True(File.Exists(Path.Combine(_gameDir, "saves", "world", "level.dat")));
            Assert.True(File.Exists(Path.Combine(_gameDir, "config", "user.cfg")));
            Assert.True(File.Exists(Path.Combine(_gameDir, "unknown", "data.json")));
        }

        [Fact]
        public void SyncHashCache_RoundTripsAndValidatesStat()
        {
            var cache = SyncHashCache.Load(_gameDir);
            cache.Set("mods/a.jar", 100, 12345, "abc123");
            cache.Set("mods/b.jar", 200, 54321, "def456");

            Assert.True(cache.IsDirty);
            Assert.True(cache.IsUpToDate("mods/a.jar", 100, 12345, "ABC123"));
            Assert.False(cache.IsUpToDate("mods/a.jar", 101, 12345, "abc123"));
            Assert.False(cache.IsUpToDate("mods/a.jar", 100, 12346, "abc123"));
            Assert.False(cache.IsUpToDate("mods/a.jar", 100, 12345, "other"));
            Assert.False(cache.IsUpToDate("mods/missing.jar", 100, 12345, "abc123"));
            Assert.True(cache.IsUpToDate("mods/missing.jar", 100, 12345, ""));

            cache.Save(_gameDir);
            Assert.False(cache.IsDirty);

            var loaded = SyncHashCache.Load(_gameDir);
            Assert.Equal(2, loaded.Count);
            Assert.True(loaded.IsUpToDate("mods/a.jar", 100, 12345, "abc123"));
            Assert.True(loaded.TryGet("mods/b.jar", 200, 54321, out var hash));
            Assert.Equal("def456", hash);

            loaded.Remove("mods/a.jar");
            Assert.True(loaded.IsDirty);
            Assert.False(loaded.IsUpToDate("mods/a.jar", 100, 12345, "abc123"));
        }

        [Fact]
        public void SyncHashCache_IgnoresCorruptOrUnknownVersionFile()
        {
            var path = SyncHashCache.GetPath(_gameDir);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "{not valid json");

            var cache = SyncHashCache.Load(_gameDir);

            Assert.Equal(0, cache.Count);
            Assert.False(cache.IsDirty);

            File.WriteAllText(path, "{\"version\":999,\"files\":{\"mods/a.jar\":{\"size\":1,\"lastWriteUtcTicks\":1,\"sha256\":\"x\"}}}");
            Assert.Equal(0, SyncHashCache.Load(_gameDir).Count);
        }
    }
}
