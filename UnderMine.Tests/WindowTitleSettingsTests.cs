using System;
using System.IO;
using UnderMine.Core.Game;
using Xunit;

namespace UnderMine.Tests
{
    /// <summary>
    /// FancyMenu renders config/fancymenu/options.txt's custom_window_title as the Minecraft
    /// window title. The launcher fills an empty title with the server display name, but must
    /// never overwrite a title that the build or the player already configured.
    /// </summary>
    public class WindowTitleSettingsTests : IDisposable
    {
        private readonly string _instancePath;

        public WindowTitleSettingsTests()
        {
            _instancePath = Path.Combine(Path.GetTempPath(), "undermine-title-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(_instancePath, "mods"));
        }

        public void Dispose()
        {
            try { Directory.Delete(_instancePath, true); } catch { /* best effort */ }
        }

        private string OptionsPath => Path.Combine(_instancePath, "config", "fancymenu", "options.txt");

        private void InstallFancyMenuJar()
        {
            File.WriteAllText(
                Path.Combine(_instancePath, "mods", "fancymenu_neoforge_3.9.14_MC_1.21.1.jar"),
                "stub");
        }

        private static readonly string ShippedOptions =
            "##[window]\n" +
            "\n" +
            "B:show_custom_window_icon = 'false';\n" +
            "S:custom_window_title = '';\n" +
            "\n" +
            "##[ui]\n" +
            "B:enable_ui_animations = 'true';\n";

        [Fact]
        public void Apply_CreatesMinimalConfigWhenFancyMenuIsInstalled()
        {
            InstallFancyMenuJar();

            var outcome = WindowTitleSettings.Apply(_instancePath, "UnderMine Create");

            Assert.Equal(WindowTitleOutcome.Applied, outcome);
            var text = File.ReadAllText(OptionsPath);
            Assert.Contains("##[window]", text);
            Assert.Contains("S:custom_window_title = 'UnderMine Create';", text);
        }

        [Fact]
        public void Apply_FillsEmptyTitleAndKeepsEveryOtherSetting()
        {
            InstallFancyMenuJar();
            Directory.CreateDirectory(Path.GetDirectoryName(OptionsPath)!);
            File.WriteAllText(OptionsPath, ShippedOptions);

            var outcome = WindowTitleSettings.Apply(_instancePath, "UnderMine Create");

            Assert.Equal(WindowTitleOutcome.Applied, outcome);
            var lines = File.ReadAllLines(OptionsPath);
            Assert.Contains("S:custom_window_title = 'UnderMine Create';", lines);
            Assert.DoesNotContain("S:custom_window_title = '';", lines);
            Assert.Contains("B:show_custom_window_icon = 'false';", lines);
            Assert.Contains("B:enable_ui_animations = 'true';", lines);
            Assert.Equal(7, lines.Length);
        }

        [Fact]
        public void Apply_PreservesExistingCustomTitle()
        {
            InstallFancyMenuJar();
            Directory.CreateDirectory(Path.GetDirectoryName(OptionsPath)!);
            var original = ShippedOptions.Replace(
                "S:custom_window_title = '';",
                "S:custom_window_title = 'TerraFirmaGreg-Modern';");
            File.WriteAllText(OptionsPath, original);

            var outcome = WindowTitleSettings.Apply(_instancePath, "Tfcraft");

            Assert.Equal(WindowTitleOutcome.PreservedExistingTitle, outcome);
            Assert.Equal(original, File.ReadAllText(OptionsPath));
        }

        [Fact]
        public void Apply_InsertsMissingPropertyIntoWindowSection()
        {
            InstallFancyMenuJar();
            Directory.CreateDirectory(Path.GetDirectoryName(OptionsPath)!);
            File.WriteAllText(
                OptionsPath,
                "##[window]\n" +
                "\n" +
                "B:show_custom_window_icon = 'false';\n" +
                "\n" +
                "##[ui]\n" +
                "B:enable_ui_animations = 'true';\n");

            var outcome = WindowTitleSettings.Apply(_instancePath, "UnderMine Create");

            Assert.Equal(WindowTitleOutcome.Applied, outcome);
            var lines = File.ReadAllLines(OptionsPath);
            var titleIndex = Array.IndexOf(lines, "S:custom_window_title = 'UnderMine Create';");
            var nextSectionIndex = Array.IndexOf(lines, "##[ui]");
            Assert.True(titleIndex > 0);
            Assert.True(nextSectionIndex > titleIndex);
            Assert.Contains("B:show_custom_window_icon = 'false';", lines);
        }

        [Fact]
        public void Apply_AppendsWindowSectionWhenConfigHasNone()
        {
            InstallFancyMenuJar();
            Directory.CreateDirectory(Path.GetDirectoryName(OptionsPath)!);
            File.WriteAllText(
                OptionsPath,
                "##[ui]\n" +
                "B:enable_ui_animations = 'true';\n");

            var outcome = WindowTitleSettings.Apply(_instancePath, "UnderMine Create");

            Assert.Equal(WindowTitleOutcome.Applied, outcome);
            var text = File.ReadAllText(OptionsPath);
            Assert.Contains("B:enable_ui_animations = 'true';", text);
            Assert.Contains("##[window]", text);
            Assert.Contains("S:custom_window_title = 'UnderMine Create';", text);
        }

        [Fact]
        public void Apply_IsNoOpWithoutFancyMenu()
        {
            var outcome = WindowTitleSettings.Apply(_instancePath, "UnderMine Create");

            Assert.Equal(WindowTitleOutcome.NotApplicable, outcome);
            Assert.False(File.Exists(OptionsPath));
        }

        [Fact]
        public void Apply_WorksWhenConfigExistsEvenIfJarNameDiffers()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(OptionsPath)!);
            File.WriteAllText(OptionsPath, ShippedOptions);

