using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using UnderMine.Models;
using UnderMine.Services;

namespace UnderMine.Core.Game
{
    /// <summary>
    /// Locates a Java runtime able to run a build. Resolution order:
    /// user-configured path -> bundled instance runtime -> system Java -> API download.
    /// The API serves a cached Temurin JRE archive; the launcher verifies its SHA-256 before
    /// extracting it.
    /// </summary>
    public class JavaRuntimeService
    {
        private static readonly TimeSpan ProcessVersionTimeout = TimeSpan.FromSeconds(10);
        private static readonly Regex JavaVersionRegex = new(
            @"^[ \t]*(?:openjdk|java)\s+version\s+""(?<version>[^""]+)""",
            RegexOptions.IgnoreCase | RegexOptions.Multiline |
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        // Archive downloads are tens of megabytes; use a finite overall timeout while
        // still allowing the caller to cancel immediately.
        private static readonly HttpClient ApiClient = CreateApiClient();
        private static readonly ConcurrentDictionary<string, int> VersionCache =
            new(StringComparer.OrdinalIgnoreCase);
        private static readonly object SystemJavaCacheLock = new();
        private static IReadOnlyList<string>? _systemJavaCache;

        private readonly ProgressService _reporter;
        private readonly ContextData _contextData;
        private readonly ILogger<JavaRuntimeService> _logger;

        public JavaRuntimeService(
            ProgressService reporter,
            ContextData contextData,
            ILogger<JavaRuntimeService> logger)
        {
            _reporter = reporter;
            _contextData = contextData;
            _logger = logger;
        }

        /// <summary>
        /// Resolves a Java executable with at least <paramref name="requiredMajor"/>.
        /// Returns null when nothing suitable is available.
        /// </summary>
        public async Task<string?> ResolveJavaAsync(
            string? preferredPath,
            string launcherRoot,
            int requiredMajor,
            string? authToken,
            CancellationToken ct)
        {
            // 1. User-configured executable.
            if (!string.IsNullOrWhiteSpace(preferredPath) && File.Exists(preferredPath))
            {
                var major = await GetMajorVersionAsync(preferredPath, ct).ConfigureAwait(false);
                if (major <= 0 || major >= requiredMajor)
                    return preferredPath;

                _reporter.Log($"[Java] Configured Java {major} is older than required {requiredMajor}; ignoring {preferredPath}", "WARN");
            }

            // 2. Runtime already provisioned next to the launcher data.
            var runtimeRoot = Path.Combine(launcherRoot, "runtime");
            if (Directory.Exists(runtimeRoot))
            {
                var (bundled, bundledMajor) = await PickBestJavaAsync(
                    EnumerateJavaExecutables(runtimeRoot), requiredMajor, ct).ConfigureAwait(false);
                if (bundled != null)
                {
                    _reporter.Log($"[Java] Using bundled runtime (Java {bundledMajor}): {bundled}");
                    return bundled;
                }
            }

            // 3. System Java (JAVA_HOME, PATH, well-known install roots).
            var (systemJava, systemMajor) = await PickBestJavaAsync(
                FindSystemJava(), requiredMajor, ct).ConfigureAwait(false);
            if (systemJava != null)
            {
                _reporter.Log($"[Java] Using system Java (Java {systemMajor}): {systemJava}");
                return systemJava;
            }

            // 4. Download from our API (it caches the Temurin archive server-side).
            if (string.IsNullOrWhiteSpace(authToken))
            {
                _reporter.Log("[Java] No session token available; cannot download Java from the API.", "ERROR");
                return null;
            }

            _reporter.Log($"[Java] No Java {requiredMajor}+ found, downloading JRE {requiredMajor} from the API...");
            return await DownloadFromApiAsync(launcherRoot, requiredMajor, authToken, ct);
        }

        /// <summary>Reads the major version of a java executable ("21", "8", ...). 0 when unknown.</summary>
        public static int GetMajorVersion(string javaExe)
            => GetMajorVersionAsync(javaExe).GetAwaiter().GetResult();

        /// <summary>
        /// Async version-aware probe. Waiting for the child process is cancellable and capped
        /// so a broken java binary cannot freeze the launcher or be mistaken
        /// for a user cancellation.
        /// </summary>
        public static async Task<int> GetMajorVersionAsync(
            string javaExe,
            CancellationToken ct = default)
        {
            if (VersionCache.TryGetValue(javaExe, out var cached))
                return cached;

            Process? process = null;
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = javaExe,
                    Arguments = "-version",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                process = Process.Start(psi);
                if (process == null) return 0;

                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(ProcessVersionTimeout);

                // Drain both pipes while the process runs; a full pipe can otherwise deadlock
                // the child before it exits and before the timeout is reached.
                var stdout = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
                var stderr = process.StandardError.ReadToEndAsync(timeoutCts.Token);
                await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);

                // `java -version` prints to stderr on all JDKs.
                var output = await stderr.ConfigureAwait(false) + await stdout.ConfigureAwait(false);
                var version = ParseMajorVersion(output);

                if (version > 0)
                    VersionCache[javaExe] = version;

                return version;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                return 0;
            }
            finally
            {
                if (process != null)
                {
                    try
                    {
                        if (!process.HasExited)
                            process.Kill(entireProcessTree: true);
                    }
                    catch
                    {
                        // Best effort: the probe result is already unknown.
                    }

                    process.Dispose();
                }
            }
        }

