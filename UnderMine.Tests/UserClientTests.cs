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
    }
}
