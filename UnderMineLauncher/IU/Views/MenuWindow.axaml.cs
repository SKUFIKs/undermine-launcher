using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnderMine.Core.Game;
using UnderMine.Core.Network;
using UnderMine.Models;
using UnderMine.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace UnderMine.IU;

public partial class MenuWindow : Window
{
    private int ServerId { get; set; }
    private readonly ContextData _contextData;
    private readonly LoginResult _loginResult;
    private readonly ProgressService _reporter;
    private readonly UserClient _apiService;
    private readonly InstallGame _installGame;
    private readonly ProcessLauncher _processLauncher;
    private readonly ServerListCache _serverCache;
    private readonly SessionStore _session;
    private readonly UpdateService _updateService;
    private ProfileManager _userData = null!;
    private readonly ILogger<MenuWindow> _logger;
    private bool _updateReadyNotified;

    private UserDto? _userInfo;
    private bool _isProfileStatsRefreshing;

    private CancellationTokenSource? _installCts;
    private bool _isInstalling;
    private DateTimeOffset _gameStartedAt;
    private readonly DispatcherTimer _statusTimer;
    private List<ServerListItem> _serverItems = new();

    public MenuWindow(
        ContextData contextData,
        LoginResult loginResult,
        ProgressService reporter,
        InstallGame installGame,
        UserClient apiService,
        ProcessLauncher processLauncher,
        ServerListCache serverCache,
        SessionStore session,
        UpdateService updateService,
        ILogger<MenuWindow> logger)
    {
        InitializeComponent();

        _contextData = contextData;
        _loginResult = loginResult;
        _installGame = installGame;
        _reporter = reporter;
        _apiService = apiService;
        _processLauncher = processLauncher;
        _serverCache = serverCache;
        _session = session;
        _updateService = updateService;
        _logger = logger;

        _updateService.StatusChanged += OnUpdateStatusChanged;
        ApplyUpdateStatus(_updateService.Status);

        // The API pings servers every 30 s by default; refresh the picker at a lighter
        // cadence so the online dots and player counts stay reasonably fresh.
        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        _statusTimer.Tick += (_, _) => _ = RefreshServerStatusesAsync();

        _processLauncher.GameExited += OnGameExited;

        _reporter.OnLog += UpdateConsoleLabel;
        _reporter.OnProgressUpdate += UpdateProgress;

        LogLabel.IsVisible = true;
        PlayServer.IsVisible = true; // Servers — стартовая вкладка, показываем её сразу

        _ = InitWindowAsync();
        _statusTimer.Start();
    }

    protected override void OnClosed(EventArgs e)
    {
        // Сервисы — синглтоны: обязательно отписываемся, иначе закрытые окна
        // продолжают получать события (утечка и обращения к мёртвому UI).
        _processLauncher.GameExited -= OnGameExited;
        _reporter.OnLog -= UpdateConsoleLabel;
        _reporter.OnProgressUpdate -= UpdateProgress;
        _updateService.StatusChanged -= OnUpdateStatusChanged;
        _statusTimer.Stop();

        _installCts?.Cancel();
        _installCts?.Dispose();
        _installCts = null;

        base.OnClosed(e);
    }

