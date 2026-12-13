/*
 * SPDX-FileCopyrightText: © 2026 Trey Thomas <trey@treythomas.codes>
 *
 * SPDX-License-Identifier: MPL-2.0
 */

using System.Net.Http;
using System.Text;
using System.Text.Json;
using TreyThomasCodes.Nt8Automater.Settings;

namespace TreyThomasCodes.Nt8Automater.Automation;

/// <summary>Sends remote alerts (ntfy, Discord, custom webhook) and check-in pings.</summary>
public static class AlertSender
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    /// <summary>After a run: alert as configured, and check in if it succeeded. Problems are logged, never thrown.</summary>
    public static void AfterRun(RunOutcome outcome)
    {
        AlertSettings alerts;
        try { alerts = AppSettings.Load().Alerts; }
        catch { return; }

        var isProblem = outcome.ExitCode != ExitCodes.Success;
        if (alerts.Service != AlertService.None && (isProblem || !alerts.OnlyProblems))
        {
            var (eventName, title) = outcome.ExitCode switch
            {
                ExitCodes.Success => ("success", "NinjaTrader is ready"),
                ExitCodes.Stopped => ("stopped", "NT8 Automater stopped"),
                _ => ("failed", "NT8 Automater needs attention"),
            };
            if (SendAsync(alerts, eventName, title, outcome.Summary, isProblem, outcome.ExitCode).GetAwaiter().GetResult() is { } error)
                Log.Warn($"Couldn't send the alert: {error}");
            else
                Log.FileOnly($"Alert sent via {alerts.Service}.");
        }

        if (!isProblem && alerts.CheckInUrl.Length > 0)
        {
            if (CheckInAsync(alerts.CheckInUrl).GetAwaiter().GetResult() is { } error)
                Log.Warn($"Couldn't check in: {error}");
            else
                Log.FileOnly("Checked in.");
        }
    }

    /// <summary>Sends a test alert with the given (possibly unsaved) settings. Returns an error message, or null if it worked.</summary>
    public static Task<string?> SendTestAsync(AlertSettings alerts) =>
        SendAsync(alerts, "test", "NT8 Automater test alert", "If you can see this, alerts are working.", isProblem: false, exitCode: null);

    /// <summary>Returns an error message in plain English, or null if the alert was accepted.</summary>
    static async Task<string?> SendAsync(AlertSettings alerts, string eventName, string title, string message, bool isProblem, int? exitCode)
    {
        var machine = Environment.MachineName;
        try
        {
            using var response = alerts.Service switch
            {
                AlertService.Ntfy => await PostJsonAsync(
                    alerts.NtfyServer.TrimEnd('/') + "/",
                    new
                    {
                        topic = alerts.NtfyTopic,
                        title,
                        message = $"{message}\n({machine})",
                        priority = isProblem ? 4 : 3, // 4 = high: makes the phone buzz even when quiet
                        tags = new[] { isProblem ? "warning" : "white_check_mark" },
                    }),

                AlertService.Discord => await PostJsonAsync(
                    alerts.DiscordWebhookUrl,
                    new
                    {
                        username = "NT8 Automater",
                        content = Truncate($"{(isProblem ? "⚠️" : "✅")} **{title}** ({machine})\n{message}", 1900),
                    }),

                AlertService.Webhook => await PostJsonAsync(
                    alerts.CustomWebhookUrl,
                    new
                    {
                        app = "NT8 Automater",
                        @event = eventName, // success, failed, stopped or test
                        title,
                        message,
                        machine,
                        exitCode,
                        time = DateTimeOffset.Now,
                    }),

                _ => null,
            };

            if (response is null)
                return "no alert service is chosen.";
            return response.IsSuccessStatusCode
                ? null
                : $"the service answered \"{(int)response.StatusCode} {response.ReasonPhrase}\". Check the address or topic.";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or UriFormatException)
        {
            return ex is TaskCanceledException
                ? "the service didn't answer in time. Check your internet connection."
                : $"{ex.Message} Check the address and your internet connection.";
        }
    }

    static async Task<string?> CheckInAsync(string url)
    {
        try
        {
            using var response = await Http.GetAsync(url);
            return response.IsSuccessStatusCode ? null : $"the check-in service answered \"{(int)response.StatusCode} {response.ReasonPhrase}\".";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or UriFormatException)
        {
            return ex is TaskCanceledException ? "the check-in service didn't answer in time." : ex.Message;
        }
    }

    /// <summary>Checks an address the user typed; returns a plain-English problem, or null if it looks usable.</summary>
    public static string? ValidateUrl(string url, string what)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            return $"The {what} must be a full web address starting with https://.";
        return null;
    }

    /// <summary>
    /// POSTs JSON with a Content-Length. (PostAsJsonAsync streams it chunked, which some webhook receivers reject.)
    /// </summary>
    static Task<HttpResponseMessage> PostJsonAsync(string url, object body) =>
        Http.PostAsync(url, new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"));

    static string Truncate(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
}
