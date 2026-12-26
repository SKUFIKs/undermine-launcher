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
            Assert.Null(TelegramLink.BuildAppLink("http://t.me/staging_undermine_bot?start=link_abc"));
            Assert.Null(TelegramLink.BuildAppLink("https://evil.example/staging_undermine_bot?start=link_abc"));
        }

        [Fact]
        public void GetSafeWebLink_AcceptsTelegramHostsAndRejectsOtherSchemes()
        {
            Assert.Equal(BotLink, TelegramLink.GetSafeWebLink(BotLink));
            Assert.Equal(
                "https://telegram.me/staging_undermine_bot?start=link_abc123",
                TelegramLink.GetSafeWebLink("https://telegram.me/staging_undermine_bot?start=link_abc123"));
            Assert.Null(TelegramLink.GetSafeWebLink("http://t.me/staging_undermine_bot?start=link_abc"));
            Assert.Null(TelegramLink.GetSafeWebLink("file:///etc/passwd"));
            Assert.Null(TelegramLink.GetSafeWebLink("javascript:alert(1)"));
            Assert.Null(TelegramLink.GetSafeWebLink("https://evil.example/staging_undermine_bot?start=link_abc"));
            Assert.Null(TelegramLink.GetSafeWebLink("https://user:pass@t.me/staging_undermine_bot?start=link_abc"));
            Assert.Null(TelegramLink.GetSafeWebLink("https://t.me/ab?start=link_abc"));
        }

        [Fact]
        public void GetSafeWebLink_RejectsUnsafeStartPayloads()
        {
            Assert.Equal(BotLink, TelegramLink.GetSafeWebLink(BotLink + "\r\n"));
            Assert.Null(TelegramLink.GetStartPayload("https://t.me/staging_undermine_bot?start=bad%0Avalue"));
            Assert.Null(TelegramLink.GetStartPayload(
                "https://t.me/staging_undermine_bot?start=" + new string('a', 257)));
        }
    }
}
