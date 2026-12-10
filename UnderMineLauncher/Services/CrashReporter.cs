using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Serilog;

namespace UnderMine.Services;

/// <summary>Everything the crash window needs to display and export.</summary>
public sealed record CrashReportInfo(
    string Context,
    Exception? Exception,
    string ReportPath,
    string Details,
    ReportBundle? Bundle = null)
{
    public string Summary => Exception is null
        ? Context
        : $"{Exception.GetType().Name}: {Exception.Message}";
}

/// <summary>
/// Last-resort crash reporting. This type must not depend on Avalonia or the DI container:
/// it is called when the UI may already be unusable or when the process is terminating.
/// </summary>
public static class CrashReporter
{
    private const uint MbIconError = 0x00000010;
    private const uint MbOk = 0x00000000;
    private const uint MbTopMost = 0x00040000;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBox(IntPtr hWnd, string text, string caption, uint type);

    public static string LogDirectory { get; private set; } = string.Empty;

    public static void Initialize(string logDirectory)
    {
        LogDirectory = logDirectory;
    }

    /// <summary>
    /// Writes a crash report next to the rolling logs and shows a native dialog. Used for
    /// process-terminating failures, where an Avalonia window can no longer be trusted.
    /// </summary>
    public static string ReportFatal(Exception? exception, string context)
    {
        var report = CreateReport(exception, context);
        ShowNativeDialog(report);
        return report.ReportPath;
    }

    /// <summary>
    /// Writes the report file and returns its details without showing any UI. The caller decides
    /// whether to show the in-app crash window or a native dialog.
    /// </summary>
    public static CrashReportInfo CreateReport(Exception? exception, string context)
    {
        var details = BuildDetails(exception, context);
        var reportPath = WriteReport(details, context);

        try
        {
            Log.Fatal(exception, "Crash: {Context}", context);
        }
        catch
        {
            // Logging is best effort while the process is going down.
        }

        return new CrashReportInfo(context, exception, reportPath, details);
    }

    private static string BuildDetails(Exception? exception, string context)
    {
        var text = new StringBuilder()
            .AppendLine($"Time: {DateTimeOffset.Now:O}")
            .AppendLine($"Launcher: {ThisAssembly.Git.BaseTag}")
            .AppendLine($"OS: {Environment.OSVersion}")
            .AppendLine($"Runtime: {RuntimeInformation.FrameworkDescription}")
            .AppendLine($"Context: {context}")
            .AppendLine()
            .AppendLine(exception?.ToString() ?? "No exception object was provided.");

        return text.ToString();
    }

    private static string WriteReport(string details, string context)
    {
        try
        {
            if (string.IsNullOrEmpty(LogDirectory))
            {
                LogDirectory = Path.Combine(
                    new SystemService().GetStorageDirectory().Value, "logs");
            }

            Directory.CreateDirectory(LogDirectory);

            var path = Path.Combine(
                LogDirectory,
                $"crash-{DateTime.Now:yyyyMMdd-HHmmssfff}.log");

            File.WriteAllText(path, details, Encoding.UTF8);
            return path;
        }
        catch (Exception ex)
        {
            try
            {
                Log.Error(ex, "Could not write the crash report for {Context}", context);
            }
            catch
            {
                // Nothing else we can do.
            }

            return string.Empty;
        }
    }

    private static void ShowNativeDialog(CrashReportInfo report)
    {
        var message = new StringBuilder()
            .AppendLine("Лаунчер UnderMine аварийно завершился.")
            .AppendLine()
            .AppendLine(report.Context);

        if (report.Exception != null)
        {
            message.AppendLine()
                .AppendLine($"{report.Exception.GetType().Name}: {report.Exception.Message}");
        }

        if (!string.IsNullOrEmpty(report.ReportPath))
        {
            message.AppendLine()
                .AppendLine("Полный отчёт сохранён:")
                .AppendLine(report.ReportPath);
        }

        message.AppendLine()
            .AppendLine("Приложите этот файл при описании проблемы.");

        try
        {
            if (OperatingSystem.IsWindows())
            {
                MessageBox(IntPtr.Zero, message.ToString(), "UnderMine Launcher",
                    MbIconError | MbOk | MbTopMost);
            }
            else
            {
                Console.Error.WriteLine($"[UnderMine Launcher] {message}");
            }
        }
        catch
        {
            // Never throw from the crash reporter.
        }
    }
}
