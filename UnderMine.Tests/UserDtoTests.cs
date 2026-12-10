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
    }
}
