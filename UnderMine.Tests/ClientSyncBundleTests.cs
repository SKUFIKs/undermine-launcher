using System;
using System.IO;
using System.IO.Compression;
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
    public class ClientSyncBundleTests
    {
        [Fact]
        public async Task SyncAsync_DownloadsBundleAndExtractsFiles()
        {
            var root = Path.Combine(Path.GetTempPath(), "undermine-sync-" + Guid.NewGuid().ToString("N"));
            var gameDir = Path.Combine(root, "game");
            Directory.CreateDirectory(gameDir);

            var zipPath = Path.Combine(root, "bundle.zip");
            var aBytes = Encoding.UTF8.GetBytes("hello from a");
            var bBytes = Encoding.UTF8.GetBytes("hello from b");

            Directory.CreateDirectory(root);
            using (var zipStream = File.Create(zipPath))
            using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Create))
            {
                await WriteEntryAsync(archive, "a.txt", aBytes);
                await WriteEntryAsync(archive, "sub/b.txt", bBytes);
            }

            var zipBytes = await File.ReadAllBytesAsync(zipPath);
            var zipSha = Convert.ToHexString(SHA256.HashData(zipBytes)).ToLowerInvariant();

            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;

            var serveTask = Task.Run(async () =>
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                using var client = await listener.AcceptTcpClientAsync(timeout.Token);
                await using var stream = client.GetStream();

                var buffer = new byte[4096];
                var requestBytes = await stream.ReadAsync(buffer, timeout.Token);
                Assert.True(requestBytes > 0, "The launcher did not send an HTTP request.");

                var header = Encoding.ASCII.GetBytes(
                    $"HTTP/1.1 200 OK\r\nContent-Length: {zipBytes.Length}\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(header, timeout.Token);
                await stream.WriteAsync(zipBytes, timeout.Token);
                await stream.FlushAsync(timeout.Token);
            });

            try
            {
                var baseUrl = $"http://127.0.0.1:{port}";
                var manifest = new BuildManifest
                {
                    BuildId = "test",
                    DisplayName = "Test",
                    Files =
                    {
                        new ManifestFile
                        {
                            Path = "a.txt",
                            Size = aBytes.Length,
                            Sha256 = Convert.ToHexString(SHA256.HashData(aBytes)).ToLowerInvariant(),
                            Policy = SyncPolicy.ForceSync,
                            Url = baseUrl + "/a.txt",
                            BundleId = "bundle-0001",
                            BundleEntry = "a.txt"
                        },
                        new ManifestFile
                        {
                            Path = "sub/b.txt",
                            Size = bBytes.Length,
                            Sha256 = Convert.ToHexString(SHA256.HashData(bBytes)).ToLowerInvariant(),
                            Policy = SyncPolicy.ForceSync,
                            Url = baseUrl + "/sub/b.txt",
                            BundleId = "bundle-0001",
                            BundleEntry = "sub/b.txt"
                        }
                    },
                    Bundles =
                    {
                        new ManifestBundle
                        {
                            Id = "bundle-0001",
                            Url = baseUrl + "/bundle.zip",
                            Sha256 = zipSha,
                            Size = zipBytes.Length,
                            UncompressedSize = aBytes.Length + bBytes.Length,
                            FileCount = 2
                        }
                    }
                };

                using var reporter = new ProgressService(NullLogger<ProgressService>.Instance);
                var service = new ClientSyncService(reporter, NullLogger<ClientSyncService>.Instance);

                var result = await service.SyncAsync(manifest, gameDir);

                Assert.True(result.Success);
                Assert.Equal(aBytes.Length, new FileInfo(Path.Combine(gameDir, "a.txt")).Length);
                Assert.Equal(bBytes.Length, new FileInfo(Path.Combine(gameDir, "sub", "b.txt")).Length);
                Assert.Equal("hello from a", await File.ReadAllTextAsync(Path.Combine(gameDir, "a.txt")));
                Assert.Equal("hello from b", await File.ReadAllTextAsync(Path.Combine(gameDir, "sub", "b.txt")));
            }
            finally
            {
                listener.Stop();
                try { await serveTask; } catch { /* listener stopped */ }
                try { Directory.Delete(root, recursive: true); } catch { }
            }
        }

        private static async Task WriteEntryAsync(ZipArchive archive, string name, byte[] content)
        {
            var entry = archive.CreateEntry(name, CompressionLevel.Fastest);
            await using var stream = entry.Open();
            await stream.WriteAsync(content);
        }
    }
}
