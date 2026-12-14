using Avalonia;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;
using System;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using UnderMine.Core.Network;
using UnderMine.Core.Game;
using UnderMine.Models;
using UnderMine.Services;
using Velopack;
using DotNetEnv;

namespace UnderMine;

class Program
{
    public static IHost? Host { get; private set; }
    public static IServiceProvider Services => Host?.Services ?? throw new InvalidOperationException("Host not initialized");

    [STAThread]
    public static void Main(string[] args)
    {
        // Velopack hooks (install/update/uninstall) must run before any application code.
        // A downloaded update is applied automatically on the next normal launch; the
        // running process itself is never restarted by the background updater.
        VelopackApp.Build().SetAutoApplyOnStartup(true).Run();

        // Load .env next to the executable first; fall back to the current directory for
        // development (dotnet run from the repository root).
        var envPath = Path.Combine(AppContext.BaseDirectory, ".env");
        if (File.Exists(envPath))
            DotNetEnv.Env.Load(envPath);
        else
            DotNetEnv.Env.Load();

        // Configure Serilog. Always write under the per-user storage directory: the install
        // directory may be read-only (Program Files) and logs must survive updates.
        var logDirectory = Path.Combine(
            new SystemService().GetStorageDirectory().Value, "logs");
        Directory.CreateDirectory(logDirectory);

        // One complete log file per launcher run: easy to find and safe to attach to a bug report.
        var sessionLogDirectory = Path.Combine(
            new SystemService().GetStorageDirectory().Value, "launcher-logs");
        Directory.CreateDirectory(sessionLogDirectory);
        ProgressService.CleanupSessionLogs(sessionLogDirectory);

        var sessionLogFile = Path.Combine(
            sessionLogDirectory, $"{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.log");
        ProgressService.ConfigureSessionLog(sessionLogDirectory, sessionLogFile);

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft", Serilog.Events.LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}")
            .WriteTo.File(
                path: Path.Combine(logDirectory, "launcher-.log"),
                outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}",
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 7,
                fileSizeLimitBytes: 10 * 1024 * 1024,
                rollOnFileSizeLimit: true,
                flushToDiskInterval: TimeSpan.FromSeconds(1))
            .WriteTo.File(
                path: sessionLogFile,
                outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}",
                flushToDiskInterval: TimeSpan.FromSeconds(1))
            .CreateLogger();

        CrashReporter.Initialize(logDirectory);

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            var exception = e.ExceptionObject as Exception;
            CrashReporter.ReportFatal(exception, exception == null
                ? $"Необработанное исключение: {e.ExceptionObject}"
                : "Необработанное исключение");

            // The process is going down: make sure the fatal entry reached the log file.
            Log.CloseAndFlush();
        };

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error(e.Exception, "Unobserved task exception");
            e.SetObserved();
        };

        try
        {
            Log.Information("Starting UnderMine Launcher");

            // Build DI container. Configuration comes exclusively from .env / process
            // environment; appsettings.json is intentionally not loaded.
            var host = Microsoft.Extensions.Hosting.Host.CreateDefaultBuilder(args)
                .UseSerilog()
                .ConfigureAppConfiguration((_, configuration) =>
                {
                    configuration.Sources.Clear();
                    configuration.AddEnvironmentVariables();
                })
                .ConfigureServices((context, services) =>
                {
                    // Configuration
                    services.Configure<ContextData>(context.Configuration.GetSection("Api"));
                    services.AddSingleton(sp => sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<ContextData>>().Value);

                    services.Configure<LauncherUpdateOptions>(context.Configuration.GetSection("Update"));
                    services.AddSingleton(sp => sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<LauncherUpdateOptions>>().Value);

                    // HTTP Client
                    services.AddSingleton<HttpClient>(sp =>
                    {
                        var contextData = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<ContextData>>().Value;
                        var client = new HttpClient
                        {
                            BaseAddress = new Uri(contextData.BaseUrl),
                            Timeout = TimeSpan.FromSeconds(30)
                        };

                        var launcherVersion = string.IsNullOrWhiteSpace(ThisAssembly.Git.BaseTag)
                            ? "dev"
                            : ThisAssembly.Git.BaseTag;
                        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Launcher-Version", launcherVersion);
                        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"UnderMineLauncher/{launcherVersion}");

                        return client;
                    });

                    // Services
                    services.AddSingleton<SystemService>();
                    services.AddSingleton<ProgressService>();
                    services.AddSingleton<UpdateService>();
                    services.AddSingleton<ProfileManager>();
                    services.AddSingleton<SessionStore>();
                    services.AddSingleton<ServerListCache>();
                    services.AddSingleton<AuthService>();
                    services.AddSingleton<UserClient>();
                    services.AddSingleton<ClientSyncService>();
                    services.AddSingleton<ProcessLauncher>();
                    services.AddSingleton<JavaRuntimeService>();
                    services.AddSingleton<InstallGame>();
                    services.AddSingleton<ReportService>();
                    services.AddTransient<UnderMine.IU.AuthWindow>();
                    services.AddLogging();
                })
                .Build();

            Host = host;

            // Fail fast instead of silently talking to the placeholder API URL when
            // the installer is missing its .env file.
            var contextData = host.Services.GetRequiredService<ContextData>();
            if (string.IsNullOrWhiteSpace(contextData.BaseUrl) ||
                contextData.BaseUrl.Contains("example.com", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "API base URL is not configured. Put a .env file next to UnderMineLauncher.exe " +
                    "with API__BaseUrl=... (see .env.debug / .env.release).");
            }

            // Start the background update check after the host is fully configured. It
            // downloads only; the pending package is applied by Velopack on next launch.
            host.Services.GetRequiredService<UpdateService>().Start();

            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            CrashReporter.ReportFatal(ex, "Приложение аварийно завершилось при запуске");
        }
        finally
        {
            Log.CloseAndFlush();
        }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
