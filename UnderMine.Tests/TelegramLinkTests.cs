using UnderMine.Core.Network;
using Xunit;

namespace UnderMine.Tests
{
    public class TelegramLinkTests
    {
        private const string BotLink =
            "https://t.me/staging_undermine_bot?start=link_abc123";

        [Fact]
        public void BuildManualCommand_ExtractsStartPayload()
        {
            Assert.Equal("/start link_abc123", TelegramLink.BuildManualCommand(BotLink));
        }

        [Fact]
        public void BuildAppLink_UsesTgResolve()
        {
            Assert.Equal(
                "tg://resolve?domain=staging_undermine_bot&start=link_abc123",
                TelegramLink.BuildAppLink(BotLink));
            Assert.Equal(
                "tg://resolve?domain=staging_undermine_bot",
                TelegramLink.BuildAppLink("https://t.me/staging_undermine_bot"));
        }

        [Fact]
        public void GetStartPayload_HandlesAdditionalParametersAndEscaping()
        {
            const string link =
                "https://t.me/bot?foo=bar&start=link_abc%2D123&x=1";

            Assert.Equal("link_abc-123", TelegramLink.GetStartPayload(link));
        }

        [Fact]
        public void FormatBotName_ReturnsUsername()
        {
            Assert.Equal("Бот: @staging_undermine_bot", TelegramLink.FormatBotName(BotLink));
        }

        [Fact]
        public void BuildManualCommand_ReturnsNullWithoutStartPayload()
        {
            Assert.Null(TelegramLink.BuildManualCommand("https://t.me/staging_undermine_bot"));
            Assert.Null(TelegramLink.BuildManualCommand("not a link"));
        }

        [Fact]
        public void BuildAppLink_ReturnsNullForInvalidLink()
        {
            Assert.Null(TelegramLink.BuildAppLink("not a link"));
            Assert.Null(TelegramLink.BuildAppLink("https://t.me/"));
        }
    }
}
