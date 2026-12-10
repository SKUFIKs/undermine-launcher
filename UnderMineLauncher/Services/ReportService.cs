using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using UnderMine.Models;

namespace UnderMine.Services;

public sealed record ReportUploadResult(bool Success, string Message, long? ReportId = null);

/// <summary>
/// Builds and uploads crash reports. Uploads happen only after the player ticks the consent box
/// in the crash window; the method enforces the same rule on its own as a second guard.
/// All attachments are plain-text logs, capped at 8 MB each, and known token formats are
/// scrubbed before anything leaves the machine.
/// </summary>
public sealed class ReportService
{
    private const int MaxAttachmentBytes = 6 * 1024 * 1024;
    private const string ConsentVersion = "1";

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromMinutes(2)
    };

    private static readonly Regex JwtRegex = new(
        @"\beyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\b",
        RegexOptions.Compiled);

    private static readonly Regex AccessTokenArgRegex = new(
        @"(?i)(--accessToken[ =])\S+",
        RegexOptions.Compiled);

    private static readonly Regex BearerRegex = new(
        @"(?i)(Bearer\s+)[A-Za-z0-9._~+/=-]{16,}",
        RegexOptions.Compiled);

    private static readonly Regex PasswordRegex = new(
        @"(?i)(password\s*[=:]\s*)\S+",
        RegexOptions.Compiled);

    private readonly ContextData _context;
    private readonly SessionStore _session;
    private readonly ILogger<ReportService> _logger;

    public ReportService(ContextData context, SessionStore session, ILogger<ReportService> logger)
    {
        _context = context;
        _session = session;
        _logger = logger;
    }

    /// <summary>Launcher crash: session log + the locally written crash report.</summary>
    public ReportBundle CreateLauncherBundle(string? crashReportPath, string context, string details)
    {
        return new ReportBundle
        {
            Kind = "launcher",
            Title = "Launcher error",
            Summary = Truncate($"{context}\n\n{details}", 3900),
            LauncherVersion = ThisAssembly.Git.BaseTag,
            LauncherLogPath = ProgressService.SessionLogFile,
            LauncherCrashPath = crashReportPath
        };
    }

    /// <summary>
    /// Minecraft crash: launcher session log plus debug.log, the newest crash report and latest.log
    /// from the instance directory.
    /// </summary>
    public ReportBundle CreateMinecraftBundle(
        string? gameDir,
        ServerList? server,
        int exitCode,
        DateTimeOffset startedAt)
    {
        var crash = FindLatestCrashReport(gameDir, startedAt);
        var debug = ExistingPath(gameDir, "logs", "debug.log");
        var latest = ExistingPath(gameDir, "logs", "latest.log");

        var summary = new StringBuilder()
            .AppendLine($"Minecraft завершился с кодом {exitCode}.");

        if (crash != null)
        {
            summary.AppendLine();
            summary.AppendLine($"Крэш-репорт: {Path.GetFileName(crash)}");
            var head = ReadHead(crash, 40);
            if (!string.IsNullOrWhiteSpace(head))
                summary.AppendLine(head);
        }
        else
        {
            summary.AppendLine("Крэш-репорт не найден — смотрите latest.log.");
        }

        return new ReportBundle
        {
            Kind = "minecraft",
            Title = "Minecraft crashed",
            Summary = Truncate(summary.ToString(), 3900),
            LauncherVersion = ThisAssembly.Git.BaseTag,
            MinecraftVersion = server?.GameVersion,
            Loader = server?.LoaderType,
            ServerName = server?.ServerName,
            LauncherLogPath = ProgressService.SessionLogFile,
            MinecraftDebugPath = debug,
            MinecraftCrashPath = crash,
            MinecraftLatestPath = latest
        };
    }

    public string DescribeMinecraftCrash(string? gameDir, int exitCode, DateTimeOffset startedAt)
    {
        var builder = new StringBuilder()
            .AppendLine($"Minecraft завершился с кодом {exitCode}.");

        var crash = FindLatestCrashReport(gameDir, startedAt);
        if (crash != null)
        {
            builder.AppendLine()
                .AppendLine($"Крэш-репорт: {crash}")
                .AppendLine()
                .AppendLine(ReadHead(crash, 80));
        }
        else
        {
            builder.AppendLine("Крэш-репорт не найден. Проверьте latest.log в папке logs.");
        }

        return builder.ToString();
    }

    public static string? FindLatestCrashReport(string? gameDir, DateTimeOffset? startedAt = null)
    {
        if (string.IsNullOrWhiteSpace(gameDir))
            return null;

        var directory = Path.Combine(gameDir, "crash-reports");
        if (!Directory.Exists(directory))
            return null;

        try
        {
            // Five-minute slack for clock skew between the launcher and the game process.
            var threshold = startedAt?.LocalDateTime.AddMinutes(-5) ?? DateTime.MinValue;

            return Directory.EnumerateFiles(directory, "crash-*.txt")
                .Select(path => new FileInfo(path))
                .Where(info => info.LastWriteTime >= threshold)
                .OrderByDescending(info => info.LastWriteTime)
                .FirstOrDefault()?.FullName;
        }
        catch
        {
            return null;
        }
    }

    public async Task<ReportUploadResult> UploadAsync(
        ReportBundle bundle,
        bool consent,
        CancellationToken cancellationToken = default)
    {
        if (!consent)
            return new ReportUploadResult(false, "Отправка возможна только с согласия пользователя.");

        if (!bundle.CanUpload)
            return new ReportUploadResult(false, "Нет файлов, подходящих для отправки.");

        var session = await _session.LoadAsync();
        var token = session?.Token;

        var attachments = BuildAttachments(bundle, token);
        if (attachments.Count == 0)
            return new ReportUploadResult(false, "Не удалось прочитать файлы отчёта.");

        try
        {
            using var form = new MultipartFormDataContent();

            void AddText(string name, string? value)
            {
                if (!string.IsNullOrWhiteSpace(value))
                    form.Add(new StringContent(value, Encoding.UTF8), name);
            }

            AddText("kind", bundle.Kind);
            AddText("title", bundle.Title);
            AddText("summary", bundle.Summary);
            AddText("launcherVersion", bundle.LauncherVersion);
            AddText("minecraftVersion", bundle.MinecraftVersion);
            AddText("loader", bundle.Loader);
            AddText("serverName", bundle.ServerName);
            AddText("os", RuntimeInformation.OSDescription);
            AddText("deviceId", new SystemService().Scan().deviceId);
            AddText("consent", "true");
            AddText("consentVersion", ConsentVersion);

            foreach (var attachment in attachments)
            {
                var content = new ByteArrayContent(attachment.Content);
                content.Headers.ContentType = new MediaTypeHeaderValue("text/plain")
                {
                    CharSet = "utf-8"
                };
                form.Add(content, attachment.Field, attachment.FileName);
            }

            var url = new Uri(
                new Uri(_context.BaseUrl.TrimEnd('/') + "/"),
                _context.ReportsEndpoint.TrimStart('/'));

            using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = form };

            request.Headers.TryAddWithoutValidation("User-Agent", $"UnderMineLauncher/{ThisAssembly.Git.BaseTag}");
            request.Headers.TryAddWithoutValidation("X-Launcher-Version", ThisAssembly.Git.BaseTag);

            if (!string.IsNullOrWhiteSpace(token))
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            using var response = await Http.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var message = ExtractError(body) ?? $"HTTP {(int)response.StatusCode}";
                _logger.LogWarning("Report upload rejected ({Status}): {Message}", (int)response.StatusCode, message);
                return new ReportUploadResult(false, message);
            }

            long? reportId = null;
            try
            {
                using var document = JsonDocument.Parse(body);
                if (document.RootElement.TryGetProperty("id", out var id) && id.TryGetInt64(out var value))
                    reportId = value;
            }
            catch
            {
                // A successful response without a parsable body is still a successful upload.
            }

            _logger.LogInformation("Crash report uploaded successfully (id {ReportId}).", reportId);
            return new ReportUploadResult(true, "Отчёт отправлен. Спасибо!", reportId);
        }
        catch (TaskCanceledException)
        {
            return new ReportUploadResult(false, "Превышено время ожидания отправки.");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Crash report upload failed.");
            return new ReportUploadResult(false, ex.Message);
        }
    }

    private static List<ReportAttachment> BuildAttachments(ReportBundle bundle, string? sessionToken)
    {
        var attachments = new List<ReportAttachment>(4);

        var launcher = new StringBuilder();
        AppendFile(launcher, bundle.LauncherLogPath, "=== ЛОГ ЛАУНЧЕРА ===", 4 * 1024 * 1024);
        AppendFile(launcher, bundle.LauncherCrashPath, "=== КРАШ-РЕПОРТ ЛАУНЧЕРА ===", 2 * 1024 * 1024);

        if (launcher.Length > 0)
            attachments.Add(new ReportAttachment(
                "launcherLog", "launcher.log", PrepareContent(launcher.ToString(), sessionToken)));

        AddFile(attachments, bundle.MinecraftDebugPath, "minecraftDebug", "debug.log", sessionToken);
        AddFile(attachments, bundle.MinecraftCrashPath, "minecraftCrash", "crash-report.txt", sessionToken);
        AddFile(attachments, bundle.MinecraftLatestPath, "minecraftLatest", "latest.log", sessionToken);

        return attachments;
    }

    private static void AddFile(
        List<ReportAttachment> attachments,
        string? path,
        string field,
        string fileName,
        string? sessionToken)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return;

        try
        {
            var text = ReadTextTail(path, MaxAttachmentBytes);
            attachments.Add(new ReportAttachment(
                field, fileName, PrepareContent(text, sessionToken)));
        }
        catch
        {
            // A locked/oversized file must not abort the whole report.
        }
    }

    private static void AppendFile(
        StringBuilder builder,
        string? path,
        string header,
        int maxBytes)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return;

        try
        {
            builder.AppendLine(header);
            builder.AppendLine(ReadTextTail(path, maxBytes));
            builder.AppendLine();
        }
        catch
        {
            // Skip unreadable files.
        }
    }

    private static string ReadTextTail(string path, int maxBytes)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

        var truncated = stream.Length > maxBytes;
        if (truncated)
            stream.Seek(-maxBytes, SeekOrigin.End);

        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var text = reader.ReadToEnd();

        return truncated ? "[... начало файла обрезано ...]\n" + text : text;
    }

    private static byte[] PrepareContent(string text, string? sessionToken)
    {
        var scrubbed = ScrubSecrets(text, sessionToken);

        if (scrubbed.Length > MaxAttachmentBytes)
            scrubbed = "[... начало файла обрезано ...]\n" + scrubbed[^MaxAttachmentBytes..];

        return Encoding.UTF8.GetBytes(scrubbed);
    }

    public static string ScrubSecrets(string text, string? sessionToken)
    {
        if (!string.IsNullOrEmpty(sessionToken) && sessionToken.Length >= 16)
            text = text.Replace(sessionToken, "***", StringComparison.Ordinal);

        text = JwtRegex.Replace(text, "***JWT***");
        text = AccessTokenArgRegex.Replace(text, "$1***");
        text = BearerRegex.Replace(text, "$1***");
        text = PasswordRegex.Replace(text, "$1***");

        return text;
    }

    private static string? ExistingPath(string? root, params string[] parts)
    {
        if (string.IsNullOrWhiteSpace(root))
            return null;

        var path = Path.Combine(new[] { root }.Concat(parts).ToArray());
        return File.Exists(path) ? path : null;
    }

    private static string ReadHead(string path, int maxLines)
    {
        try
        {
            return string.Join("\n", File.ReadLines(path).Take(maxLines));
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string? ExtractError(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return null;

        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;

            foreach (var name in new[] { "message", "Message", "error", "Error" })
            {
                if (root.TryGetProperty(name, out var value) &&
                    value.ValueKind == JsonValueKind.String)
                {
                    var text = value.GetString();
                    if (!string.IsNullOrWhiteSpace(text))
                        return text;
                }
            }
        }
        catch
        {
            // Not JSON: show a short plain-text response as-is.
        }

        return body.Length > 300 ? body[..300] : body;
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];

    private sealed record ReportAttachment(string Field, string FileName, byte[] Content);
}