        /// <summary>Parses a major version out of `java -version` output.</summary>
        public static int ParseMajorVersion(string output)
        {
            if (string.IsNullOrEmpty(output)) return 0;

            var match = JavaVersionRegex.Match(output);
            if (!match.Success) return 0;

            var version = match.Groups["version"].Value;
            var parts = version.Split('.', '_', '-', '+');
            if (parts.Length == 0 || !int.TryParse(parts[0], out var major)) return 0;

            // Legacy "1.8.0_402" -> 8
            if (major == 1 && parts.Length > 1 && int.TryParse(parts[1], out var legacy))
                return legacy;

            return major;
        }

        /// <summary>
        /// Returns the executable whose major version is the smallest value &gt;= <paramref name="requiredMajor"/>
        /// (the closest match), or null when none qualifies. Preferring the closest match keeps a build
        /// on the Java major version it targets (e.g. 21) instead of an arbitrary newer one (e.g. 25).
        /// </summary>
        private static async Task<(string? Path, int Major)> PickBestJavaAsync(
            IEnumerable<string> executables,
            int requiredMajor,
            CancellationToken ct)
        {
            string? best = null;
            var bestMajor = int.MaxValue;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var exe in executables)
            {
                ct.ThrowIfCancellationRequested();
                if (!seen.Add(exe)) continue;

                var major = await GetMajorVersionAsync(exe, ct).ConfigureAwait(false);
                if (major < requiredMajor) continue;

                if (major == requiredMajor)
                    return (exe, major);

                if (major < bestMajor)
                {
                    best = exe;
                    bestMajor = major;
                }
            }

