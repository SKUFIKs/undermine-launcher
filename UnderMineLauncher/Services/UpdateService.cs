using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Velopack;
using Velopack.Exceptions;
using Velopack.Sources;

namespace UnderMine.Services;

public enum LauncherUpdateState
{
    Disabled,
    Checking,
    Downloading,
    Ready,
    UpToDate,
    Failed
}

/// <summary>Current background-update state exposed to the UI.</summary>
public sealed record LauncherUpdateStatus(
    LauncherUpdateState State,
    string Message,
    int Progress = 0,
    string? Version = null);

/// <summary>
/// Checks GitHub Releases for a newer launcher and downloads it in the background.
/// The update is intentionally not applied here: Velopack keeps the downloaded
/// package and applies it on the next normal launch (auto-apply on startup).
/// </summary>
public sealed class UpdateService : IDisposable
{
    private readonly LauncherUpdateOptions _options;
    private readonly ILogger<UpdateService> _logger;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _gate = new();

    private UpdateManager? _manager;
    private VelopackAsset? _readyAsset;
    private LauncherUpdateStatus _status = new(LauncherUpdateState.Disabled, "Обновления не проверялись");
    private bool _notInstalledLogged;
    private int _started;

    public UpdateService(LauncherUpdateOptions options, ILogger<UpdateService> logger)
    {
        _options = options;
        _logger = logger;
    }

    public event EventHandler<LauncherUpdateStatus>? StatusChanged;

    public LauncherUpdateStatus Status
    {
        get
        {
            lock (_gate)
                return _status;
        }
    }

    public bool IsReady => Status.State == LauncherUpdateState.Ready;

    /// <summary>Starts the background loop once. Safe to call from multiple places.</summary>
    public void Start()
    {
        if (!_options.Enabled)
        {
            SetStatus(new LauncherUpdateStatus(LauncherUpdateState.Disabled, "Обновления отключены"));
            return;
        }

        if (Interlocked.Exchange(ref _started, 1) != 0)
            return;

        _ = Task.Run(() => RunLoopAsync(_cts.Token));
    }

