/*
 * SPDX-FileCopyrightText: © 2026 Trey Thomas <trey@treythomas.codes>
 *
 * SPDX-License-Identifier: MPL-2.0
 */

namespace TreyThomasCodes.Nt8Automater;

/// <summary>An error whose message is safe and meaningful to show to a non-technical user.</summary>
public sealed class FriendlyException(string message, string? hint = null, Exception? inner = null)
    : Exception(message, inner)
{
    /// <summary>What the user should try next, in plain English.</summary>
    public string? Hint { get; } = hint;
}
