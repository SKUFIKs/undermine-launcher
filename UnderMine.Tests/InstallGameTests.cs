using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using UnderMine.Core.Game;
using UnderMine.Core.Network;
using UnderMine.Models;
using UnderMine.Services;
using Xunit;

namespace UnderMine.Tests
{
    public class InstallGameTests
    {
        [Fact]
        public async Task InstallAndLaunchGame_ManifestTimeout_IsReportedAsErrorNotCancellation()
        {
            using var http = new HttpClient(new TimeoutOnManifestHandler());
            using var reporter = new ProgressService(NullLogger<ProgressService>.Instance);
            var logs = new List<string>();
            reporter.OnLog += logs.Add;

            var context = new ContextData
            {
                BaseUrl = "https://test.local/",
                ServerListEndpoint = "/api/v1.0/servers"
            };
            var installGame = CreateInstallGame(http, reporter, context);

            var result = await RunInstallAsync(installGame, context, CancellationToken.None);

            Assert.False(result);
            Assert.DoesNotContain(
                logs, line => line.Contains("Installation cancelled", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(
                logs, line => line.Contains("Critical error", StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public async Task InstallAndLaunchGame_UserCancellation_IsReportedAsCancelled()
        {
            using var http = new HttpClient(new TimeoutOnManifestHandler());
            using var reporter = new ProgressService(NullLogger<ProgressService>.Instance);
            var logs = new List<string>();
            reporter.OnLog += logs.Add;

            var context = new ContextData
            {
                BaseUrl = "https://test.local/",
                ServerListEndpoint = "/api/v1.0/servers"
            };
            var installGame = CreateInstallGame(http, reporter, context);

            using var cts = new CancellationTokenSource();
            cts.Cancel();

            var result = await RunInstallAsync(installGame, context, cts.Token);

            Assert.False(result);
            Assert.Contains(
                logs, line => line.Contains("Installation cancelled", StringComparison.OrdinalIgnoreCase));
        }

        private static InstallGame CreateInstallGame(
            HttpClient http,
            ProgressService reporter,
            ContextData context)
        {
            var userClient = new UserClient(http, context, reporter);
            var sync = new ClientSyncService(reporter, NullLogger<ClientSyncService>.Instance);
            var processLauncher = new ProcessLauncher(NullLogger<ProcessLauncher>.Instance);
            var java = new JavaRuntimeService(
                reporter, context, NullLogger<JavaRuntimeService>.Instance);

            return new InstallGame(
                userClient,
                sync,
                processLauncher,
                java,
                reporter,
                new SystemService(),
                NullLogger<InstallGame>.Instance);
        }

        private static async Task<bool> RunInstallAsync(
            InstallGame installGame,
            ContextData context,
            CancellationToken ct)
        {
            var root = Path.Combine(
                Path.GetTempPath(), "undermine-install-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);

            try
            {
                return await installGame.InstallAndLaunchGame(
                    context,
                    new LoginResult { Token = "test-token", UserId = 1, Login = "player" },
                    serverId: 2,
                    new UserDto("player", Guid.NewGuid(), "Player"),
                    new LauncherOptions
                    {
                        InstallationPath = root,
                        MaxMemoryMb = 1024,
                        LauncherVersion = "test"
                    },
                    ct);
            }
            finally
            {
                try { Directory.Delete(root, recursive: true); }
                catch { /* best effort */ }
            }
        }

        private sealed class TimeoutOnManifestHandler : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                if (cancellationToken.IsCancellationRequested)
                    return Task.FromCanceled<HttpResponseMessage>(cancellationToken);

                if (request.RequestUri?.AbsolutePath.EndsWith(
                        "/api/v1.0/servers/2/manifest", StringComparison.OrdinalIgnoreCase) == true)
                {
                    return Task.FromException<HttpResponseMessage>(
                        new TaskCanceledException("The request timed out.", new TimeoutException()));
                }

                const string serverJson =
                    """{"id":"2","serverName":"Test","gameVersion":"1.21.1","loaderType":"fabric","ipAddress":"127.0.0.1:25565"}""";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(serverJson, Encoding.UTF8, "application/json")
                });
            }
        }
    }
}
