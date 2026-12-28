using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using UnderMine.Core.Game;
using UnderMine.Core.Network;
using UnderMine.Models;
using UnderMine.Services;
using Microsoft.Extensions.Logging;

namespace UnderMine.IU;

public partial class AuthWindow : Window
{
    private const double LoginCardWidth = 410;
    private const double VerificationCardWidth = 680;

    private readonly AuthService _authService;
    private readonly ProgressService _reporter;
    private readonly ContextData _contextData;
    private readonly InstallGame _installGame;
    private readonly SessionStore _session;
    private readonly UserClient _userClient;
    private readonly ProcessLauncher _processLauncher;
    private readonly ServerListCache _serverCache;
    private readonly UpdateService _updateService;
    private readonly ILogger<AuthWindow> _logger;
    private readonly ILoggerFactory _loggerFactory;
    private bool _autoLoginInProgress;

    private Guid? _verificationChallengeId;
    private string? _verificationBotLink;
    private DateTime? _verificationExpiresAt;
    private string? _pendingUsername;
    private bool _verificationBusy;
    private bool _resendCooldownActive;
    private CancellationTokenSource? _resendCooldownCts;

    public AuthWindow(
        AuthService authService,
        ProgressService reporter,
        ContextData contextData,
        InstallGame installGame,
        SessionStore session,
        UserClient userClient,
        ProcessLauncher processLauncher,
        ServerListCache serverCache,
        UpdateService updateService,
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
        _updateService = updateService;
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<AuthWindow>();

        _updateService.StatusChanged += OnUpdateStatusChanged;
        _ = InitAsync();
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
                _session, _updateService, _loggerFactory.CreateLogger<MenuWindow>());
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
                }
                else
                {
                    profile.Username = string.Empty;
                    profile.SaveUser = false;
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
            else if (result.RequiresVerification)
            {
                // The account exists but was created before Telegram confirmation.
                // The API returns a fresh challenge so the user can finish it here.
                if (result.ChallengeId.HasValue && !string.IsNullOrWhiteSpace(result.BotLink))
                {
                    ShowVerification(result, username);
                }
                else
                {
                    ShowError("Аккаунт требует подтверждения, но сервер не вернул ссылку. Попробуйте позже.");
                    SetUIEnabled(true);
                }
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
            ShowError("Ошибка входа: " + ex.Message);
            SetUIEnabled(true);
        }
    }

    private LoginResult ValidateInput(string? user, string? pass)
    {
        // Login must not be stricter than the server: accounts created through other clients
        // may have usernames/passwords that do not match the current registration policy.
        if (string.IsNullOrWhiteSpace(user) || string.IsNullOrWhiteSpace(pass))
            return new LoginResult { ErrorMessage = "Заполните все поля" };

        return new LoginResult { Success = true };
    }

    /// <summary>
    /// Mirrors the server-side PasswordPolicy: BCrypt only uses the first 72 bytes, so both
    /// limits are checked here to avoid a confusing round-trip error.
    /// </summary>
    private static string? ValidatePassword(string password)
    {
        if (password.Length < 8)
            return "Пароль должен быть не короче 8 символов.";

        if (System.Text.Encoding.UTF8.GetByteCount(password) > 72)
            return "Пароль слишком длинный (максимум 72 байта).";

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
                ShowError("Заполните все поля");
                return;
            }

            var result = await RegistrationMetod(username, password, confirmPassword);

            if (!result.Success)
            {
                ShowError(result.ErrorMessage);
                return;
            }

            if (result.RequiresVerification)
            {
                // The account is created, but login stays blocked until Telegram confirms it.
                RegPassBox.Text = string.Empty;
                ConfPassBox.Text = string.Empty;

                if (result.ChallengeId.HasValue && !string.IsNullOrWhiteSpace(result.BotLink))
                {
                    ShowVerification(result, username);
                }
                else
                {
                    ShowError("Аккаунт создан, но сервер не вернул ссылку для Telegram. Войдите, чтобы получить новую.");
                    LogBox.Text = username;
                    LoginButton_OnClick(null, null);
                }

                return;
            }

            RegPassBox.Text = string.Empty;
            ConfPassBox.Text = string.Empty;
            ShowSuccess("Регистрация успешна!");

            await Task.Delay(1000);
            LogBox.Text = username;
            LoginButton_OnClick(null, null);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected registration error");
            ShowError("Ошибка регистрации: " + ex.Message);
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
            return new LoginResult { Success = false, ErrorMessage = "Пустой логин или пароль." };
        }

        if (password != confirmPassword)
        {
            return new LoginResult { Success = false, ErrorMessage = "Пароли не совпадают." };
        }

        if (username.Length < 3 || username.Length > 16)
        {
            return new LoginResult { Success = false, ErrorMessage = "Логин должен быть от 3 до 16 символов." };
        }

        if (!Regex.IsMatch(username, @"^[a-zA-Z0-9]+$"))
        {
            return new LoginResult { Success = false, ErrorMessage = "Недопустимые символы. Используйте только латинские буквы и цифры." };
        }

        var passwordError = ValidatePassword(password);
        if (passwordError != null)
        {
            return new LoginResult { Success = false, ErrorMessage = passwordError };
        }

        // Keep the challenge fields returned by the API: registration now requires
        // Telegram confirmation before the account can log in.
        return await _authService.Register(username, password);
    }

    private void ShowVerification(LoginResult result, string? username)
    {
        if (result.ChallengeId is not Guid challengeId ||
            challengeId == Guid.Empty ||
            string.IsNullOrWhiteSpace(result.BotLink))
        {
            ShowError("Сервер не вернул данные для подтверждения через Telegram. Попробуйте войти заново.");
            SetUIEnabled(true);
            return;
        }

        _verificationChallengeId = challengeId;
        _verificationBotLink = result.BotLink;
        _verificationExpiresAt = result.ExpiresAt;
        _pendingUsername = string.IsNullOrWhiteSpace(username) ? result.Login : username;
        LogBox.Text = _pendingUsername;

        CodeBox.Text = string.Empty;
        BotLinkLabel.Text = TelegramLink.FormatBotName(result.BotLink);
        UpdateVerificationHint();

        _resendCooldownCts?.Cancel();
        _resendCooldownActive = false;
        ResendButton.IsEnabled = true;
        ResendButton.Content = "Отправить ссылку заново";

        UpdateVerificationQr();
        AuthCard.Width = VerificationCardWidth;
        LogPanel.IsVisible = false;
        RegPanel.IsVisible = false;
        VerifyPanel.IsVisible = true;

        SetUIEnabled(true);
        CodeBox.Focus();
    }

    private void UpdateVerificationHint()
    {
        var expiry = _verificationExpiresAt.HasValue
            ? $" Ссылка действует до {_verificationExpiresAt.Value.ToLocalTime():HH:mm}."
            : string.Empty;
        var account = string.IsNullOrWhiteSpace(_pendingUsername)
            ? "аккаунт"
            : $"аккаунт {_pendingUsername}";

        VerifyHint.Text =
            $"Подтвердите {account}: отсканируйте QR-код или откройте Telegram. " +
            "Бот пришлёт 6-значный код." + expiry;
    }

    private void OpenTelegramButton_OnClick(object? sender, RoutedEventArgs e)
    {
        if (!TryGetTelegramLinks(out var webLink, out var appLink))
        {
            ShowError("Ссылка на Telegram недоступна. Запросите новую.");
            return;
        }

        // tg:// opens the Telegram app directly; https://t.me is the browser fallback.
        if (!string.IsNullOrWhiteSpace(appLink) && TryStartUrl(appLink))
            return;

        if (TryStartUrl(webLink))
            return;

        ShowError("Не удалось открыть Telegram. Нажмите «Скопировать» и отправьте команду боту вручную.");
    }

    private async void CopyCommandButton_OnClick(object? sender, RoutedEventArgs e)
    {
        var command = TelegramLink.BuildManualCommand(_verificationBotLink);
        if (string.IsNullOrWhiteSpace(command))
        {
            ShowError("Команда для бота недоступна. Запросите новую ссылку.");
            return;
        }

        try
        {
            var clipboard = Clipboard;
            if (clipboard == null)
            {
                ShowError("Буфер обмена недоступен.");
                return;
            }

            await clipboard.SetTextAsync(command);
            CopyCommandButton.Content = "Скопировано";
            ShowSuccess("Команда скопирована. Отправьте её боту в Telegram.");
            await Task.Delay(1500);
            CopyCommandButton.Content = "Скопировать";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not copy the Telegram command");
            ShowError("Не удалось скопировать команду. Попробуйте ещё раз.");
        }
    }

    private bool TryGetTelegramLinks(out string webLink, out string? appLink)
    {
        webLink = string.Empty;
        appLink = null;

        var safeLink = TelegramLink.GetSafeWebLink(_verificationBotLink);
        if (string.IsNullOrWhiteSpace(safeLink))
            return false;

        webLink = safeLink;
        appLink = TelegramLink.BuildAppLink(safeLink);
        return true;
    }

    private bool TryStartUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
            return true;
        }
        catch (Exception ex)
        {
            // The URL contains a one-time token, so do not write it to the log.
            _logger.LogWarning(ex, "Could not open a Telegram link");
            return false;
        }
    }

    private async void ConfirmCodeButton_OnClick(object? sender, RoutedEventArgs e) => await ConfirmCodeAsync();

    private void CodeBox_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;

        e.Handled = true;
        _ = ConfirmCodeAsync();
    }

    private void CodeBox_OnTextInput(object? sender, TextInputEventArgs e)
    {
        if (string.IsNullOrEmpty(e.Text))
            return;

        foreach (var c in e.Text)
        {
            if (!char.IsDigit(c))
            {
                e.Handled = true;
                return;
            }
        }
    }

    private async Task ConfirmCodeAsync()
    {
        if (_verificationBusy)
            return;

        if (_verificationChallengeId is not Guid challengeId)
        {
            ShowError("Сессия подтверждения не найдена. Вернитесь ко входу.");
            return;
        }

        var code = (CodeBox.Text ?? string.Empty).Trim();
        if (code.Length != 6 || !Regex.IsMatch(code, @"^\d{6}$"))
        {
            ShowError("Введите 6-значный код из Telegram.");
            CodeBox.Focus();
            return;
        }

        _verificationBusy = true;
        SetUIEnabled(false);

        try
        {
            var result = await _authService.ConfirmTelegram(challengeId, code);

            if (!result.Success)
            {
                ShowError(GetVerificationErrorMessage(result));
                return;
            }

            if (string.IsNullOrEmpty(result.Token))
            {
                ShowError("Сервер не вернул токен авторизации. Попробуйте войти заново.");
                return;
            }

            try
            {
                await _session.SaveAsync(result);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not persist the session after Telegram confirmation");
            }

            _logger.LogInformation("Telegram confirmation completed for {Login}", result.Login);
            OpenMainWindow(result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected Telegram confirmation error");
            ShowError("Не удалось подтвердить аккаунт: " + ex.Message);
        }
        finally
        {
            _verificationBusy = false;

            // The window is closed after a successful confirmation; re-enabling the
            // hidden panel is harmless and keeps the error path usable.
            if (VerifyPanel.IsVisible)
                SetUIEnabled(true);
        }
    }

    private async void ResendButton_OnClick(object? sender, RoutedEventArgs e) => await ResendAsync();

    private async Task ResendAsync()
    {
        if (_verificationBusy || _verificationChallengeId is not Guid challengeId)
            return;

        _verificationBusy = true;
        SetUIEnabled(false);

        try
        {
            var result = await _authService.ResendTelegram(challengeId);

            if (!result.Success)
            {
                ShowError(GetVerificationErrorMessage(result));

                if (result.RetryAfterSeconds is > 0)
                    StartResendCooldown(result.RetryAfterSeconds.Value);

                return;
            }

            if (result.ChallengeId is not Guid newChallengeId ||
                newChallengeId == Guid.Empty ||
                string.IsNullOrWhiteSpace(result.BotLink))
            {
                ShowError("Сервер не вернул новую ссылку. Попробуйте позже.");
                return;
            }

            _verificationChallengeId = newChallengeId;
            _verificationBotLink = result.BotLink;
            _verificationExpiresAt = result.ExpiresAt;

            UpdateVerificationQr();
            BotLinkLabel.Text = TelegramLink.FormatBotName(result.BotLink);
            UpdateVerificationHint();
            CodeBox.Text = string.Empty;
            CodeBox.Focus();

            ShowSuccess("Ссылка обновлена.");
            StartResendCooldown(60);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected Telegram resend error");
            ShowError("Не удалось обновить ссылку: " + ex.Message);
        }
        finally
        {
            _verificationBusy = false;
            if (VerifyPanel.IsVisible)
                SetUIEnabled(true);
        }
    }

    private void StartResendCooldown(int seconds)
    {
        if (seconds <= 0)
            seconds = 1;

        _resendCooldownCts?.Cancel();
        _resendCooldownCts?.Dispose();
        _resendCooldownCts = new CancellationTokenSource();
        _resendCooldownActive = true;

        _ = RunResendCooldownAsync(seconds, _resendCooldownCts.Token);
    }

    private async Task RunResendCooldownAsync(int seconds, CancellationToken ct)
    {
        try
        {
            for (var remaining = seconds; remaining > 0; remaining--)
            {
                ResendButton.IsEnabled = false;
                ResendButton.Content = $"Повторить через {remaining} с";
                await Task.Delay(1000, ct);
            }
        }
        catch (OperationCanceledException)
        {
            // A new challenge or a panel switch superseded this countdown.
        }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                _resendCooldownActive = false;
                ResendButton.IsEnabled = VerifyPanel.IsVisible && !_verificationBusy;
                ResendButton.Content = "Отправить ссылку заново";
            }
        }
    }

    private void BackToLoginButton_OnClick(object? sender, RoutedEventArgs e)
    {
        _resendCooldownCts?.Cancel();
        _resendCooldownActive = false;
        ResendButton.Content = "Отправить ссылку заново";
        ResendButton.IsEnabled = true;

        _verificationChallengeId = null;
        _verificationBotLink = null;
        _verificationExpiresAt = null;
        CodeBox.Text = string.Empty;
        ClearVerificationQr();

        VerifyPanel.IsVisible = false;
        RegPanel.IsVisible = false;
        LogPanel.IsVisible = true;
        AuthCard.Width = LoginCardWidth;

        SetUIEnabled(true);
        LogBox.Focus();
    }

    private static string GetVerificationErrorMessage(LoginResult result)
    {
        return result.ErrorCode switch
        {
            "INVALID_CODE" when result.RemainingAttempts is int attempts =>
                $"Неверный код. Осталось попыток: {attempts}.",
            "INVALID_CODE" => "Неверный код. Проверьте цифры и попробуйте снова.",
            "CODE_NOT_ISSUED" => "Код ещё не выдан. Откройте ссылку в Telegram и нажмите Start.",
            "CODE_EXPIRED" => "Срок действия кода истёк. Запросите новую ссылку.",
            "CHALLENGE_NOT_FOUND" => "Ссылка не найдена. Запросите новую.",
            "CHALLENGE_EXPIRED" => "Ссылка устарела. Запросите новую.",
            "CHALLENGE_ALREADY_USED" => "Этот код уже использован. Войдите в аккаунт.",
            "USER_NOT_FOUND" => "Аккаунт не найден. Зарегистрируйтесь заново.",
            "TOO_MANY_ATTEMPTS" => "Слишком много попыток. Запросите новую ссылку.",
            "INVALID_REQUEST" => "Некорректный запрос. Попробуйте ещё раз.",
            "INTERNAL_ERROR" => "Ошибка сервера. Попробуйте позже.",
            "TELEGRAM_ALREADY_LINKED" => "Этот Telegram уже привязан к другому аккаунту.",
            "ACCOUNT_ALREADY_LINKED" => "К аккаунту уже привязан Telegram.",
            "RESEND_COOLDOWN" when result.RetryAfterSeconds is int seconds =>
                $"Ссылку можно запросить через {seconds} с.",
            "RESEND_COOLDOWN" => "Ссылку можно запросить чуть позже.",
            "TELEGRAM_BOT_DISABLED" => "Подтверждение через Telegram временно недоступно.",
            "ACCOUNT_BANNED" => "Аккаунт заблокирован.",
            _ => string.IsNullOrWhiteSpace(result.ErrorMessage)
                ? "Не удалось подтвердить аккаунт. Попробуйте ещё раз."
                : result.ErrorMessage
        };
    }

    private async Task LoadUserSettings()
    {
        var loaded = await ProfileManager.Load();
        if (loaded.SaveUser)
        {
            SaveUserBox.IsChecked = true;
            LogBox.Text = loaded.Username;
        }
    }

    private async void SaveUserBox_OnChecked(object? sender, RoutedEventArgs e)
    {
        var profile = await ProfileManager.Load();

        if (SaveUserBox.IsChecked == true)
        {
            var username = LogBox.Text;

            if (!string.IsNullOrEmpty(username))
            {
                profile.Username = username;
                profile.SaveUser = true;
                await profile.Save();
            }
        }
        else
        {
            profile.SaveUser = false;
            profile.Username = string.Empty;
            await profile.Save();
        }
    }

    private void LoginButton_OnClick(object? sender, RoutedEventArgs? e)
    {
        ClearVerificationQr();
        VerifyPanel.IsVisible = false;
        RegPanel.IsVisible = false;
        LogPanel.IsVisible = true;
        AuthCard.Width = LoginCardWidth;

        // Move focus off the hidden toggle button so its focus adorner is not left behind.
        LogBox.Focus();
    }

    private void Registration_OnClick(object? sender, RoutedEventArgs e)
    {
        ClearVerificationQr();
        VerifyPanel.IsVisible = false;
        RegPanel.IsVisible = true;
        LogPanel.IsVisible = false;
        AuthCard.Width = LoginCardWidth;

        RegLogBox.Focus();
    }

    private void UpdateVerificationQr()
    {
        ClearVerificationQr();
        if (!TelegramQr.TryCreate(_verificationBotLink, out var qr) || qr == null)
            return;

        using var stream = new MemoryStream(qr.Png);
        QrImage.Source = new Bitmap(stream);
        QrImage.IsVisible = true;
        QrUnavailableText.IsVisible = false;
    }

    private void ClearVerificationQr()
    {
        var previous = QrImage.Source as Bitmap;
        QrImage.Source = null;
        previous?.Dispose();
        QrImage.IsVisible = false;
        QrUnavailableText.IsVisible = true;
    }

    private async void ShowError(string? msg)
    {
        if (MainToast != null)
        {
            await MainToast.ShowMessage(msg ?? "Неизвестная ошибка", isError: true);
        }
    }

    private async void ShowSuccess(string msg)
    {
        if (MainToast != null)
        {
            await MainToast.ShowMessage(msg, isError: false);
        }
    }

    private void OnUpdateStatusChanged(object? sender, LauncherUpdateStatus status)
    {
        if (status.State != LauncherUpdateState.Ready)
            return;

        Dispatcher.UIThread.Post(() => ShowSuccess(status.Message));
    }

    private void SetUIEnabled(bool enabled)
    {
        AuthButton.IsEnabled = enabled;
        RegButton.IsEnabled = enabled;
        LoginButton.IsEnabled = enabled;
        Registration.IsEnabled = enabled;
        ConfirmCodeButton.IsEnabled = enabled;
        OpenTelegramButton.IsEnabled = enabled;
        CopyCommandButton.IsEnabled = enabled &&
                                      !string.IsNullOrWhiteSpace(
                                          TelegramLink.BuildManualCommand(_verificationBotLink));
        BackToLoginButton.IsEnabled = enabled;
        CodeBox.IsEnabled = enabled;
        ShowPassToggle.IsEnabled = enabled;
        ShowRegPassToggle.IsEnabled = enabled;
        ShowConfPassToggle.IsEnabled = enabled;
        ResendButton.IsEnabled = enabled && !_resendCooldownActive;
    }

    private void ShowPassToggle_OnClick(object? sender, RoutedEventArgs e)
        => PassBox.RevealPassword = ShowPassToggle.IsChecked == true;

    private void ShowRegPassToggle_OnClick(object? sender, RoutedEventArgs e)
        => RegPassBox.RevealPassword = ShowRegPassToggle.IsChecked == true;

    private void ShowConfPassToggle_OnClick(object? sender, RoutedEventArgs e)
        => ConfPassBox.RevealPassword = ShowConfPassToggle.IsChecked == true;

    protected override void OnClosed(EventArgs e)
    {
        _updateService.StatusChanged -= OnUpdateStatusChanged;
        _resendCooldownCts?.Cancel();
        _resendCooldownCts?.Dispose();
        _resendCooldownCts = null;
        ClearVerificationQr();
        base.OnClosed(e);
    }
}
