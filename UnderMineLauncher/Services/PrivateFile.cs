using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace UnderMine.Services;

/// <summary>
/// Writes application-owned files atomically with owner-only permissions on Unix.
/// The temporary file is created with the restrictive mode before any secret bytes
/// are written, and it is removed if the write or rename fails.
/// </summary>
internal static class PrivateFile
{
    private const UnixFileMode UserOnlyFileMode =
        UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private const UnixFileMode UserOnlyDirectoryMode =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    public static async Task WriteAllTextAtomicallyAsync(string path, string content)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(directory, UserOnlyDirectoryMode);
        }

        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            Options = FileOptions.Asynchronous
        };

        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UserOnlyFileMode;

        try
        {
            await using (var stream = new FileStream(temp, options))
            {
                await using var writer = new StreamWriter(
                    stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                await writer.WriteAsync(content);
            }

            File.Move(temp, path, overwrite: true);

            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(path, UserOnlyFileMode);
        }
        catch
        {
            try
            {
                if (File.Exists(temp))
                    File.Delete(temp);
            }
            catch
            {
                // Best effort cleanup; preserve the original failure.
            }

            throw;
        }
    }
}
