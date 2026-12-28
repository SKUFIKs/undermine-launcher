using System;
using System.Text.Json.Serialization;

namespace UnderMine.Models;

public class ContextData
{
    // Placeholder used only when no .env / API__BaseUrl is configured.
    public string BaseUrl { get; set; } = "https://api.example.com/";
    public string LoginEndpoint { get; set; } = "/api/v1.0/login";
    public string RegisterEndpoint { get; set; } = "/api/v1.0/register";
    public string ValidateTokenEndpoint { get; set; } = "/api/v1.0/validate-token";
    public string TelegramConfirmEndpoint { get; set; } = "/api/v1.0/auth/telegram/confirm";
    public string TelegramResendEndpoint { get; set; } = "/api/v1.0/auth/telegram/resend";
    public string UserInfoEndpoint { get; set; } = "/api/v1.0/user_data";
    public string UserStatsEndpoint { get; set; } = "/api/v1.0/user_data/statistics";
    public string ServerListEndpoint { get; set; } = "/api/v1.0/servers";
    public string ServerStatusEndpoint { get; set; } = "/api/v1.0/servers/status";
    public string ServerAssertionEndpoint { get; set; } = "/api/v1.0/auth/server-assertion";
    public string JavaRuntimeEndpoint { get; set; } = "/api/v1.0/java";
    public string ReportsEndpoint { get; set; } = "/api/v1.0/reports";
}

public record UserDto(
    string Username,
    Guid Uuid,
    string RealName = ""
)
{
    /// <summary>
    /// Name passed to Minecraft. The API keeps the login lower-case and stores the
    /// original spelling in realName, so the game must receive the real name.
    /// </summary>
    [JsonIgnore]
    public string PlayerName => string.IsNullOrWhiteSpace(RealName) ? Username : RealName;
}

public record UserProfileDto(
    string RealName,
    Guid Uuid,
    string Role,
    UserStatsDto? Statistics
);

public record UserStatsDto(
    long PlayTime,
    long Murders,
    long Deaths,
    long PlayTimeSeconds = 0,
    long DistanceMeters = 0,
    long MobKills = 0,
    long PlayerKills = 0,
    long DamageDealt = 0,
    long DamageTaken = 0,
    bool HasServerStats = false,
    long? UpdatedAt = null
);

public class LoginResult
{
    [JsonPropertyName("token")]
    public string Token { get; init; } = string.Empty;

    [JsonPropertyName("success")]
    public bool Success { get; init; }

    [JsonPropertyName("message")]
    public string ErrorMessage { get; init; } = string.Empty;

    [JsonPropertyName("userId")]
    public long UserId { get; init; }

    [JsonPropertyName("login")]
    public string Login { get; init; } = string.Empty;

    /// <summary>True when the account exists but still has to be confirmed in Telegram.</summary>
    [JsonPropertyName("requiresVerification")]
    public bool RequiresVerification { get; init; }

    [JsonPropertyName("challengeId")]
    public Guid? ChallengeId { get; init; }

    [JsonPropertyName("botLink")]
    public string? BotLink { get; init; }

    [JsonPropertyName("expiresAt")]
    public DateTime? ExpiresAt { get; init; }

    /// <summary>Machine-readable API error code, e.g. <c>TELEGRAM_NOT_VERIFIED</c>.</summary>
    [JsonPropertyName("error")]
    public string? ErrorCode { get; init; }

    [JsonPropertyName("remainingAttempts")]
    public int? RemainingAttempts { get; init; }

    [JsonPropertyName("retry_after")]
    public int? RetryAfterSeconds { get; init; }
}
