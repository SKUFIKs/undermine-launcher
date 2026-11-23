using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Extensions.Logging;

namespace UnderMine.Core.Game
{
    /// <summary>A server as it appears in Minecraft's multiplayer list.</summary>
    public sealed record GameServerEntry(string Name, string Address);

    /// <summary>
    /// Maintains the selected launcher server in the instance's <c>servers.dat</c>. Minecraft
    /// reads that file for the multiplayer list, so writing it before launch makes the server
    /// show up in-game without manual setup. Existing entries are preserved.
    /// </summary>
    public static class GameServerList
    {
        public const string FileName = "servers.dat";

        private const string ServersKey = "servers";
        private const string NameKey = "name";
        private const string AddressKey = "ip";
        private const string HiddenKey = "hidden";

        /// <summary>
        /// Adds or updates the server in <c>servers.dat</c>. Best effort: a failed write must not
        /// prevent the game from launching, so errors are logged and reported as <c>false</c>.
        /// </summary>
        public static bool EnsureServer(
            string instancePath,
            string serverName,
            string serverAddress,
            ILogger? logger = null)
        {
            if (string.IsNullOrWhiteSpace(instancePath) ||
                string.IsNullOrWhiteSpace(serverName) ||
                string.IsNullOrWhiteSpace(serverAddress))
            {
                return false;
            }

            var name = serverName.Trim();
            var address = serverAddress.Trim();

            try
            {
                Directory.CreateDirectory(instancePath);
                var path = Path.Combine(instancePath, FileName);
                var root = LoadOrCreate(path, logger);

                var servers = GetOrCreateServers(root);
                var entry = FindEntry(servers, name, address);
                if (entry == null)
                {
                    entry = new NbtCompound();
                    // Put the launcher's server first; existing entries keep their relative order.
                    servers.Items.Insert(0, entry);
                }

                entry.Set(NameKey, new NbtString(name));
                entry.Set(AddressKey, new NbtString(address));
                // Make sure a previously hidden entry is visible in the in-game list.
                entry.Set(HiddenKey, new NbtByte(0));

                WriteAtomically(path, Nbt.Write(root));
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                logger?.LogWarning(ex, "Could not update {FileName} for {ServerName}", FileName, name);
                return false;
            }
        }

        /// <summary>
        /// Reads the server entries from <c>servers.dat</c>. Used by diagnostics and tests.
        /// </summary>
        public static IReadOnlyList<GameServerEntry> ReadServers(string instancePath)
        {
            var path = Path.Combine(instancePath, FileName);
            if (!File.Exists(path))
                return Array.Empty<GameServerEntry>();

            using var stream = File.OpenRead(path);
            var root = Nbt.Read(stream);
            if (root.Get(ServersKey) is not NbtList list)
                return Array.Empty<GameServerEntry>();

            return list.Items
                .OfType<NbtCompound>()
                .Select(entry => new GameServerEntry(
                    GetString(entry, NameKey) ?? string.Empty,
                    GetString(entry, AddressKey) ?? string.Empty))
                .Where(entry => entry.Address.Length > 0)
                .ToList();
        }

        private static NbtCompound LoadOrCreate(string path, ILogger? logger)
        {
            if (!File.Exists(path) || new FileInfo(path).Length == 0)
                return new NbtCompound();

            try
            {
                using var stream = File.OpenRead(path);
                return Nbt.Read(stream);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                // Keep the original so the player can recover it manually, then start clean.
                logger?.LogWarning(ex, "{FileName} is unreadable; rebuilding it", FileName);
                try { File.Copy(path, path + ".bak", overwrite: true); } catch { /* best effort */ }
                return new NbtCompound();
            }
        }

        private static NbtList GetOrCreateServers(NbtCompound root)
        {
            if (root.Get(ServersKey) is NbtList existing && existing.ElementType == NbtTag.TCompound)
                return existing;

            var servers = new NbtList(NbtTag.TCompound);
            root.Set(ServersKey, servers);
            return servers;
        }

        private static NbtCompound? FindEntry(NbtList servers, string name, string address)
        {
            var entries = servers.Items.OfType<NbtCompound>().ToList();

            // The address identifies a server; if it exists under another name, rename it.
            var byAddress = entries.FirstOrDefault(entry =>
                string.Equals(GetString(entry, AddressKey), address, StringComparison.OrdinalIgnoreCase));
            if (byAddress != null)
                return byAddress;

            // Otherwise reuse a previous entry for the same launcher server (its IP may have changed).
            return entries.FirstOrDefault(entry =>
                string.Equals(GetString(entry, NameKey), name, StringComparison.OrdinalIgnoreCase));
        }

        private static string? GetString(NbtCompound compound, string key)
            => (compound.Get(key) as NbtString)?.Value;

        private static void WriteAtomically(string path, byte[] bytes)
        {
            var temp = path + ".tmp";
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, overwrite: true);
        }
    }
}
