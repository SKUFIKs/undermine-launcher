using System.Text.Json;
using UnderMine.Models;
using Xunit;

namespace UnderMine.Tests
{
    public class BuildManifestBundleTests
    {
        [Fact]
        public void DeserializesBundleMetadataAndFileReferences()
        {
            const string json = """
            {
              "buildId": "abc",
              "files": [
                {
                  "path": "assets/objects/aa/abc",
                  "sha256": "deadbeef",
                  "size": 123,
                  "policy": "FORCE_SYNC",
                  "url": "https://cdn/builds/abc/assets/objects/aa/abc",
                  "bundleId": "bundle-0001",
                  "bundleEntry": "assets/objects/aa/abc"
                }
              ],
              "bundles": [
                {
                  "id": "bundle-0001",
                  "url": "https://cdn/builds/abc/bundles/bundle-0001.zip",
                  "sha256": "cafebabe",
                  "size": 456,
                  "uncompressedSize": 123,
                  "fileCount": 1
                }
              ]
            }
            """;

            var manifest = JsonSerializer.Deserialize<BuildManifest>(json);

            Assert.NotNull(manifest);
            Assert.Single(manifest!.Files);
            Assert.Equal("bundle-0001", manifest.Files[0].BundleId);
            Assert.Equal("assets/objects/aa/abc", manifest.Files[0].BundleEntry);
            Assert.Single(manifest.Bundles);
            Assert.Equal(456, manifest.Bundles[0].Size);
            Assert.Equal(1, manifest.Bundles[0].FileCount);
        }

        [Fact]
        public void OldManifestWithoutBundlesHasEmptyList()
        {
            const string json = """
            { "buildId": "abc", "files": [] }
            """;

            var manifest = JsonSerializer.Deserialize<BuildManifest>(json);

            Assert.NotNull(manifest);
            Assert.Empty(manifest!.Bundles);
        }
    }
}
