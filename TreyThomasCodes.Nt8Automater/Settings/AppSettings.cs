/*
 * SPDX-FileCopyrightText: © 2026 Trey Thomas <trey@treythomas.codes>
 *
 * SPDX-License-Identifier: MPL-2.0
 */

using System.Text.Json;
using System.Text.Json.Serialization;

namespace TreyThomasCodes.Nt8Automater.Settings;

/// <summary>
/// Who is responsible for NinjaTrader's connection. By default NinjaTrader asks "Live Trading or
/// Simulation?" after login, and the answer decides what it connects to, so the automater picks the
/// connection. In multi-provider mode (a NinjaTrader option, needed for IBKR, Schwab, Market Replay,
/// Sim101 and so on) there is no question: the automater stays out of connections entirely and relies
/// on the user's own connection settings (e.g. "Connect on start-up").
/// </summary>
public enum TradingMode
{
    /// <summary>Answer NinjaTrader's question with Live Trading.</summary>
    Live,

    /// <summary>Answer NinjaTrader's question with Simulation.</summary>
    Simulation,

    /// <summary>NinjaTrader is in multi-provider mode, so there is no question to answer.</summary>
    MultiProvider,
}

public enum StrategySelection
{
    /// <summary>Turn on every strategy in NinjaTrader's Strategies tab (v1 behaviour).</summary>
    All,

    /// <summary>Turn on only <see cref="AppSettings.ChosenStrategies"/>; leave the others as they are.</summary>
    Chosen,

    /// <summary>Turn on none: only start NinjaTrader and log in.</summary>
    None,
}

/// <summary>
/// Non-secret settings, saved as JSON in %APPDATA%\NT8Automater\settings.json.
/// The username and password live in Windows Credential Manager (see <see cref="CredentialStore"/>).
/// </summary>
public sealed class AppSettings
{
    public const int DefaultConnectionDelaySeconds = 10;
    public const int MaxConnectionDelaySeconds = 3600;

    static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NT8Automater", "settings.json");

    public static string DefaultNinjaTraderPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"NinjaTrader 8\bin\NinjaTrader.exe");

    public static bool Exists => File.Exists(FilePath);

    public string NinjaTraderPath { get; set; } = DefaultNinjaTraderPath;
    public TradingMode Mode { get; set; } = TradingMode.Simulation;
    public int ConnectionDelaySeconds { get; set; } = DefaultConnectionDelaySeconds;

    /// <summary>
    /// Which strategies a run turns on. New setups start at None, which fails safe (nothing is turned on that the user
    /// didn't pick, and every run says so); v1 setups keep turning on all of them.
    /// </summary>
    public StrategySelection Strategies { get; set; } = StrategySelection.None;

    /// <summary>The strategies to turn on when <see cref="Strategies"/> is <see cref="StrategySelection.Chosen"/>.</summary>
    public List<StrategyKey> ChosenStrategies { get; set; } = [];

    /// <summary>Remote alerts and check-ins.</summary>
    public AlertSettings Alerts { get; set; } = new();

    /// <summary>Offer beta versions (GitHub pre-releases) as updates too. For testers; off by default.</summary>
    public bool BetaUpdates { get; set; }

    /// <summary>Set once the user has accepted moving a v1 (environment variable) setup; stops the offer reappearing.</summary>
    public bool V1MigrationDone { get; set; }

    /// <summary>Loads saved settings, or defaults if there are none or the file is unreadable.</summary>
    public static AppSettings Load()
    {
        if (!Exists)
            return new AppSettings();
        try
        {
            var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonOptions) ?? new AppSettings();
            if (string.IsNullOrWhiteSpace(loaded.NinjaTraderPath))
                loaded.NinjaTraderPath = DefaultNinjaTraderPath;
            if (loaded.ConnectionDelaySeconds is < 0 or > MaxConnectionDelaySeconds)
                loaded.ConnectionDelaySeconds = DefaultConnectionDelaySeconds;
            return loaded;
        }
        catch (Exception ex)
        {
            Log.Warn("Your saved settings couldn't be read, so the defaults are being used. Please check them and save again.");
            Log.FileOnly(ex.ToString());
            return new AppSettings();
        }
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
    }
}
