# CLAUDE.md

## Overview

WPF desktop app (`NT8Automater.exe`) that automates NinjaTrader 8 with UI Automation (FlaUI): launches NinjaTrader (aborts if it's already running), logs in, answers the Live/Simulation prompt, then enables strategies in the Control Center. Many users are non-technical: all user-facing text (UI, errors, hints, README) must be plain English.

## Build & Run

```bash
dotnet build TreyThomasCodes.Nt8Automater.sln
dotnet run --project TreyThomasCodes.Nt8Automater               # window
dotnet run --project TreyThomasCodes.Nt8Automater -- --headless # no window
```

Windows only, for building and running (.NET 10, WPF). Releases: push a tag like `v2.1.0` (a suffix makes a pre-release). `.github/workflows/release.yml` sets the version and packs it with Velopack.

## Verifying changes

There are no automated tests. Check that `dotnet build` passes. Changes to automation need a manual run against a real NinjaTrader 8 install; if you couldn't do that, say so instead of calling the change verified.

## Layout (`TreyThomasCodes.Nt8Automater/`)

- `Program.cs`: entry point and flags: none or `--autorun` (startup entry: runs immediately) opens the window; `--headless` has no window (Task Scheduler/scripts); `--no-notify`.
- `MainWindow`, `StrategiesPanel`, `AlertsWindow`: the UI (settings, Run/Stop, strategy choice, remote alerts).
- `Automation/NinjaTraderAutomator.cs`: the UI automation.
- `Automation/AutomationRunner.cs`: wraps a run for both modes: log file, exception-to-message mapping, alerts, `RunOutcome` (exit code 0 success, 1 failed, 2 stopped).
- `Automation/AlertSender.cs`: ntfy/Discord/webhook alerts and check-in pings.
- `DesktopNotifier.cs`: end-of-run Windows notifications. `AppUpdates.cs`: Velopack updates.
- `Settings/`: settings.json, Credential Manager, the startup entry, v1 env vars and migration, and reading NinjaTrader's strategy database.

Configuration precedence: in `--headless`, `NT8A_*` env vars (listed in the README) override saved settings, and a path as the first non-flag argument overrides everything. In the window, env vars only pre-fill the form on first run.

## Rules

Rules tied to one piece of code are commented at that spot (startup order in `Program.Main`, update behaviour, the package id in `release.yml`, notification clicks, alert POSTs, strategy defaults, database access, the icon): read those comments before changing that code, and keep them when moving it. The rules below apply everywhere:

- Never log the password, and never put credentials in alerts.
- Agreements, questions and live vs. sim are the user's decisions: never auto-answer or guess (see below).
- Prefer failing safe: when unsure, stop the run with a clear message rather than turn something on.

## Errors & Logging

Throw `AutomationException(message, hint)` for errors users should see: a plain-English message plus a "What to try" hint. Any other exception is shown as a generic message, with the stack trace only in the log. All output goes through `Log` (one file per run in `%LOCALAPPDATA%\NT8Automater\logs\`). Use `Log.FileOnly` for diagnostic detail.

## NinjaTrader 8 automation (verified on a real install: don't "fix" without re-testing)

FlaUI.UIA3 5.0.0. Find elements by AutomationId. Wait with the cancellable `WaitFor` helper, not `Retry.WhileNull()`. Prefer UIA patterns (Value, Invoke, SelectionItem) over `Click()`: they work when the desktop isn't rendered and don't move the mouse. The exception is the Enabled checkbox below.

- **Trading mode.** The Live/Simulation prompt is NinjaTrader's default after login. Turning on multi-provider mode in NinjaTrader (needed for IBKR, Schwab, Market Replay, etc.) removes the prompt, and the Control Center appears directly. `TradingMode` is about who owns the connection: Live/Simulation means the automater answers the prompt, and MultiProvider means it leaves connections to the user's NinjaTrader setup ("Connect on start-up"). A mismatch stops the run. Never guess live vs. sim. Explain it in these terms in user-facing text.
- **Sim101** can only be chosen as a strategy's account in multi-provider mode. A strategy created on Sim101 that way keeps the account and still runs in default mode, but can't be set back to Sim101 once changed. Don't assume a Sim101 test strategy exists or can be created in default mode.
- **Enabled checkbox** must be clicked for real. Its TogglePattern flips the box without running the command, so the strategy stays disabled while looking checked.
- **Enabled checkboxes are greyed out** until there's a data connection. Wait up to `ConnectionWait`, never click a disabled one, and report "not connected" rather than a generic failure. The tool never connects for the user.
- **Read enabled state** from the row's `RecordRowN_Enabled` cell, not the checkbox. Cell AutomationIds are `RecordRowN_<column header>`.
- **Strategies grid** is inside TabItem `StrategiesGridTabItem`. Only the selected tab's content exists in the tree.
- **Chosen strategies:** if a chosen one is missing from the grid, the run fails before anything is turned on. Unchosen strategies are never turned off. `StrategySelection.None` means log in only: stop without opening the Strategies tab.
- **Dialogs: never press anything in them**, even OK-only ones. Any `NTMessageBox` or other modal NinjaTrader window stops the run. "Action Required" (exchange data agreement) has no AutomationIds and can appear mid-run and steal focus, so the Space key fails: check for dialogs before any fallback mouse click.
- **Strategies database** (`Documents\NinjaTrader 8\db\NinjaTrader.sqlite`) is undocumented, and reading it can block NinjaTrader's writes. Its format and the access rules are in `NinjaTraderStrategies.cs`. `StrategyKey` (name + instrument + account display name) matches the grid's cells exactly. Enabled state isn't stored. Treat any unexpected format as unreadable, never guess.

## Conventions

- Commits: Conventional Commits (`feat:`, `fix:`, `docs:`, `chore:`).
- License MPL-2.0, REUSE compliant: new source files need the SPDX header (copy it from an existing file). Files that can't carry a header are covered in `REUSE.toml`.
