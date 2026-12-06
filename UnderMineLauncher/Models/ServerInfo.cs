namespace UnderMine.Models;

public record ServerList(
    string Id,
    string ServerName,
    string GameVersion,
    string LoaderType,
    string IPAddress,
    ServerConfig? Config);

// The API only exposes the loader build for the server; installer/mod/shaders links were removed.
public record ServerConfig(
    string LoaderVersion);