    private async Task RunLoopAsync(CancellationToken ct)
    {
        try
        {
            var initialDelay = TimeSpan.FromSeconds(Math.Max(1, _options.InitialDelaySeconds));
            await Task.Delay(initialDelay, ct).ConfigureAwait(false);

            var interval = TimeSpan.FromMinutes(Math.Max(5, _options.CheckIntervalMinutes));
            while (!ct.IsCancellationRequested)
            {
                await CheckNowAsync(ct).ConfigureAwait(false);
                await Task.Delay(interval, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Normal shutdown.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Background update loop stopped unexpectedly");
        }
    }

    /// <summary>Runs one check/download pass. Public for the settings/UI refresh action.</summary>
    public async Task CheckNowAsync(CancellationToken ct = default)
    {
        var manager = GetManager();
        if (manager == null)
            return;

        try
        {
            // A package can already be downloaded from an earlier session. Auto-apply
            // normally handles it before the UI starts, but keep this for diagnostics.
            var pending = manager.UpdatePendingRestart;
            if (pending != null)
            {
                _readyAsset = pending;
                SetReady(pending.Version?.ToString() ?? "?");
                return;
            }

            SetStatus(new LauncherUpdateStatus(LauncherUpdateState.Checking, "Проверка обновлений..."));

            var update = await manager.CheckForUpdatesAsync().ConfigureAwait(false);
            if (update == null)
            {
                SetStatus(new LauncherUpdateStatus(LauncherUpdateState.UpToDate, "Обновлений нет"));
                return;
            }

            var version = update.TargetFullRelease.Version?.ToString() ?? "?";
            SetStatus(new LauncherUpdateStatus(
                LauncherUpdateState.Downloading,
                $"Загрузка обновления {version}...",
                0,
                version));

            await manager.DownloadUpdatesAsync(
                update,
                progress =>
                {
                    var value = Math.Clamp(progress, 0, 100);
                    SetStatus(new LauncherUpdateStatus(
                        LauncherUpdateState.Downloading,
                        $"Загрузка обновления {version}... {value}%",
                        value,
                        version));
                },
                ct).ConfigureAwait(false);

            _readyAsset = update.TargetFullRelease;
            SetReady(version);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (NotInstalledException)
        {
            SetStatus(new LauncherUpdateStatus(
                LauncherUpdateState.Disabled,
                "Автообновление доступно только для установленной версии"));
        }
        catch (AcquireLockFailedException ex)
        {
            // Another instance/download is already working on the package. The next
            // scheduled pass will pick up the result.
            _logger.LogDebug(ex, "Another update operation is in progress");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not check or download launcher update");
            SetStatus(new LauncherUpdateStatus(
                LauncherUpdateState.Failed,
                "Не удалось проверить обновления"));
        }
    }

    /// <summary>
    /// Applies the downloaded package and restarts the launcher. Only called from an
    /// explicit user action; normal background downloads never restart the launcher.
    /// </summary>
    public bool TryApplyAndRestart()
    {
        var manager = _manager;
        var asset = manager?.UpdatePendingRestart ?? _readyAsset;
        if (manager == null || asset == null)
            return false;

        try
        {
            manager.ApplyUpdatesAndRestart(asset);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not apply launcher update");
            return false;
        }
    }

    private UpdateManager? GetManager()
    {
        if (_manager != null)
            return _manager;

        if (!_options.Enabled)
        {
            SetStatus(new LauncherUpdateStatus(LauncherUpdateState.Disabled, "Обновления отключены"));
            return null;
        }

        try
        {
            var prerelease = _options.Prerelease ?? IsPrereleaseBuild();
            var source = new GithubSource(_options.RepositoryUrl, null!, prerelease);
            var manager = new UpdateManager(source);

            if (!manager.IsInstalled)
            {
                if (!_notInstalledLogged)
                {
                    _notInstalledLogged = true;
                    _logger.LogInformation(
                        "Velopack update checks are disabled: this is a portable/debug run, not an installed launcher");
                }

                SetStatus(new LauncherUpdateStatus(
                    LauncherUpdateState.Disabled,
                    "Автообновление доступно только для установленной версии"));
                return null;
            }

            _manager = manager;
            _logger.LogInformation(
                "Velopack updates enabled for {AppId} {Version} (prerelease={Prerelease})",
                manager.AppId,
                manager.CurrentVersion,
                prerelease);
            return manager;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not initialize Velopack UpdateManager");
            SetStatus(new LauncherUpdateStatus(
                LauncherUpdateState.Failed,
                "Не удалось инициализировать обновления"));
            return null;
        }
    }

    private void SetReady(string version)
    {
        SetStatus(new LauncherUpdateStatus(
            LauncherUpdateState.Ready,
            $"Обновление {version} загружено. Перезапустите лаунчер.",
            100,
            version));
    }

    private void SetStatus(LauncherUpdateStatus status)
    {
        var changed = false;
        lock (_gate)
        {
            if (_status != status)
            {
                _status = status;
                changed = true;
            }
        }

        if (!changed)
            return;

        try
        {
            StatusChanged?.Invoke(this, status);
        }
        catch (Exception ex)
        {
            // A broken UI subscriber must not stop the background loop.
            _logger.LogWarning(ex, "Update status subscriber failed");
        }
    }

    private static bool IsPrereleaseBuild()
    {
        var tag = ThisAssembly.Git.BaseTag;
        if (string.IsNullOrWhiteSpace(tag))
            return false;

        return tag.Contains("-debug", StringComparison.OrdinalIgnoreCase)
            || tag.Contains("-dev", StringComparison.OrdinalIgnoreCase)
            || tag.Contains("-beta", StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
    }
}
