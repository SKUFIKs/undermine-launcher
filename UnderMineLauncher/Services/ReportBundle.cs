using System;
using System.Collections.Generic;
using System.IO;

namespace UnderMine.Services;

/// <summary>
/// Files and metadata for one crash report. Only paths are stored here; the contents are read,
/// scrubbed and truncated by <see cref="ReportService"/> right before the upload.
/// A launcher-only report sends the launcher log (with the local crash report appended);
/// a Minecraft report additionally sends debug.log, the newest crash report and latest.log.
/// </summary>
public sealed class ReportBundle
{
    public string Kind { get; init; } = "launcher";
    public string Title { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;

    public string? LauncherVersion { get; init; }
    public string? MinecraftVersion { get; init; }
    public string? Loader { get; init; }
    public string? ServerName { get; init; }

    public string? LauncherLogPath { get; init; }
    public string? LauncherCrashPath { get; init; }
    public string? MinecraftDebugPath { get; init; }
    public string? MinecraftCrashPath { get; init; }
    public string? MinecraftLatestPath { get; init; }

    public bool HasLauncherLog => Exists(LauncherLogPath);
    public bool HasLauncherCrash => Exists(LauncherCrashPath);
    public bool HasMinecraftDebug => Exists(MinecraftDebugPath);
    public bool HasMinecraftCrash => Exists(MinecraftCrashPath);
    public bool HasMinecraftLatest => Exists(MinecraftLatestPath);

    public bool HasMinecraftFiles => HasMinecraftDebug || HasMinecraftCrash || HasMinecraftLatest;

    /// <summary>The public endpoint also enforces these rules; this is only a UI guard.</summary>
    public bool CanUpload =>
        HasLauncherLog && (Kind == "launcher" || HasMinecraftFiles);

    public IReadOnlyList<string> DescribeFiles()
    {
        var files = new List<string>();

        if (HasLauncherLog)
            files.Add(HasLauncherCrash
                ? "Лог лаунчера + краш-репорт лаунчера"
                : "Лог лаунчера");

        if (HasMinecraftDebug) files.Add("Minecraft debug.log");
        if (HasMinecraftCrash) files.Add("Minecraft crash report");
        if (HasMinecraftLatest) files.Add("Minecraft latest.log");

        return files;
    }

    private static bool Exists(string? path) =>
        !string.IsNullOrWhiteSpace(path) && File.Exists(path);
}