            var outcome = WindowTitleSettings.Apply(_instancePath, "UnderMine Create");

            Assert.Equal(WindowTitleOutcome.Applied, outcome);
            Assert.Contains("S:custom_window_title = 'UnderMine Create';", File.ReadAllText(OptionsPath));
        }

        [Fact]
        public void Apply_SanitizesControlCharactersAndLength()
        {
            InstallFancyMenuJar();
            Directory.CreateDirectory(Path.GetDirectoryName(OptionsPath)!);
            File.WriteAllText(OptionsPath, ShippedOptions);
            var longName = "Line1\nLine2\r\n" + new string('X', 300);

            var outcome = WindowTitleSettings.Apply(_instancePath, longName);

            Assert.Equal(WindowTitleOutcome.Applied, outcome);
            var text = File.ReadAllText(OptionsPath);
            Assert.Contains("S:custom_window_title = 'Line1 Line2 ", text);
            Assert.DoesNotContain("Line1\nLine2", text);
            Assert.True(WindowTitleSettings.NormalizeTitle(longName).Length <= 128);
        }

        [Fact]
        public void Apply_PreservesCrlfLineEndings()
        {
            InstallFancyMenuJar();
            Directory.CreateDirectory(Path.GetDirectoryName(OptionsPath)!);
            File.WriteAllText(OptionsPath, ShippedOptions.Replace("\n", "\r\n"));

            var outcome = WindowTitleSettings.Apply(_instancePath, "UnderMine Create");

            Assert.Equal(WindowTitleOutcome.Applied, outcome);
            var text = File.ReadAllText(OptionsPath);
            Assert.Contains("S:custom_window_title = 'UnderMine Create';\r\n", text);
            Assert.DoesNotContain("\n", text.Replace("\r\n", string.Empty));
        }

        [Fact]
        public void Apply_TrimsServerName()
        {
            InstallFancyMenuJar();
            Directory.CreateDirectory(Path.GetDirectoryName(OptionsPath)!);
            File.WriteAllText(OptionsPath, ShippedOptions);

            var outcome = WindowTitleSettings.Apply(_instancePath, "  UnderMine   Create  ");

            Assert.Equal(WindowTitleOutcome.Applied, outcome);
            Assert.Contains("S:custom_window_title = 'UnderMine Create';", File.ReadAllText(OptionsPath));
        }
    }
}
