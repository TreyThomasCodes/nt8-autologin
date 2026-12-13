/*
 * SPDX-FileCopyrightText: © 2026 Trey Thomas <trey@treythomas.codes>
 *
 * SPDX-License-Identifier: MPL-2.0
 */

using System.Security.Cryptography;

namespace TreyThomasCodes.Nt8Automater.Settings;

public enum AlertService
{
    None,

    /// <summary>ntfy.sh (or a self-hosted ntfy server): free phone app, no account.</summary>
    Ntfy,

    /// <summary>A Discord channel webhook.</summary>
    Discord,

    /// <summary>Any URL, which receives a JSON POST.</summary>
    Webhook,
}

/// <summary>
/// Remote alerts, for when nobody is watching the screen (e.g. a VPS). The topic and URLs act as passwords
/// (anyone who has them can read or post alerts), but can't do anything to NinjaTrader.
/// </summary>
public sealed class AlertSettings
{
    public const string DefaultNtfyServer = "https://ntfy.sh";

    public AlertService Service { get; set; } = AlertService.None;
    public string NtfyServer { get; set; } = DefaultNtfyServer;
    public string NtfyTopic { get; set; } = "";
    public string DiscordWebhookUrl { get; set; } = "";
    public string CustomWebhookUrl { get; set; } = "";

    /// <summary>True: alert only when a run fails or is stopped. False: after every run.</summary>
    public bool OnlyProblems { get; set; } = true;

    /// <summary>Opened after every successful run, for dead-man's-switch services such as healthchecks.io.</summary>
    public string CheckInUrl { get; set; } = "";

    public AlertSettings Clone() => (AlertSettings)MemberwiseClone();

    /// <summary>A hard-to-guess ntfy topic. ntfy topics are public to anyone who knows the name.</summary>
    public static string NewNtfyTopic()
    {
        // 16 characters from 32 (5 bits each, no bias since 256 % 32 == 0) = 80 bits: far beyond guessable.
        // Grouped in fours (e.g. nt8a-ke6z-bviw-7x7p-szu5) because people type it into a phone app by hand.
        const string alphabet = "abcdefghijkmnpqrstuvwxyz23456789"; // no look-alikes (l/1, o/0)
        var chars = RandomNumberGenerator.GetBytes(16).Select(b => alphabet[b % alphabet.Length]).ToArray();
        return "nt8a-" + string.Join("-", chars.Chunk(4).Select(group => new string(group)));
    }
}
