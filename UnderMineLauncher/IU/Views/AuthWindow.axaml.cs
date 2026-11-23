using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using System;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnderMine.Core.Game;
using UnderMine.Core.Network;
using UnderMine.Models;
using UnderMine.Services;
using Microsoft.Extensions.Logging;

namespace UnderMine.IU;

public partial class AuthWindow : Window
{
    private readonly AuthService _authService;
    private readonly ProgressService _reporter;
    private readonly ContextData _contextData;
    private readonly InstallGame _installGame;
    private readonly SessionStore _session;
    private readonly UserClient _userClient;
    private readonly ProcessLauncher _processLauncher;
    private readonly ServerListCache _serverCache;
    private readonly ILogger<AuthWindow> _logger;
    private readonly ILoggerFactory _loggerFactory;
    private bool _autoLoginInProgress;

    public AuthWindow(
        AuthService authService,
        ProgressService reporter,
        ContextData contextData,
        InstallGame installGame,
        SessionStore session,
        UserClient userClient,
        ProcessLauncher processLauncher,
        ServerListCache serverCache,
        ILoggerFactory loggerFactory)
    {
        InitializeComponent();

        _authService = authService;
        _reporter = reporter;
        _contextData = contextData;
        _installGame = installGame;
        _session = session;
        _userClient = userClient;
        _processLauncher = processLauncher;
        _serverCache = serverCache;
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<AuthWindow>();

        _ = InitAsync();

        PassBox.PasswordChar = '•';
        RegPassBox.PasswordChar = '•';
        ConfPassBox.PasswordChar = '•';
    }

    private async Task InitAsync()
    {
        await LoadUserSettings();
        ShowVersion();
        await TryAutoLoginAsync();
    }

    private async Task TryAutoLoginAsync()
    {
        if (_autoLoginInProgress)
            return;

        _autoLoginInProgress = true;

        try
        {
            var session = await _session.LoadAsync();
            if (session == null)
                return;

            if (!await _authService.ValidateToken(session.Token))
            {
                _session.Clear();
                _logger.LogInformation("Stored session is no longer valid; showing login");
                return;
            }

            var result = new LoginResult
            {
                Success = true,
                Token = session.Token,
                UserId = session.UserId,
                Login = session.Login
            };

            _logger.LogInformation("Restored session for {Login}", session.Login);
            OpenMainWindow(result);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Auto-login failed; showing login");
        }
        finally
        {
            _autoLoginInProgress = false;
        }
    }