            return (best, bestMajor == int.MaxValue ? 0 : bestMajor);
        }

        private static IEnumerable<string> EnumerateJavaExecutables(string root)
        {
            string[] names = OperatingSystem.IsWindows()
                ? new[] { "java.exe" }
                : new[] { "java" };

            if (!Directory.Exists(root))
                yield break;

            var pending = new Stack<string>();
            pending.Push(root);

            while (pending.Count > 0)
            {
                var directory = pending.Pop();

                string[] files;
                try { files = Directory.GetFiles(directory); }
                catch { files = Array.Empty<string>(); }

                foreach (var file in files)
                {
                    if (names.Contains(Path.GetFileName(file), StringComparer.OrdinalIgnoreCase))
                        yield return file;
                }

                string[] subdirectories;
                try { subdirectories = Directory.GetDirectories(directory); }
                catch { continue; }

                foreach (var subdirectory in subdirectories)
                {
                    try
                    {
                        // Do not follow junctions/symlinks: they can loop or point outside
                        // the runtime directory and are never provisioned by the launcher.
                        if ((File.GetAttributes(subdirectory) & FileAttributes.ReparsePoint) != 0)
                            continue;

                        pending.Push(subdirectory);
                    }
                    catch
                    {
                        // Skip a directory that disappeared or is inaccessible.
                    }
                }
            }
        }

        private static IEnumerable<string> FindSystemJava()
        {
            lock (SystemJavaCacheLock)
            {
                if (_systemJavaCache != null)
                    return _systemJavaCache;
            }

            var candidates = new List<string>();

            var javaHome = NormalizeEnvironmentPath(Environment.GetEnvironmentVariable("JAVA_HOME"));
            if (!string.IsNullOrEmpty(javaHome))
            {
                candidates.Add(Path.Combine(javaHome, "bin", "java.exe"));
                candidates.Add(Path.Combine(javaHome, "bin", "java"));
            }

            var path = Environment.GetEnvironmentVariable("PATH");
            if (!string.IsNullOrEmpty(path))
            {
                foreach (var rawDir in path.Split(Path.PathSeparator))
                {
                    var dir = NormalizeEnvironmentPath(rawDir);
                    if (string.IsNullOrEmpty(dir)) continue;

                    candidates.Add(Path.Combine(dir, "java.exe"));
                    candidates.Add(Path.Combine(dir, "java"));
                }
            }

            if (OperatingSystem.IsWindows())
            {
                foreach (var programFiles in new[]
                         {
                             Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                             Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
                         })
                {
                    if (string.IsNullOrEmpty(programFiles)) continue;

                    foreach (var vendor in new[]
                             {
                                 "Java", "Eclipse Adoptium", "AdoptOpenJDK", "Microsoft",
                                 "Amazon Corretto", "Zulu", "BellSoft", "IBM", "Semeru", "Oracle"
                             })
                    {
                        foreach (var dir in SafeDirectories(Path.Combine(programFiles, vendor)))
                        {
                            candidates.Add(Path.Combine(dir, "bin", "java.exe"));

                            // Some vendor layouts add another directory below the vendor root.
                            foreach (var nested in SafeDirectories(dir))
                                candidates.Add(Path.Combine(nested, "bin", "java.exe"));
                        }
                    }
                }
            }
            else
            {
                foreach (var jvm in SafeDirectories("/usr/lib/jvm"))
                    candidates.Add(Path.Combine(jvm, "bin", "java"));

                if (OperatingSystem.IsMacOS())
                {
                    foreach (var jdk in SafeDirectories("/Library/Java/JavaVirtualMachines"))
                        candidates.Add(Path.Combine(jdk, "Contents", "Home", "bin", "java"));
                }
            }

            var resolved = candidates
                .Where(File.Exists)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            lock (SystemJavaCacheLock)
            {
                _systemJavaCache = resolved;
            }

            return resolved;
        }

        private static string NormalizeEnvironmentPath(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return string.Empty;

            return Environment.ExpandEnvironmentVariables(path.Trim().Trim('"')).Trim();
        }

        private static IEnumerable<string> SafeDirectories(string root)
        {
            try
            {
                return Directory.Exists(root)
                    ? Directory.GetDirectories(root)
                    : Array.Empty<string>();
            }
            catch
            {
                return Enumerable.Empty<string>();
            }
        }

        private async Task<string?> DownloadFromApiAsync(
            string launcherRoot,
            int major,
            string authToken,
            CancellationToken ct)
        {
            var runtimeRoot = Path.Combine(launcherRoot, "runtime");
            Directory.CreateDirectory(runtimeRoot);

            var targetDir = Path.Combine(runtimeRoot, $"jre-{major}");

            // Reuse an already downloaded runtime if it is complete.
            if (Directory.Exists(targetDir))
            {
                var existing = EnumerateJavaExecutables(targetDir).FirstOrDefault();
                if (existing != null && await GetMajorVersionAsync(existing, ct).ConfigureAwait(false) >= major)
                    return existing;
            }

            var (os, arch) = GetApiPlatform();
            var archivePath = Path.Combine(
                runtimeRoot, $"jre-{major}-{Guid.NewGuid():N}.archive");

            try
            {
                // The first request may make the API download and verify a ~50 MB archive.
                await _reporter.ReportAsync("java", 0.05, "Preparing Java runtime on the server...");
                var descriptor = await GetRuntimeDescriptorAsync(major, os, arch, authToken, ct);

                _reporter.Log(
                    $"[Java] Downloading {descriptor.FileName} ({FormatMb(descriptor.SizeBytes)}) from the API...");

                await DownloadArchiveAsync(descriptor, authToken, archivePath, ct);

                await _reporter.ReportAsync("java", 0.9, "Verifying Java archive...");
                var actualHash = await ComputeSha256Async(archivePath, ct);
                if (!string.Equals(actualHash, descriptor.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("Java archive checksum mismatch.");
                }

                await _reporter.ReportAsync("java", 0.95, "Extracting Java runtime...");

                var tempDir = Path.Combine(runtimeRoot, $"jre-{major}-extract");
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
                Directory.CreateDirectory(tempDir);

                if (descriptor.FileName.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase))
                {
                    await using var file = File.OpenRead(archivePath);
                    await using var gzip = new GZipStream(file, CompressionMode.Decompress);
                    TarFile.ExtractToDirectory(gzip, tempDir, overwriteFiles: true);
                }
                else
                {
                    ZipFile.ExtractToDirectory(archivePath, tempDir, overwriteFiles: true);
                }

                // Temurin archives wrap everything in a single top-level directory.
                var top = Directory.EnumerateDirectories(tempDir).FirstOrDefault()
                          ?? throw new InvalidOperationException("Unexpected JRE archive layout");

                if (Directory.Exists(targetDir)) Directory.Delete(targetDir, true);
                Directory.Move(top, targetDir);
                Directory.Delete(tempDir, true);

                var javaExe = EnumerateJavaExecutables(targetDir).FirstOrDefault();
                if (javaExe == null)
                    throw new InvalidOperationException("Java executable not found in downloaded JRE");

                _reporter.Log($"[Java] JRE {major} installed: {javaExe}");
                return javaExe;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to download/install Java {Major} from the API", major);
                _reporter.Log($"[Java] Failed to install Java {major}: {ex.Message}", "ERROR");
                return null;
            }
            finally
            {
                try { if (File.Exists(archivePath)) File.Delete(archivePath); } catch { }
            }
        }

        private async Task<JavaRuntimeDescriptor> GetRuntimeDescriptorAsync(
            int major,
            string os,
            string arch,
            string authToken,
            CancellationToken ct)
        {
            var baseUrl = _contextData.BaseUrl?.TrimEnd('/')
                          ?? throw new InvalidOperationException("API base URL is not configured.");

            var endpoint = _contextData.JavaRuntimeEndpoint;
            if (!endpoint.StartsWith('/'))
                endpoint = "/" + endpoint;

            var url = $"{baseUrl}{endpoint}/{major}" +
                      $"?os={Uri.EscapeDataString(os)}&arch={Uri.EscapeDataString(arch)}";

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", authToken);

            using var response = await ApiClient.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
                throw await CreateApiErrorAsync(response, ct);

            var descriptor = await response.Content.ReadFromJsonAsync<JavaRuntimeDescriptor>(cancellationToken: ct);
            if (descriptor == null ||
                descriptor.Major != major ||
                !string.Equals(descriptor.Os, os, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(descriptor.Arch, arch, StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(descriptor.FileName) ||
                string.IsNullOrWhiteSpace(descriptor.DownloadUrl) ||
                descriptor.SizeBytes <= 0 ||
                !IsValidSha256(descriptor.Sha256))
            {
                throw new InvalidOperationException("The API returned an invalid Java runtime descriptor.");
            }

            return descriptor;
        }

        private async Task DownloadArchiveAsync(
            JavaRuntimeDescriptor descriptor,
            string authToken,
            string path,
            CancellationToken ct)
        {
            var url = ResolveDownloadUrl(descriptor.DownloadUrl);

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", authToken);

            using var response = await ApiClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode)
                throw await CreateApiErrorAsync(response, ct);

            var total = descriptor.SizeBytes;
            await using var source = await response.Content.ReadAsStreamAsync(ct);
            await using var target = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

            var buffer = new byte[81920];
            long readTotal = 0;
            int read;

            while ((read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), ct)) > 0)
            {
                readTotal += read;
                if (readTotal > descriptor.SizeBytes)
                {
                    throw new InvalidDataException(
                        $"Java archive exceeded the declared size of {descriptor.SizeBytes} bytes.");
                }

                await target.WriteAsync(buffer.AsMemory(0, read), ct);

                if (total > 0)
                {
                    await _reporter.ReportAsync(
                        "java",
                        Math.Clamp((double)readTotal / total * 0.85, 0, 0.85),
                        $"Downloading Java {FormatMb(readTotal)}/{FormatMb(total)}");
                }
            }

            if (readTotal != descriptor.SizeBytes)
            {
                throw new InvalidDataException(
                    $"Java archive size mismatch: expected {descriptor.SizeBytes} bytes, got {readTotal}.");
            }
        }

        private static async Task<string> ComputeSha256Async(string path, CancellationToken ct)
        {
            await using var stream = File.OpenRead(path);
            var hash = await SHA256.HashDataAsync(stream, ct);
            return Convert.ToHexString(hash).ToLowerInvariant();
        }

        private string ResolveDownloadUrl(string downloadUrl)
        {
            if (Uri.TryCreate(downloadUrl, UriKind.Absolute, out var absolute))
            {
                if (absolute.Scheme != Uri.UriSchemeHttp && absolute.Scheme != Uri.UriSchemeHttps)
                    throw new InvalidOperationException("The Java download URL must use HTTP(S).");

                // Never forward the bearer token to a host other than the configured API.
                if (!Uri.TryCreate(_contextData.BaseUrl, UriKind.Absolute, out var apiUri) ||
                    !string.Equals(absolute.Scheme, apiUri.Scheme, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(absolute.Host, apiUri.Host, StringComparison.OrdinalIgnoreCase) ||
                    absolute.Port != apiUri.Port)
                {
                    throw new InvalidOperationException(
                        "The Java download URL points outside the configured API.");
                }

                return absolute.ToString();
            }

            var baseUrl = _contextData.BaseUrl?.TrimEnd('/')
                          ?? throw new InvalidOperationException("API base URL is not configured.");

            return baseUrl + (downloadUrl.StartsWith('/') ? downloadUrl : "/" + downloadUrl);
        }

        private static async Task<HttpRequestException> CreateApiErrorAsync(
            HttpResponseMessage response,
            CancellationToken ct)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            if (body.Length > 1000)
                body = body[..1000];

            return new HttpRequestException(
                $"Java API returned HTTP {(int)response.StatusCode}: {body}",
                null,
                response.StatusCode);
        }

        private static string FormatMb(long bytes) => $"{bytes / 1048576.0:0.0} MB";

        private static bool IsValidSha256(string? value)
            => !string.IsNullOrWhiteSpace(value) &&
               value.Length == 64 &&
               value.All(char.IsAsciiHexDigit);

        private static HttpClient CreateApiClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
            var version = string.IsNullOrWhiteSpace(ThisAssembly.Git.BaseTag)
                ? "dev"
                : ThisAssembly.Git.BaseTag;

            client.DefaultRequestHeaders.TryAddWithoutValidation("X-Launcher-Version", version);
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"UnderMineLauncher/{version}");
            return client;
        }

        private static (string Os, string Arch) GetApiPlatform()
        {
            var os = OperatingSystem.IsWindows() ? "windows"
                : OperatingSystem.IsMacOS() ? "mac"
                : "linux";

            var arch = RuntimeInformation.OSArchitecture switch
            {
                Architecture.Arm64 => "aarch64",
                Architecture.Arm => "arm",
                Architecture.X86 => "x32",
                _ => "x64"
            };

            return (os, arch);
        }
    }
}
