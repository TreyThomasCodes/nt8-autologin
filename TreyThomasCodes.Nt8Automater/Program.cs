/*
 * SPDX-FileCopyrightText: © 2024 Trey Thomas <trey@treythomas.codes>
 *
 * SPDX-License-Identifier: MPL-2.0
 */

using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Tools;
using FlaUI.UIA3;

var noPause = args.Any(a => a.Equals("--no-pause", StringComparison.OrdinalIgnoreCase));
var positionalArgs = args.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToArray();

Log.Init();
Log.FileOnly($"NT8Automater {Assembly.GetExecutingAssembly().GetName().Version} on {Environment.OSVersion}");

int exitCode;
try
{
    exitCode = Run(positionalArgs);
}
catch (FriendlyException ex)
{
    Log.Error(ex.Message);
    if (ex.Hint is not null)
        Log.Hint(ex.Hint);
    if (ex.InnerException is not null)
        Log.FileOnly(ex.InnerException.ToString());
    exitCode = 1;
}
catch (Exception ex)
{
    Log.Error("Something unexpected went wrong while controlling NinjaTrader.");
    Log.Hint("Check NinjaTrader for any error or pop-up windows, then try again.");
    Log.FileOnly(ex.ToString());
    exitCode = 1;
}

if (exitCode != 0 && Log.FilePath is not null)
{
    Console.WriteLine();
    Console.WriteLine($"Details were saved to: {Log.FilePath}");
    Console.WriteLine("If you need help, send that file to whoever set up this tool for you.");
}
Log.FileOnly($"Exit code {exitCode}");

// When started by double-click the console window belongs to us and would vanish
// immediately, so keep it open long enough to read.
if (!noPause && ConsoleHelper.OwnsConsoleWindow() && !Console.IsInputRedirected)
{
    Console.WriteLine();
    if (exitCode != 0)
    {
        Console.WriteLine("Press any key to close this window.");
        Console.ReadKey(intercept: true);
    }
    else
    {
        Console.WriteLine("This window will close in 15 seconds (press any key to close now).");
        var closeAt = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < closeAt && !Console.KeyAvailable)
            Thread.Sleep(100);
    }
}

return exitCode;

