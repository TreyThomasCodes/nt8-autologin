<!--
SPDX-FileCopyrightText: © 2024 Trey Thomas <trey@treythomas.codes>

SPDX-License-Identifier: MPL-2.0
-->

# NT8Automater

Automatically launches NinjaTrader 8, logs in, and enables all strategies in the Control Center.

> **Use at your own risk.** This software is provided as-is with no warranties. You are a chode if you run software like this from the internet without auditing it and understanding it. It interacts with your trading software, and you are solely responsible for any consequences of its use.

## Getting Started

1. Download `NT8Automater.exe` from the [latest release](../../releases/latest).
2. Double-click it.
3. Fill in:
   * **NinjaTrader username** and **Password**: the ones you use to log in to NinjaTrader. The password is saved securely in Windows Credential Manager, only for your Windows account.
   * **Trading mode**: decides who's responsible for NinjaTrader's connection.
     * **Live trading** or **Simulation**: NinjaTrader normally asks "Live Trading or Simulation?" after login, and the answer decides what it connects to. NT8 Automater answers it for you.
     * **Multi-provider mode**: if you've turned on multi-provider mode in NinjaTrader's options (needed for IBKR, Schwab, Market Replay and other non-NinjaTrader connections), NinjaTrader doesn't ask. NT8 Automater then leaves connections entirely to you, so set your connections to **Connect on start-up** in NinjaTrader.

     If this doesn't match how NinjaTrader is set up, the tool stops instead of guessing.
   * **NinjaTrader location**: usually already correct. Use **Browse...** if NinjaTrader is installed somewhere else.
   * **Wait after login**: how long to let connections and charts load before turning strategies on. Increase this if strategies fail to enable.
   * **Run automatically when I sign in to Windows**: tick this to have everything happen by itself each time you sign in.
4. Click **Save and run now**.

While it works, the window minimizes itself so it doesn't get in NinjaTrader's way. Don't use the mouse or keyboard until it's done. When it finishes, a Windows notification tells you how it went. If something went wrong, the window also comes back so you can see what to try. When it starts automatically at sign-in, the window closes itself 15 seconds after a successful run (click the notification to keep it open).

Close NinjaTrader before running. The tool needs to start NinjaTrader itself, and stops if NinjaTrader is already open.

## What It Does

1. Launches NinjaTrader 8 (stops if it's already running)
2. Fills in your username and password and clicks Login
3. Selects Live or Simulation mode (if configured)
4. Waits for the Control Center to appear
5. Waits for connections to initialize
6. Opens the Strategies tab and enables all strategies

## Troubleshooting

Each run writes a log file to `%LOCALAPPDATA%\NT8Automater\logs\` (the newest 20 are kept). Click **Open log folder** to find it. If something goes wrong, the window says what to try. Send the newest log file along when asking for help. Passwords are never written to the log.

* **It doesn't work when the computer is locked or I'm connected by Remote Desktop.** Windows doesn't allow controlling other apps while the screen is locked or a Remote Desktop window is minimized or disconnected. Stay signed in with the screen unlocked while it runs.
* **"NinjaTrader isn't connected to a data source".** NinjaTrader won't let strategies be turned on until it's connected, and the tool waits up to 30 seconds for that. In multi-provider mode, connecting is up to you: turn on **Connect on start-up** in your connection's settings. In Live trading or Simulation mode, NinjaTrader's own connection didn't come up; check your internet connection and NinjaTrader's Log tab.
* **Strategies fail to enable.** Increase **Wait after login** so NinjaTrader has more time to connect.

## Advanced: Scripts and Task Scheduler

Run `NT8Automater.exe --headless` to run without a window, for example from Task Scheduler. It uses the settings saved in the window, and these environment variables override them:

* `NT8A_USER` and `NT8A_PASS`: NinjaTrader username and password. If either is set, both are taken from the environment instead of Credential Manager.
* `NT8A_PATH`: path to NinjaTrader.exe.
* `NT8A_LIVE`: `TRUE`/`yes`/`1`/`live` for live trading, `FALSE`/`no`/`0`/`sim` for simulation. As in v1, leave it out for multi-provider mode if no settings have been saved in the window.
* `NT8A_CONN_DELAY`: seconds to wait after login (0 to 3600).

A path given as the first argument overrides everything else. Output is written to the log file and to the console it was started from. It also shows a Windows notification when it finishes, which stays in the notification centre; clicking it opens that run's log. Add `--no-notify` to turn this off. Exit codes: `0` success, `1` failure (including any strategy that could not be enabled), `2` stopped with Ctrl+C.

From `cmd`, use `start /wait NT8Automater.exe --headless` so the prompt waits for it to finish.

### Upgrading from v1

v1 was configured only with the environment variables above. The first time you open v2, it offers to move them:

* Your username and password go into Windows Credential Manager, and the other settings into v2's own settings.
* The old variables are removed from your Windows account. Variables set for all users, or set by a script or scheduled task, can't be removed automatically. You'll be told which ones are left and where they are, because `NT8A_PASS` keeps your password in plain text.
* If v1 was started automatically (a shortcut or script in your Startup folder, or a scheduled task), v2 offers to switch to its own **Run automatically when I sign in to Windows** setting. Startup-folder shortcuts are removed for you. Scripts and scheduled tasks are left for you to remove, or change a task to use `--headless` to keep using it.

If you say no, you'll be asked again next time.
