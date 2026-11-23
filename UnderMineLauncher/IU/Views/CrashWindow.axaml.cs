using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using UnderMine.Services;

namespace UnderMine.IU;

/// <summary>
/// In-app crash dialog. Shown for exceptions that were caught by the Avalonia dispatcher, so
/// the process can stay alive and the user can copy the report or open the log folder.
/// </summary>
public partial class CrashWindow : Window
{
    private static CrashWindow? _current;
    private readonly CrashReportInfo _report;
    private readonly ReportBundle? _bundle;
    private bool _sending;

    /// <summary>True while a crash dialog is already on screen.</summary>
    public static bool IsOpen => _current != null;

    public CrashWindow(CrashReportInfo report)
    {
        InitializeComponent();

        _report = report;
        ContextText.Text = report.Context;
        SummaryText.Text = report.Summary;
        ReportPathBox.Text = string.IsNullOrWhiteSpace(report.ReportPath)
            ? "Не удалось сохранить файл отчёта. Полные детали доступны ниже."
            : report.ReportPath;
        DetailsBox.Text = report.Details;
        OpenFolderButton.IsEnabled = !string.IsNullOrWhiteSpace(report.ReportPath);

        _bundle = report.Bundle;
        if (_bundle is { CanUpload: true })
        {
            SendPanel.IsVisible = true;
            BundleFilesText.Text = string.Join("\n", _bundle.DescribeFiles());
        }

        Closed += (_, _) =>
        {
            if (ReferenceEquals(_current, this))
                _current = null;
        };
    }

    /// <summary>
    /// Shows the crash window on the UI thread. Safe to call from any thread; falls back to a
    /// native dialog if the window cannot be created.
    /// </summary>
    public static void ShowReport(CrashReportInfo report)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => ShowReport(report));
            return;
        }

        if (_current != null)
        {
            _current.Activate();
            return;
        }

        try
        {
            var window = new CrashWindow(report);
            _current = window;
            window.Show();
            window.Activate();
        }
        catch
        {
            _current = null;
            CrashReporter.ReportFatal(report.Exception, report.Context);
        }
    }

    private async void CopyButton_OnClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var text = _report.Details;
            if (!string.IsNullOrWhiteSpace(_report.ReportPath))
                text += $"\nReport file: {_report.ReportPath}";

            var clipboard = Clipboard;
            if (clipboard == null)
                return;

            await clipboard.SetTextAsync(text);
            CopyButton.Content = "Скопировано";
            await Task.Delay(1500);
            CopyButton.Content = "Скопировать";
        }
        catch
        {
            CopyButton.Content = "Не удалось скопировать";
        }
    }

    private void OpenFolderButton_OnClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var reportPath = _report.ReportPath;

            if (OperatingSystem.IsWindows() && File.Exists(reportPath))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{reportPath}\"")
                {
                    UseShellExecute = true
                });
                return;
            }

            var directory = string.IsNullOrWhiteSpace(reportPath)
                ? CrashReporter.LogDirectory
                : Path.GetDirectoryName(reportPath);

            if (!string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = directory,
                    UseShellExecute = true
                });
            }
        }
        catch
        {
            // Opening Explorer is a convenience; the path is still visible in the dialog.
        }
    }

    private void ConsentCheckBox_OnChanged(object? sender, RoutedEventArgs e)
    {
        SendButton.IsEnabled = _bundle is { CanUpload: true }
                               && ConsentCheckBox.IsChecked == true
                               && !_sending;
    }

    private async void SendButton_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_bundle is not { CanUpload: true } || ConsentCheckBox.IsChecked != true)
            return;

        _sending = true;
        SendButton.IsEnabled = false;
        SendStatusText.Text = "Отправка...";

        try
        {
            var service = Program.Services.GetRequiredService<ReportService>();
            var result = await service.UploadAsync(_bundle, consent: true);

            SendStatusText.Text = result.Success
                ? "Отчёт отправлен. Спасибо!"
                : $"Не удалось отправить: {result.Message}";

            if (result.Success)
            {
                ConsentCheckBox.IsEnabled = false;
                SendButton.Content = "Отправлено";
            }
        }
        catch (Exception ex)
        {
            SendStatusText.Text = "Ошибка отправки: " + ex.Message;
        }
        finally
        {
            _sending = false;
            if (SendButton.Content is not "Отправлено")
                SendButton.IsEnabled = ConsentCheckBox.IsChecked == true;
        }
    }

    private void ContinueButton_OnClick(object? sender, RoutedEventArgs e) => Close();

    private void CloseButton_OnClick(object? sender, RoutedEventArgs e) => Close();

    private void ExitButton_OnClick(object? sender, RoutedEventArgs e)
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown(1);
            return;
        }

        Environment.Exit(1);
    }

    private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            this.BeginMoveDrag(e);
    }
}
