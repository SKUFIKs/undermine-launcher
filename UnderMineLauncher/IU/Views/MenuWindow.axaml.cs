using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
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
    private ProfileManager _userData = null!;
    private readonly ILogger<MenuWindow> _logger;

    private UserDto? _userInfo;

    private CancellationTokenSource? _installCts;
    private bool _isInstalling;
    private DateTimeOffset _gameStartedAt;

    public MenuWindow(
        ContextData contextData,
        LoginResult loginResult,
        ProgressService reporter,
        InstallGame installGame,
        UserClient apiService,
        ProcessLauncher processLauncher,
        ServerListCache serverCache,
        SessionStore session,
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
        _logger = logger;

        _processLauncher.GameExited += OnGameExited;

        _reporter.OnLog += UpdateConsoleLabel;
        _reporter.OnProgressUpdate += UpdateProgress;

        LogLabel.IsVisible = true;
        PlayServer.IsVisible = true; // Servers — стартовая вкладка, показываем её сразу

        _ = InitWindowAsync();
    }

    protected override void OnClosed(EventArgs e)
    {
        // Сервисы — синглтоны: обязательно отписываемся, иначе закрытые окна
        // продолжают получать события (утечка и обращения к мёртвому UI).
        _processLauncher.GameExited -= OnGameExited;
        _reporter.OnLog -= UpdateConsoleLabel;
        _reporter.OnProgressUpdate -= UpdateProgress;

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
                await MainToast.ShowMessage(msg ?? "Unknown error", isError: true);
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
                throw new InvalidOperationException("User data not received.");

            UsernameLabel.Text = _userInfo.Username;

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
            HandleException("Error loading user data", ex);
        }
    }

    private void PopulateProfile(UserProfileDto profile)
    {
        ProfileUsername.Text = profile.RealName;
        ProfileRoleText.Text = string.IsNullOrWhiteSpace(profile.Role) ? "Игрок" : profile.Role;
        ProfileUuid.Text = profile.Uuid.ToString();
        ProfilePlayTime.Content = FormatPlayTime(profile.Statistics?.PlayTime ?? 0);
        ProfileKills.Content = (profile.Statistics?.Murders ?? 0).ToString("N0");
        ProfileDeaths.Content = (profile.Statistics?.Deaths ?? 0).ToString("N0");
    }

    private void PopulateProfile(UserDto user)
    {
        ProfileUsername.Text = user.Username;
        ProfileRoleText.Text = "Игрок";
        ProfileUuid.Text = user.Uuid.ToString();
        ProfilePlayTime.Content = "—";
        ProfileKills.Content = "—";
        ProfileDeaths.Content = "—";
    }

    private static string FormatPlayTime(int totalMinutes)
    {
        if (totalMinutes < 60)
            return $"{totalMinutes} мин";

        var hours = totalMinutes / 60;
        var minutes = totalMinutes % 60;
        return minutes > 0 ? $"{hours} ч {minutes} мин" : $"{hours} ч";
    }

    private void ProfileButton_OnClick(object? sender, RoutedEventArgs e)
    {
        HideAllPanels();
        ProfilePanel.IsVisible = true;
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

            Dispatcher.UIThread.Post(() =>
            {
                ApplyServerList(serverLists);
            });
        }
        catch (Exception ex)
        {
            var cached = await _serverCache.LoadAsync();
            if (cached != null)
            {
                _logger.LogWarning(ex, "Server list unavailable; using cached list");
                Dispatcher.UIThread.Post(() =>
                {
                    ApplyServerList(cached);
                });
                ShowError("Server is unavailable. Showing the cached server list.");
            }
            else
            {
                HandleException("Error loading server list", ex);
                EmptyServersText.IsVisible = true;
            }
        }
    }

    /// <summary>
    /// Binds the server list and preselects the first available server so PLAY works
    /// without an extra click right after the launcher starts.
    /// </summary>
    private void ApplyServerList(List<ServerList>? servers)
    {
        ServerListBox.ItemsSource = servers;
        EmptyServersText.IsVisible = servers is null || servers.Count == 0;

        if (servers is { Count: > 0 })
            ServerListBox.SelectedIndex = 0;
    }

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
            ShowError("The game is already running.");
            return;
        }

        if (ServerListBox.SelectedItem is not ServerList selectedServer)
        {
            ShowError("Select a server from the list before launching.");
            return;
        }

        if (_userInfo == null)
        {
            ShowError("User data not loaded yet. Wait a moment...");
            await LoadUserDataAsync();
            if (_userInfo == null) return;
        }

        if (!int.TryParse(selectedServer.Id, out int parsedId))
        {
            ShowError("Server data error: invalid ID.");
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
                selectedServer.IPAddress);

            if (launchResult)
                ShowSuccess($"{selectedServer.ServerName} launched!");
            else if (!_installCts.IsCancellationRequested)
                ShowError("Launch failed. Check the logs.");
        }
        catch (Exception ex)
        {
            HandleException("Critical error during launch", ex);
        }
        finally
        {
            EndInstallUI();
        }
    }

    /// <summary>Switches the UI into "installing" mode: overlay on, Play button becomes Cancel.</summary>
    private void BeginInstallUI()
    {
        _isInstalling = true;
        SetNavigationEnabled(false);
        PlayButton.IsEnabled = true;
        PlayButton.Content = "CANCEL";
        ProgressBar.IsVisible = true;
        Loader.Progress = 0;
        PercentText.Text = "0%";
        LogBox.Text = "Preparing...";
    }

    private void EndInstallUI()
    {
        _isInstalling = false;
        _installCts?.Dispose();
        _installCts = null;

        SetNavigationEnabled(true);
        ProgressBar.IsVisible = false;

        if (_processLauncher.IsRunning)
        {
            PlayButton.Content = "RUNNING";
            PlayButton.IsEnabled = false;
        }
        else
        {
            PlayButton.IsEnabled = true;
            PlayButton.Content = "PLAY";
        }
    }

    private void OnGameExited(int exitCode)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_isInstalling)
                return;

            PlayButton.Content = "PLAY";
            PlayButton.IsEnabled = true;

            try
            {
                var gameDir = _processLauncher.LastGameDirectory;
                var server = ServerListBox.SelectedItem as ServerList;
                var reportService = Program.Services.GetService<ReportService>();
                var crashPath = ReportService.FindLatestCrashReport(gameDir, _gameStartedAt);
                var isCrash = exitCode != 0 || crashPath != null;

                if (!isCrash)
                {
                    ShowSuccess($"Game exited (code {exitCode}).");
                    return;
                }

                var bundle = reportService?.CreateMinecraftBundle(gameDir, server, exitCode, _gameStartedAt);
                var details = reportService?.DescribeMinecraftCrash(gameDir, exitCode, _gameStartedAt)
                              ?? $"Minecraft завершился с кодом {exitCode}.";

                CrashWindow.ShowReport(new CrashReportInfo(
                    "Minecraft crashed",
                    null,
                    crashPath ?? ProgressService.SessionLogFile,
                    details,
                    bundle));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not build the Minecraft crash report");
                ShowSuccess($"Game exited (code {exitCode}).");
            }
        });
    }

    private void CancelInstall()
    {
        try { _installCts?.Cancel(); } catch { /* ignored */ }

        PlayButton.Content = "CANCELING...";
        PlayButton.IsEnabled = false;
        LogBox.Text = "Cancelling...";
    }

    /// <summary>Receives 0..100 install progress and updates the overlay.</summary>
    private void UpdateProgress(string message, double value, string tag)
    {
        if (!ProgressBar.IsVisible) ProgressBar.IsVisible = true;

        Loader.Progress = value;

        var percentText = $"{(int)Math.Round(value)}%";
        if (PercentText.Text != percentText)
            PercentText.Text = percentText;

        if (!string.IsNullOrWhiteSpace(message))
        {
            if (LogBox.Text != message)
                LogBox.Text = message;

            // During the download the top message is just "Downloading N/M" and the bottom
            // line is driven by the one-per-second speed log entries. Other progress
            // messages can reuse the bottom line as a status line.
            var isDownloadProgress = tag == "sync" &&
                                     message.StartsWith("Downloading ", StringComparison.Ordinal);
            if (!isDownloadProgress)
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
            if (scale.Labels.Count < 5)
                return;

            var min = ParseLabel(scale.FirstValue, MemorySlider.Minimum);
            var max = ParseLabel(scale.FifthValue, MemorySlider.Maximum);
            if (max <= min)
                return;

            MemorySlider.Minimum = min;
            MemorySlider.Maximum = max;

            var step = scale.Step > 0 ? scale.Step : (max - min) / 4;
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

    private static double ParseLabel(string label, double fallback)
        => double.TryParse(label, System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;

    private async void SaveButton_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_userData == null) return;

        _userData.MemorySettings = (int)Math.Clamp(MemorySlider.Value, MemorySlider.Minimum, MemorySlider.Maximum);
        _userData.JavaPath = string.IsNullOrWhiteSpace(JavaPathTextBox.Text) ? null : JavaPathTextBox.Text.Trim();
        _userData.InstallationPath = string.IsNullOrWhiteSpace(InstallationPath.Text) ? null : InstallationPath.Text.Trim();

        await _userData.Save();
        ShowSuccess("Settings saved.");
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

        ShowSuccess("Settings reset to defaults.");
    }

    private void OpenLogsButton_OnClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var directory = _reporter.LogDirectory;

            if (!Directory.Exists(directory))
            {
                ShowError("The log folder does not exist yet. Launch the game once and try again.");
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
            HandleException("Could not open the log folder", ex);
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
                Title = "Select Java executable",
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
            HandleException("Failed to select Java executable", ex);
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
        string cleanText = text.Trim();
        if (string.IsNullOrEmpty(cleanText)) return;

        if (cleanText.Length > 120)
            cleanText = cleanText.Substring(0, 117) + "...";

        if (!Equals(LogLabel.Content, cleanText))
            LogLabel.Content = cleanText;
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

    private void TitleBar_PointerPressed(object sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            this.BeginMoveDrag(e);
        }
    }

    private async void OverviewSettings_OnClick(object? sender, RoutedEventArgs e)
    {
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage == null) return;

        try
        {
            var result = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Select the game installation folder",
                AllowMultiple = false,
                SuggestedStartLocation = await ResolveStartFolderAsync(storage, InstallationPath.Text)
            });

            if (result.Count > 0)
                InstallationPath.Text = result[0].Path.LocalPath;
        }
        catch (Exception ex)
        {
            HandleException("Failed to select installation folder", ex);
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

    private void ExitButton_OnClick(object? sender, RoutedEventArgs e) => Close();
}
