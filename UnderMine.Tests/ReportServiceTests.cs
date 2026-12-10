using System;
using System.IO;
using UnderMine.Services;
using Xunit;

namespace UnderMine.Tests
{
    public class ReportServiceTests : IDisposable
    {
        private readonly string _dir =
            Path.Combine(Path.GetTempPath(), "undermine-report-" + Guid.NewGuid().ToString("N"));

        public ReportServiceTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            try { Directory.Delete(_dir, true); } catch { /* best effort */ }
        }

        [Fact]
        public void ScrubSecrets_MasksJwtAccessTokenBearerAndPassword()
        {
            const string token =
                "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.c2lnbmF0dXJlLXRlc3Q";
            var text =
                $"token={token}\n" +
                $"--accessToken {token}\n" +
                "Authorization: Bearer abcdefghijklmnopqrstuvwxyz\n" +
                "password=hunter2";

            var scrubbed = ReportService.ScrubSecrets(text, token);

            Assert.DoesNotContain(token, scrubbed);
            Assert.DoesNotContain("hunter2", scrubbed);
            Assert.DoesNotContain("abcdefghijklmnopqrstuvwxyz", scrubbed);
            Assert.Contains("***", scrubbed);
        }

        [Fact]
        public void FindLatestCrashReport_PicksNewestFileAfterThreshold()
        {
            var crashDir = Path.Combine(_dir, "crash-reports");
            Directory.CreateDirectory(crashDir);

            var old = Path.Combine(crashDir, "crash-old.txt");
            var recent = Path.Combine(crashDir, "crash-new.txt");
            File.WriteAllText(old, "old");
            File.WriteAllText(recent, "new");
            File.SetLastWriteTime(old, DateTime.Now.AddHours(-2));
            File.SetLastWriteTime(recent, DateTime.Now.AddMinutes(-1));

            var found = ReportService.FindLatestCrashReport(_dir, DateTimeOffset.Now.AddMinutes(-10));

            Assert.Equal(recent, found);
        }

        [Fact]
        public void FindLatestCrashReport_ReturnsNullWithoutDirectory()
        {
            Assert.Null(ReportService.FindLatestCrashReport(_dir));
        }

        [Fact]
        public void ReportBundle_RequiresMinecraftFilesForMinecraftKind()
        {
            var launcherLog = Path.Combine(_dir, "launcher.log");
            File.WriteAllText(launcherLog, "log");

            var launcher = new ReportBundle
            {
                Kind = "launcher",
                LauncherLogPath = launcherLog
            };
            Assert.True(launcher.CanUpload);

            var minecraft = new ReportBundle
            {
                Kind = "minecraft",
                LauncherLogPath = launcherLog
            };
            Assert.False(minecraft.CanUpload);

            var debug = Path.Combine(_dir, "debug.log");
            File.WriteAllText(debug, "debug");

            var minecraftWithFile = new ReportBundle
            {
                Kind = "minecraft",
                LauncherLogPath = launcherLog,
                MinecraftDebugPath = debug
            };
            Assert.True(minecraftWithFile.CanUpload);
        }
    }
}
