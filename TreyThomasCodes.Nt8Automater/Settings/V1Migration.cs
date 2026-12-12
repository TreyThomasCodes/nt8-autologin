/*
 * SPDX-FileCopyrightText: © 2026 Trey Thomas <trey@treythomas.codes>
 *
 * SPDX-License-Identifier: MPL-2.0
 */

namespace TreyThomasCodes.Nt8Automater.Settings;

public sealed class MigrationReport
{
    /// <summary>Things that were done, in plain English.</summary>
    public List<string> Done { get; } = [];

    /// <summary>Things the user still needs to do themselves, in plain English.</summary>
    public List<string> ToDo { get; } = [];
}

/// <summary>
/// Moves a v1 setup (NT8A_* environment variables, with the password in plain text) into
/// Credential Manager and settings.json, then removes the variables where this app is allowed to.
/// </summary>
public static class V1Migration
{
    static readonly string[] VariableNames = ["NT8A_USER", "NT8A_PASS", "NT8A_PATH", "NT8A_LIVE", "NT8A_CONN_DELAY"];

    /// <summary>True when v1 variables are visible to this process and migration hasn't been done yet.</summary>
    public static bool IsNeeded =>
        !AppSettings.Load().V1MigrationDone
        && VariableNames.Any(n => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(n)));

    public static MigrationReport Migrate()
    {
        var report = new MigrationReport();

        // --- Settings: only take the v1 values if nothing has been saved in the window yet ---
        var settingsExisted = AppSettings.Exists;
        var settings = AppSettings.Load();
        if (!settingsExisted)
        {
            if (EnvironmentSettings.Path is { } path)
                settings.NinjaTraderPath = path;

            // v1 turned on every strategy; keep doing that until the user chooses otherwise.
            settings.Strategies = StrategySelection.All;

            // In v1, leaving NT8A_LIVE out meant multi-provider mode.
            if (EnvironmentSettings.Live is null)
                settings.Mode = TradingMode.MultiProvider;
            else if (EnvironmentSettings.Live is { } live)
            {
                try { settings.Mode = EnvironmentSettings.ParseTradingMode(live); }
                catch (AutomationException)
                {
                    report.ToDo.Add($"The old trading mode setting (\"{live}\") wasn't recognized. Check \"Trading mode\" and click Save.");
                }
            }

            if (EnvironmentSettings.ConnDelay is { } delay)
            {
                if (int.TryParse(delay, out var seconds) && seconds is >= 0 and <= AppSettings.MaxConnectionDelaySeconds)
                    settings.ConnectionDelaySeconds = seconds;
                else
                    report.ToDo.Add($"The old wait-after-login setting (\"{delay}\") wasn't a valid number. Check \"Wait after login\" and click Save.");
            }
        }

        // --- Login: move it to Credential Manager unless one is already saved there ---
        NinjaTraderCredentials? saved = null;
        try { saved = CredentialStore.Read(); }
        catch { /* unreadable: treat as missing and overwrite */ }

        if (saved is null)
        {
            if (EnvironmentSettings.User is { } user && EnvironmentSettings.Password is { } pass)
            {
                CredentialStore.Write(new NinjaTraderCredentials(user, pass));
                report.Done.Add("Your username and password were moved to Windows Credential Manager.");
            }
            else if (EnvironmentSettings.User is not null || EnvironmentSettings.Password is not null)
            {
                report.ToDo.Add("Only part of your login was found. Enter your username and password and click Save.");
            }
        }

        settings.V1MigrationDone = true;
        settings.Save();
        report.Done.Add("Your other settings were saved.");

        // --- Remove the old variables ---
        var removed = new List<string>();
        var systemWide = new List<string>();
        var fromLauncher = new List<string>();
        foreach (var name in VariableNames)
        {
            if (Environment.GetEnvironmentVariable(name) is null)
                continue;

            var inUser = Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.User) is not null;
            var inMachine = Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.Machine) is not null;

            if (inUser)
            {
                try
                {
                    Environment.SetEnvironmentVariable(name, null, EnvironmentVariableTarget.User);
                    removed.Add(name);
                }
                catch (Exception ex)
                {
                    Log.FileOnly($"Couldn't remove user variable {name}: {ex}");
                    systemWide.Add(name); // report it as needing manual removal
                    continue;
                }
            }

            if (inMachine)
                systemWide.Add(name);
            else if (!inUser)
                fromLauncher.Add(name);
            else
                Environment.SetEnvironmentVariable(name, null); // gone for good, so stop using it in this session too
        }

        if (removed.Count > 0)
            report.Done.Add($"The old settings were removed from Windows ({string.Join(", ", removed)}).");

        var passwordStillExposed = systemWide.Contains("NT8A_PASS") || fromLauncher.Contains("NT8A_PASS")
            ? " Until it's removed, your password is still stored in plain text."
            : "";

        if (systemWide.Count > 0)
            report.ToDo.Add(
                $"Some old settings are set for everyone on this computer, and only an administrator can remove them: {string.Join(", ", systemWide)}. " +
                "Remove them under System Properties → Environment Variables → System variables, or ask whoever set up this computer." +
                passwordStillExposed);

        if (fromLauncher.Count > 0)
            report.ToDo.Add(
                $"Some old settings come from whatever started NT8 Automater (such as a script or scheduled task), so they can't be removed from here: {string.Join(", ", fromLauncher)}. " +
                "Remove them from that script or task." +
                passwordStillExposed);

        return report;
    }
}
