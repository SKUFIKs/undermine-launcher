using System.Globalization;
using UnderMine.Services;
using Xunit;

namespace UnderMine.Tests
{
    public class PlayerStatisticsFormatterTests
    {
        private static readonly CultureInfo RuCulture = CultureInfo.GetCultureInfo("ru-RU");

        [Theory]
        [InlineData(0, "0 мин")]
        [InlineData(45, "45 сек")]
        [InlineData(125, "2 мин")]
        [InlineData(3660, "1 ч 1 мин")]
        [InlineData(7200, "2 ч")]
        [InlineData(90000, "1 д 1 ч")]
        [InlineData(172800, "2 д")]
        public void FormatPlayTime_FormatsSecondsForProfile(long seconds, string expected)
        {
            Assert.Equal(expected, PlayerStatisticsFormatter.FormatPlayTime(seconds));
        }

        [Fact]
        public void FormatPlayTimeMinutes_UsesLegacyMinutes()
        {
            Assert.Equal("0 мин", PlayerStatisticsFormatter.FormatPlayTimeMinutes(0));
            Assert.Equal("1 ч 30 мин", PlayerStatisticsFormatter.FormatPlayTimeMinutes(90));
        }

        [Theory]
        [InlineData(0, "0 км")]
        [InlineData(850, "0,85 км")]
        [InlineData(12500, "12,5 км")]
        public void FormatDistance_UsesKilometers(long meters, string expected)
        {
            Assert.Equal(expected, PlayerStatisticsFormatter.FormatDistance(meters));
        }

        [Fact]
        public void FormatDistance_UsesGroupingForLargeDistances()
        {
            var expected = $"{1234.5m.ToString("N0", RuCulture)} км";
            Assert.Equal(expected, PlayerStatisticsFormatter.FormatDistance(1_234_500));
        }

        [Fact]
        public void FormatCount_ClampsNegativeValuesAndGroupsThousands()
        {
            Assert.Equal("0", PlayerStatisticsFormatter.FormatCount(-5));
            Assert.Equal(1234L.ToString("N0", RuCulture), PlayerStatisticsFormatter.FormatCount(1234));
        }

        [Theory]
        [InlineData(0, "0 HP")]
        [InlineData(15, "1,5 HP")]
        [InlineData(200, "20 HP")]
        public void FormatDamage_ConvertsTenthsOfHealthPointToHp(long tenths, string expected)
        {
            Assert.Equal(expected, PlayerStatisticsFormatter.FormatDamage(tenths));
        }
    }
}
