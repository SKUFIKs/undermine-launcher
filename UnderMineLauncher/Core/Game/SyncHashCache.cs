using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace UnderMine.Core.Game
{
    /// <summary>
    /// Per-instance cache of SHA-256 hashes for local game files. Hashing tens of thousands of
    /// tiny files (scripts, assets, configs) on every launch is expensive; as long as the file's
    /// size and last-write time are unchanged, the cached hash can be trusted instead of reading
    /// the whole file again. Any touch/replace changes the stat and forces a fresh hash check.
    /// </summary>
    public sealed class SyncHashCache
    {
        public const string RelativePath = ".undermine/sync-cache.json";
        private const int FormatVersion = 1;

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        private readonly ConcurrentDictionary<string, Entry> _entries =
            new(StringComparer.OrdinalIgnoreCase);

        public int Count => _entries.Count;

        public bool IsDirty { get; private set; }

        public static string GetPath(string instancePath)
            => Path.Combine(instancePath, ".undermine", "sync-cache.json");

        public static SyncHashCache Load(string instancePath, ILogger? logger = null)
        {
            var cache = new SyncHashCache();
            try
            {
                var path = GetPath(instancePath);
                if (!File.Exists(path))
                    return cache;

                var document = JsonSerializer.Deserialize<CacheDocument>(File.ReadAllText(path), JsonOptions);
                if (document == null || document.Version != FormatVersion || document.Files == null)
                    return cache;

                foreach (var pair in document.Files)
                {
                    if (string.IsNullOrWhiteSpace(pair.Key) ||
                        pair.Value == null ||
                        string.IsNullOrWhiteSpace(pair.Value.Sha256))
                    {
                        continue;
                    }

                    cache._entries[pair.Key] = pair.Value;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
            {
                logger?.LogDebug(ex, "Ignoring unreadable sync hash cache in {InstancePath}", instancePath);
            }

            return cache;
        }

        public bool IsUpToDate(string relativePath, long size, long lastWriteUtcTicks, string expectedSha256)
        {
            if (string.IsNullOrEmpty(expectedSha256))
                return true;

            if (!_entries.TryGetValue(relativePath, out var entry))
                return false;

            return entry.Size == size &&
                   entry.LastWriteUtcTicks == lastWriteUtcTicks &&
                   string.Equals(entry.Sha256, expectedSha256, StringComparison.OrdinalIgnoreCase);
        }

        public bool TryGet(string relativePath, long size, long lastWriteUtcTicks, out string sha256)
        {
            if (_entries.TryGetValue(relativePath, out var entry) &&
                entry.Size == size &&
                entry.LastWriteUtcTicks == lastWriteUtcTicks &&
                !string.IsNullOrEmpty(entry.Sha256))
            {
                sha256 = entry.Sha256;
                return true;
            }

            sha256 = string.Empty;
            return false;
        }

        public void Set(string relativePath, long size, long lastWriteUtcTicks, string sha256)
        {
            if (string.IsNullOrWhiteSpace(relativePath) || string.IsNullOrEmpty(sha256))
                return;

            if (_entries.TryGetValue(relativePath, out var existing) &&
                existing.Size == size &&
                existing.LastWriteUtcTicks == lastWriteUtcTicks &&
                string.Equals(existing.Sha256, sha256, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _entries[relativePath] = new Entry
            {
                Size = size,
                LastWriteUtcTicks = lastWriteUtcTicks,
                Sha256 = sha256
            };
            IsDirty = true;
        }

        public void Remove(string relativePath)
        {
            if (_entries.TryRemove(relativePath, out _))
                IsDirty = true;
        }

        public void Save(string instancePath, ILogger? logger = null)
        {
            if (!IsDirty)
                return;

            try
            {
                var path = GetPath(instancePath);
                var directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);

                var document = new CacheDocument
                {
                    Version = FormatVersion,
                    Files = _entries
                        .OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
                        .ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase)
                };

                var tempPath = path + ".tmp";
                File.WriteAllText(tempPath, JsonSerializer.Serialize(document, JsonOptions));
                File.Move(tempPath, path, overwrite: true);
                IsDirty = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                logger?.LogWarning(ex, "Could not save sync hash cache in {InstancePath}", instancePath);
            }
        }

        private sealed class CacheDocument
        {
            public int Version { get; set; }
            public Dictionary<string, Entry>? Files { get; set; }
        }

        public sealed class Entry
        {
            public long Size { get; set; }
            public long LastWriteUtcTicks { get; set; }
            public string Sha256 { get; set; } = string.Empty;
        }
    }
}
