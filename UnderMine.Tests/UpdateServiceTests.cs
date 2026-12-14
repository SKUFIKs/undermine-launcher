using Microsoft.Extensions.Logging.Abstractions;
using UnderMine.Services;
using Xunit;

namespace UnderMine.Tests
{
    public class UpdateServiceTests
    {
        [Fact]
        public void Start_WhenDisabled_DoesNotAttemptNetworkCheck()
        {
            using var service = new UpdateService(
                new LauncherUpdateOptions { Enabled = false },
                NullLogger<UpdateService>.Instance);

            service.Start();

            Assert.Equal(LauncherUpdateState.Disabled, service.Status.State);
            Assert.False(service.TryApplyAndRestart());
        }
    }
}
