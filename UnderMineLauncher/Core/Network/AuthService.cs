using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using UnderMine.Models;
using UnderMine.Services;

namespace UnderMine.Core.Network
{
    public class AuthService
    {
        private readonly ContextData _contextData;
        private readonly HttpClient _httpClient;
        private readonly ProgressService _reporter;
        private readonly ILogger<AuthService> _logger;

        public AuthService(HttpClient httpClient, ContextData contextData, ProgressService reporter, ILogger<AuthService> logger)
        {
            _httpClient = httpClient;
            _reporter = reporter;
            _contextData = contextData;
            _logger = logger;

            if (string.IsNullOrWhiteSpace(contextData.BaseUrl))
            {
                throw new ArgumentException("BaseUrl не задан. Проверьте .env.");
            }

            if (_httpClient.BaseAddress == null)
            {
                _httpClient.BaseAddress = new Uri(contextData.BaseUrl);
                _httpClient.Timeout = TimeSpan.FromSeconds(30);
            }
        }

        public async Task<LoginResult> Login(string username, string password, CancellationToken ct = default)
        {
            return await ExecuteAuthRequest(_contextData.LoginEndpoint, username, password, "Login", ct);
        }

        public async Task<LoginResult> Register(string username, string password, CancellationToken ct = default)
        {
            return await ExecuteAuthRequest(_contextData.RegisterEndpoint, username, password, "Register", ct);
        }

        /// <summary>
        /// Confirms the Telegram challenge with the 6-digit code from the bot.
        /// On success the API returns a ready-to-use JWT.
        /// </summary>
        public async Task<LoginResult> ConfirmTelegram(Guid challengeId, string code, CancellationToken ct = default)
        {
            try
            {
                _logger.LogInformation("[Auth] TelegramConfirm: confirming challenge {ChallengeId}...", challengeId);

                using var response = await _httpClient.PostAsJsonAsync(
                    _contextData.TelegramConfirmEndpoint,
                    new { challengeId, code },
                    ct).ConfigureAwait(false);

                return await ReadAuthResponseAsync(response, "TelegramConfirm", ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Auth-TelegramConfirm failed");
                return new LoginResult { Success = false, ErrorMessage = ex.Message };
            }
        }

        /// <summary>Requests a fresh deep link for an existing challenge.</summary>
        public async Task<LoginResult> ResendTelegram(Guid challengeId, CancellationToken ct = default)
        {
            try
            {
                _logger.LogInformation("[Auth] TelegramResend: refreshing challenge {ChallengeId}...", challengeId);

                using var response = await _httpClient.PostAsJsonAsync(
                    _contextData.TelegramResendEndpoint,
                    new { challengeId },
                    ct).ConfigureAwait(false);

                return await ReadAuthResponseAsync(response, "TelegramResend", ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Auth-TelegramResend failed");
                return new LoginResult { Success = false, ErrorMessage = ex.Message };
            }
        }

        /// <summary>Returns true when the API accepts the token (signature, expiry, ban/role state).</summary>
        public async Task<bool> ValidateToken(string token, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(token))
                return false;

            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, _contextData.ValidateTokenEndpoint);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

                using var response = await _httpClient.SendAsync(request, ct).ConfigureAwait(false);
                return response.IsSuccessStatusCode;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[Auth] Token validation failed");
                return false;
            }
        }