static int Run(string[] positionalArgs)
{
    // --- Read and validate settings before touching NinjaTrader ---
    var path = positionalArgs.Length > 0
        ? positionalArgs[0]
        : Environment.GetEnvironmentVariable("NT8A_PATH")
          ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"NinjaTrader 8\bin\NinjaTrader.exe");

    var user = Environment.GetEnvironmentVariable("NT8A_USER");
    if (string.IsNullOrWhiteSpace(user))
        throw new FriendlyException(
            "Your NinjaTrader username hasn't been set up.",
            "Set the NT8A_USER environment variable to your NinjaTrader username, then run this again.");

    var pass = Environment.GetEnvironmentVariable("NT8A_PASS");
    if (string.IsNullOrEmpty(pass))
        throw new FriendlyException(
            "Your NinjaTrader password hasn't been set up.",
            "Set the NT8A_PASS environment variable to your NinjaTrader password, then run this again.");

    var liveMode = ParseLiveMode(Environment.GetEnvironmentVariable("NT8A_LIVE"));
    var delaySec = ParseConnDelay(Environment.GetEnvironmentVariable("NT8A_CONN_DELAY"));

    if (!File.Exists(path))
        throw new FriendlyException(
            $"Couldn't find NinjaTrader at: {path}",
            "Make sure NinjaTrader 8 is installed. If it's installed somewhere else, set NT8A_PATH to the full path of NinjaTrader.exe.");

    var processName = Path.GetFileNameWithoutExtension(path);
    if (Process.GetProcessesByName(processName).Length > 0)
        throw new FriendlyException(
            "NinjaTrader is already running, so nothing was done.",
            "This tool needs to start NinjaTrader itself so it can log in. Close NinjaTrader completely and run this again.");

    Log.FileOnly($"Path: {path}; User: {user}; Mode: {(liveMode is null ? "not set" : liveMode.Value ? "live" : "sim")}; Delay: {delaySec}s");

    // --- Launch and log in ---
    using var automation = new UIA3Automation();
    Log.Info("Starting NinjaTrader...");
    Application app;
    try
    {
        app = Application.Launch(new ProcessStartInfo(path));
    }
    catch (Exception ex)
    {
        throw new FriendlyException(
            "NinjaTrader couldn't be started.",
            "Try opening NinjaTrader yourself to see if it shows an error.",
            ex);
    }
    using var _ = app;

    Log.Info("Waiting for the login screen...");
    var window = app.GetMainWindow(automation, TimeSpan.FromSeconds(60))
        ?? throw new FriendlyException(
            "NinjaTrader started, but its login screen never appeared.",
            "Check whether NinjaTrader is showing an update or error message instead of the login screen.");

    var tbUser = FindRequired(window, "tbUserName").AsTextBox();
    var tbPass = FindRequired(window, "passwordBox").AsTextBox();
    var btnLogin = FindRequired(window, "btnLogin").AsButton();

    Log.Info("Logging in...");
    tbUser.Text = user;
    tbPass.Focus();
    tbPass.Text = pass;
    btnLogin.Focus();
    btnLogin.Invoke();

    if (liveMode is not null)
    {
        var targetId = liveMode.Value ? "btnLiveTrading" : "btnSimulation";
        var modeName = liveMode.Value ? "Live Trading" : "Simulation";
        var targetBtn = Retry.WhileNull(
            () => window.FindFirstDescendant(cf => cf.ByAutomationId(targetId))?.AsButton(),
            TimeSpan.FromSeconds(30),
            TimeSpan.FromMilliseconds(500),
            ignoreException: true).Result
            ?? throw new FriendlyException(
                "NinjaTrader never asked whether to use Live Trading or Simulation.",
                "Check that your username and password are correct (try logging in to NinjaTrader yourself once). " +
                "If NinjaTrader doesn't normally show that choice for you, remove the NT8A_LIVE setting.");
        Log.Info($"Selecting {modeName} mode...");
        targetBtn.Invoke();
    }

    // --- Phase 1: Find the Control Center ---
    Log.Info("Waiting for NinjaTrader to finish loading...");
    var desktop = automation.GetDesktop();
    AutomationElement? controlCenter = null;
    var ccDeadline = DateTime.UtcNow.AddSeconds(120);
    while (DateTime.UtcNow < ccDeadline)
    {
        if (app.HasExited)
            throw new FriendlyException(
                "NinjaTrader closed before it finished starting.",
                "Open NinjaTrader yourself to see if it shows an error.");

        controlCenter = TryFind(() => desktop.FindFirstDescendant(cf => cf.ByAutomationId("ControlCenter")));
        if (controlCenter is not null)
            break;

        if (liveMode is null && TryFind(() => window.FindFirstDescendant(cf => cf.ByAutomationId("btnLiveTrading"))) is not null)
            throw new FriendlyException(
                "NinjaTrader is asking whether to use Live Trading or Simulation, but this tool wasn't told which to pick.",
                "Set NT8A_LIVE to TRUE for live trading or FALSE for simulation, then run this again.");

        Thread.Sleep(TimeSpan.FromSeconds(2));
    }

    var ccWindow = controlCenter?.AsWindow()
        ?? throw new FriendlyException(
            "NinjaTrader didn't finish loading within 2 minutes.",
            "Check that your username and password are correct (try logging in to NinjaTrader yourself once), " +
            "and that NinjaTrader isn't showing an error or update message.");
    Log.FileOnly($"Found Control Center: \"{ccWindow.Name}\"");

    // Ensure the Control Center is visible and not minimized/collapsed
    if (ccWindow.Patterns.Window.IsSupported)
    {
        var windowPattern = ccWindow.Patterns.Window.Pattern;
        if (windowPattern.WindowVisualState.Value != WindowVisualState.Maximized)
        {
            Log.FileOnly("Maximizing Control Center window...");
            windowPattern.SetWindowVisualState(WindowVisualState.Maximized);
            Thread.Sleep(TimeSpan.FromSeconds(1));
        }
    }
    else
    {
        Log.Warn("Couldn't maximize the Control Center window. If enabling strategies fails, maximize it manually and try again.");
    }

    // --- Phase 2: Wait for connection readiness ---
    Log.Info($"Logged in. Waiting {delaySec}s for connections and charts to load...");
    Thread.Sleep(TimeSpan.FromSeconds(delaySec));

    // --- Phase 3: Navigate to Strategies tab and enable all strategies ---
    Log.Info("Opening the Strategies tab...");
    var tabElement = Retry.WhileNull(
        () => ccWindow.FindFirstDescendant(cf => cf.ByName("Strategies"))
            ?? ccWindow.FindFirstDescendant(cf => cf.ByAutomationId("Strategies")),
        TimeSpan.FromSeconds(30),
        TimeSpan.FromSeconds(2),
        ignoreException: true).Result
        ?? throw new FriendlyException(
            "Couldn't find the Strategies tab in the NinjaTrader Control Center.",
            "Make sure the Control Center has a Strategies tab, then try again.");

    tabElement.Click();
    Thread.Sleep(TimeSpan.FromSeconds(2)); // Brief pause for tab content to render

    // Assumes the Strategies tab grid is the first DataGrid/Table descendant in the Control Center.
    // If this finds the wrong grid, scope the search using a more specific AutomationId discovered via FlaUI Inspect.
    var strategiesGrid = Retry.WhileNull(
        () => ccWindow.FindFirstDescendant(cf => cf.ByControlType(ControlType.DataGrid))
            ?? ccWindow.FindFirstDescendant(cf => cf.ByControlType(ControlType.Table)),
        TimeSpan.FromSeconds(15),
        TimeSpan.FromSeconds(2),
        ignoreException: true).Result
        ?? throw new FriendlyException(
            "Couldn't find the list of strategies on the Strategies tab.",
            "Make sure the NinjaTrader Control Center window is visible and not covered by other windows, then try again.");

    var rows = strategiesGrid.FindAllDescendants(cf => cf.ByControlType(ControlType.DataItem));
    if (rows.Length == 0)
        rows = strategiesGrid.FindAllDescendants(cf => cf.ByControlType(ControlType.Custom));

    if (rows.Length == 0)
    {
        Log.Warn("No strategies were found on the Strategies tab, so there was nothing to enable.");
        return 0;
    }

    Log.Info($"Found {Plural(rows.Length, "strategy", "strategies")}.");

    int enabled = 0, alreadyEnabled = 0, failed = 0;
    foreach (var row in rows)
    {
        var strategyName = string.IsNullOrWhiteSpace(row.Name) ? "(unnamed strategy)" : row.Name;
        var checkbox = row.FindFirstDescendant(cf => cf.ByControlType(ControlType.CheckBox));
        if (checkbox is null)
        {
            Log.FileOnly($"  {strategyName}: no checkbox found, skipping.");
            continue;
        }

        var cb = checkbox.AsCheckBox();
        if (cb.IsChecked == true)
        {
            alreadyEnabled++;
            Log.Info($"  {strategyName}: already enabled.");
            continue;
        }

        cb.Click();
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (cb.IsChecked != true && DateTime.UtcNow < deadline)
            Thread.Sleep(100);

        if (cb.IsChecked == true)
        {
            enabled++;
            Log.Info($"  {strategyName}: enabled.");
        }
        else
        {
            failed++;
            Log.Warn($"  {strategyName}: could NOT be enabled.");
        }
    }

    Console.WriteLine();
    Log.Info($"Done. {enabled} enabled, {alreadyEnabled} already on, {failed} failed.");
    if (failed > 0)
        throw new FriendlyException(
            $"{Plural(failed, "strategy", "strategies")} could not be enabled.",
            "Check those strategies in NinjaTrader's Strategies tab and enable them by hand. NinjaTrader may show the reason in its Log tab.");

    return 0;
}

