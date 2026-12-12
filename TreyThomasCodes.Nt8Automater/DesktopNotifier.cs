/*
 * SPDX-FileCopyrightText: © 2026 Trey Thomas <trey@treythomas.codes>
 *
 * SPDX-License-Identifier: MPL-2.0
 */

using System.Diagnostics;
using CommunityToolkit.WinUI.Notifications;
using TreyThomasCodes.Nt8Automater.Automation;

namespace TreyThomasCodes.Nt8Automater;

/// <summary>
/// End-of-run Windows notifications. These are real Windows notifications registered to this app, so they
/// stay in the notification centre after the process exits (unlike tray-icon balloons, which Windows
/// removes with their process). Clicking one either opens the run's log (headless runs) or shows the
/// window, relaunching the app first if it has already closed.
/// </summary>
public static class DesktopNotifier
{
    const string ActionKey = "action";
    const string LogKey = "log";
    const string OpenLogAction = "openLog";
    const string ShowWindowAction = "showWindow";

    static readonly TaskCompletionSource<ToastArguments> FirstActivation =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Raised (on a background thread) when a notification asks for the window to be shown.</summary>
    public static event Action? ShowWindowRequested;

    /// <summary>True if Windows started this process because a notification was clicked.</summary>
    public static bool LaunchedFromNotification
    {
        get
        {
            try { return ToastNotificationManagerCompat.WasCurrentProcessToastActivated(); }
            catch { return false; }
        }
    }

    /// <summary>Call once at startup, before anything else, so notification clicks are handled.</summary>
    public static void Initialize()
    {
        try
        {
            ToastNotificationManagerCompat.OnActivated += e =>
            {
                var args = ToastArguments.Parse(e.Argument);
                try
                {
                    if (args.TryGetValue(ActionKey, out var action))
                    {
                        if (action == OpenLogAction && args.TryGetValue(LogKey, out var logPath))
                            OpenFile(logPath);
                        else if (action == ShowWindowAction)
                            ShowWindowRequested?.Invoke();
                    }
                }
                finally
                {
                    // Only after acting on it: a process launched by this click exits as soon as this is set.
                    FirstActivation.TrySetResult(args);
                }
            };
        }
        catch (Exception ex)
        {
            Log.FileOnly($"Couldn't set up notification clicks: {ex.Message}");
        }
    }

    /// <summary>
    /// For a process started by a notification click: waits for the click's details and reports whether it
    /// was fully handled (the log was opened), in which case the process should simply exit.
    /// </summary>
    public static bool HandledLaunchFromNotification(TimeSpan timeout)
    {
        if (!FirstActivation.Task.Wait(timeout))
            return false;
        return FirstActivation.Task.Result.TryGetValue(ActionKey, out var action) && action == OpenLogAction;
    }

    /// <summary>Shows the standard end-of-run notification.</summary>
    /// <param name="logPath">For headless runs: the log to open when clicked. Null for window runs, where clicking shows the window.</param>
    public static void ShowOutcome(RunOutcome outcome, string? logPath)
    {
        if (!Environment.UserInteractive)
            return; // e.g. a scheduled task running without anyone logged on: nowhere to show it

        try
        {
            var builder = new ToastContentBuilder();
            if (logPath is not null)
                builder.AddArgument(ActionKey, OpenLogAction).AddArgument(LogKey, logPath);
            else
                builder.AddArgument(ActionKey, ShowWindowAction);

            builder.AddText(outcome.ExitCode switch
            {
                ExitCodes.Success => "NinjaTrader is ready",
                ExitCodes.Stopped => "NT8 Automater stopped",
                _ => "NT8 Automater needs attention",
            });
            builder.AddText(outcome.Summary);
            if (outcome.ExitCode != ExitCodes.Success)
                builder.AddText(logPath is not null ? "Click to open the log." : "Click for details.");

            builder.Show();
        }
        catch (Exception ex)
        {
            Log.FileOnly($"Couldn't show a notification: {ex.Message}");
        }
    }

    static void OpenFile(string path)
    {
        try
        {
            // Notepad rather than the .log file association, which many PCs don't have (it can fall
            // through to a browser or an "open with" prompt).
            if (File.Exists(path))
                Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { path }, UseShellExecute = false });
            else
                Process.Start(new ProcessStartInfo(Log.LogDirectory) { UseShellExecute = true }); // log was cleaned up; show the folder
        }
        catch (Exception ex)
        {
            Log.FileOnly($"Couldn't open {path}: {ex.Message}");
        }
    }
}
