using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using UnderMine.Core.Network;
using UnderMine.Models;
using UnderMine.Services;

namespace UnderMine.Core.Game
{
    /// <summary>User-configurable launch options coming from the launcher settings.</summary>
    public class LauncherOptions
    {
        public int MaxMemoryMb { get; set; } = 4096;
        public string? JavaPath { get; set; }
        public string? InstallationPath { get; set; }
        public string LauncherVersion { get; set; } = "1.0";
    }

    /// <summary>
    /// Installs and launches Minecraft using manifest-based synchronization:
    /// fetch manifest -> sync files -> extract natives -> resolve Java -> launch.
    /// </summary>
    public class InstallGame
    {
        private readonly UserClient _userClient;
        private readonly ClientSyncService _syncService;
        private readonly ProcessLauncher _processLauncher;
        private readonly JavaRuntimeService _javaRuntime;
        private readonly ProgressService _reporter;
        private readonly SystemService _systemService;
        private readonly ILogger<InstallGame> _logger;

        public InstallGame(
            UserClient userClient,
            ClientSyncService syncService,
            ProcessLauncher processLauncher,
            JavaRuntimeService javaRuntime,
            ProgressService reporter,
            SystemService systemService,
            ILogger<InstallGame> logger)
        {
            _userClient = userClient;
            _syncService = syncService;
            _processLauncher = processLauncher;
            _javaRuntime = javaRuntime;
            _reporter = reporter;
            _systemService = systemService;
            _logger = logger;
        }

