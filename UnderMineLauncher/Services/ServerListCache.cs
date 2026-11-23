using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using UnderMine.Models;

namespace UnderMine.Services;

/// <summary>
/// Small on-disk cache of the last successfully fetched server list. It lets the launcher show
/// the server picker (and use the cached manifest) when the API is temporarily unreachable.
/// </summary>
public sealed class ServerListCache
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

    private readonly string _path;

    public ServerListCache()
    {
        var storage = new SystemService().GetStorageDirectory().Value;
        Directory.CreateDirectory(storage);
        _path = Path.Combine(storage, "servers.json");
    }

    public async Task SaveAsync(IEnumerable<ServerList> servers)
    {
        try
        {
            var json = JsonSerializer.Serialize(servers, Options);
            var temp = _path + ".tmp";
            await File.WriteAllTextAsync(temp, json);
            File.Move(temp, _path, overwrite: true);
        }
        catch
        {
            // Caching is best effort.
        }
    }

    public async Task<List<ServerList>?> LoadAsync()
    {
        try
        {
            if (!File.Exists(_path))
                return null;

            var json = await File.ReadAllTextAsync(_path);
            return JsonSerializer.Deserialize<List<ServerList>>(json, Options);
        }
        catch
        {
            return null;
        }
    }
}
