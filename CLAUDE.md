<!--
SPDX-FileCopyrightText: © 2026 Trey Thomas <trey@treythomas.codes>

SPDX-License-Identifier: MPL-2.0
-->

# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Overview

A Windows desktop app (WPF) that automates NinjaTrader 8 login and strategy enabling using UI Automation (FlaUI). Launches NinjaTrader (aborts if already running), fills in credentials, clicks login, selects live or simulation mode, then finds the Control Center and enables all strategies. Many users are non-technical: all user-facing text should be plain English.

Layout (`TreyThomasCodes.Nt8Automater/`, builds `NT8Automater.exe`):

- `Program.cs` - entry point. No args or `--autorun` → window (`--autorun` is what the Windows startup entry uses: runs immediately, closes 15s after success). `--headless` → no window, for Task Scheduler/scripts; attaches to the parent console.
- `MainWindow.xaml(.cs)` - settings form, Run/Stop, live progress list. Minimizes itself during a run so automation clicks can't land on it; stays minimized on success and only restores on failure/stop.
- `DesktopNotifier.cs` - end-of-run Windows notifications via CommunityToolkit.WinUI.Notifications, shown in both window and headless mode (`--no-notify` turns them off in headless). They're registered to the app, so they stay in the notification centre after the process exits; tray-icon balloons don't (Windows removes them with the process). Clicking one relaunches the exe if needed: headless notifications open the run's log in Notepad (many PCs have no `.log` association), window ones show the window. `Program.Main` calls `DesktopNotifier.Initialize()` first and exits early if launched only to open a log. The click handler must finish its action before signalling, or the relaunched process exits first.
- `Automation/NinjaTraderAutomator.cs` - the UI automation. Honors a `CancellationToken` between steps (Stop button / Ctrl+C).
- `Automation/AutomationRunner.cs` - wraps a run: new log file, maps exceptions to messages and returns a `RunOutcome` (exit code from `ExitCodes`: 0 success, 1 failed, 2 stopped; plus a one-line summary). Shared by the window and headless mode.
- `Settings/` - `AppSettings` (JSON in `%APPDATA%\NT8Automater\settings.json`), `CredentialStore` (username/password in Windows Credential Manager, target `NT8Automater/NinjaTrader`, via P/Invoke), `WindowsStartup` (HKCU Run key), `EnvironmentSettings` (v1 `NT8A_*` env vars), `V1Migration` (one-time move of env vars into Credential Manager/settings.json, removes user-scope vars; offered only in interactive launches, recorded via `AppSettings.V1MigrationDone`), `LegacyStartup` (finds v1 auto-starts: Startup-folder shortcuts/scripts and scheduled tasks; only user Startup-folder shortcuts are deleted automatically), `NinjaTraderStrategies` (reads NinjaTrader's saved strategies from its SQLite database for the strategies panel).
- `AlertsWindow.xaml(.cs)` + `Automation/AlertSender.cs` + `Settings/AlertSettings.cs` - remote alerts (ntfy, Discord, custom webhook) and an optional check-in URL (GET after every successful run, for dead-man's-switch services like healthchecks.io). Sent from `AutomationRunner` after every run (window and headless), using saved settings. Failures to send are logged as warnings, never fatal. POST bodies use `StringContent` (with Content-Length), not `PostAsJsonAsync` (chunked, which some receivers reject). Alerts include the machine name but never credentials.
- `AppUpdates.cs` - update check and install via Velopack's `UpdateManager` with `GithubSource`. Pre-releases are offered only with `AppSettings.BetaUpdates` on (the Updates: Stable/Beta dropdown in the window footer, installed copies only, saved as soon as it's changed); turning it off never downgrades, and a downloaded-but-unapplied beta stops being offered. Only in an installed copy, only in the window, never in `--autorun` or `--headless`, and only when the user clicks Update now (`SetAutoApplyOnStartup(false)` in `Program.Main`, so a downloaded update is never applied at the next start by itself). The window shows the version in its footer ("Development build" for local `0.0.0-dev` builds) and "Updated to version X" after an update (`OnRestarted` hook). To test updates locally, temporarily point `UpdateManager` at a local folder holding two `vpk pack` outputs; GitHub can't serve unpublished versions.
- `StrategiesPanel.xaml(.cs)` - the main window's "Active Strategies" section: None / All / only ticked, and a checklist of NinjaTrader's saved strategies (duplicates grouped, chosen-but-missing ones kept so they can be unticked), with Refresh. Windows opened by `--autorun` don't read the database; they list only the saved choices until Refresh. `AppSettings.Strategies` is `None` by default for new setups (fails safe: nothing is turned on that wasn't picked, and every run says so) and `All` for v1 setups (migration, first-run prefill, headless without settings), so v1 users keep turning on everything.