        private async Task<LoginResult> ExecuteAuthRequest(string endpoint, string username, string password, string context, CancellationToken ct)
        {
            try
            {
                _logger.LogInformation("[Auth] {Context}: attempting for user {Username}...", context, username);

                var scanner = new SystemService();
                var payload = new
                {
                    Login = username,
                    Password = password,
                    DeviceID = scanner.Scan().deviceId
                };

                using var response = await _httpClient.PostAsJsonAsync(endpoint, payload, ct).ConfigureAwait(false);

                return await ReadAuthResponseAsync(response, context, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Auth-{Context} failed", context);
                return new LoginResult { Success = false, ErrorMessage = ex.Message };
            }
        }

        /// <summary>
        /// Maps both success and error payloads to <see cref="LoginResult"/>. The API uses
        /// <c>TELEGRAM_NOT_VERIFIED</c> with a fresh challenge when an unconfirmed account
        /// tries to log in, so the caller can continue the verification flow.
        /// </summary>
        private async Task<LoginResult> ReadAuthResponseAsync(HttpResponseMessage response, string context, CancellationToken ct)
        {
            LoginResult? payload = null;
            try
            {
                payload = await response.Content
                    .ReadFromJsonAsync<LoginResult>(cancellationToken: ct)
                    .ConfigureAwait(false);
            }
            catch (JsonException)
            {
                // Empty or non-JSON body: fall back to a status-based message below.
            }
            catch (NotSupportedException)
            {
                // Unexpected content type.
            }

            if (response.IsSuccessStatusCode)
            {
                if (context is "Login" or "TelegramConfirm" && string.IsNullOrEmpty(payload?.Token))
                {
                    _logger.LogWarning("[Auth] {Context}: Server returned success but token is empty", context);
                    return new LoginResult { Success = false, ErrorMessage = "Ошибка: сервер вернул пустой токен." };
                }

                // Resend responses have no "success" flag and are just a fresh challenge.
                if (context == "TelegramResend")
                {
                    if (payload?.ChallengeId is not Guid freshChallengeId ||
                        freshChallengeId == Guid.Empty ||
                        string.IsNullOrWhiteSpace(payload.BotLink))
                    {
                        _logger.LogWarning("[Auth] TelegramResend: server returned an empty challenge");
                        return new LoginResult
                        {
                            Success = false,
                            ErrorMessage = "Сервер не вернул данные подтверждения Telegram."
                        };
                    }

                    _logger.LogInformation("[Auth] {Context}: Success.", context);
                    return new LoginResult
                    {
                        Success = true,
                        ChallengeId = freshChallengeId,
                        BotLink = payload.BotLink,
                        ExpiresAt = payload.ExpiresAt
                    };
                }

                _logger.LogInformation("[Auth] {Context}: Success.", context);
                return payload ?? new LoginResult { Success = true };
            }

            var errorMessage = payload?.ErrorMessage;
            if (string.IsNullOrWhiteSpace(errorMessage))
            {
                errorMessage = LocalizeHttpError(response.StatusCode);
            }
            else
            {
                errorMessage = LocalizeApiError(payload?.ErrorCode, errorMessage);
            }

            _logger.LogWarning("[Auth] {Context} rejected: {Error}", context, errorMessage);

            return new LoginResult
            {
                Success = false,
                ErrorMessage = errorMessage,
                ErrorCode = payload?.ErrorCode,
                RequiresVerification = payload?.RequiresVerification == true ||
                                       string.Equals(payload?.ErrorCode, "TELEGRAM_NOT_VERIFIED", StringComparison.OrdinalIgnoreCase),
                ChallengeId = payload?.ChallengeId,
                BotLink = payload?.BotLink,
                ExpiresAt = payload?.ExpiresAt,
                RemainingAttempts = payload?.RemainingAttempts,
                RetryAfterSeconds = payload?.RetryAfterSeconds
            };
        }

        private static string LocalizeHttpError(System.Net.HttpStatusCode status) => status switch
        {
            System.Net.HttpStatusCode.BadRequest => "Некорректный запрос.",
            System.Net.HttpStatusCode.Unauthorized => "Неверный логин или пароль.",
            System.Net.HttpStatusCode.Forbidden => "Доступ запрещён.",
            System.Net.HttpStatusCode.NotFound => "Сервер не найден.",
            System.Net.HttpStatusCode.TooManyRequests => "Слишком много запросов. Попробуйте позже.",
            System.Net.HttpStatusCode.ServiceUnavailable => "Сервер временно недоступен.",
            _ => $"Ошибка сервера ({(int)status})."
        };

        private static string LocalizeApiError(string? errorCode, string fallback) => errorCode switch
        {
            "USERNAME_TAKEN" => "Этот логин уже занят.",
            "WEAK_PASSWORD" => "Слабый пароль.",
            "INVALID_DEVICE_ID" => "Некорректный идентификатор устройства.",
            "DEVICE_LIMIT" => "Превышен лимит аккаунтов на это устройство.",
            "IP_LIMIT" => "Превышен лимит аккаунтов для этой сети.",
            "ACCOUNT_BANNED" => "Аккаунт заблокирован.",
            "TELEGRAM_NOT_VERIFIED" => "Аккаунт требует подтверждения Telegram.",
            _ => fallback
        };
    }
}
