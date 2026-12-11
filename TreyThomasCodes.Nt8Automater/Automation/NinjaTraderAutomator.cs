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

        SelectTab(tabElement);
        Sleep(TimeSpan.FromSeconds(2), ct); // Brief pause for tab content to render

        // The grid lives inside the Strategies TabItem (AutomationId "StrategiesGridTabItem"), and NinjaTrader
        // only builds the selected tab's content, so search inside the tab rather than the whole Control Center.
        var strategiesGrid = WaitFor(
            () => tabElement.FindFirstDescendant(cf => cf.ByControlType(ControlType.DataGrid))
                ?? tabElement.FindFirstDescendant(cf => cf.ByControlType(ControlType.Table)),
            TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(2), ct)
            ?? throw new AutomationException(
                "Couldn't find the list of strategies on the Strategies tab.",
                "Make sure the NinjaTrader Control Center window is visible and not covered by other windows, then try again.");

        // Each strategy is a DataItem row; its cells are Custom elements with AutomationIds like "RecordRow0_Strategy".
        var rows = strategiesGrid.FindAllDescendants(cf => cf.ByControlType(ControlType.DataItem));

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
            HandleNinjaTraderMessages(ccWindow, desktop);

            var strategyName = DescribeStrategy(row);
            var checkbox = row.FindFirstDescendant(cf => cf.ByControlType(ControlType.CheckBox));
            if (checkbox is null)
            {
                Log.FileOnly($"  {strategyName}: no checkbox found, skipping.");
                continue;
            }

            var cb = checkbox.AsCheckBox();
            if (IsStrategyEnabled(row, cb))
            {
                alreadyEnabled++;
                Log.Info($"  {strategyName}: already enabled.");
                continue;
            }

            if (EnableStrategy(row, cb, strategyName, ccWindow, desktop))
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

    // Prefer UI Automation patterns over mouse clicks where they work: patterns talk to the control
    // directly, so they work while the screen isn't being drawn (minimized Remote Desktop window, locked
    // or disconnected session) and don't depend on the mouse pointer.
    //
    // Exception: the strategy "Enabled" checkbox. Its TogglePattern only flips the checkbox; it does NOT
    // run NinjaTrader's EnableDisableSingleStrategyCommand, so the strategy stays disabled while the box
    // looks checked (verified against NinjaTrader 8). Only a real click enables the strategy.

    static void SelectTab(AutomationElement tab)
    {
        try
        {
            if (tab.Patterns.SelectionItem.TryGetPattern(out var selection))
            {
                selection.Select();
                if (WaitUntil(() => selection.IsSelected.Value, TimeSpan.FromSeconds(2)))
                {
                    Log.FileOnly("Strategies tab: selected via SelectionItemPattern.");
                    return;
                }
            }
            else if (tab.Patterns.Invoke.TryGetPattern(out var invoke))
            {
                invoke.Invoke();
                Log.FileOnly("Strategies tab: selected via InvokePattern.");
                return;
            }
        }
        catch (Exception ex)
        {
            Log.FileOnly($"Strategies tab: pattern selection failed ({ex.Message}).");
        }

        Log.FileOnly("Strategies tab: falling back to a mouse click.");
        tab.Click();
    }

    /// <summary>Clicks the strategy's checkbox and confirms with NinjaTrader's own Enabled value.</summary>
    static bool EnableStrategy(AutomationElement row, CheckBox cb, string strategyName, AutomationElement controlCenter, AutomationElement desktop)
    {
        cb.Click();
        var enabled = WaitUntil(() => IsStrategyEnabled(row, cb), TimeSpan.FromSeconds(3));

        // NinjaTrader may show a notice after enabling (e.g. about order confirmation). It blocks the
        // Control Center, so deal with it before moving on.
        HandleNinjaTraderMessages(controlCenter, desktop);

        if (!enabled)
            enabled = WaitUntil(() => IsStrategyEnabled(row, cb), TimeSpan.FromSeconds(2));
        Log.FileOnly($"  {strategyName}: clicked; NinjaTrader reports enabled={enabled}.");
        return enabled;
    }

    /// <summary>
    /// Whether NinjaTrader itself considers the strategy enabled, read from the row's "Enabled" cell (which
    /// reflects NinjaTrader's data). Falls back to the checkbox state if that cell can't be found.
    /// </summary>
    static bool IsStrategyEnabled(AutomationElement row, CheckBox cb) =>
        Cell(row, "Enabled") is { } value ? value.Equals("True", StringComparison.OrdinalIgnoreCase) : cb.IsChecked == true;

    /// <summary>E.g. "Sample MA crossover (MNQ 12-26, Sim101)".</summary>
    static string DescribeStrategy(AutomationElement row)
    {
        var name = Cell(row, "Strategy");
        if (string.IsNullOrWhiteSpace(name))
            return "(unnamed strategy)";
        var details = new[] { Cell(row, "Instrument"), Cell(row, "Account display name") }
            .Where(d => !string.IsNullOrWhiteSpace(d) && d != "-");
        var joined = string.Join(", ", details);
        return joined.Length > 0 ? $"{name} ({joined})" : name;
    }

    /// <summary>The text of a row's cell, found by its AutomationId suffix ("RecordRow0_&lt;column&gt;").</summary>
    static string? Cell(AutomationElement row, string column)
    {
        try
        {
            return row.FindAllChildren()
                .FirstOrDefault(c => c.Properties.AutomationId.ValueOrDefault?.EndsWith("_" + column, StringComparison.Ordinal) == true)
                ?.Name;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Dismisses NinjaTrader notices that only have an OK button, logging what they said. Anything that asks
    /// a question (more than one choice) is left for the user, and the run stops rather than guessing.
    /// </summary>
    static void HandleNinjaTraderMessages(AutomationElement controlCenter, AutomationElement desktop)
    {
        for (var i = 0; i < 5; i++)
        {
            var box = TryFind(() => controlCenter.FindFirstDescendant(cf => cf.ByAutomationId("NTMessageBox")))
                      ?? TryFind(() => desktop.FindFirstChild(cf => cf.ByAutomationId("NTMessageBox")));
            if (box is null)
                return;

            var title = box.Name;
            var text = TryFind(() => box.FindFirstDescendant(cf => cf.ByAutomationId("txtScrollBar")))?.Name ?? "";
            var choices = box.FindAllDescendants(cf => cf.ByControlType(ControlType.Button))
                .Where(b => b.Properties.AutomationId.ValueOrDefault is { } id && id.StartsWith("NTMessageBox", StringComparison.Ordinal))
                .ToArray();

            if (choices.Length == 1 && choices[0].AutomationId == "NTMessageBoxOKButton")
            {
                Log.Info($"  NinjaTrader said ({title}): {text}");
                choices[0].Patterns.Invoke.Pattern.Invoke();
                WaitUntil(() => !IsAlive(box), TimeSpan.FromSeconds(2));
                continue;
            }

            throw new AutomationException(
                $"NinjaTrader is asking a question that this tool can't answer for you: \"{title}: {text}\"",
                "Answer it in NinjaTrader, then check that your strategies are enabled.");
        }
    }

    static bool IsAlive(AutomationElement element)
    {
        try { _ = element.Properties.ProcessId.Value; return !element.IsOffscreen; }
        catch { return false; }
    }

    static bool WaitUntil(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            try
            {
                if (condition())
                    return true;
            }
            catch
            {
                // element briefly unavailable; keep polling
            }
            if (DateTime.UtcNow >= deadline)
                return false;
            Thread.Sleep(100);
        }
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