## Build & Run

```bash
dotnet build TreyThomasCodes.Nt8Automater.sln
dotnet run --project TreyThomasCodes.Nt8Automater               # window
dotnet run --project TreyThomasCodes.Nt8Automater -- --headless # no window
```

Releases: push a tag like `v2.1.0` and `.github/workflows/release.yml` builds a self-contained win-x64 publish with that version (`-p:Version`; the csproj's `0.0.0-dev` is only for local builds) and packages it with Velopack (`vpk`, pinned to the same version as the `Velopack` package) into `NT8Automater-Setup.exe` (per-user install, no admin), `NT8Automater-Portable.zip` and the update files. Tags with a suffix become pre-releases. The Velopack package id `TreyThomasCodes.Nt8Automater` is also the install folder (`%LOCALAPPDATA%\TreyThomasCodes.Nt8Automater\current\`): never change it after a release, and keep it different from the data folder `%LOCALAPPDATA%\NT8Automater` (logs), or Setup sees the data folder as an existing install. The icon is `Assets/icon.svg`, rendered into `Assets/NT8Automater.ico` (16-256 px, PNG entries); it's the exe's `ApplicationIcon` (which also gives the windows, shortcuts and notifications their icon) and `vpk pack --icon` for Setup.exe. If the SVG changes, regenerate the .ico from it at the same sizes. `VelopackApp.Build()...Run()` must stay the first thing in `Program.Main`; its uninstall hook removes the startup entry and the notification registration.

Targets `net10.0-windows10.0.19041.0` (.NET 10 LTS; .NET 8 went out of support in November 2026) (minimum Windows 10 1903, required by the notifications package) with WPF. Requires Windows for both building and running (FlaUI uses Windows UI Automation). Do not enable `InvariantGlobalization`: WPF crashes at startup with it.

## Configuration

Normally set in the window. In `--headless` mode these environment variables override saved settings (in the window they only pre-fill the form on first run, to migrate v1 setups); a path as the first non-flag arg overrides everything:

- `NT8A_USER` / `NT8A_PASS` - NT username/password (if either is set, both come from env instead of Credential Manager)
- `NT8A_PATH` - path to NinjaTrader.exe. Defaults to `C:\Program Files\NinjaTrader 8\bin\NinjaTrader.exe`.
- `NT8A_LIVE` - `TRUE`/`yes`/`1`/`live` or `FALSE`/`no`/`0`/`sim`. Omitted (with no saved settings) means multi-provider mode, as in v1.
- `NT8A_CONN_DELAY` - seconds to wait for connections after login before enabling strategies (0-3600). Defaults to `10`.

## Error Handling & Logging

Errors meant for end users are thrown as `AutomationException(message, hint)`: plain-English message plus a "What to try" hint. Anything else is reported as a generic message, with the stack trace written only to the log file. All output goes through `Log`, which writes one file per run to `%LOCALAPPDATA%\NT8Automater\logs\` and raises `Log.Message` (shown in the window or headless console); use `Log.FileOnly` for diagnostic detail. Never log the password. Unhandled exceptions in the window show a message box rather than crashing silently.

## Key Dependency

**FlaUI.UIA3 v5.0.0** - UI Automation library. Elements are located by AutomationId (e.g., `tbUserName`, `passwordBox`, `btnLogin`, `btnLiveTrading`, `btnSimulation`). Waiting uses the cancellable `WaitFor` helper in `NinjaTraderAutomator` rather than `Retry.WhileNull()`. Prefer UIA patterns (ValuePattern, InvokePattern, SelectionItemPattern) over `Click()`: they work when the desktop isn't being rendered and don't move the user's mouse.

Verified against NinjaTrader 8 (don't "fix" these without re-testing on a real install):
- The Live/Simulation prompt (`btnLiveTrading`/`btnSimulation`) is NinjaTrader's default after login. Enabling multi-provider mode in NinjaTrader's options (needed for IBKR, Schwab, Market Replay, etc.) removes it, and the Control Center appears directly. `TradingMode` is really about who owns the connection: Live/Simulation means the automater picks it (by answering the prompt); MultiProvider means the automater stays out of connections and relies on the user's NinjaTrader setup ("Connect on start-up"). It must match NinjaTrader: Live/Simulation with no prompt, or MultiProvider with a prompt, stops the run (never guess live vs. sim). User-facing text (UI help, hints, README) should explain it in those terms.
- Sim101 can only be chosen as a strategy's account in multi-provider mode. In default Simulation mode it can't be selected, but a strategy created on Sim101 in multi-provider mode keeps that account and still enables and runs (verified); once its account is changed, Sim101 can't be picked again until multi-provider mode is back on. Don't assume a Sim101 test strategy exists, or can be created, in default mode.
- The strategy Enabled checkbox (`EnableDisableSingleStrategyCommand`) must be clicked for real. Its TogglePattern only flips the checkbox and does not run NinjaTrader's command, so the strategy stays disabled while looking checked.
- The Enabled checkboxes are disabled (greyed out) until NinjaTrader has a data connection. The tool waits up to `ConnectionWait` for them, never clicks a disabled one, and reports "not connected" rather than a generic failure. It does not connect for the user; auto-connect is a per-connection NinjaTrader setting ("Connect on start-up").
- NinjaTrader saves strategies in `Documents\NinjaTrader 8\db\NinjaTrader.sqlite` (undocumented format): table `Strategies` (Name, Workspace, Userdata = UTF-16 XML whose `<_Impl>` holds the strategy's escaped XML, incl. `InstrumentOrInstrumentList`), linked to `Accounts` via `Strategy2Account`. Name + instrument + account `DisplayName` match the grid's Strategy, Instrument and "Account display name" cells exactly (`StrategyKey`). Enabled state is not stored. The DB uses SQLite's rollback journal, where readers briefly block NinjaTrader's writes: open read-only, unpooled, short timeout, one query. Never copy the file (unlocked copies can be torn). Treat any unexpected format as unreadable, never guess.
- With chosen strategies, a chosen one missing from the grid fails the run before anything is turned on; unchosen strategies are left as they are (never turned off). `StrategySelection.None` means log in only (passed to the automator as an empty `ChosenStrategies` set): the run stops after login, without opening the Strategies tab. "Only the strategies I tick" with none ticked is refused, pointing to None.
- Read enabled state from the row's `RecordRowN_Enabled` cell (NinjaTrader's data), not the checkbox. Cell AutomationIds are `RecordRowN_<column header>`.
- The Strategies grid is inside the TabItem `StrategiesGridTabItem`; only the selected tab's content exists in the tree.
- Enabling can raise an `NTMessageBox` dialog inside the Control Center that blocks further input. Any of them stops the run, even OK-only ones (a single OK can still be an acknowledgement), and nothing in them is pressed (`StopIfNinjaTraderNeedsAnswer`). "Order Confirmation" appears only when NinjaTrader's "Confirm order placement" setting is on (Control Center > Tools > Settings > Trading) and gets its own message telling the user to turn that off for unattended runs.
- Any other modal NinjaTrader window also stops the run without pressing anything (`StopIfBlockedByOtherWindow`), e.g. "Action Required" asking to accept an exchange data agreement (a child window of the Control Center with Accept/Dismiss buttons and no AutomationIds; it can appear mid-run and steals focus, so the Space key fails). Agreements and questions are the user's decision: never auto-answer them, and check for them before falling back to a mouse click.

## License

MPL-2.0. Source files include SPDX headers.
