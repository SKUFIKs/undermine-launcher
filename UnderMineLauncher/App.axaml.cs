using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using System;
using System.Net.Http;
using UnderMine.IU;
using UnderMine.Core.Network;
using UnderMine.Core.Game;
using UnderMine.Models;
using UnderMine.Services;
using Microsoft.Extensions.DependencyInjection;

namespace UnderMine;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        RequestedThemeVariant = ThemeVariant.Dark;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            Dispatcher.UIThread.UnhandledException += OnDispatcherUnhandledException;
            desktop.MainWindow = Program.Services.GetRequiredService<AuthWindow>();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static void OnDispatcherUnhandledException(object? sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // Cancellation is a normal control-flow signal; do not turn it into a crash dialog.
        if (e.Exception is OperationCanceledException)
        {
            e.Handled = true;
            return;
        }

        try
        {
            // Avoid a cascade of report files if the UI keeps throwing while the dialog is open.
            if (CrashWindow.IsOpen)
            {
                e.Handled = true;
                return;
            }

            var report = CrashReporter.CreateReport(e.Exception, "Необработанная ошибка интерфейса");

            ReportBundle? bundle = null;
            try
            {
                var reportService = Program.Services.GetService<ReportService>();
                bundle = reportService?.CreateLauncherBundle(
                    report.ReportPath, report.Context, report.Details);
            }
            catch
            {
                // The crash window must still appear even if the report bundle cannot be built.
            }

            e.Handled = true;
            CrashWindow.ShowReport(report with { Bundle = bundle });
        }
        catch
        {
            // Keep e.Handled = false so the AppDomain handler shows the native fallback.
        }
    }
}
