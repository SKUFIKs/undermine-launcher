using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using UnderMine.Models;

namespace UnderMine.Services;

public sealed class SessionData
{
    public string Token { get; set; } = string.Empty;
    public long UserId { get; set; }
    public string Login { get; set; } = string.Empty;
}

/// <summary>
/// Persists the JWT between launcher starts so the user does not have to sign in every time.
/// The file lives in the per-user storage directory; on Unix its permissions are narrowed to
/// the current user. The token is still revocable server-side (token_version/password change).
/// </summary>
public sealed class SessionStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

    private readonly string _path;

    public SessionStore()
    {
        var storage = new SystemService().GetStorageDirectory().Value;
        Directory.CreateDirectory(storage);
        _path = Path.Combine(storage, "session.json");
    }

    public async Task SaveAsync(LoginResult result)
    {
        if (string.IsNullOrWhiteSpace(result.Token))
        {
            Clear();
            return;
        }

        var data = new SessionData
        {
            Token = result.Token,
            UserId = result.UserId,
            Login = result.Login
        };

        var temp = _path + ".tmp";
        await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(data, Options));

        try
        {
            File.Move(temp, _path, overwrite: true);

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(_path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
        catch
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            throw;
        }
    }

    public async Task<SessionData?> LoadAsync()
    {
        try
        {
            if (!File.Exists(_path))
                return null;

            var json = await File.ReadAllTextAsync(_path);
            var data = JsonSerializer.Deserialize<SessionData>(json, Options);

            return string.IsNullOrWhiteSpace(data?.Token) ? null : data;
        }
        catch
        {
            Clear();
            return null;
        }
    }

    public void Clear()
    {
        try
        {
            if (File.Exists(_path))
                File.Delete(_path);
        }
        catch
        {
            // Best effort.
        }
    }
}