    private void OpenMainWindow(LoginResult result)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var secondWindow = new MenuWindow(
                _contextData, result, _reporter, _installGame, _userClient, _processLauncher, _serverCache,
                _session, _loggerFactory.CreateLogger<MenuWindow>());
            secondWindow.Show();
            Close();
        });
    }

    private void ShowVersion() => Version.Content = $"{ThisAssembly.Git.BaseTag}";

    private async void AuthButton_OnClick(object? sender, RoutedEventArgs e)
    {
        SetUIEnabled(false);

        try
        {
            var username = LogBox.Text ?? string.Empty;
            var password = PassBox.Text ?? string.Empty;

            var validation = ValidateInput(username, password);
            if (!validation.Success)
            {
                ShowError(validation.ErrorMessage);
                SetUIEnabled(true);
                return;
            }

            var result = await _authService.Login(username, password);

            if (result.Success)
            {
                var profile = await ProfileManager.Load();

                if (SaveUserBox.IsChecked == true)
                {
                    profile.Username = username;
                    profile.SaveUser = true;
                    profile.Password = password;
                }
                else
                {
                    profile.Username = string.Empty;
                    profile.SaveUser = false;
                    profile.Password = null;
                }

                await profile.Save();

                try
                {
                    await _session.SaveAsync(result);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Could not persist the login session");
                }

                OpenMainWindow(result);
            }
            else
            {
                ShowError(result.ErrorMessage);
                SetUIEnabled(true);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected login error");
            ShowError("Login failed: " + ex.Message);
            SetUIEnabled(true);
        }
    }

    private LoginResult ValidateInput(string? user, string? pass)
    {
        // Login must not be stricter than the server: accounts created through other clients
        // may have usernames/passwords that do not match the current registration policy.
        if (string.IsNullOrWhiteSpace(user) || string.IsNullOrWhiteSpace(pass))
            return new LoginResult { ErrorMessage = "Fill in all fields" };

        return new LoginResult { Success = true };
    }

    /// <summary>
    /// Mirrors the server-side PasswordPolicy: BCrypt only uses the first 72 bytes, so both
    /// limits are checked here to avoid a confusing round-trip error.
    /// </summary>
    private static string? ValidatePassword(string password)
    {
        if (password.Length < 8)
            return "Password must be at least 8 characters long.";

        if (System.Text.Encoding.UTF8.GetByteCount(password) > 72)
            return "Password is too long (max 72 bytes).";

        return null;
    }

    private async void RegButton_OnClick(object? sender, RoutedEventArgs e)
    {
        SetUIEnabled(false);

        try
        {
            var username = RegLogBox.Text ?? string.Empty;
            var password = RegPassBox.Text ?? string.Empty;
            var confirmPassword = ConfPassBox.Text ?? string.Empty;

            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
            {
                ShowError("Fill in all fields");
                return;
            }

            var result = await RegistrationMetod(username, password, confirmPassword);

            if (!result.Success)
            {
                ShowError(result.ErrorMessage);
                return;
            }

            ShowSuccess("Registration successful!");

            await Task.Delay(1000);
            LogBox.Text = username;
            LoginButton_OnClick(null, null);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected registration error");
            ShowError("Registration failed: " + ex.Message);
        }
        finally
        {
            SetUIEnabled(true);
        }
    }

    public async Task<LoginResult> RegistrationMetod(string username, string password, string confirmPassword)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            return new LoginResult { Success = false, ErrorMessage = "Empty username or password." };
        }

        if (password != confirmPassword)
        {
            return new LoginResult { Success = false, ErrorMessage = "Passwords do not match." };
        }

        if (username.Length < 3 || username.Length > 16)
        {
            return new LoginResult { Success = false, ErrorMessage = "Username must be 3–16 characters long." };
        }

        if (!Regex.IsMatch(username, @"^[a-zA-Z0-9]+$"))
        {
            return new LoginResult { Success = false, ErrorMessage = "Invalid characters. Use only Latin letters and numbers in the username." };
        }

        var passwordError = ValidatePassword(password);
        if (passwordError != null)
        {
            return new LoginResult { Success = false, ErrorMessage = passwordError };
        }

        var result = await _authService.Register(username, password);

        if (!result.Success) return result;

        return new LoginResult { Success = true, ErrorMessage = "Registration successful." };
    }

    private async Task LoadUserSettings()
    {
        var loaded = await ProfileManager.Load();
        if (loaded.SaveUser)
        {
            SaveUserBox.IsChecked = true;
            LogBox.Text = loaded.Username;
            PassBox.Text = loaded.Password;
        }
    }

    private async void SaveUserBox_OnChecked(object? sender, RoutedEventArgs e)
    {
        var profile = await ProfileManager.Load();

        if (SaveUserBox.IsChecked == true)
        {
            var username = LogBox.Text;
            var password = PassBox.Text;

            if (!string.IsNullOrEmpty(username))
            {
                profile.Username = username;
                profile.SaveUser = true;
                if (!string.IsNullOrEmpty(password))
                    profile.Password = password;
                await profile.Save();
            }
        }
        else
        {
            profile.SaveUser = false;
            profile.Username = string.Empty;
            profile.Password = null;
            await profile.Save();
        }
    }

    private void LoginButton_OnClick(object? sender, RoutedEventArgs? e)
    {
        RegPanel.IsVisible = false;
        LogPanel.IsVisible = true;

        // Move focus off the hidden toggle button so its focus adorner is not left behind.
        LogBox.Focus();
    }

    private void Registration_OnClick(object? sender, RoutedEventArgs e)
    {
        RegPanel.IsVisible = true;
        LogPanel.IsVisible = false;

        RegLogBox.Focus();
    }

    private void CloseButton_OnClick(object? sender, RoutedEventArgs e) => Close();

    private async void ShowError(string? msg)
    {
        if (MainToast != null)
        {
            await MainToast.ShowMessage(msg ?? "Unknown error", isError: true);
        }
    }

    private async void ShowSuccess(string msg)
    {
        if (MainToast != null)
        {
            await MainToast.ShowMessage(msg, isError: false);
        }
    }

    private void SetUIEnabled(bool enabled)
    {
        AuthButton.IsEnabled = enabled;
        RegButton.IsEnabled = enabled;
        LoginButton.IsEnabled = enabled;
        Registration.IsEnabled = enabled;
    }

    private void ShowPassBox_OnChecked(object? sender, RoutedEventArgs e)
    {
        if (sender is CheckBox)
        {
            PassBox.PasswordChar = ShowPassBox.IsChecked == true ? '\0' : '•';
        }
    }

    private void TitleBar_PointerPressed(object sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            this.BeginMoveDrag(e);
        }
    }

}
