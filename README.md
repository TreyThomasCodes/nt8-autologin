<!--
SPDX-FileCopyrightText: © 2024 Trey Thomas <trey@treythomas.codes>

SPDX-License-Identifier: MPL-2.0
-->

# NT8 Automater

[![Latest release](https://img.shields.io/github/v/release/TreyThomasCodes/nt8-autologin?label=download)](https://github.com/TreyThomasCodes/nt8-autologin/releases/latest)
[![License: MPL-2.0](https://img.shields.io/github/license/TreyThomasCodes/nt8-autologin)](LICENSE)
![Windows](https://img.shields.io/badge/platform-Windows%2010%2B-0078D4)

Starts NinjaTrader 8, logs you in, and turns on your strategies, so you don't have to do it by hand every time you sign in or your computer restarts.

> **Use at your own risk.** This software is provided as-is, with no warranty of any kind. It controls your trading software and can turn on strategies that place real orders. Read and understand what it does before running it, and test it with a simulation account first. You are solely responsible for any consequences of using it.

## Requirements

* Windows 10 (version 1903 or later) or Windows 11
* NinjaTrader 8

## Getting Started

![The NT8 Automater window after a successful run](docs/images/main-window.png)

> [!IMPORTANT]
> **Windows will warn you when you run the installer.** NT8 Automater isn't code-signed yet, so Windows shows a **"Windows protected your PC"** screen with only a **Don't run** button. This is expected: click **More info**, then **Run anyway**. Only do this for `NT8Automater-Setup.exe` downloaded from this project's [releases page](../../releases).

1. Download `NT8Automater-Setup.exe` from the [latest release](../../releases/latest).
2. Double-click it, and get past the Windows warning as described above (**More info**, then **Run anyway**). It installs for your Windows account only (no administrator password needed), adds NT8 Automater to the Start menu and desktop, and opens it.
3. Fill in:
   * **NinjaTrader username** and **Password**: the ones you use to log in to NinjaTrader. The password is saved securely in Windows Credential Manager, only for your Windows account.
   * **Trading mode**: decides who's responsible for NinjaTrader's connection.
     * **Live trading** or **Simulation**: NinjaTrader normally asks "Live Trading or Simulation?" after login, and the answer decides what it connects to. NT8 Automater answers it for you.
     * **Multi-provider mode**: if you've turned on multi-provider mode in NinjaTrader's options (needed for IBKR, Schwab, Market Replay and other non-NinjaTrader connections), NinjaTrader doesn't ask. NT8 Automater then leaves connections entirely to you, so set your connections to **Connect on start-up** in NinjaTrader.

     If this doesn't match how NinjaTrader is set up, the tool stops instead of guessing.
   * **NinjaTrader location**: usually already correct. Use **Browse...** if NinjaTrader is installed somewhere else.
   * **Wait after login**: how long to let connections and charts load before turning strategies on. Increase this if strategies fail to enable.
   * **Active Strategies**: on the right of the window. It starts at **None**, which only starts NinjaTrader and logs in. Choose **Only the strategies I tick** and tick the strategies NT8 Automater should turn on, or **All strategies**. The list comes from the strategies NinjaTrader has saved, so set them up in NinjaTrader's Strategies tab first (click **Refresh** after adding one while the window is open). Strategies you don't tick are left as they are.
   * **Remote alerts**: optional. Click **Set up...** to get a message on your phone or elsewhere when a run finishes; see [Remote alerts](#remote-alerts).
   * **Run automatically when I sign in to Windows**: tick this to have everything happen by itself each time you sign in.
4. Close NinjaTrader if it's open. The tool needs to start NinjaTrader itself.
5. Click **Save and run now**.

It counts down for five seconds (click **Stop** to cancel), then minimizes itself so it doesn't get in NinjaTrader's way. Don't use the mouse or keyboard until it's done: it uses them in NinjaTrader. When it finishes, a Windows notification tells you how it went. If something went wrong, the window comes back and says what to try. When it starts automatically at sign-in, the window closes itself 15 seconds after a successful run; click the notification to keep it open.

### Updates

When you open the window and a new version is out, a banner offers it: click **What's new** to read about it, or **Update now** to install it. NT8 Automater restarts as the new version, keeping your settings. It never updates by itself, and runs that start automatically never check, so an update can't change anything on a VPS while nobody is watching. The installed version is shown at the bottom of the window.

Testers can set **Updates** (beside the version) to **Beta** to be offered beta versions too. Betas may have problems, so don't use them on the computer you trade live with. Switching back to **Stable** doesn't undo a beta: you keep it until the next stable version comes out, which is then offered as usual.

## What It Does

1. Starts NinjaTrader 8. It stops if NinjaTrader is already running.
2. Fills in your username and password and logs in.
3. Answers NinjaTrader's "Live Trading or Simulation?" question, unless you use multi-provider mode.
4. Waits for the Control Center, then for your **Wait after login** time.
5. Opens the Strategies tab. If NinjaTrader isn't connected yet, it waits up to 30 seconds for the connection.
6. Turns on each strategy you chose that isn't already on, and checks with NinjaTrader that each one really started. Other strategies are left as they are.
7. Shows a Windows notification with the result.

It doesn't change your NinjaTrader settings, connect to data sources for you, or turn strategies off.

Which strategies to turn on is chosen from the ones NinjaTrader has saved, so NinjaTrader doesn't need to be running to pick them:

## Remote alerts

Windows notifications only help if someone is looking at the screen. To hear about runs on a VPS or an unattended PC, click **Set up...** next to **Remote alerts** and choose where to send them:

* **ntfy phone app** (easiest, free, no account): install the ntfy app on your phone, tap **+**, and subscribe to the topic NT8 Automater shows you. Keep the topic private; anyone who knows it can read your alerts.
* **A Discord channel**: in Discord, open your server's settings → **Integrations** → **Webhooks** → **New Webhook**, pick a channel, click **Copy Webhook URL**, and paste it in.
* **Custom webhook** (advanced): NT8 Automater sends a JSON POST with `app`, `event` (`success`, `failed`, `stopped` or `test`), `title`, `message`, `machine`, `exitCode` and `time`.

![Setting up remote alerts with the ntfy phone app](docs/images/remote-alerts.png)

Choose whether to be alerted only when something goes wrong, or after every run, and use **Send test alert** to check it works. Alerts include this computer's name, so you can tell several machines apart, but never your NinjaTrader login.

### Check-ins: noticing when nothing runs at all

Alerts can't tell you about a run that never happened, for example if the VPS doesn't start. For that, use a check-in service such as [healthchecks.io](https://healthchecks.io) (free for personal use):

1. Create a check there that expects a ping, for example, once a day by your usual start time, and set up how it should alert you.
2. Copy the check's ping address into **Check-in address**.

NT8 Automater opens that address after every successful run. If it doesn't arrive in time, the service alerts you.

## Troubleshooting

Each run writes a log file to `%LOCALAPPDATA%\NT8Automater\logs\` (the newest 20 are kept). Click **Open log folder** to find it. When something goes wrong, the window says what to try. Send the newest log file along when asking for help. Passwords are never written to the log.

* **"Windows protected your PC" when installing.** Expected, because NT8 Automater isn't code-signed yet. Click **More info** (the small link under the message), then **Run anyway**. If there's no **Run anyway** button, your PC's security settings block unsigned apps; ask whoever manages the PC.
* **"NinjaTrader is already running".** Close NinjaTrader completely and run again.
* **"NinjaTrader didn't ask whether to use Live Trading or Simulation" / "NinjaTrader is asking whether to use Live Trading or Simulation".** **Trading mode** doesn't match NinjaTrader's multi-provider setting. Choose **Multi-provider mode** if you've turned it on in NinjaTrader's options, otherwise choose **Live trading** or **Simulation**.
* **"NinjaTrader isn't connected to a data source".** NinjaTrader won't let strategies be turned on until it's connected. In multi-provider mode, connecting is up to you: turn on **Connect on start-up** in your connection's settings. In Live trading or Simulation mode, NinjaTrader's own connection didn't come up; check your internet connection and NinjaTrader's Log tab.
* **"NinjaTrader's order confirmation is turned on".** With NinjaTrader's order confirmation on, turning on a strategy brings up a message about it, and NT8 Automater never answers NinjaTrader's messages for you. To run unattended, turn it off in NinjaTrader: **Control Center > Tools > Settings > Trading > Confirm order placement**. It only affects orders you place by hand; strategy orders are never confirmed either way.
* **"NinjaTrader is showing a message (or window) that needs your answer".** NinjaTrader showed something during the run, such as an exchange agreement to accept. NT8 Automater stops without pressing anything in it, because the decision is yours. Answer it in NinjaTrader, then turn on any strategies that are still off.
* **"Chosen strategy isn't in NinjaTrader's Strategies tab".** A strategy you chose has been renamed or removed, or is in a workspace NinjaTrader didn't open. Nothing is turned on in that case. Update your choice under **Active Strategies** and click **Save**.
* **Some strategies "could not be enabled".** Turn them on by hand in the Strategies tab; NinjaTrader's Log tab may say why. Increasing **Wait after login** can help.
* **It fails when the screen is locked or I'm connected by Remote Desktop.** Turning strategies on needs an unlocked screen that Windows is actually drawing. See [Running on a VPS](#running-on-a-vps).

## Running on a VPS

To have NinjaTrader start by itself whenever the VPS restarts:

1. Set up Windows to sign in automatically as your trading user. Use Microsoft's [Autologon](https://learn.microsoft.com/sysinternals/downloads/autologon) tool, which stores the password encrypted; avoid registry methods that store it in plain text.
2. In NinjaTrader, turn off **Confirm order placement** (Control Center > Tools > Settings > Trading), and answer any agreements or messages NinjaTrader shows after login. NT8 Automater stops at any NinjaTrader message rather than answer it for you.
3. Sign in as that user, open NT8 Automater, fill in your settings, tick **Run automatically when I sign in to Windows**, and click **Save and run now** to test it.
4. Restart the VPS to check that it all happens without you.

While NT8 Automater is running, keep these in mind:

* **Don't minimize the Remote Desktop window.** When it's minimized, Windows stops drawing the VPS's screen and strategies can't be turned on. To make it keep drawing, on the computer you connect *from*, create the registry value `HKEY_CURRENT_USER\Software\Microsoft\Terminal Server Client\RemoteDesktop_SuppressWhenMinimized` (DWORD) and set it to `2`.
* **Disconnect, don't sign out.** Signing out closes NinjaTrader. Once the run has finished, disconnecting is fine; NinjaTrader keeps running.
* **Make sure the screen doesn't lock** (or a screensaver start) right after the automatic sign-in.

Nobody may be watching the screen on a VPS, so check the notification centre or the log after a restart to confirm your strategies were turned on.

## Advanced: Scripts and Task Scheduler

Run `NT8Automater.exe --headless` to run without a window, for example from Task Scheduler. Once installed, it's at `%LOCALAPPDATA%\TreyThomasCodes.Nt8Automater\current\NT8Automater.exe`; that path stays the same across updates. It uses the settings saved in the window, and these environment variables override them:

* `NT8A_USER` and `NT8A_PASS`: NinjaTrader username and password. If either is set, both are taken from the environment instead of Credential Manager.
* `NT8A_PATH`: path to NinjaTrader.exe.
* `NT8A_LIVE`: `TRUE`/`yes`/`1`/`live` for live trading, `FALSE`/`no`/`0`/`sim` for simulation. As in v1, leave it out for multi-provider mode if no settings have been saved in the window.
* `NT8A_CONN_DELAY`: seconds to wait after login (0 to 3600).

Which strategies to turn on always comes from the window's saved settings. With no saved settings, all strategies are turned on, as in v1.

A path given as the first argument overrides everything else. Output is written to the log file and to the console it was started from. It also shows a Windows notification when it finishes, which stays in the notification centre; clicking it opens that run's log. Add `--no-notify` to turn this off.

Exit codes: `0` success, `1` failure (including any strategy that could not be turned on), `2` stopped with Ctrl+C.

From `cmd`, use `start /wait NT8Automater.exe --headless` so the prompt waits for it to finish.

### Upgrading from v1

v1 was configured only with the environment variables above. The first time you open v2, it offers to move them:

* Your username and password go into Windows Credential Manager, and the other settings into v2's own settings. **Active Strategies** is set to **All strategies**, as in v1; choose **Only the strategies I tick** to pick specific ones.
* The old variables are removed from your Windows account. Variables set for all users, or set by a script or scheduled task, can't be removed automatically. You'll be told which ones are left and where they are, because `NT8A_PASS` keeps your password in plain text.
* If v1 was started automatically (a shortcut or script in your Startup folder, or a scheduled task), v2 offers to switch to its own **Run automatically when I sign in to Windows** setting. Startup-folder shortcuts are removed for you. Scripts and scheduled tasks are left for you to remove, or change a task to use `--headless` to keep using it.

If you say no, you'll be asked again next time.

v1 was named `TreyThomasCodes.Nt8Automater.exe` and came as a zip; v2 is `NT8Automater.exe` and comes with an installer. Once v2 is set up, you can delete v1's folder.

## License

[MPL-2.0](LICENSES/MPL-2.0.txt)
