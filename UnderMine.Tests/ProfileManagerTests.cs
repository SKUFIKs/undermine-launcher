using System;
using System.Text.Json;
using UnderMine.Models;
using Xunit;

namespace UnderMine.Tests
{
    public class ProfileManagerTests
    {
        [Fact]
        public void Defaults_AreSane()
        {
            var profile = new ProfileManager();

            Assert.False(profile.SaveUser);
            Assert.Null(profile.Username);
            Assert.Equal(6144, profile.MemorySettings);
            Assert.Null(profile.JavaPath);
            Assert.Null(profile.InstallationPath);
        }

        [Fact]
        public void SerializedProfile_DoesNotContainPasswordMaterial()
        {
            var json = JsonSerializer.Serialize(new ProfileManager { SaveUser = true, Username = "player" });

            Assert.DoesNotContain("Password", json, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void LegacyEncryptedPassword_IsIgnoredAndDroppedOnReserialize()
        {
            const string legacyJson =
                "{\"SaveUser\":true,\"Username\":\"player\",\"EncryptedPassword\":\"legacy-ciphertext\"}";

            var profile = JsonSerializer.Deserialize<ProfileManager>(legacyJson);

            Assert.NotNull(profile);
            Assert.True(profile!.SaveUser);
            Assert.Equal("player", profile.Username);
            Assert.DoesNotContain(
                "EncryptedPassword",
                JsonSerializer.Serialize(profile),
                StringComparison.OrdinalIgnoreCase);
        }

    }
}
