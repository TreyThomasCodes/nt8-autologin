/*
 * SPDX-FileCopyrightText: © 2026 Trey Thomas <trey@treythomas.codes>
 *
 * SPDX-License-Identifier: MPL-2.0
 */

using System.Diagnostics;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.UIA3;
using TreyThomasCodes.Nt8Automater.Settings;
using FlaUiApplication = FlaUI.Core.Application;

namespace TreyThomasCodes.Nt8Automater.Automation;

public sealed record AutomationOptions(
    string NinjaTraderPath,
    string UserName,
    string Password,
    TradingMode Mode,
    int ConnectionDelaySeconds);

/// <summary>Launches NinjaTrader, logs in, and enables all strategies in the Control Center.</summary>
public static class NinjaTraderAutomator
{
    /// <returns>A one-line, plain-English summary of what was done.</returns>
    public static string Run(AutomationOptions o, CancellationToken ct)
    {
        // --- Validate before touching NinjaTrader ---
        if (string.IsNullOrWhiteSpace(o.UserName) || string.IsNullOrEmpty(o.Password))
            throw new AutomationException(
                "Your NinjaTrader username and password haven't been set up.",
                "Open NT8 Automater, enter them, and click Save.");

        if (!File.Exists(o.NinjaTraderPath))
            throw new AutomationException(
                $"Couldn't find NinjaTrader at: {o.NinjaTraderPath}",
                "Make sure NinjaTrader 8 is installed. If it's installed somewhere else, choose its location in NT8 Automater's settings.");

        var processName = Path.GetFileNameWithoutExtension(o.NinjaTraderPath);
        if (Process.GetProcessesByName(processName).Length > 0)
            throw new AutomationException(
                "NinjaTrader is already running, so nothing was done.",
                "This tool needs to start NinjaTrader itself so it can log in. Close NinjaTrader completely and run this again.");

        Log.FileOnly($"Path: {o.NinjaTraderPath}; User: {o.UserName}; Mode: {o.Mode}; Delay: {o.ConnectionDelaySeconds}s");

        // --- Launch and log in ---
        using var automation = new UIA3Automation();
        Log.Info("Starting NinjaTrader...");
        FlaUiApplication app;
        try
        {
            app = FlaUiApplication.Launch(new ProcessStartInfo(o.NinjaTraderPath));
        }
        catch (Exception ex)
        {
            throw new AutomationException(
                "NinjaTrader couldn't be started.",
                "Try opening NinjaTrader yourself to see if it shows an error.",
                ex);
        }
        using var _ = app;

        Log.Info("Waiting for the login screen...");
        var window = app.GetMainWindow(automation, TimeSpan.FromSeconds(60))
            ?? throw new AutomationException(
                "NinjaTrader started, but its login screen never appeared.",
                "Check whether NinjaTrader is showing an update or error message instead of the login screen.");
        ct.ThrowIfCancellationRequested();

        var tbUser = FindRequired(window, "tbUserName", ct).AsTextBox();
        var tbPass = FindRequired(window, "passwordBox", ct).AsTextBox();
        var btnLogin = FindRequired(window, "btnLogin", ct).AsButton();

        Log.Info("Logging in...");
        tbUser.Text = o.UserName;
        tbPass.Focus();
        tbPass.Text = o.Password;
        btnLogin.Focus();
        btnLogin.Invoke();

        if (o.Mode != TradingMode.NotAsked)
        {
            var isLive = o.Mode == TradingMode.Live;
            var targetId = isLive ? "btnLiveTrading" : "btnSimulation";
            var targetBtn = WaitFor(
                () => window.FindFirstDescendant(cf => cf.ByAutomationId(targetId)),
                TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(500), ct)
                ?? throw new AutomationException(
                    "NinjaTrader never asked whether to use Live Trading or Simulation.",
                    "Check that your username and password are correct (try logging in to NinjaTrader yourself once). " +
                    "If NinjaTrader doesn't normally show that choice for you, set Trading mode to \"NinjaTrader doesn't ask me\".");
            Log.Info($"Selecting {(isLive ? "Live Trading" : "Simulation")} mode...");
            targetBtn.AsButton().Invoke();
        }

        // --- Phase 1: Find the Control Center ---
        Log.Info("Waiting for NinjaTrader to finish loading...");
        var desktop = automation.GetDesktop();
        AutomationElement? controlCenter = null;
        var ccDeadline = DateTime.UtcNow.AddSeconds(120);
        while (DateTime.UtcNow < ccDeadline)
        {
            if (app.HasExited)
                throw new AutomationException(
                    "NinjaTrader closed before it finished starting.",
                    "Open NinjaTrader yourself to see if it shows an error.");

            controlCenter = TryFind(() => desktop.FindFirstDescendant(cf => cf.ByAutomationId("ControlCenter")));
            if (controlCenter is not null)
                break;

            if (o.Mode == TradingMode.NotAsked
                && TryFind(() => window.FindFirstDescendant(cf => cf.ByAutomationId("btnLiveTrading"))) is not null)
                throw new AutomationException(
                    "NinjaTrader is asking whether to use Live Trading or Simulation, but this tool wasn't told which to pick.",
                    "Set Trading mode to Live or Simulation in NT8 Automater's settings, then run again.");

            Sleep(TimeSpan.FromSeconds(2), ct);
        }

        var ccWindow = controlCenter?.AsWindow()
            ?? throw new AutomationException(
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
                Sleep(TimeSpan.FromSeconds(1), ct);
            }
        }
        else
        {
            Log.Warn("Couldn't maximize the Control Center window. If enabling strategies fails, maximize it manually and try again.");
        }

