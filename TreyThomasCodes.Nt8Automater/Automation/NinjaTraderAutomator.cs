/*
 * SPDX-FileCopyrightText: © 2026 Trey Thomas <trey@treythomas.codes>
 *
 * SPDX-License-Identifier: MPL-2.0
 */

using System.Diagnostics;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using FlaUI.UIA3;
using TreyThomasCodes.Nt8Automater.Settings;
using FlaUiApplication = FlaUI.Core.Application;

namespace TreyThomasCodes.Nt8Automater.Automation;

public sealed record AutomationOptions(
    string NinjaTraderPath,
    string UserName,
    string Password,
    TradingMode Mode,
    int ConnectionDelaySeconds,
    IReadOnlySet<StrategyKey>? ChosenStrategies = null) // null: turn on all strategies
{
    /// <summary>Whether a strategy may be turned on: all are, unless specific strategies were chosen.</summary>
    public bool IsChosen(StrategyKey key) => ChosenStrategies is null || ChosenStrategies.Contains(key);
}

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
            // Start NinjaTrader in its own folder, as its shortcut does. Otherwise it inherits our
            // working directory, often our self-contained install folder full of .NET Core runtime
            // DLLs. The C# compiler looks there first for bare references like System.dll, so
            // NinjaScript (even NinjaTrader's own files) fails to compile with netstandard errors.
            app = FlaUiApplication.Launch(new ProcessStartInfo(o.NinjaTraderPath)
            {
                WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(o.NinjaTraderPath))!,
            });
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

        // --- Phase 1: Wait for the Control Center ---
        // Depending on the account, NinjaTrader may first ask "Live Trading or Simulation?". Wait for
        // whichever comes first: answer the question if it's asked, carry on if the Control Center appears.
        Log.Info("Waiting for NinjaTrader to finish loading...");
        var desktop = automation.GetDesktop();
        var modeName = o.Mode == TradingMode.Live ? "Live Trading" : "Simulation";
        var modeButtonId = o.Mode == TradingMode.Live ? "btnLiveTrading" : "btnSimulation";
        var modeChosen = false;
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

            if (!modeChosen)
            {
                if (o.Mode == TradingMode.MultiProvider)
                {
                    // Never guess between live and simulated trading.
                    if (TryFind(() => window.FindFirstDescendant(cf => cf.ByAutomationId("btnLiveTrading"))) is not null)
                        throw new AutomationException(
                            "NinjaTrader is asking whether to use Live Trading or Simulation, but NT8 Automater is set to multi-provider mode.",
                            "Set Trading mode to Live trading or Simulation in NT8 Automater, then run again. " +
                            "(NinjaTrader only skips this question when multi-provider mode is turned on in its options.)");
                }
                else if (TryFind(() => window.FindFirstDescendant(cf => cf.ByAutomationId(modeButtonId))) is { } modeButton)
                {
                    Log.Info($"Selecting {modeName} mode...");
                    modeButton.AsButton().Invoke();
                    modeChosen = true;
                }
            }

            Sleep(TimeSpan.FromSeconds(1), ct);
        }

        // NinjaTrader skips the question only in multi-provider mode. Then "Simulation" means nothing and
        // the user may be connected to a live account, so stop rather than carry on under a false belief.
        if (controlCenter is not null && o.Mode != TradingMode.MultiProvider && !modeChosen)
            throw new AutomationException(
                $"NinjaTrader didn't ask whether to use Live Trading or Simulation, so it's in multi-provider mode. Your {modeName} setting can't be applied.",
                "If you use multi-provider mode on purpose, set Trading mode to Multi-provider mode in NT8 Automater. " +
                "Otherwise turn multi-provider mode off in NinjaTrader's options. NinjaTrader was left open and no strategies were turned on.");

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

        // The user chose "None": NinjaTrader is started and logged in, nothing more.
        if (o.ChosenStrategies is { Count: 0 })
        {
            Log.Info("Logged in. Active Strategies is set to None, so none were turned on.");
            return "Logged in. Active Strategies is set to None, so none were turned on.";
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

        if (rows.Length == 0 && o.ChosenStrategies is null)
        {
            Log.Warn("No strategies were found on the Strategies tab, so there was nothing to enable.");
            return "Logged in, but no strategies were found to turn on.";
        }

        Log.Info($"Found {Plural(rows.Length, "strategy", "strategies")}.");

        // First pass: which strategies still need turning on.
        StopIfNinjaTraderNeedsAnswer(ccWindow, desktop);
        int enabled = 0, alreadyEnabled = 0, failed = 0, notConnected = 0, leftOff = 0;
        var pending = new List<(AutomationElement Row, CheckBox Box, string Name)>();
        var found = new HashSet<StrategyKey>();
        foreach (var row in rows)
        {
            var strategyName = DescribeStrategy(row);
            var key = KeyOf(row);
            if (key is not null)
                found.Add(key);
            if (key is null ? o.ChosenStrategies is not null : !o.IsChosen(key))
            {
                leftOff++;
                Log.Info($"  {strategyName}: not chosen, left as it is.");
                continue;
            }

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
            }
            else
            {
                pending.Add((row, cb, strategyName));
            }
        }

        // A chosen strategy that NinjaTrader doesn't show (renamed, deleted, or in a workspace that isn't open)
        // can't be turned on. Say so now, before turning anything on.
        var missing = o.ChosenStrategies?.Where(k => !found.Contains(k)).ToList() ?? [];
        if (missing.Count > 0)
            throw new AutomationException(
                $"{Plural(missing.Count, "chosen strategy isn't", "chosen strategies aren't")} in NinjaTrader's Strategies tab: " +
                string.Join("; ", missing) + ". Nothing was turned on.",
                "It may have been renamed or removed, or be in a workspace NinjaTrader didn't open. " +
                "Update your choice under \"Active Strategies\" in NT8 Automater and click Save.");

        // NinjaTrader greys out the Enabled checkboxes until it's connected to a data source, which can
        // take a while after login (e.g. right after a VPS boots). Wait for that instead of failing.
        if (pending.Any(p => !IsCheckboxUsable(p.Box)))
        {
            Log.Info($"Waiting up to {(int)ConnectionWait.TotalSeconds} seconds for NinjaTrader to connect to your data source...");
            var connected = WaitUntil(() => pending.All(p => IsCheckboxUsable(p.Box)), ConnectionWait, ct);
            Log.FileOnly($"Checkboxes usable after waiting: {connected}.");
        }

        foreach (var (row, cb, strategyName) in pending)
        {
            ct.ThrowIfCancellationRequested();
            StopIfNinjaTraderNeedsAnswer(ccWindow, desktop);

            if (!IsCheckboxUsable(cb))
            {
                notConnected++;
                Log.Warn($"  {strategyName}: can't be turned on until NinjaTrader is connected.");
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

        Log.Info($"Done. {enabled} enabled, {alreadyEnabled} already on, {failed + notConnected} not enabled, {leftOff} not chosen.");
        if (notConnected > 0)
            throw new AutomationException(
                $"NinjaTrader isn't connected to a data source, so {Plural(notConnected, "strategy", "strategies")} couldn't be turned on.",
                o.Mode == TradingMode.MultiProvider
                    // Multi-provider: connections are the user's responsibility, not this tool's.
                    ? "In multi-provider mode, NT8 Automater doesn't connect for you. In NinjaTrader, turn on \"Connect on start-up\" " +
                      "in your connection's settings so it connects by itself, then run this again."
                    // Live/Simulation: NinjaTrader's own connection should have come up after the choice was made.
                    : "NinjaTrader's connection didn't come up after login. Check your internet connection and NinjaTrader's Log tab, " +
                      "then run this again.");
        if (failed > 0)
            throw new AutomationException(
                $"{Plural(failed, "strategy", "strategies")} could not be enabled.",
                "Check those strategies in NinjaTrader's Strategies tab and enable them by hand. NinjaTrader may show the reason in its Log tab.");

        var summary = (enabled, alreadyEnabled) switch
        {
            (0, 0) => "Logged in, but no strategies could be turned on.",
            (0, 1) => "Logged in. Your strategy was already on.",
            (0, _) => $"Logged in. All {alreadyEnabled} strategies were already on.",
            (_, 0) => $"Logged in and turned on {Plural(enabled, "strategy", "strategies")}.",
            _ => $"Logged in and turned on {Plural(enabled, "strategy", "strategies")} ({alreadyEnabled} already on).",
        };
        if (leftOff > 0)
            summary += $" {Plural(leftOff, "other strategy was", "other strategies were")} not chosen and left as {(leftOff == 1 ? "it was" : "they were")}.";
        return summary;
    }

    // Prefer UI Automation patterns over mouse clicks where they work: patterns talk to the control
    // directly, so they work while the screen isn't being drawn (minimized Remote Desktop window, locked
    // or disconnected session) and don't depend on the mouse pointer.
    //
    // Exception: the strategy "Enabled" checkbox. Its TogglePattern only flips the checkbox; it does NOT
    // run NinjaTrader's EnableDisableSingleStrategyCommand, so the strategy stays disabled while the box
    // looks checked (verified against NinjaTrader 8). What does work is going through WPF's click path:
    // Space on the focused checkbox (ToggleButton handles it via OnClick, which runs the command), with a
    // real mouse click as the fallback. Space is preferred because it doesn't move the user's mouse.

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

    /// <summary>Turns the strategy on (Space key, else a click) and confirms with NinjaTrader's own Enabled value.</summary>
    static bool EnableStrategy(AutomationElement row, CheckBox cb, string strategyName, AutomationElement controlCenter, AutomationElement desktop)
    {
        var method = "Space key";
        var enabled = TryPressSpace(cb, controlCenter, strategyName) && ConfirmEnabled(row, cb, controlCenter, desktop);

        // Re-read before falling back: if the strategy did turn on (slowly), clicking would turn it off again.
        if (!enabled && !IsStrategyEnabled(row, cb))
        {
            // A NinjaTrader dialog that just opened is the usual reason the Space key couldn't work; never click past one.
            StopIfNinjaTraderNeedsAnswer(controlCenter, desktop);
            method = "mouse click";
            Log.FileOnly($"  {strategyName}: falling back to a mouse click.");
            cb.Click();
            enabled = ConfirmEnabled(row, cb, controlCenter, desktop);
        }

        enabled = enabled || IsStrategyEnabled(row, cb);
        Log.FileOnly($"  {strategyName}: used {method}; NinjaTrader reports enabled={enabled}.");
        return enabled;
    }

    /// <summary>Focuses the checkbox and presses Space, but only if the checkbox really has keyboard focus.</summary>
    static bool TryPressSpace(CheckBox cb, AutomationElement controlCenter, string strategyName)
    {
        try
        {
            controlCenter.AsWindow().SetForeground();
            cb.Focus();
            if (!WaitUntil(() => cb.Properties.HasKeyboardFocus.ValueOrDefault, TimeSpan.FromSeconds(1)))
            {
                Log.FileOnly($"  {strategyName}: couldn't give the checkbox keyboard focus.");
                return false;
            }
            Keyboard.Type(VirtualKeyShort.SPACE);
            return true;
        }
        catch (Exception ex)
        {
            Log.FileOnly($"  {strategyName}: Space key failed ({ex.Message}).");
            return false;
        }
    }

    /// <summary>Waits for NinjaTrader to report the strategy enabled; stops if it shows a message instead.</summary>
    static bool ConfirmEnabled(AutomationElement row, CheckBox cb, AutomationElement controlCenter, AutomationElement desktop)
    {
        var enabled = WaitUntil(() => IsStrategyEnabled(row, cb), TimeSpan.FromSeconds(3));

        // NinjaTrader may show a message after enabling (e.g. about order confirmation). It blocks the
        // Control Center and is the user's to answer, so stop rather than carry on underneath it.
        StopIfNinjaTraderNeedsAnswer(controlCenter, desktop);

        return enabled || WaitUntil(() => IsStrategyEnabled(row, cb), TimeSpan.FromSeconds(2));
    }

    /// <summary>
    /// Whether NinjaTrader itself considers the strategy enabled, read from the row's "Enabled" cell (which
    /// reflects NinjaTrader's data). Falls back to the checkbox state if that cell can't be found.
    /// </summary>
    static bool IsStrategyEnabled(AutomationElement row, CheckBox cb) =>
        Cell(row, "Enabled") is { } value ? value.Equals("True", StringComparison.OrdinalIgnoreCase) : cb.IsChecked == true;

    /// <summary>The row's identity as shown in the grid, matching <see cref="NinjaTraderStrategies"/>; null if unreadable.</summary>
    static StrategyKey? KeyOf(AutomationElement row)
    {
        var name = Cell(row, "Strategy");
        var instrument = Cell(row, "Instrument");
        var account = Cell(row, "Account display name");
        return string.IsNullOrWhiteSpace(name) || instrument is null || account is null
            ? null
            : new StrategyKey(name, instrument, account);
    }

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
    /// Stops the run if NinjaTrader is showing any dialog. The tool never presses anything in one, not even an
    /// OK-only notice: a single OK can still mean "I acknowledge" or "I agree", and that's the user's decision.
    /// </summary>
    static void StopIfNinjaTraderNeedsAnswer(AutomationElement controlCenter, AutomationElement desktop)
    {
        var box = TryFind(() => controlCenter.FindFirstDescendant(cf => cf.ByAutomationId("NTMessageBox")))
                  ?? TryFind(() => desktop.FindFirstChild(cf => cf.ByAutomationId("NTMessageBox")));
        if (box is null)
        {
            StopIfBlockedByOtherWindow(controlCenter, desktop);
            return;
        }

        var title = box.Name?.Trim() ?? "";
        var text = TryFind(() => box.FindFirstDescendant(cf => cf.ByAutomationId("txtScrollBar")))?.Name?.Trim() ?? "";
        Log.FileOnly($"Blocking NinjaTrader message \"{title}\": {text}");

        // Shown when a strategy is turned on while NinjaTrader's "Confirm order placement" setting is on.
        if (title.Equals("Order Confirmation", StringComparison.OrdinalIgnoreCase))
            throw new AutomationException(
                "NinjaTrader's order confirmation is turned on, so it asked you to acknowledge that strategy orders are sent " +
                "without confirmation. NT8 Automater stopped without answering it.",
                "To let strategies turn on unattended, turn off order confirmation in NinjaTrader: Control Center > Tools > " +
                "Settings > Trading > \"Confirm order placement\". It only affects orders you place by hand; strategy orders " +
                "never ask. For now, answer the message in NinjaTrader and turn on any strategies that are still off.");

        throw new AutomationException(
            $"NinjaTrader is showing a message that needs your answer: \"{title}" + (text.Length > 0 ? $": {text}\"" : "\"") +
            ". NT8 Automater stopped without answering it.",
            "Read it and answer it yourself in NinjaTrader (this tool never answers NinjaTrader's messages for you). " +
            "Then turn on any strategies that are still off, or close NinjaTrader and run this again.");
    }
    /// <summary>
    /// Stops the run if NinjaTrader shows any other modal window, e.g. "Action Required" asking to accept an
    /// exchange data agreement. Those are the user's decision (sometimes a legal one): never press anything in them.
    /// </summary>
    static void StopIfBlockedByOtherWindow(AutomationElement controlCenter, AutomationElement desktop)
    {
        var modal = TryFind(() => controlCenter.FindAllChildren(cf => cf.ByControlType(ControlType.Window)).FirstOrDefault(IsModal));
        if (modal is null)
        {
            var pid = controlCenter.Properties.ProcessId.ValueOrDefault;
            modal = TryFind(() => desktop.FindAllChildren(cf => cf.ByProcessId(pid).And(cf.ByControlType(ControlType.Window)))
                .FirstOrDefault(w => !Equals(w, controlCenter) && IsModal(w)));
        }
        if (modal is null)
            return;

        var title = string.IsNullOrWhiteSpace(modal.Name) ? "(untitled window)" : modal.Name.Trim();
        var firstLine = TryFind(() => modal.FindAllChildren(cf => cf.ByControlType(ControlType.Text))
            .Select(t => t.Name?.Trim())
            .FirstOrDefault(t => t is not null && t.Any(char.IsLetter) && t != title)); // skips icon glyphs
        var buttons = TryFind(() => string.Join(", ", modal.FindAllChildren(cf => cf.ByControlType(ControlType.Button))
            .Select(b => b.Name?.Trim())
            .Where(n => !string.IsNullOrEmpty(n) && n != "Close")));
        Log.FileOnly($"Blocking NinjaTrader window \"{title}\", buttons: {buttons}");

        throw new AutomationException(
            $"NinjaTrader is showing a window that needs your answer: \"{title}" + (firstLine is null ? "\"" : $": {firstLine}\"") +
            ". NT8 Automater stopped without answering it.",
            "Read it and answer it yourself in NinjaTrader (this tool never accepts agreements or answers NinjaTrader's messages for you). " +
            "Then turn on any strategies that are still off, or close NinjaTrader and run this again.");
    }

    static bool IsModal(AutomationElement window)
    {
        try { return window.Patterns.Window.TryGetPattern(out var p) && p.IsModal.Value; }
        catch { return false; }
    }

    /// <summary>How long to wait for the Enabled checkboxes to become usable (NinjaTrader connected).</summary>
    static readonly TimeSpan ConnectionWait = TimeSpan.FromSeconds(30);

    /// <summary>NinjaTrader disables the checkbox while there's no data connection.</summary>
    static bool IsCheckboxUsable(CheckBox cb)
    {
        try { return cb.IsEnabled; }
        catch { return false; }
    }

    /// <summary>Like <see cref="WaitUntil(Func{bool}, TimeSpan)"/>, but polls every second and stops if the run is stopped.</summary>
    static bool WaitUntil(Func<bool> condition, TimeSpan timeout, CancellationToken ct)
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
            Sleep(TimeSpan.FromSeconds(1), ct);
        }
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

    static T? TryFind<T>(Func<T?> find) where T : class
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
