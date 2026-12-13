/*
 * SPDX-FileCopyrightText: © 2026 Trey Thomas <trey@treythomas.codes>
 *
 * SPDX-License-Identifier: MPL-2.0
 */

using System.Reflection;

namespace TreyThomasCodes.Nt8Automater.Automation;

public static class ExitCodes
{
    public const int Success = 0;
    public const int Failed = 1;
    public const int Stopped = 2;
}

/// <param name="ExitCode">One of <see cref="ExitCodes"/>.</param>
/// <param name="Summary">One plain-English line describing the outcome, e.g. for a notification.</param>
public sealed record RunOutcome(int ExitCode, string Summary);

/// <summary>Runs the automation with a fresh log file and turns every outcome into user-facing messages and an exit code.</summary>
public static class AutomationRunner
{
    /// <param name="getOptions">Builds the options; any <see cref="AutomationException"/> it throws is reported like a run failure.</param>
    public static RunOutcome Execute(Func<AutomationOptions> getOptions, CancellationToken ct)
    {
        Log.StartNewFile();
        Log.FileOnly($"NT8Automater {Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion} on {Environment.OSVersion}");

        int exitCode;
        string summary;
        try
        {
            summary = NinjaTraderAutomator.Run(getOptions(), ct);
            exitCode = ExitCodes.Success;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            Log.Warn("Stopped before finishing. NinjaTrader was left as it was; check it before trading.");
            exitCode = ExitCodes.Stopped;
            summary = "Stopped before finishing. Check NinjaTrader before trading.";
        }
        catch (AutomationException ex)
        {
            Log.Error(ex.Message);
            if (ex.Hint is not null)
                Log.Hint(ex.Hint);
            if (ex.InnerException is not null)
                Log.FileOnly(ex.InnerException.ToString());
            exitCode = ExitCodes.Failed;
            summary = ex.Message;
        }
        catch (Exception ex)
        {
            Log.Error("Something unexpected went wrong while controlling NinjaTrader.");
            Log.Hint("Check NinjaTrader for any error or pop-up windows, then try again.");
            Log.FileOnly(ex.ToString());
            exitCode = ExitCodes.Failed;
            summary = "Something unexpected went wrong while controlling NinjaTrader.";
        }

        var outcome = new RunOutcome(exitCode, summary);
        AlertSender.AfterRun(outcome);

        if (exitCode == ExitCodes.Failed && Log.FilePath is not null)
            Log.Info($"Details were saved to: {Log.FilePath}. If you need help, send that file to whoever set up this tool for you.");
        Log.FileOnly($"Exit code {exitCode}");
        return outcome;
    }
}
