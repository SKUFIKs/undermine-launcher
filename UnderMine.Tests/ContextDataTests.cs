using UnderMine.Models;
using Xunit;

namespace UnderMine.Tests
{
    public class ContextDataTests
    {
        [Fact]
        public void DefaultValues_AreSet()
        {
            var cd = new ContextData();
            Assert.False(string.IsNullOrWhiteSpace(cd.BaseUrl));
            Assert.False(string.IsNullOrWhiteSpace(cd.LoginEndpoint));
            Assert.False(string.IsNullOrWhiteSpace(cd.RegisterEndpoint));
            Assert.False(string.IsNullOrWhiteSpace(cd.ValidateTokenEndpoint));
            Assert.False(string.IsNullOrWhiteSpace(cd.TelegramConfirmEndpoint));
            Assert.False(string.IsNullOrWhiteSpace(cd.TelegramResendEndpoint));
            Assert.False(string.IsNullOrWhiteSpace(cd.ServerListEndpoint));
            Assert.False(string.IsNullOrWhiteSpace(cd.ServerStatusEndpoint));
            Assert.False(string.IsNullOrWhiteSpace(cd.ServerAssertionEndpoint));
            Assert.False(string.IsNullOrWhiteSpace(cd.JavaRuntimeEndpoint));
        }
    }
}
