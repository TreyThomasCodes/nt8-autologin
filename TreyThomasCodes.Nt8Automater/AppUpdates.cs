/*
 * SPDX-FileCopyrightText: © 2026 Trey Thomas <trey@treythomas.codes>
 *
 * SPDX-License-Identifier: MPL-2.0
 */

using Velopack;
using Velopack.Sources;

namespace TreyThomasCodes.Nt8Automater;

/// <summary>What the update banner should offer.</summary>
public abstract record UpdateOffer(string Version)
{
    /// <summary>A newer release is on GitHub; nothing has been downloaded.</summary>
    public sealed record Available(string Version, UpdateInfo Info) : UpdateOffer(Version);

    /// <summary>An update was downloaded earlier but not applied (e.g. the restart failed).</summary>
    public sealed record ReadyToApply(string Version, VelopackAsset Asset) : UpdateOffer(Version);
}

/// <summary>
/// Checks GitHub Releases for a newer version and installs it, but only when the user clicks: never on its own,
/// because an unattended update on a trading VPS could break things nobody is there to notice. Only works in an
/// installed copy (Setup.exe or the portable zip); development builds never check. Beta versions (GitHub pre-releases,
/// tags like v2.1.0-beta.1) are offered only to testers who opt in (<see cref="Settings.AppSettings.BetaUpdates"/>).
/// </summary>
public static class AppUpdates
{
    const string RepoUrl = "https://github.com/TreyThomasCodes/nt8-autologin";

    /// <summary>This copy's version, e.g. "2.1.0" (without the build's commit), or null for a local development build.</summary>
    public static string? CurrentVersion { get; } = ReadCurrentVersion();

    /// <summary>Set when this process was started right after installing an update: the version it updated to.</summary>
    public static string? JustUpdatedTo { get; set; }

    static string? ReadCurrentVersion()
    {
        var informational = typeof(AppUpdates).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion;
        var version = informational?.Split('+')[0];
        return string.IsNullOrEmpty(version) || version.StartsWith("0.0.0", StringComparison.Ordinal) ? null : version;
    }

    /// <summary>The page describing a release, for "What's new".</summary>
    public static string ReleasePage(string version) => $"{RepoUrl}/releases/tag/v{version}";

    static UpdateManager? CreateManager(bool beta)
    {
        try
        {
            // Pre-releases (tags like v2.1.0-beta.1) are offered only with beta updates on. Turning them off never
            // downgrades: a tester stays on their beta until a newer regular version comes out (2.1.0 > 2.1.0-beta.1).
            // To test updates locally, temporarily use a SimpleFileSource on a folder holding two `vpk pack` outputs:
            // GitHub can't serve unpublished versions.
            var manager = new UpdateManager(new GithubSource(RepoUrl, accessToken: null, prerelease: beta));
            return manager.IsInstalled ? manager : null;
        }
        catch (Exception ex)
        {
            Log.FileOnly($"Update check unavailable: {ex.Message}");
            return null;
        }
    }

    /// <summary>What to offer, or null if up to date, not installed, or GitHub couldn't be reached.</summary>
    public static async Task<UpdateOffer?> CheckAsync(bool beta)
    {
        var manager = CreateManager(beta);
        if (manager is null)
            return null;
        try
        {
            // A beta downloaded before beta updates were turned off isn't offered any more.
            if (manager.UpdatePendingRestart is { } pending && (beta || !pending.Version.IsPrerelease))
                return new UpdateOffer.ReadyToApply(pending.Version.ToString(), pending);

            var info = await manager.CheckForUpdatesAsync();
            return info is null ? null : new UpdateOffer.Available(info.TargetFullRelease.Version.ToString(), info);
        }
        catch (Exception ex)
        {
            // Offline, GitHub down, rate-limited: just don't offer anything this time.
            Log.FileOnly($"Update check failed: {ex.Message}");
            return null;
        }
    }

    /// <summary>Downloads the update if needed, then closes the app, installs it and starts the new version.</summary>
    public static async Task InstallAndRestartAsync(UpdateOffer offer, bool beta, Action<int> progress)
    {
        var manager = CreateManager(beta) ?? throw new InvalidOperationException("This copy of NT8 Automater wasn't installed, so it can't update itself.");
        var asset = offer switch
        {
            UpdateOffer.ReadyToApply ready => ready.Asset,
            UpdateOffer.Available available => await Download(manager, available.Info, progress),
            _ => throw new ArgumentOutOfRangeException(nameof(offer)),
        };
        manager.ApplyUpdatesAndRestart(asset);
    }

    static async Task<VelopackAsset> Download(UpdateManager manager, UpdateInfo info, Action<int> progress)
    {
        await manager.DownloadUpdatesAsync(info, progress);
        return info.TargetFullRelease;
    }
}
