using System;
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
    public class AuthServiceTests : IDisposable
    {
        private static readonly Guid ChallengeId = Guid.Parse("8f30c9b2-2a6f-4b4e-8f2c-7f0f2e6a1b3c");
        private readonly ProgressService _reporter = new(NullLogger<ProgressService>.Instance);

        public void Dispose() => _reporter.Dispose();

        [Fact]
        public async Task Register_ParsesTelegramChallenge()
        {
            const string json = """
                {
                  "success": true,
                  "message": "Registration created. Confirm your account via Telegram.",
                  "userId": 42,
                  "login": "skuf",
                  "requiresVerification": true,
                  "challengeId": "8f30c9b2-2a6f-4b4e-8f2c-7f0f2e6a1b3c",
                  "botLink": "https://t.me/staging_undermine_bot?start=link_abc",
                  "expiresAt": "2026-12-04T12:00:00Z"
                }
                """;

            var (service, handler) = CreateService(_ => Json(HttpStatusCode.OK, json));

            var result = await service.Register("skuf", "password123");

            Assert.Contains("\"deviceID\"", handler.LastBody);
            Assert.True(result.Success);
            Assert.True(result.RequiresVerification);
            Assert.Equal(ChallengeId, result.ChallengeId);
            Assert.Equal("https://t.me/staging_undermine_bot?start=link_abc", result.BotLink);
            Assert.Equal(42, result.UserId);
            Assert.Equal("skuf", result.Login);
            Assert.NotNull(result.ExpiresAt);
        }

        [Fact]
        public async Task Login_Success_ReturnsToken()
        {
            const string json = """
                {
                  "success": true,
                  "token": "jwt-token",
                  "userId": 42,
                  "login": "skuf",
                  "expiresIn": 2592000
                }
                """;

            var (service, _) = CreateService(_ => Json(HttpStatusCode.OK, json));

            var result = await service.Login("skuf", "password123");

            Assert.True(result.Success);
            Assert.Equal("jwt-token", result.Token);
            Assert.Equal(42, result.UserId);
            Assert.Equal("skuf", result.Login);
        }

        [Fact]
        public async Task Login_TelegramNotVerified_ReturnsChallengeInsteadOfPlainError()
        {
            const string json = """
                {
                  "status": 403,
                  "error": "TELEGRAM_NOT_VERIFIED",
                  "message": "Account requires Telegram verification.",
                  "challengeId": "8f30c9b2-2a6f-4b4e-8f2c-7f0f2e6a1b3c",
                  "botLink": "https://t.me/staging_undermine_bot?start=link_abc",
                  "expiresAt": "2026-12-04T12:00:00Z"
                }
                """;

            var (service, _) = CreateService(_ => Json(HttpStatusCode.Forbidden, json));

            var result = await service.Login("skuf", "password123");

            Assert.False(result.Success);
            Assert.True(result.RequiresVerification);
            Assert.Equal("TELEGRAM_NOT_VERIFIED", result.ErrorCode);
            Assert.Equal(ChallengeId, result.ChallengeId);
            Assert.Equal("https://t.me/staging_undermine_bot?start=link_abc", result.BotLink);
        }

        [Fact]
        public async Task ConfirmTelegram_SendsCodeAndReturnsToken()
        {
            const string json = """
                {
                  "success": true,
                  "userId": 42,
                  "login": "skuf",
                  "token": "jwt-token",
                  "expiresIn": 2592000
                }
                """;

            var (service, handler) = CreateService(_ => Json(HttpStatusCode.OK, json));

            var result = await service.ConfirmTelegram(ChallengeId, "123456");

            Assert.True(result.Success);
            Assert.Equal("jwt-token", result.Token);
            Assert.Equal(42, result.UserId);
            Assert.Contains("\"challengeId\"", handler.LastBody);
            Assert.Contains("\"code\":\"123456\"", handler.LastBody);
        }

        [Fact]
        public async Task ConfirmTelegram_InvalidCode_KeepsRemainingAttempts()
        {
            const string json = """
                {
                  "status": 400,
                  "error": "INVALID_CODE",
                  "message": "Invalid verification code.",
                  "remainingAttempts": 4
                }
                """;

            var (service, _) = CreateService(_ => Json(HttpStatusCode.BadRequest, json));

            var result = await service.ConfirmTelegram(ChallengeId, "000000");

            Assert.False(result.Success);
            Assert.Equal("INVALID_CODE", result.ErrorCode);
            Assert.Equal(4, result.RemainingAttempts);
            Assert.Contains("Invalid verification code.", result.ErrorMessage);
        }

        [Fact]
        public async Task ResendTelegram_ReturnsFreshChallenge()
        {
            var freshId = Guid.NewGuid();
            var json = $$"""
                {
                  "challengeId": "{{freshId}}",
                  "botLink": "https://t.me/staging_undermine_bot?start=link_new",
                  "expiresAt": "2026-12-04T12:10:00Z"
                }
                """;

            var (service, handler) = CreateService(_ => Json(HttpStatusCode.OK, json));

            var result = await service.ResendTelegram(ChallengeId);

            Assert.True(result.Success);
            Assert.Equal(freshId, result.ChallengeId);
            Assert.Equal("https://t.me/staging_undermine_bot?start=link_new", result.BotLink);
            Assert.Contains("\"challengeId\"", handler.LastBody);
        }

        [Fact]
        public async Task ResendTelegram_EmptyChallenge_IsFailure()
        {
            const string json = """
                {
                  "challengeId": null,
                  "botLink": null,
                  "expiresAt": null
                }
                """;

            var (service, _) = CreateService(_ => Json(HttpStatusCode.OK, json));

            var result = await service.ResendTelegram(ChallengeId);

            Assert.False(result.Success);
            Assert.Contains("данные подтверждения Telegram", result.ErrorMessage);
        }

        [Fact]
        public async Task ResendTelegram_Cooldown_KeepsRetryAfter()
        {
            const string json = """
                {
                  "status": 429,
                  "error": "RESEND_COOLDOWN",
                  "message": "Please wait before requesting another Telegram verification link.",
                  "retry_after": 42
                }
                """;

            var (service, _) = CreateService(_ => Json(HttpStatusCode.TooManyRequests, json));

            var result = await service.ResendTelegram(ChallengeId);

            Assert.False(result.Success);
            Assert.Equal("RESEND_COOLDOWN", result.ErrorCode);
            Assert.Equal(42, result.RetryAfterSeconds);
        }

        private (AuthService Service, StubHandler Handler) CreateService(
            Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            var handler = new StubHandler(responder);
            var client = new HttpClient(handler)
            {
                BaseAddress = new Uri("https://test.local/")
            };

            var context = new ContextData { BaseUrl = "https://test.local/" };
            var service = new AuthService(
                client, context, _reporter, NullLogger<AuthService>.Instance);

            return (service, handler);
        }

        private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
            new(status)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };

        private sealed class StubHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

            public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
            {
                _responder = responder;
            }

            public string LastBody { get; private set; } = string.Empty;

            protected override async Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request, CancellationToken cancellationToken)
            {
                LastBody = request.Content == null
                    ? string.Empty
                    : await request.Content.ReadAsStringAsync(cancellationToken);

                return _responder(request);
            }
        }
    }
}
