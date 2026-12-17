using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using UnderMine.Services;

namespace UnderMine.Models
{
    public class ProfileManager
    {
        public bool SaveUser { get; set; } = false;
        public string? Username { get; set; }

        public int MemorySettings { get; set; } = 6144;
        public string? JavaPath { get; set; }

        /// <summary>
        /// Root folder under which game instances are installed
        /// (&lt;root&gt;/instances/&lt;ServerName&gt;). Null means the default storage directory.
        /// </summary>
        public string? InstallationPath { get; set; }

        private static readonly string SettingsPath = GetSettingsPath();
        private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

        private static string GetSettingsPath()
        {
            var pathService = new SystemService();
            string baseStorage = pathService.GetStorageDirectory()?.Value ?? AppDomain.CurrentDomain.BaseDirectory;

            // Older builds nested settings under <AppData>/UnderMine/UnderMine. Move them to the
            // expected <AppData>/UnderMine/settings.json on first launch so upgrades keep settings.
            var legacyPath = Path.Combine(baseStorage, "UnderMine", "settings.json");
            var settingsPath = Path.Combine(baseStorage, "settings.json");

            try
            {
                Directory.CreateDirectory(baseStorage);
                if (!File.Exists(settingsPath) && File.Exists(legacyPath))
                    File.Move(legacyPath, settingsPath);
            }
            catch
            {
                // Best effort: if migration fails, a new settings file will be created.
            }

            return settingsPath;
        }

        public async Task Save()
        {
            try
            {
                string json = JsonSerializer.Serialize(this, Options);
                await PrivateFile.WriteAllTextAtomicallyAsync(SettingsPath, json);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[ERROR] Save UserData: {ex.Message}");
            }
        }

        public static async Task<ProfileManager> Load()
        {
            try
            {
                if (!File.Exists(SettingsPath))
                {
                    var defaultData = new ProfileManager();
                    await defaultData.Save();
                    return defaultData;
                }

                string json = await File.ReadAllTextAsync(SettingsPath);
                var profile = JsonSerializer.Deserialize<ProfileManager>(json, Options) ?? new ProfileManager();

                // Older builds persisted a reversibly encrypted password. Drop that legacy
                // secret on load; auto-login relies on session.json instead.
                if (json.Contains("\"EncryptedPassword\"", StringComparison.OrdinalIgnoreCase))
                {
                    await profile.Save();
                }
                else if (!OperatingSystem.IsWindows())
                {
                    try
                    {
                        File.SetUnixFileMode(
                            SettingsPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                    }
                    catch
                    {
                        // Best effort: loading the profile must not fail on chmod.
                    }
                }

                return profile;
            }
            catch
            {
                return new ProfileManager();
            }
        }

        public static void ResetToDefault()
        {
            try
            {
                if (File.Exists(SettingsPath)) File.Delete(SettingsPath);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[ERROR] Reset UserData: {ex.Message}");
            }
        }

    }
}
