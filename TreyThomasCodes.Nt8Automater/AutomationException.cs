/*
 * SPDX-FileCopyrightText: © 2026 Trey Thomas <trey@treythomas.codes>
 *
 * SPDX-License-Identifier: MPL-2.0
 */

namespace TreyThomasCodes.Nt8Automater;

/// <summary>
/// An expected failure that stops an automation run, such as missing settings or NinjaTrader not
/// responding as expected. <see cref="Exception.Message"/> and <see cref="Hint"/> are written for the
/// end user and are shown to them as-is; unexpected exceptions are reported generically instead.
/// </summary>
public sealed class AutomationException : Exception
{
    public AutomationException()
    {
    }

    public AutomationException(string message)
        : base(message)
    {
    }

    public AutomationException(string message, Exception? innerException)
        : base(message, innerException)
    {
    }

    public AutomationException(string message, string? hint, Exception? innerException = null)
        : base(message, innerException)
    {
        Hint = hint;
    }

    /// <summary>What the user should try next, in plain English.</summary>
    public string? Hint { get; }
}