    private async void ShowError(string? msg)
    {
        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            if (MainToast != null)
            {
                await MainToast.ShowMessage(msg ?? "Неизвестная ошибка", isError: true);
            }
        });
    }

    private async void ShowSuccess(string msg)
    {
        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            if (MainToast != null)
            {
                await MainToast.ShowMessage(msg, isError: false);
            }
        });
    }

    private void OnUpdateStatusChanged(object? sender, LauncherUpdateStatus status)
    {
        Dispatcher.UIThread.Post(() => ApplyUpdateStatus(status));
    }

    private void ApplyUpdateStatus(LauncherUpdateStatus status)
    {
        var show = status.State is LauncherUpdateState.Downloading or LauncherUpdateState.Ready;
        UpdateStatusText.IsVisible = show;
        ApplyUpdateButton.IsVisible = status.State == LauncherUpdateState.Ready;

        if (show)
            UpdateStatusText.Text = status.Message;

        if (status.State == LauncherUpdateState.Ready && !_updateReadyNotified)
        {
            _updateReadyNotified = true;
            _ = MainToast.ShowMessage(status.Message, isError: false);
        }
    }

    private void ApplyUpdateButton_OnClick(object? sender, RoutedEventArgs e)
    {
        if (!_updateService.TryApplyAndRestart())
            ShowError("Обновление ещё не загружено.");
    }

    private async Task InitWindowAsync()
    {
        var settingsTask = LoadSettingsAsync();
        var userDataTask = LoadUserDataAsync();
        var serverListTask = LoadServerList();

        await Task.WhenAll(settingsTask, userDataTask, serverListTask);
    }

    public async Task LoadUserDataAsync()
    {
        try
        {
            _userInfo = await _apiService.GetUserInfo(_loginResult);

            if (_userInfo == null)
                throw new InvalidOperationException("Данные пользователя не получены.");

            UsernameLabel.Text = _userInfo.PlayerName;

            try
            {
                var stats = await _apiService.GetUserStatistics(_loginResult, CancellationToken.None);
                PopulateProfile(stats);
            }
            catch (Exception ex)
            {
                // Profile stats are optional; keep the username/UUID card usable.
                _logger.LogWarning(ex, "Could not load player statistics");
                PopulateProfile(_userInfo);
            }
        }
        catch (Exception ex)
        {
            HandleException("Ошибка загрузки данных пользователя", ex);
        }
    }

    private void PopulateProfile(UserProfileDto profile)
    {
        ProfileUsername.Text = profile.RealName;
        ProfileRoleText.Text = FormatRole(profile.Role);
        ProfileUuid.Text = profile.Uuid.ToString();
        ApplyProfileStatistics(profile.Statistics);
    }

    private void PopulateProfile(UserDto user)
    {
        ProfileUsername.Text = user.PlayerName;
        ProfileRoleText.Text = "Игрок";
        ProfileUuid.Text = user.Uuid.ToString();
        PopulateEmptyStatistics();
    }

    private void ApplyProfileStatistics(UserStatsDto? stats)
    {
        if (stats == null)
        {
            PopulateEmptyStatistics();
            return;
        }

        ProfilePlayTime.Text = stats.HasServerStats
            ? PlayerStatisticsFormatter.FormatPlayTime(stats.PlayTimeSeconds)
            : PlayerStatisticsFormatter.FormatPlayTimeMinutes(stats.PlayTime);
        ProfileDeaths.Text = PlayerStatisticsFormatter.FormatCount(stats.Deaths);

        if (stats.HasServerStats)
        {
            ProfileDistance.Text = PlayerStatisticsFormatter.FormatDistance(stats.DistanceMeters);
            ProfileMobKills.Text = PlayerStatisticsFormatter.FormatCount(stats.MobKills);
            ProfilePlayerKills.Text = PlayerStatisticsFormatter.FormatCount(stats.PlayerKills);
            ProfileDamageDealt.Text = PlayerStatisticsFormatter.FormatDamage(stats.DamageDealt);
            ProfileDamageTaken.Text = PlayerStatisticsFormatter.FormatDamage(stats.DamageTaken);
            return;
        }

        // Legacy API responses only provide total kills/time; detailed metrics are unknown.
        ProfileDistance.Text = "—";
        ProfileMobKills.Text = "—";
        ProfilePlayerKills.Text = "—";
        ProfileDamageDealt.Text = "—";
        ProfileDamageTaken.Text = "—";
    }

    private void PopulateEmptyStatistics()
    {
        ProfilePlayTime.Text = "—";
        ProfileDistance.Text = "—";
        ProfileMobKills.Text = "—";
        ProfilePlayerKills.Text = "—";
        ProfileDamageDealt.Text = "—";
        ProfileDamageTaken.Text = "—";
        ProfileDeaths.Text = "—";
    }

    private static string FormatRole(string? role) => role?.Trim().ToLowerInvariant() switch
    {
        "admin" => "Администратор",
        "moderator" => "Модератор",
        "user" => "Игрок",
        _ when string.IsNullOrWhiteSpace(role) => "Игрок",
        _ => role ?? "Игрок"
    };

    private async void CopyUuidButton_OnClick(object? sender, RoutedEventArgs e)
    {
        var uuid = ProfileUuid.Text;
        if (string.IsNullOrWhiteSpace(uuid))
            return;

        try
        {
            var clipboard = Clipboard;
            if (clipboard == null)
                return;

            await clipboard.SetTextAsync(uuid);
            CopyUuidText.Text = "Скопировано";
            await Task.Delay(1500);
            CopyUuidText.Text = "Копировать";
        }
        catch (Exception ex)
        {
            HandleException("Не удалось скопировать UUID", ex);
        }
    }

    private async void ProfileButton_OnClick(object? sender, RoutedEventArgs e)
    {
        HideAllPanels();
        ProfilePanel.IsVisible = true;
        await RefreshProfileStatisticsAsync();
    }

    private async Task RefreshProfileStatisticsAsync()
    {
        if (_isProfileStatsRefreshing)
            return;

        _isProfileStatsRefreshing = true;
        try
        {
            var stats = await _apiService.GetUserStatistics(_loginResult, CancellationToken.None);
            await Dispatcher.UIThread.InvokeAsync(() => PopulateProfile(stats));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not refresh player statistics");
        }
        finally
        {
            _isProfileStatsRefreshing = false;
        }
    }

    private void SettingsButton_OnClick(object? sender, RoutedEventArgs e)
    {
        HideAllPanels();
        SettingsPanel.IsVisible = true;
    }

    private void ServerSelectionButton_OnClick(object sender, RoutedEventArgs e)
    {
        HideAllPanels();
        PlayServer.IsVisible = true;
    }

    private void HideAllPanels()
    {
        SettingsPanel.IsVisible = false;
        ProfilePanel.IsVisible = false;
        PlayServer.IsVisible = false;
    }

    private async Task LoadServerList()
    {
        try
        {
            var serverLists = await _apiService.GetServerList(_loginResult, CancellationToken.None);
            await _serverCache.SaveAsync(serverLists);

            var statuses = await TryGetServerStatusesAsync();

            Dispatcher.UIThread.Post(() =>
            {
                ApplyServerList(serverLists, statuses);
            });
        }
        catch (Exception ex)
        {
            var cached = await _serverCache.LoadAsync();
            if (cached != null)
            {
                _logger.LogWarning(ex, "Server list unavailable; using cached list");
                var statuses = await TryGetServerStatusesAsync();
                Dispatcher.UIThread.Post(() =>
                {
                    ApplyServerList(cached, statuses);
                });
                ShowError("Сервер недоступен. Показан кэшированный список.");
            }
            else
            {
                HandleException("Ошибка загрузки списка серверов", ex);
                EmptyServersText.IsVisible = true;
            }
        }
    }

    /// <summary>
    /// Binds the server list and preselects the first available server so PLAY works
    /// without an extra click right after the launcher starts.
    /// </summary>
    private void ApplyServerList(List<ServerList>? servers, List<ServerStatus>? statuses)
    {
        var statusById = new Dictionary<long, ServerStatus>();
        if (statuses != null)
        {
            foreach (var status in statuses)
                statusById[status.ServerId] = status;
        }

        _serverItems = servers?
            .Select(server => new ServerListItem(
                server,
                long.TryParse(server.Id, out var id) && statusById.TryGetValue(id, out var status)
                    ? status
                    : null))
            .ToList() ?? new List<ServerListItem>();

        ServerListBox.ItemsSource = _serverItems;

        var count = _serverItems.Count;
        ServerCountText.Text = count == 0 ? "нет" : count.ToString();
        EmptyServersText.IsVisible = count == 0;

        if (count > 0)
        {
            ServerListBox.SelectedIndex = 0;
        }
        else
        {
            UpdateHero(null);
        }
    }

    private async Task<List<ServerStatus>?> TryGetServerStatusesAsync()
    {
        try
        {
            return await _apiService.GetServerStatuses(_loginResult, CancellationToken.None);
        }
        catch (Exception ex)
        {
            // Status is optional: the list still works, rows just show "Нет данных".
            _logger.LogWarning(ex, "Could not load server statuses");
            return null;
        }
    }

    private async Task RefreshServerStatusesAsync()
    {
        if (_serverItems.Count == 0)
            return;

        var statuses = await TryGetServerStatusesAsync();
        if (statuses == null)
            return;

        var statusById = new Dictionary<long, ServerStatus>();
        foreach (var status in statuses)
            statusById[status.ServerId] = status;

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            foreach (var item in _serverItems)
            {
                if (long.TryParse(item.Id, out var id) && statusById.TryGetValue(id, out var status))
                    item.Status = status;
            }

            UpdateHero(ServerListBox.SelectedItem as ServerListItem);
        });
    }

    private void ServerListBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
        => UpdateHero(ServerListBox.SelectedItem as ServerListItem);

    private void UpdateHero(ServerListItem? item)
    {
        if (item == null)
        {
            HeroServerName.Text = "Сервер не выбран";
            HeroLoaderText.Text = "—";
            HeroVersionText.Text = "—";
            HeroAddressText.Text = "—";
            HeroLoaderValue.Text = "—";
            HeroVersionValue.Text = "—";
            HeroRamValue.Text = "—";
            HeroStatusText.Text = "Нет данных";
            HeroPlayersText.Text = string.Empty;
            SetHeroStatusDots(online: false, offline: false, unknown: true);
            HeroDescriptionText.Text = "Выберите сервер из списка слева.";
            PlayButton.IsEnabled = false;
            return;
        }

        HeroServerName.Text = item.ServerName;
        HeroLoaderText.Text = item.LoaderType;
        HeroVersionText.Text = item.GameVersion;
        HeroAddressText.Text = item.IPAddress;
        HeroLoaderValue.Text = item.LoaderType;
        HeroVersionValue.Text = item.GameVersion;
        HeroRamValue.Text = "4 GB";

        HeroStatusText.Text = item.StatusText;
        HeroPlayersText.Text = item.IsOnline ? item.PlayersText : string.Empty;
        SetHeroStatusDots(item.IsOnline, item.IsOffline, item.IsUnknown);

        HeroDescriptionText.Text = "Сборка UnderMine. Описание и новости появятся позже.";
        PlayButton.IsEnabled = !_isInstalling && !_processLauncher.IsRunning;
    }

    private void SetHeroStatusDots(bool online, bool offline, bool unknown)
    {
        HeroStatusDotOnline.IsVisible = online;
        HeroStatusDotOffline.IsVisible = offline;
        HeroStatusDotUnknown.IsVisible = unknown;
    }

    private async void HeroAddressButton_OnClick(object? sender, RoutedEventArgs e)
    {
        var address = HeroAddressText.Text;
        if (string.IsNullOrWhiteSpace(address) || address == "—")
            return;

        try
        {
            var clipboard = Clipboard;
            if (clipboard == null)
                return;

            await clipboard.SetTextAsync(address);
            ShowSuccess("Адрес сервера скопирован.");
        }
        catch (Exception ex)
        {
            HandleException("Не удалось скопировать адрес", ex);
        }
    }

    private void OpenLogsFooterButton_OnClick(object? sender, RoutedEventArgs e)
        => OpenLogsButton_OnClick(sender, e);

    private async void PlayButton_OnClick(object? sender, RoutedEventArgs e)
    {
        // While installing, the Play button doubles as a Cancel button.
        if (_isInstalling)
        {
            CancelInstall();
            return;
        }

        if (_processLauncher.IsRunning)
        {
            ShowError("Игра уже запущена.");
            return;
        }

        if (ServerListBox.SelectedItem is not ServerListItem selectedItem)
        {
            ShowError("Выберите сервер перед запуском.");
            return;
        }

        var selectedServer = selectedItem.Server;

        if (_userInfo == null)
        {
            ShowError("Данные пользователя ещё не загружены. Подождите...");
            await LoadUserDataAsync();
            if (_userInfo == null) return;
        }

        if (!int.TryParse(selectedServer.Id, out int parsedId))
        {
            ShowError("Ошибка данных сервера: неверный ID.");
            return;
        }

        _installCts = new CancellationTokenSource();

        try
        {
            _gameStartedAt = DateTimeOffset.UtcNow;
            BeginInstallUI();
            this.ServerId = parsedId;

            var options = new LauncherOptions
            {
                MaxMemoryMb = _userData?.MemorySettings ?? 4096,
                JavaPath = string.IsNullOrWhiteSpace(JavaPathTextBox.Text) ? null : JavaPathTextBox.Text.Trim(),
                InstallationPath = string.IsNullOrWhiteSpace(InstallationPath.Text) ? null : InstallationPath.Text.Trim(),
                LauncherVersion = $"{ThisAssembly.Git.BaseTag}"
            };

            bool launchResult = await _installGame.InstallAndLaunchGame(
                _contextData,
                _loginResult,
                parsedId,
                _userInfo,
                options,
                _installCts.Token,
                selectedServer.ServerName,
                selectedServer.IPAddress,
                _serverItems.Select(item => item.Server).ToList());

            if (launchResult)
                ShowSuccess($"«{selectedServer.ServerName}» запущен!");
            else if (!_installCts.IsCancellationRequested)
                ShowError("Не удалось запустить игру. Проверьте логи.");
        }
        catch (Exception ex)
        {
            HandleException("Критическая ошибка при запуске", ex);
        }
        finally
        {
            EndInstallUI();
        }
    }

    private void SetPlayButtonState(bool installing, bool running = false)
    {
        PlayButton.Classes.Remove("Primary");
        PlayButton.Classes.Remove("DangerOutline");

        if (installing)
        {
            PlayButton.Classes.Add("DangerOutline");
            PlayButton.Content = "ОТМЕНА";
            PlayButton.IsEnabled = true;
        }
        else if (running)
        {
            PlayButton.Classes.Add("Primary");
            PlayButton.Content = "ЗАПУЩЕНА";
            PlayButton.IsEnabled = false;
        }
        else
        {
            PlayButton.Classes.Add("Primary");
            PlayButton.Content = "ИГРАТЬ";
            PlayButton.IsEnabled = true;
        }
    }

    /// <summary>Switches the UI into "installing" mode: footer progress on, Play becomes Cancel.</summary>
    private void BeginInstallUI()
    {
        _isInstalling = true;
        SetNavigationEnabled(false);
        SetPlayButtonState(installing: true);
        InstallProgressPanel.IsVisible = true;
        InstallProgressBar.Value = 0;
        ProgressPercentText.Text = "0%";
        SetStatusLine("Подготовка...");
    }

    private void EndInstallUI()
    {
        _isInstalling = false;
        _installCts?.Dispose();
        _installCts = null;

        SetNavigationEnabled(true);
        InstallProgressPanel.IsVisible = false;

        if (_processLauncher.IsRunning)
        {
            SetPlayButtonState(false, running: true);
            SetStatusLine("Игра запущена");
        }
        else
        {
            SetPlayButtonState(false);
            SetStatusLine("Готов к запуску");
        }
    }

    private void OnGameExited(int exitCode)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_isInstalling)
                return;

            SetPlayButtonState(false);
            SetStatusLine("Готов к запуску");

            try
            {
                var gameDir = _processLauncher.LastGameDirectory;
                var server = (ServerListBox.SelectedItem as ServerListItem)?.Server;
                var reportService = Program.Services.GetService<ReportService>();
                var crashPath = ReportService.FindLatestCrashReport(gameDir, _gameStartedAt);
                var isCrash = exitCode != 0 || crashPath != null;

                if (!isCrash)
                {
                    ShowSuccess($"Игра завершена (код {exitCode}).");
                    return;
                }

                var bundle = reportService?.CreateMinecraftBundle(gameDir, server, exitCode, _gameStartedAt);
                var details = reportService?.DescribeMinecraftCrash(gameDir, exitCode, _gameStartedAt)
                              ?? $"Minecraft завершился с кодом {exitCode}.";

                CrashWindow.ShowReport(new CrashReportInfo(
                    "Minecraft завершился с ошибкой",
                    null,
                    crashPath ?? ProgressService.SessionLogFile,
                    details,
                    bundle));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not build the Minecraft crash report");
                ShowSuccess($"Игра завершена (код {exitCode}).");
            }
        });
    }

    private void CancelInstall()
    {
        try { _installCts?.Cancel(); } catch { /* ignored */ }

        SetPlayButtonState(installing: true);
        PlayButton.Content = "ОТМЕНА...";
        PlayButton.IsEnabled = false;
        SetStatusLine("Отмена...");
    }

    /// <summary>Receives 0..100 install progress and updates the footer.</summary>
    private void UpdateProgress(string message, double value, string tag)
    {
        InstallProgressPanel.IsVisible = true;
        InstallProgressBar.Value = value;

        var percentText = $"{(int)Math.Round(value)}%";
        if (ProgressPercentText.Text != percentText)
            ProgressPercentText.Text = percentText;

        if (!string.IsNullOrWhiteSpace(message))
        {
            // Progress messages include chunk/file counts; the one-per-second speed logs
            // update the same line. Both are useful, so do not hide download messages.
            SetStatusLine(message);
        }
    }

    private async Task LoadSettingsAsync()
    {
        _userData = await ProfileManager.Load() ?? new ProfileManager();

        JavaPathTextBox.Text = _userData.JavaPath;

        InstallationPath.Text = string.IsNullOrWhiteSpace(_userData.InstallationPath)
            ? new SystemService().GetStorageDirectory().Value
            : _userData.InstallationPath;

        Version.Content = $"{ThisAssembly.Git.BaseTag}";

        await InitializeMemorySliderAsync();

        // Если сохранённое значение вне диапазона слайдера — возвращаемся к дефолту (и зажимаем)
        var memory = _userData.MemorySettings;
        if (memory < MemorySlider.Minimum || memory > MemorySlider.Maximum)
            memory = 6144;
        memory = (int)Math.Clamp(memory, MemorySlider.Minimum, MemorySlider.Maximum);

        _userData.MemorySettings = memory;
        MemorySlider.Value = memory;
        MemoryTextBox.Text = memory.ToString();

        MemorySlider.ValueChanged += (s, e) =>
        {
            _userData.MemorySettings = (int)e.NewValue;
            MemoryTextBox.Text = ((int)e.NewValue).ToString();
        };
    }

    /// <summary>
    /// Настраивает слайдер памяти и подписи шкалы по данным системы (см. SystemService.InitializeMemorySliderAsync).
    /// </summary>
    private async Task InitializeMemorySliderAsync()
    {
        try
        {
            var scale = await new SystemService().InitializeMemorySliderAsync();
            if (scale.Labels.Count < 5 || scale.Max <= scale.Min)
                return;

            MemorySlider.Minimum = scale.Min;
            MemorySlider.Maximum = scale.Max;

            var step = scale.Step > 0 ? scale.Step : 512;
            MemorySlider.TickFrequency = step;
            MemorySlider.SmallChange = step;
            MemorySlider.LargeChange = step;

            FirstValue.Content = scale.FirstValue;
            SecondValue.Content = scale.SecondValue;
            ThirdValue.Content = scale.ThirdValue;
            FourthValue.Content = scale.FourthValue;
            FifthValue.Content = scale.FifthValue;
        }
        catch
        {
            // Системные значения недоступны — остаются значения по умолчанию из разметки
        }
    }

    private async void SaveButton_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_userData == null) return;

        _userData.MemorySettings = (int)Math.Clamp(MemorySlider.Value, MemorySlider.Minimum, MemorySlider.Maximum);
        _userData.JavaPath = string.IsNullOrWhiteSpace(JavaPathTextBox.Text) ? null : JavaPathTextBox.Text.Trim();
        _userData.InstallationPath = string.IsNullOrWhiteSpace(InstallationPath.Text) ? null : InstallationPath.Text.Trim();

        await _userData.Save();
        SettingsStatusText.Text = "Сохранено";
        ShowSuccess("Настройки сохранены.");
    }

    private async void DefaultButton_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_userData == null) return;

        var memory = (int)Math.Clamp(6144, MemorySlider.Minimum, MemorySlider.Maximum);

        _userData.MemorySettings = memory;
        _userData.JavaPath = null;
        _userData.InstallationPath = null;
        await _userData.Save();

        MemorySlider.Value = memory;
        MemoryTextBox.Text = memory.ToString();
        JavaPathTextBox.Text = string.Empty;
        InstallationPath.Text = new SystemService().GetStorageDirectory().Value;

        SettingsStatusText.Text = "Сброшено";
        ShowSuccess("Настройки сброшены.");
    }

    private void OpenLogsButton_OnClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var directory = _reporter.LogDirectory;

            if (!Directory.Exists(directory))
            {
                ShowError("Папка логов ещё не создана. Запустите игру и попробуйте снова.");
                return;
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = directory,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            HandleException("Не удалось открыть папку логов", ex);
        }
    }

    private async void JavaPathBrowseButton_OnClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
            if (storage == null)
                return;

            var result = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Выберите исполняемый файл Java",
                AllowMultiple = false,
                SuggestedStartLocation = await ResolveStartFolderAsync(storage, JavaPathTextBox.Text),
                FileTypeFilter = new[] { new FilePickerFileType("Java Executable") { Patterns = new[] { "java.exe", "javaw.exe" } } }
            });

            if (result.Count > 0)
            {
                JavaPathTextBox.Text = result[0].Path.LocalPath;
            }
        }
        catch (Exception ex)
        {
            HandleException("Не удалось выбрать Java", ex);
        }
    }

    private void UpdateConsoleLabel(string text)
    {
        Dispatcher.UIThread.Post(() =>
        {
            SetStatusLine(text);
        });
    }

    /// <summary>
    /// Shows a short status line in the bottom log row. Log lines and progress updates
    /// share it, so long messages are trimmed to keep the layout stable.
    /// </summary>
    private void SetStatusLine(string text)
    {
        string cleanText = StatusTextLocalizer.Localize(text);
        if (string.IsNullOrEmpty(cleanText)) return;

        // Never show raw DTO dumps or JSON payloads in the launcher footer.
        if (cleanText.Contains("UserDto", StringComparison.OrdinalIgnoreCase) ||
            cleanText.StartsWith("{", StringComparison.Ordinal) ||
            cleanText.StartsWith("[", StringComparison.Ordinal))
        {
            return;
        }

        if (cleanText.Length > 120)
            cleanText = cleanText.Substring(0, 117) + "...";

        if (!string.Equals(LogLabel.Text, cleanText, StringComparison.Ordinal))
            LogLabel.Text = cleanText;
    }

    private void SetNavigationEnabled(bool enabled)
    {
        SettingsButton.IsEnabled = enabled;
        ProfileButton.IsEnabled = enabled;
        ServerSelectionButton.IsEnabled = enabled;
        ServerListBox.IsEnabled = enabled;
    }

    private void HandleException(string context, Exception ex)
    {
        _reporter.Log($"[{context}] Error: {ex.Message}", "CRITICAL");

        ShowError($"{context}: {ex.Message}");
    }

    private async void OverviewSettings_OnClick(object? sender, RoutedEventArgs e)
    {
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage == null) return;

        try
        {
            var result = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Выберите папку установки игры",
                AllowMultiple = false,
                SuggestedStartLocation = await ResolveStartFolderAsync(storage, InstallationPath.Text)
            });

            if (result.Count > 0)
                InstallationPath.Text = result[0].Path.LocalPath;
        }
        catch (Exception ex)
        {
            HandleException("Не удалось выбрать папку установки", ex);
        }
    }

    /// <summary>
    /// Открывает диалог в папке из текстового поля (путь установки/Java),
    /// а если её нет — в папке хранения лаунчера. Иначе Windows показывает «Документы».
    /// </summary>
    private async Task<IStorageFolder?> ResolveStartFolderAsync(IStorageProvider storage, string? path)
    {
        if (!string.IsNullOrWhiteSpace(path))
        {
            try
            {
                var folder = await storage.TryGetFolderFromPathAsync(path);
                if (folder != null) return folder;
            }
            catch { /* fall through to the default */ }
        }

        try
        {
            var defaultPath = _userData?.InstallationPath
                ?? new SystemService().GetStorageDirectory().Value;
            var folder = await storage.TryGetFolderFromPathAsync(defaultPath);
            if (folder != null) return folder;
        }
        catch { /* ignore */ }

        return null;
    }

    private void LogoutButton_OnClick(object? sender, RoutedEventArgs e)
    {
        _session.Clear();
        var authWindow = Program.Services.GetRequiredService<AuthWindow>();
        authWindow.Show();
        Close();
    }
}
