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

    }
}
