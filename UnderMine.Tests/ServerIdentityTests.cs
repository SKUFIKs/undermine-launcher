using System.Text.Json;
using UnderMine.Models;
using Xunit;

namespace UnderMine.Tests
{
    public class ServerIdentityTests
    {
        private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

        [Fact]
        public void DeserializesServerIdentityFromListAndConfig()
        {
            const string json = """
            {
              "id": "7",
              "serverName": "UnderMine Create",
              "gameVersion": "1.21.1",
              "loaderType": "fabric",
              "ipAddress": "127.0.0.1:25565",
              "serverPublicKey": "top-level-key",
              "serverKeyFingerprint": "top-level-fp",
              "config": {
                "loaderVersion": "0.19.3",
                "serverPublicKey": "config-key",
                "serverKeyFingerprint": "config-fp"
              }
            }
            """;

            var server = JsonSerializer.Deserialize<ServerList>(json, WebJson);

            Assert.NotNull(server);
            Assert.Equal("top-level-key", server!.ServerPublicKey);
            Assert.Equal("top-level-fp", server.ServerKeyFingerprint);
            Assert.Equal("config-key", server.Config?.ServerPublicKey);
            Assert.Equal("config-fp", server.Config?.ServerKeyFingerprint);
        }

        [Fact]
        public void LegacyServerPayloadWithoutIdentityStillDeserializes()
        {
            const string json = """
            {
              "id": "8",
              "serverName": "Legacy",
              "gameVersion": "1.21.1",
              "loaderType": "fabric",
              "ipAddress": "127.0.0.1:25566",
              "config": { "loaderVersion": "0.19.3" }
            }
            """;

            var server = JsonSerializer.Deserialize<ServerList>(json, WebJson);

            Assert.NotNull(server);
            Assert.Null(server!.ServerPublicKey);
            Assert.Null(server.ServerKeyFingerprint);
            Assert.Null(server.Config?.ServerPublicKey);
            Assert.Null(server.Config?.ServerKeyFingerprint);
        }
    }
}
