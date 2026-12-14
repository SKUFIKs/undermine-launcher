namespace UnderMine.Services;

/// <summary>
/// Settings for the Velopack update channel. Values can be overridden with
/// <c>Update__Enabled</c>, <c>Update__RepositoryUrl</c>, <c>Update__Prerelease</c>,
/// <c>Update__InitialDelaySeconds</c> and <c>Update__CheckIntervalMinutes</c>.
/// </summary>
public sealed class LauncherUpdateOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary>Public GitHub repository that hosts the Velopack release assets.</summary>
    public string RepositoryUrl { get; set; } = "https://github.com/SKUFIKs/undermine-launcher";

    /// <summary>
    /// Null means "detect from the build tag": debug/dev/beta builds read GitHub
    /// pre-releases, stable builds read normal releases.
    /// </summary>
    public bool? Prerelease { get; set; }

    public int InitialDelaySeconds { get; set; } = 12;

    public int CheckIntervalMinutes { get; set; } = 360;
}
