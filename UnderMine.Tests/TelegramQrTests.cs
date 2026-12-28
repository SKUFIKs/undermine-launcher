using System;
using UnderMine.Core.Network;
using Xunit;

namespace UnderMine.Tests
{
    public class TelegramQrTests
    {
        private const string TelegramLink =
            "https://t.me/staging_undermine_bot?start=link_abc123";

        [Fact]
        public void TryCreate_EncodesTelegramLinkWithQuietZone()
        {
            Assert.True(TelegramQr.TryCreate(TelegramLink, out var code));
            Assert.NotNull(code);

            Assert.True(code!.Size > 8);
            Assert.True(code.Size % 4 == 1);
            Assert.Equal(0x89, code.Png[0]);
            Assert.Equal((byte)'P', code.Png[1]);
            Assert.Equal((byte)'N', code.Png[2]);
            Assert.Equal((byte)'G', code.Png[3]);

            var hasDarkModule = false;
            var minDarkX = code.Size;
            var minDarkY = code.Size;
            var maxDarkX = -1;
            var maxDarkY = -1;

            for (var y = 0; y < code.Size; y++)
            {
                for (var x = 0; x < code.Size; x++)
                {
                    if (x < 4 || x >= code.Size - 4 || y < 4 || y >= code.Size - 4)
                        Assert.False(code.Dark(x, y));

                    if (!code.Dark(x, y))
                        continue;

                    hasDarkModule = true;
                    minDarkX = Math.Min(minDarkX, x);
                    minDarkY = Math.Min(minDarkY, y);
                    maxDarkX = Math.Max(maxDarkX, x);
                    maxDarkY = Math.Max(maxDarkY, y);
                }
            }

            Assert.True(hasDarkModule);
            Assert.Equal(4, minDarkX);
            Assert.Equal(4, minDarkY);
            Assert.Equal(code.Size - 5, maxDarkX);
            Assert.Equal(code.Size - 5, maxDarkY);
            Assert.False(code.Dark(-1, 0));
            Assert.False(code.Dark(0, -1));
            Assert.False(code.Dark(code.Size, 0));
            Assert.False(code.Dark(0, code.Size));
        }

        [Fact]
        public void TryCreate_RejectsNonTelegramLinks()
        {
            Assert.False(TelegramQr.TryCreate(null, out _));
            Assert.False(TelegramQr.TryCreate(string.Empty, out _));
            Assert.False(TelegramQr.TryCreate("https://evil.example/staging_undermine_bot?start=link_abc", out _));
            Assert.False(TelegramQr.TryCreate("http://t.me/staging_undermine_bot?start=link_abc", out _));
            Assert.False(TelegramQr.TryCreate("javascript:alert(1)", out _));
        }

        [Fact]
        public void TryEncode_RejectsInvalidPayloads()
        {
            Assert.False(TelegramQr.TryEncode(null, out _));
            Assert.False(TelegramQr.TryEncode(string.Empty, out _));
            Assert.False(TelegramQr.TryEncode("   ", out _));
            Assert.False(TelegramQr.TryEncode(TelegramLink + "\n", out _));
            Assert.False(TelegramQr.TryEncode(TelegramLink + "\t", out _));
            Assert.False(TelegramQr.TryEncode("\u0000", out _));
            Assert.False(TelegramQr.TryEncode("\u007f", out _));
            Assert.False(TelegramQr.TryEncode("\u0085", out _));
            Assert.False(TelegramQr.TryEncode(new string('a', TelegramQr.MaxPayloadLength + 1), out _));
        }

        [Fact]
        public void TryEncode_SupportsUtf8AndRejectsPayloadsAboveQrCapacity()
        {
            Assert.True(TelegramQr.TryEncode("https://t.me/bot?start=\u0442\u0435\u0441\u0442", out _));
            Assert.True(TelegramQr.TryEncode(new string('a', TelegramQr.MaxPayloadLength), out _));
            Assert.False(TelegramQr.TryEncode(new string('\u0800', TelegramQr.MaxPayloadLength), out _));
        }

        [Fact]
        public void RepeatedGenerationIsStable()
        {
            Assert.True(TelegramQr.TryCreate(TelegramLink, out var first));
            Assert.True(TelegramQr.TryCreate(TelegramLink, out var second));
            Assert.NotNull(first);
            Assert.NotNull(second);
            Assert.Equal(first!.Size, second!.Size);
            Assert.Equal(first.Png, second.Png);
        }
    }
}
