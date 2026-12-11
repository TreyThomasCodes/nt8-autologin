/*
 * SPDX-FileCopyrightText: © 2026 Trey Thomas <trey@treythomas.codes>
 *
 * SPDX-License-Identifier: MPL-2.0
 */

using System.Drawing;
using System.Windows.Forms;

namespace TreyThomasCodes.Nt8Automater;

/// <summary>
/// Shows Windows notifications through a notification-area (tray) icon. Windows 10 and 11 display
/// these as regular notifications. The icon is only visible after the first notification.
/// </summary>
public sealed class DesktopNotifier : IDisposable
{
    const int TimeoutMs = 10_000; // Windows decides the actual duration; this is a hint.

    readonly NotifyIcon _icon;

    /// <summary>Raised on the UI thread when the user clicks the notification or the tray icon.</summary>
    public event Action? Activated;

    public DesktopNotifier()
    {
        _icon = new NotifyIcon
        {
            Icon = LoadAppIcon(),
            Text = "NT8 Automater",
            Visible = false,
        };
        _icon.BalloonTipClicked += (_, _) => Activated?.Invoke();
        _icon.MouseClick += (_, _) => Activated?.Invoke();
    }

    public void Show(string title, string message, bool isError)
    {
        _icon.Visible = true;
        _icon.ShowBalloonTip(TimeoutMs, title, message, isError ? ToolTipIcon.Error : ToolTipIcon.Info);
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }

    /// <summary>The exe's own icon, so this picks up a real app icon once one is added.</summary>
    static Icon LoadAppIcon()
    {
        try
        {
            if (Environment.ProcessPath is { } exe && Icon.ExtractAssociatedIcon(exe) is { } icon)
                return icon;
        }
        catch
        {
            // fall through to the generic icon
        }
        return SystemIcons.Application;
    }
}
