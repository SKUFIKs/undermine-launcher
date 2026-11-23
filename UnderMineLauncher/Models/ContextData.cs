using System;
using System.Text.Json.Serialization;

namespace UnderMine.Models;

public class ContextData
{
    // Default placeholder. Set Api:BaseUrl (or API__BaseUrl in .env) to your own API.
    public string BaseUrl { get; set; } = "https://api.example.com/";
    public string LoginEndpoint { get; set; } = "/api/v1.0/login";
    public string RegisterEndpoint { get; set; } = "/api/v1.0/register";
    public string ValidateTokenEndpoint { get; set; } = "/api/v1.0/validate-token";
    public string UserInfoEndpoint { get; set; } = "/api/v1.0/user_data";
    public string UserStatsEndpoint { get; set; } = "/api/v1.0/user_data/statistics";
    public string ServerListEndpoint { get; set; } = "/api/v1.0/servers";
    public string JavaRuntimeEndpoint { get; set; } = "/api/v1.0/java";
    public string ReportsEndpoint { get; set; } = "/api/v1.0/reports";
}

public record UserDto(
    string Username,
    Guid Uuid
);

public record UserProfileDto(
    string RealName,
    Guid Uuid,
    string Role,
    UserStatsDto Statistics
);

public record UserStatsDto(
    int PlayTime,
    int Murders,
    int Deaths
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
}
