/*
 * SPDX-FileCopyrightText: © 2024 Trey Thomas <trey@treythomas.codes>
 *
 * SPDX-License-Identifier: MPL-2.0
 */

using System.Runtime.InteropServices;
using CommunityToolkit.WinUI.Notifications;
using TreyThomasCodes.Nt8Automater.Automation;
using TreyThomasCodes.Nt8Automater.Settings;
using Velopack;

namespace TreyThomasCodes.Nt8Automater;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        // Must come first: the installer and updater start the exe with their own arguments and expect it
        // to handle them and exit. Uninstalling also removes what the app registered with Windows.
        VelopackApp.Build()
            // Updates are installed only when the user clicks "Update now", never at the next start by themselves.
            .SetAutoApplyOnStartup(false)
            .OnRestarted(version => AppUpdates.JustUpdatedTo = version.ToString())
            .OnBeforeUninstallFastCallback(_ =>
            {
                try { WindowsStartup.SetEnabled(false); } catch { }
                try { ToastNotificationManagerCompat.Uninstall(); } catch { }
            })
            .Run();

        DesktopNotifier.Initialize();

        // Started by a click on a notification after the run that showed it had exited: either just
        // open that run's log, or carry on and show the window.
        if (DesktopNotifier.LaunchedFromNotification && DesktopNotifier.HandledLaunchFromNotification(TimeSpan.FromSeconds(5)))
            return ExitCodes.Success;

        if (HasFlag(args, "--headless"))
            return RunHeadless(args);

        var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnMainWindowClose };
        app.DispatcherUnhandledException += (_, e) =>
        {
            ReportCrash(e.Exception);
            e.Handled = true;
            app.Shutdown(ExitCodes.Failed);
        };
        MainWindow window;
        try
        {
            window = new MainWindow(autorun: HasFlag(args, "--autorun"));
        }
        catch (Exception ex)
        {
            ReportCrash(ex);
            return ExitCodes.Failed;
        }
        return app.Run(window);
    }

    /// <summary>Last resort for bugs in the window itself, so the app never just vanishes.</summary>
    static void ReportCrash(Exception ex)
    {
        if (Log.FilePath is null)
            Log.StartNewFile();
        Log.FileOnly("Unhandled exception in the window: " + ex);
        System.Windows.MessageBox.Show(
            "NT8 Automater ran into a problem and needs to close.\n\n" +
            (Log.FilePath is { } path
                ? $"Details were saved to:\n{path}\n\nIf you need help, send that file to whoever set up this tool for you."
                : ex.Message),
            "NT8 Automater", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
    }

    /// <summary>No window: for Task Scheduler and scripts. Output goes to the calling console (if any) and the log file.</summary>
    static int RunHeadless(string[] args)
    {
        // This is a GUI exe, so it has no console of its own; borrow the caller's if there is one.
        AttachConsole(ATTACH_PARENT_PROCESS);

        Log.Message += (level, message) =>
        {
            ConsoleColor? color = level switch
            {
                LogLevel.Warn => ConsoleColor.Yellow,
                LogLevel.Error => ConsoleColor.Red,
                LogLevel.Hint => ConsoleColor.Cyan,
                _ => null,
            };
            if (color is { } c) Console.ForegroundColor = c;
            Console.WriteLine(message);
            if (color is not null) Console.ResetColor();
        };

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };

        var commandLinePath = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal));
        var outcome = AutomationRunner.Execute(() => EnvironmentSettings.ResolveHeadless(commandLinePath), cts.Token);
        Console.Out.Flush();

        // Nobody may be watching the console (e.g. Task Scheduler), so also say how it went on screen.
        // The notification outlives this process; clicking it opens the log, since there's no window.
        if (!HasFlag(args, "--no-notify"))
            DesktopNotifier.ShowOutcome(outcome, Log.FilePath ?? Log.LogDirectory);

        return outcome.ExitCode;
    }

    static bool HasFlag(string[] args, string flag) =>
        args.Any(a => a.Equals(flag, StringComparison.OrdinalIgnoreCase));

    const int ATTACH_PARENT_PROCESS = -1;

    [DllImport("kernel32.dll")]
    static extern bool AttachConsole(int processId);
}