        public async Task<bool> InstallAndLaunchGame(
            ContextData contextData,
            LoginResult loginResult,
            int serverId,
            UserDto userInfo,
            LauncherOptions options,
            CancellationToken ct,
            string? serverNameHint = null,
            string? serverAddress = null,
            IReadOnlyList<ServerList>? trustedServers = null)
        {
            try
            {
                RegisterStages();

                _logger.LogInformation("Starting install and launch for server {ServerId}", serverId);
                await _reporter.ReportAsync("manifest", 0.1, "Fetching server config...");

                // 1. Server config (display name used for the instance folder). If the API is
                // unreachable, fall back to the name passed by the UI / cached server list.
                string serverName;
                string serverDisplayName;
                ServerList? serverInfo = null;
                try
                {
                    serverInfo = await _userClient.GetServerConfig(loginResult, ct, serverId)
                        ?? throw new InvalidOperationException("Server config not received.");

                    // The instance folder keeps the API's canonical name; the in-game entry uses
                    // the name the player selected in the launcher (they match in practice).
                    string? folderName = serverInfo.ServerName;
                    serverName = PathSafety.SanitizeFolderName(folderName);
                    string? displayName = string.IsNullOrWhiteSpace(serverNameHint) ? folderName : serverNameHint;
                    serverDisplayName = string.IsNullOrWhiteSpace(displayName) ? "Server" : displayName!.Trim();
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    serverDisplayName = string.IsNullOrWhiteSpace(serverNameHint) ? "Server" : serverNameHint!.Trim();
                    serverName = PathSafety.SanitizeFolderName(serverDisplayName);
                    _logger.LogWarning(ex, "Server config unavailable; using instance name {ServerName}", serverName);
                    _reporter.Log("Offline mode: using the cached instance.", "WARN");
                }

                // 2. Resolve the instance directory (spec: <root>/instances/<ServerName>).
                var root = string.IsNullOrWhiteSpace(options.InstallationPath)
                    ? _systemService.GetStorageDirectory().Value
                    : options.InstallationPath!;
                var instancesRoot = Path.Combine(root, "instances");
                var instancePath = PathSafety.ResolveChildUnderRoot(instancesRoot, serverName);
                Directory.CreateDirectory(instancePath);
                _logger.LogInformation("Instance path: {InstancePath}", instancePath);
                _reporter.Log($"Instance path: {instancePath}");

                // 3. Build manifest: API first, cached manifest as an offline fallback.
                await _reporter.ReportAsync("manifest", 0.6, "Fetching build manifest...");
                BuildManifest? manifest;
                try
                {
                    manifest = await _userClient.GetBuildManifest(loginResult, ct, serverId)
                        ?? throw new InvalidOperationException("Build manifest not received.");
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    manifest = LoadCachedManifest(instancePath);
                    if (manifest == null)
                        throw new InvalidOperationException(
                            "The server is unavailable and no cached manifest exists for this instance.", ex);

                    _logger.LogWarning(ex, "Build manifest unavailable; using cached manifest");
                    _reporter.Log("Offline mode: using the cached manifest.", "WARN");
                }

                await _reporter.ReportAsync("manifest", 1, $"Manifest: {manifest.DisplayName} ({manifest.Files.Count} files)");

                // 4. Synchronize files.
                var syncResult = await _syncService.SyncAsync(manifest, instancePath, ct);
                if (!syncResult.Success)
                    throw new InvalidOperationException("Failed to synchronize game files.");

                // 5. Extract native libraries (LWJGL etc.).
                await _reporter.ReportAsync("natives", 0.2, "Extracting native libraries...");
                var libraryPaths = manifest.Files
                    .Where(f => f.Path.StartsWith("libraries/", StringComparison.OrdinalIgnoreCase))
                    .Select(f => f.Path);
                var natives = NativesExtractor.Extract(instancePath, libraryPaths, _logger);
                await _reporter.ReportAsync("natives", 1, $"Extracted {natives} native file(s).");

                // 6. Resolve (or download) a suitable Java runtime.
                await _reporter.ReportAsync("java", 0.05, "Locating Java runtime...");
                var javaPath = await _javaRuntime.ResolveJavaAsync(
                    options.JavaPath, root, manifest.JavaVersion, loginResult.Token, ct);
                if (string.IsNullOrEmpty(javaPath))
                    throw new InvalidOperationException($"Java {manifest.JavaVersion}+ could not be found or installed.");
                await _reporter.ReportAsync("java", 1, $"Java ready: {javaPath}");

                // 7. First start of this instance: Minecraft has no --fullscreen flag, it reads the
                //    setting from options.txt. The shipped build sets fullscreen:false, so flip it
                //    once here; every later launch keeps whatever the player chose in game (F11).
                var firstLaunch = !FirstLaunchSettings.HasLaunchedBefore(instancePath);
                if (firstLaunch && !FirstLaunchSettings.ForceFullscreen(instancePath))
                    _logger.LogWarning("Could not enable fullscreen in {InstancePath}", instancePath);

                // 8. Make sure the selected server is present in the in-game multiplayer list.
                if (!string.IsNullOrWhiteSpace(serverAddress))
                {
                    if (GameServerList.EnsureServer(instancePath, serverDisplayName, serverAddress, _logger))
                    {
                        _logger.LogInformation("Ensured server {ServerName} ({Address}) in {FileName}",
                            serverDisplayName, serverAddress, GameServerList.FileName);
                    }
                    else
                    {
                        _logger.LogWarning("Could not add server {ServerName} ({Address}) to {FileName}",
                            serverDisplayName, serverAddress, GameServerList.FileName);
                    }
                }

                // 9. FancyMenu can replace the Minecraft window title with a custom string. Builds
                //    like Tfcraft already ship the modpack name there; for instances without one,
                //    use the server display name so the window identifies the server/build.
                var titleOutcome = WindowTitleSettings.Apply(instancePath, serverDisplayName);
                switch (titleOutcome)
                {
                    case WindowTitleOutcome.Applied:
                        _logger.LogInformation("Set FancyMenu window title to {Title}", serverDisplayName);
                        break;
                    case WindowTitleOutcome.PreservedExistingTitle:
                        _logger.LogInformation("Keeping existing FancyMenu window title in {InstancePath}", instancePath);
                        break;
                    case WindowTitleOutcome.Failed:
                        _logger.LogWarning("Could not update FancyMenu window title in {InstancePath}", instancePath);
                        break;
                }

                // 10. Build and launch the process.
                await _reporter.ReportAsync("launch", 0.5, "Launching Minecraft...");
                var deviceId = _systemService.Scan().deviceId;
                var startInfo = _processLauncher.BuildProcess(
                    manifest,
                    instancePath,
                    javaPath,
                    // The game and the server auth expect the original-case real name,
                    // not the lower-case login stored as Username.
                    userInfo.PlayerName,
                    userInfo.Uuid.ToString(),
                    loginResult.Token,
                    options.MaxMemoryMb,
                    NativesExtractor.GetNativesDirectory(instancePath),
                    "UnderMineLauncher",
                    options.LauncherVersion,
                    apiBaseUrl: contextData.BaseUrl,
                    deviceId: deviceId,
                    serverId: serverId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    trustedServers: trustedServers,
                    selectedServer: serverInfo,
                    serverAssertionEndpoint: contextData.ServerAssertionEndpoint);

                var process = _processLauncher.Launch(startInfo);
                process.Exited += (_, _) => _logger.LogInformation("Game exited with code {Code}", TryGetExitCode(process));

                if (firstLaunch)
                    FirstLaunchSettings.MarkLaunched(instancePath);

                CacheManifest(instancePath, manifest);

                await _reporter.ReportAsync("launch", 1, "Game launched.");
                _reporter.Log("Game launched successfully!", "SUCCESS");
                return true;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                _reporter.Log("Installation cancelled.", "WARN");
                return false;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Install and launch failed for server {ServerId}", serverId);
                _reporter.LogException(ex, "InstallAndLaunchGame");
                return false;
            }
        }

        private void RegisterStages()
        {
            _reporter.RegisterStage("manifest", 1);
            _reporter.RegisterStage("sync", 10);
            _reporter.RegisterStage("natives", 1);
            _reporter.RegisterStage("java", 2);
            _reporter.RegisterStage("launch", 1);
            _reporter.Reset();
        }

        private static int? TryGetExitCode(Process process)
        {
            try { return process.ExitCode; }
            catch { return null; }
        }

        private static void CacheManifest(string instancePath, BuildManifest manifest)
        {
            try
            {
                var json = JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(Path.Combine(instancePath, "manifest.json"), json);
            }
            catch
            {
                // Caching is best-effort.
            }
        }

        private static BuildManifest? LoadCachedManifest(string instancePath)
        {
            try
            {
                var path = Path.Combine(instancePath, "manifest.json");
                if (!File.Exists(path))
                    return null;

                return JsonSerializer.Deserialize<BuildManifest>(File.ReadAllText(path));
            }
            catch
            {
                return null;
            }
        }
    }
}
