using System;
using System.Text.Json;
using UnderMine.Models;
using Xunit;

namespace UnderMine.Tests
{
    public class UserDtoTests
    {
        private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

        [Fact]
        public void DeserializesRealNameAndPrefersItForTheGame()
        {
            const string json = """
                {"username":"skuf","realName":"SKUF","uuid":"8f30c9b2-2a6f-4b4e-8f2c-7f0f2e6a1b3c"}
                """;

            var user = JsonSerializer.Deserialize<UserDto>(json, WebJson);

            Assert.NotNull(user);
            Assert.Equal("skuf", user!.Username);
            Assert.Equal("SKUF", user.RealName);
            Assert.Equal("SKUF", user.PlayerName);
        }

        [Fact]
        public void FallsBackToUsernameWhenRealNameIsMissing()
        {
            var user = new UserDto("skuf", Guid.NewGuid());

            Assert.Equal("skuf", user.PlayerName);
        }

        [Fact]
        public void DeserializesExtendedProfileStatistics()
        {
            const string json = """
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
                """;

            var profile = JsonSerializer.Deserialize<UserProfileDto>(json, WebJson);

            Assert.NotNull(profile);
            Assert.NotNull(profile!.Statistics);
            Assert.Equal(30, profile.Statistics.PlayTime);
            Assert.Equal(18, profile.Statistics.Murders);
            Assert.Equal(4, profile.Statistics.Deaths);
            Assert.Equal(1800, profile.Statistics.PlayTimeSeconds);
            Assert.Equal(2233, profile.Statistics.DistanceMeters);
            Assert.Equal(15, profile.Statistics.MobKills);
            Assert.Equal(3, profile.Statistics.PlayerKills);
            Assert.Equal(750, profile.Statistics.DamageDealt);
            Assert.Equal(400, profile.Statistics.DamageTaken);
            Assert.True(profile.Statistics.HasServerStats);
            Assert.Equal(1796400000123, profile.Statistics.UpdatedAt);
        }

        [Fact]
        public void DeserializesLegacyStatisticsWithDefaultsForNewFields()
        {
            const string json = """
                {
                  "realName": "SKUF",
                  "uuid": "8f30c9b2-2a6f-4b4e-8f2c-7f0f2e6a1b3c",
                  "role": "user",
                  "statistics": {
                    "playTime": 90,
                    "murders": 12,
                    "deaths": 5
                  }
                }
                """;

            var profile = JsonSerializer.Deserialize<UserProfileDto>(json, WebJson);

            Assert.NotNull(profile);
            Assert.NotNull(profile!.Statistics);
            Assert.Equal(90, profile.Statistics.PlayTime);
            Assert.Equal(12, profile.Statistics.Murders);
            Assert.Equal(5, profile.Statistics.Deaths);
            Assert.Equal(0, profile.Statistics.PlayTimeSeconds);
            Assert.Equal(0, profile.Statistics.DistanceMeters);
            Assert.False(profile.Statistics.HasServerStats);
            Assert.Null(profile.Statistics.UpdatedAt);
        }
    }
}