static AutomationElement FindRequired(Window window, string automationId) =>
    Retry.WhileNull(
        () => window.FindFirstDescendant(cf => cf.ByAutomationId(automationId)),
        TimeSpan.FromSeconds(15),
        TimeSpan.FromMilliseconds(500),
        ignoreException: true).Result
    ?? throw new FriendlyException(
        "The NinjaTrader login screen didn't look the way this tool expected.",
        $"A NinjaTrader update may have changed it (missing element: {automationId}). Check for a newer version of this tool.");

static AutomationElement? TryFind(Func<AutomationElement?> find)
{
    try { return find(); }
    catch { return null; }
}

static bool? ParseLiveMode(string? raw)
{
    if (string.IsNullOrWhiteSpace(raw))
        return null;
    return raw.Trim().ToLowerInvariant() switch
    {
        "true" or "yes" or "y" or "1" or "live" => true,
        "false" or "no" or "n" or "0" or "sim" or "simulation" => false,
        _ => throw new FriendlyException(
            $"The NT8A_LIVE setting is \"{raw}\", which isn't recognized.",
            "Use TRUE for live trading or FALSE for simulation. Remove it entirely if NinjaTrader doesn't ask you to choose."),
    };
}

static int ParseConnDelay(string? raw)
{
    const int defaultDelay = 10;
    if (string.IsNullOrWhiteSpace(raw))
        return defaultDelay;
    if (int.TryParse(raw, out var parsed) && parsed is >= 0 and <= 3600)
        return parsed;
    Log.Warn($"NT8A_CONN_DELAY must be a whole number of seconds between 0 and 3600. Using the default of {defaultDelay}s.");
    return defaultDelay;
}

