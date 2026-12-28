using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using UnderMine.Core.Network;
using UnderMine.Models;
using UnderMine.Services;
using Xunit;

namespace UnderMine.Tests
{
    public class UserClientTests
    {
        private const string SecretToken =
            "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiI0MiIsInVzZXJuYW1lIjoic2t1ZiJ9.c2lnbmF0dXJlLXRlc3Q";

        [Fact]
        public async Task GetUserInfo_NeverWritesBearerTokenToDiagnosticLog()
        {
            var handler = new JsonHandler(
                """
                {"username":"skuf","uuid":"8f30c9b2-2a6f-4b4e-8f2c-7f0f2e6a1b3c","realName":"SKUF"}
                """);
            using var http = new HttpClient(handler) { BaseAddress = new Uri("https://test.local/") };
            using var reporter = new ProgressService(NullLogger<ProgressService>.Instance);
            var logged = new List<string>();
            reporter.OnLog += logged.Add;

            var client = new UserClient(http, new ContextData { BaseUrl = "https://test.local/" }, reporter);
            var user = await client.GetUserInfo(new LoginResult
            {
                Token = SecretToken,
                UserId = 42,
                Login = "skuf"
            });

            Assert.Equal("skuf", user.Username);
            Assert.DoesNotContain(logged, line => line.Contains(SecretToken, StringComparison.Ordinal));
            Assert.DoesNotContain(logged, line => line.Contains(SecretToken[..10], StringComparison.Ordinal));
        }

        [Fact]
        public async Task GetUserStatistics_RequestsProfileEndpointAndReadsExtendedStats()
        {
            var handler = new StatisticsJsonHandler(
                """
                {
                  "realName": "SKUF",
                  "uuid": "8f30c9b2-2a6f-4b4e-8f2c-7f0f2e6a1b3c",
                  "role": "user",
                  "statistics": {
                    "playTime": 30,
                    "murders": 18,
                    "deaths": 4,
                    "playTimeSeconds": 1800,
                    "distanceMeters": 2233,
                    "mobKills": 15,
                    "playerKills": 3,
                    "damageDealt": 750,
                    "damageTaken": 400,
                    "hasServerStats": true,
                    "updatedAt": 1796400000123
                  }
                }
                """);
            using var http = new HttpClient(handler) { BaseAddress = new Uri("https://test.local/") };
            using var reporter = new ProgressService(NullLogger<ProgressService>.Instance);
            var client = new UserClient(http, new ContextData { BaseUrl = "https://test.local/" }, reporter);

            var profile = await client.GetUserStatistics(
                new LoginResult { Token = SecretToken },
                CancellationToken.None);

            Assert.Equal("https://test.local/api/v1.0/user_data/statistics", handler.RequestUri?.ToString());
            Assert.Equal("SKUF", profile.RealName);
            Assert.NotNull(profile.Statistics);
            Assert.Equal(1800, profile.Statistics!.PlayTimeSeconds);
            Assert.Equal(2233, profile.Statistics.DistanceMeters);
            Assert.Equal(15, profile.Statistics.MobKills);
            Assert.Equal(3, profile.Statistics.PlayerKills);
            Assert.Equal(750, profile.Statistics.DamageDealt);
            Assert.Equal(400, profile.Statistics.DamageTaken);
            Assert.Equal(4, profile.Statistics.Deaths);
            Assert.True(profile.Statistics.HasServerStats);
        }

        private sealed class JsonHandler : HttpMessageHandler
        {
            private readonly string _json;

            public JsonHandler(string json) => _json = json;

            protected override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
                Assert.Equal(SecretToken, request.Headers.Authorization?.Parameter);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(_json, Encoding.UTF8, "application/json")
                });
            }
        }

        private sealed class StatisticsJsonHandler : HttpMessageHandler
        {
            private readonly string _json;

            public StatisticsJsonHandler(string json) => _json = json;

            public Uri? RequestUri { get; private set; }

            protected override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                RequestUri = request.RequestUri;
                Assert.Equal(HttpMethod.Get, request.Method);
                Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
                Assert.Equal(SecretToken, request.Headers.Authorization?.Parameter);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(_json, Encoding.UTF8, "application/json")
                });
            }
        }
    }
}
