using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using UnderMine.Core.Game;
using UnderMine.Models;
using UnderMine.Services;
using Xunit;

namespace UnderMine.Tests
{
    public class JavaRuntimeServiceTests
    {
        [Fact]
        public void JavaRuntimeDescriptor_DeserializesApiPayload()
        {
            const string json = """
            {
              "major": 21,
              "os": "windows",
              "arch": "x64",
              "version": "21.0.13+9.0.LTS",
              "fileName": "OpenJDK21U-jre_x64_windows_hotspot_21.0.13_9.zip",
              "sizeBytes": 49106397,
              "sha256": "2332c0b4cff6bed722da3567c91d5e47568bcba863fa4945d0a8d6fc76158628",
              "downloadUrl": "/api/v1.0/java/21/download?os=windows&arch=x64"
            }
            """;

            var descriptor = JsonSerializer.Deserialize<JavaRuntimeDescriptor>(json);

            Assert.NotNull(descriptor);
            Assert.Equal(21, descriptor!.Major);
            Assert.Equal("windows", descriptor.Os);
            Assert.Equal("x64", descriptor.Arch);
            Assert.Equal(49106397, descriptor.SizeBytes);
            Assert.Contains("/download", descriptor.DownloadUrl);
        }

        [Fact]
        public async Task ResolveJavaAsync_DownloadsAndExtractsFromApi()
        {
            var archive = CreateFakeJreArchive();
            var checksum = Convert.ToHexString(SHA256.HashData(archive)).ToLowerInvariant();

            var metadata = JsonSerializer.Serialize(new
            {
                major = 99,
                os = "windows",
                arch = "x64",
                version = "99.0.0",
                fileName = "jre.zip",
                sizeBytes = archive.Length,
                sha256 = checksum,
                downloadUrl = "/api/v1.0/java/99/download?os=windows&arch=x64"
            });

            await using var api = new FakeJavaApi(archive, metadata);
            var root = Path.Combine(
                Path.GetTempPath(), "undermine-java-launcher-tests", Guid.NewGuid().ToString("N"));

            try
            {
                var context = new ContextData
                {
                    BaseUrl = api.BaseUrl,
                    JavaRuntimeEndpoint = "/api/v1.0/java"
                };

                using var reporter = new ProgressService(NullLogger<ProgressService>.Instance);
                var service = new JavaRuntimeService(
                    reporter, context, NullLogger<JavaRuntimeService>.Instance);

                var javaPath = await service.ResolveJavaAsync(
                    null, root, 99, "test-token", CancellationToken.None);

                Assert.NotNull(javaPath);
                Assert.True(File.Exists(javaPath));
                Assert.EndsWith(
                    Path.Combine("bin", "java.exe"), javaPath, StringComparison.OrdinalIgnoreCase);

                var runtimeRoot = Path.Combine(root, "runtime");
                Assert.Empty(Directory.GetFiles(runtimeRoot, "*.archive"));
            }
            finally
            {
                try
                {
                    if (Directory.Exists(root))
                        Directory.Delete(root, recursive: true);
                }
                catch
                {
                    // Best effort cleanup.
                }
            }
        }

        [Theory]
        [InlineData("openjdk version \"25.0.1\" 2025-10-21 LTS", 25)]
        [InlineData("openjdk version \"17.0.9\" 2023-10-17", 17)]
        [InlineData("openjdk version \"21.0.2\" 2024-01-16", 21)]
        [InlineData("java version \"1.8.0_402\"", 8)]
        [InlineData("Picked up JAVA_TOOL_OPTIONS: \"-Dfile.encoding=UTF-8\"\nopenjdk version \"21.0.4\" 2024-07-16 LTS", 21)]
        [InlineData("Picked up _JAVA_OPTIONS: \"-Xmx512m\"\r\njava version \"1.8.0_402\"", 8)]
        [InlineData("", 0)]
        [InlineData("command not found", 0)]
        public void ParseMajorVersion_ReadsMajorFromVersionOutput(string output, int expected)
        {
            Assert.Equal(expected, JavaRuntimeService.ParseMajorVersion(output));
        }

        private static byte[] CreateFakeJreArchive()
        {
            using var stream = new MemoryStream();
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            {
                var entry = zip.CreateEntry("jre/bin/java.exe");
                using var entryStream = entry.Open();
                entryStream.Write(new byte[] { 0x4D, 0x5A });
            }

            return stream.ToArray();
        }

        /// <summary>
        /// Minimal loopback HTTP server for the two requests made by JavaRuntimeService:
        /// metadata and the archive download.
        /// </summary>
        private sealed class FakeJavaApi : IAsyncDisposable
        {
            private readonly TcpListener _listener;
            private readonly byte[] _archive;
            private readonly byte[] _metadata;
            private readonly CancellationTokenSource _cts = new();
            private readonly Task _server;

            public string BaseUrl { get; }

            public FakeJavaApi(byte[] archive, string metadata)
            {
                _archive = archive;
                _metadata = Encoding.UTF8.GetBytes(metadata);

                _listener = new TcpListener(IPAddress.Loopback, 0);
                _listener.Start();

                var port = ((IPEndPoint)_listener.LocalEndpoint).Port;
                BaseUrl = $"http://127.0.0.1:{port}";
                _server = Task.Run(RunAsync);
            }

            private async Task RunAsync()
            {
                while (!_cts.IsCancellationRequested)
                {
                    TcpClient client;
                    try
                    {
                        client = await _listener.AcceptTcpClientAsync(_cts.Token);
                    }
                    catch
                    {
                        break;
                    }

                    using (client)
                    {
                        await HandleAsync(client);
                    }
                }
            }

            private async Task HandleAsync(TcpClient client)
            {
                using var stream = client.GetStream();
                using var reader = new StreamReader(
                    stream, Encoding.ASCII, detectEncodingFromByteOrderMarks: false,
                    bufferSize: 1024, leaveOpen: true);

                var requestLine = await reader.ReadLineAsync(_cts.Token) ?? string.Empty;
                string line;
                do
                {
                    line = await reader.ReadLineAsync(_cts.Token) ?? string.Empty;
                } while (line.Length > 0);

                var isDownload = requestLine.Contains("/download", StringComparison.OrdinalIgnoreCase);
                var body = isDownload ? _archive : _metadata;
                var contentType = isDownload ? "application/zip" : "application/json";

                var header = $"HTTP/1.1 200 OK\r\n" +
                             $"Content-Type: {contentType}\r\n" +
                             $"Content-Length: {body.Length}\r\n" +
                             "Connection: close\r\n\r\n";

                await stream.WriteAsync(Encoding.ASCII.GetBytes(header), _cts.Token);
                await stream.WriteAsync(body, _cts.Token);
            }

            public async ValueTask DisposeAsync()
            {
                _cts.Cancel();
                _listener.Stop();

                try { await _server; } catch { /* shutdown */ }

                _cts.Dispose();
            }
        }
    }
}