static string Plural(int count, string singular, string plural) =>
    $"{count} {(count == 1 ? singular : plural)}";

/// <summary>An error whose message is safe and meaningful to show to a non-technical user.</summary>
sealed class FriendlyException(string message, string? hint = null, Exception? inner = null)
    : Exception(message, inner)
{
    public string? Hint { get; } = hint;
}

/// <summary>Writes to the console and to a timestamped log file under %LOCALAPPDATA%\NT8Automater\logs.</summary>
static class Log
{
    const int KeepLogs = 20;
    static StreamWriter? _file;

    public static string? FilePath { get; private set; }

    public static void Init()
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NT8Automater", "logs");
            Directory.CreateDirectory(dir);

            // File names embed a sortable timestamp, so name order is age order.
            foreach (var old in new DirectoryInfo(dir).GetFiles("nt8automater-*.log")
                         .OrderByDescending(f => f.Name).Skip(KeepLogs - 1))
            {
                try { old.Delete(); } catch { /* in use or locked; not important */ }
            }

            FilePath = Path.Combine(dir, $"nt8automater-{DateTime.Now:yyyyMMdd-HHmmss}.log");
            _file = new StreamWriter(FilePath, append: true) { AutoFlush = true };
        }
        catch
        {
            // Logging to a file is a convenience; never let it stop the run.
            FilePath = null;
            _file = null;
        }
    }

    public static void Info(string message) => Write(message, "INFO", null);
    public static void Warn(string message) => Write("WARNING: " + message.TrimStart(), "WARN", ConsoleColor.Yellow);
    public static void Error(string message) => Write("ERROR: " + message, "ERROR", ConsoleColor.Red);
    public static void Hint(string message) => Write("What to try: " + message, "HINT", ConsoleColor.Cyan);
    public static void FileOnly(string message) => WriteFile("DEBUG", message);

    static void Write(string message, string level, ConsoleColor? color)
    {
        if (color is { } c)
            Console.ForegroundColor = c;
        Console.WriteLine(message);
        if (color is not null)
            Console.ResetColor();
        WriteFile(level, message);
    }

    static void WriteFile(string level, string message)
    {
        try { _file?.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}"); }
        catch { /* ignore */ }
    }
}

static class ConsoleHelper
{
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern uint GetConsoleProcessList(uint[] processList, uint processCount);

    /// <summary>
    /// True when this process is the only one attached to its console, i.e. Windows created the
    /// console for us (double-click, shortcut) rather than us running inside an existing terminal.
    /// </summary>
    public static bool OwnsConsoleWindow()
    {
        try { return GetConsoleProcessList(new uint[2], 2) <= 1; }
        catch { return false; }
    }
}
