/*
 * SPDX-FileCopyrightText: © 2026 Trey Thomas <trey@treythomas.codes>
 *
 * SPDX-License-Identifier: MPL-2.0
 */

using TreyThomasCodes.Nt8Automater.Automation;

namespace TreyThomasCodes.Nt8Automater.Settings;

/// <summary>
/// The v1 NT8A_* environment variables. In headless mode they override saved settings;
/// in the window they only pre-fill the form the first time (to migrate v1 setups).
/// </summary>
public static class EnvironmentSettings
{
    public static string? User => Get("NT8A_USER");
    public static string? Password => Get("NT8A_PASS");
    public static string? Path => Get("NT8A_PATH");
    public static string? Live => Get("NT8A_LIVE");
    public static string? ConnDelay => Get("NT8A_CONN_DELAY");

    /// <summary>True if any v1 variable is set, i.e. this looks like a v1 setup.</summary>
    public static bool AnyV1VariableSet => (User ?? Password ?? Path ?? Live ?? ConnDelay) is not null;

    /// <summary>Options for a headless run: command-line path, then environment variables, then saved settings.</summary>
    public static AutomationOptions ResolveHeadless(string? commandLinePath)
    {
        var saved = AppSettings.Load();

        string? user, pass;
        if (User is not null || Password is not null)
        {
            user = User;
            pass = Password;
        }
        else
        {
            NinjaTraderCredentials? creds;
            try { creds = CredentialStore.Read(); }
            catch (Exception ex)
            {
                throw new AutomationException(
                    "Your saved NinjaTrader login couldn't be read from Windows Credential Manager.",
                    "Open NT8 Automater, re-enter your username and password, and click Save.", ex);
            }
            user = creds?.UserName;
            pass = creds?.Password;
        }

        // Without saved settings this is a v1-style setup, which turned on every strategy.
        HashSet<StrategyKey>? chosen = null;
        if (AppSettings.Exists && saved.Strategies == StrategySelection.None)
            chosen = []; // empty: log in only
        else if (AppSettings.Exists && saved.Strategies == StrategySelection.Chosen)
        {
            if (saved.ChosenStrategies.Count == 0)
                throw new AutomationException(
                    "No strategies have been chosen to turn on.",
                    "Open NT8 Automater, tick them under \"Active Strategies\" (or choose \"None\" to only log in), and click Save.");
            chosen = saved.ChosenStrategies.ToHashSet();
        }

        return new AutomationOptions(
            commandLinePath ?? Path ?? saved.NinjaTraderPath,
            user ?? "",
            pass ?? "",
            // In v1, leaving NT8A_LIVE out meant multi-provider mode; keep that meaning until settings are saved.
            Live is { } live ? ParseTradingMode(live) : AppSettings.Exists ? saved.Mode : TradingMode.MultiProvider,
            ConnDelay is { } delay ? ParseConnDelay(delay) : saved.ConnectionDelaySeconds,
            chosen);
    }

    public static TradingMode ParseTradingMode(string raw) =>
        raw.Trim().ToLowerInvariant() switch
        {
            "true" or "yes" or "y" or "1" or "live" => TradingMode.Live,
            "false" or "no" or "n" or "0" or "sim" or "simulation" => TradingMode.Simulation,
            _ => throw new AutomationException(
                $"The NT8A_LIVE setting is \"{raw}\", which isn't recognized.",
                "Use TRUE for live trading or FALSE for simulation. Remove it entirely if NinjaTrader is in multi-provider mode."),
        };

    public static int ParseConnDelay(string raw)
    {
        if (int.TryParse(raw, out var parsed) && parsed is >= 0 and <= AppSettings.MaxConnectionDelaySeconds)
            return parsed;
        Log.Warn($"NT8A_CONN_DELAY must be a whole number of seconds between 0 and {AppSettings.MaxConnectionDelaySeconds}. " +
                 $"Using the default of {AppSettings.DefaultConnectionDelaySeconds}s.");
        return AppSettings.DefaultConnectionDelaySeconds;
    }

    static string? Get(string name) =>
        Environment.GetEnvironmentVariable(name) is { } value && !string.IsNullOrWhiteSpace(value) ? value : null;
}