        // --- Phase 2: Wait for connection readiness ---
        Log.Info($"Logged in. Waiting {o.ConnectionDelaySeconds}s for connections and charts to load...");
        Sleep(TimeSpan.FromSeconds(o.ConnectionDelaySeconds), ct);

        // --- Phase 3: Navigate to Strategies tab and enable all strategies ---
        Log.Info("Opening the Strategies tab...");
        var tabElement = WaitFor(
            () => ccWindow.FindFirstDescendant(cf => cf.ByName("Strategies"))
                ?? ccWindow.FindFirstDescendant(cf => cf.ByAutomationId("Strategies")),
            TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(2), ct)
            ?? throw new AutomationException(
                "Couldn't find the Strategies tab in the NinjaTrader Control Center.",
                "Make sure the Control Center has a Strategies tab, then try again.");

        tabElement.Click();
        Sleep(TimeSpan.FromSeconds(2), ct); // Brief pause for tab content to render

        // Assumes the Strategies tab grid is the first DataGrid/Table descendant in the Control Center.
        // If this finds the wrong grid, scope the search using a more specific AutomationId discovered via FlaUI Inspect.
        var strategiesGrid = WaitFor(
            () => ccWindow.FindFirstDescendant(cf => cf.ByControlType(ControlType.DataGrid))
                ?? ccWindow.FindFirstDescendant(cf => cf.ByControlType(ControlType.Table)),
            TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(2), ct)
            ?? throw new AutomationException(
                "Couldn't find the list of strategies on the Strategies tab.",
                "Make sure the NinjaTrader Control Center window is visible and not covered by other windows, then try again.");

        var rows = strategiesGrid.FindAllDescendants(cf => cf.ByControlType(ControlType.DataItem));
        if (rows.Length == 0)
            rows = strategiesGrid.FindAllDescendants(cf => cf.ByControlType(ControlType.Custom));

        if (rows.Length == 0)
        {
            Log.Warn("No strategies were found on the Strategies tab, so there was nothing to enable.");
            return "Logged in, but no strategies were found to turn on.";
        }

        Log.Info($"Found {Plural(rows.Length, "strategy", "strategies")}.");

        int enabled = 0, alreadyEnabled = 0, failed = 0;
        foreach (var row in rows)
        {
            ct.ThrowIfCancellationRequested();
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

        Log.Info($"Done. {enabled} enabled, {alreadyEnabled} already on, {failed} failed.");
        if (failed > 0)
            throw new AutomationException(
                $"{Plural(failed, "strategy", "strategies")} could not be enabled.",
                "Check those strategies in NinjaTrader's Strategies tab and enable them by hand. NinjaTrader may show the reason in its Log tab.");

        return (enabled, alreadyEnabled) switch
        {
            (0, 0) => "Logged in, but no strategies could be turned on.",
            (0, 1) => "Logged in. Your strategy was already on.",
            (0, _) => $"Logged in. All {alreadyEnabled} strategies were already on.",
            (_, 0) => $"Logged in and turned on {Plural(enabled, "strategy", "strategies")}.",
            _ => $"Logged in and turned on {Plural(enabled, "strategy", "strategies")} ({alreadyEnabled} already on).",
        };
    }

    static AutomationElement FindRequired(Window window, string automationId, CancellationToken ct) =>
        WaitFor(() => window.FindFirstDescendant(cf => cf.ByAutomationId(automationId)),
            TimeSpan.FromSeconds(15), TimeSpan.FromMilliseconds(500), ct)
        ?? throw new AutomationException(
            "The NinjaTrader login screen didn't look the way this tool expected.",
            $"A NinjaTrader update may have changed it (missing element: {automationId}). Check for a newer version of this tool.");

    /// <summary>Polls <paramref name="find"/> until it returns an element, the timeout passes, or the run is stopped.</summary>
    static AutomationElement? WaitFor(Func<AutomationElement?> find, TimeSpan timeout, TimeSpan interval, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            if (TryFind(find) is { } found)
                return found;
            if (DateTime.UtcNow >= deadline)
                return null;
            Sleep(interval, ct);
        }
    }

    static AutomationElement? TryFind(Func<AutomationElement?> find)
    {
        try { return find(); }
        catch { return null; }
    }

    /// <summary>Sleeps, but wakes immediately and throws if the run is stopped.</summary>
    static void Sleep(TimeSpan duration, CancellationToken ct)
    {
        if (ct.WaitHandle.WaitOne(duration))
            ct.ThrowIfCancellationRequested();
    }

    static string Plural(int count, string singular, string plural) =>
        $"{count} {(count == 1 ? singular : plural)}";
}
