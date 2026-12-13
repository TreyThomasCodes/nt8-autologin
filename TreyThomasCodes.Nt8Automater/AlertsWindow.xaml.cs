/*
 * SPDX-FileCopyrightText: © 2026 Trey Thomas <trey@treythomas.codes>
 *
 * SPDX-License-Identifier: MPL-2.0
 */

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TreyThomasCodes.Nt8Automater.Automation;
using TreyThomasCodes.Nt8Automater.Settings;

namespace TreyThomasCodes.Nt8Automater;

/// <summary>Sets up remote alerts (ntfy, Discord, custom webhook) and the optional check-in address.</summary>
public partial class AlertsWindow : Window
{
    public AlertSettings Result { get; private set; }

    public AlertsWindow(AlertSettings current)
    {
        InitializeComponent();
        Result = current.Clone();

        ServiceBox.SelectedItem = ServiceBox.Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == current.Service.ToString());
        NtfyTopicBox.Text = current.NtfyTopic.Length > 0 ? current.NtfyTopic : AlertSettings.NewNtfyTopic();
        NtfyServerBox.Text = current.NtfyServer;
        DiscordUrlBox.Text = current.DiscordWebhookUrl;
        WebhookUrlBox.Text = current.CustomWebhookUrl;
        OnlyProblemsRadio.IsChecked = current.OnlyProblems;
        EveryRunRadio.IsChecked = !current.OnlyProblems;
        CheckInBox.Text = current.CheckInUrl;
    }

    AlertService SelectedService =>
        Enum.Parse<AlertService>((string)((ComboBoxItem)ServiceBox.SelectedItem).Tag);

    void ServiceBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NtfyPanel is null)
            return; // still loading
        var service = SelectedService;
        NtfyPanel.Visibility = service == AlertService.Ntfy ? Visibility.Visible : Visibility.Collapsed;
        DiscordPanel.Visibility = service == AlertService.Discord ? Visibility.Visible : Visibility.Collapsed;
        WebhookPanel.Visibility = service == AlertService.Webhook ? Visibility.Visible : Visibility.Collapsed;
        WhenPanel.Visibility = service == AlertService.None ? Visibility.Collapsed : Visibility.Visible;
        TestButton.IsEnabled = service != AlertService.None;
        StatusText.Text = "";
    }

    void CopyTopic_Click(object sender, RoutedEventArgs e)
    {
        Clipboard.SetText(NtfyTopicBox.Text.Trim());
        ShowStatus("Topic copied.", isError: false);
    }

    async void TestButton_Click(object sender, RoutedEventArgs e)
    {
        if (ReadForm() is not { } settings)
            return;
        TestButton.IsEnabled = false;
        ShowStatus("Sending...", isError: false);
        var error = await AlertSender.SendTestAsync(settings);
        TestButton.IsEnabled = true;
        ShowStatus(error is null ? "Test alert sent. Check that it arrived." : $"The test alert couldn't be sent: {error}", error is not null);
    }

    void OkButton_Click(object sender, RoutedEventArgs e)
    {
        if (ReadForm() is not { } settings)
            return;
        Result = settings;
        DialogResult = true;
    }

    /// <summary>The form's values, or null (after saying why) if something needed is missing or invalid.</summary>
    AlertSettings? ReadForm()
    {
        var s = Result.Clone();
        s.Service = SelectedService;
        s.NtfyTopic = NtfyTopicBox.Text.Trim();
        s.NtfyServer = NtfyServerBox.Text.Trim().Length > 0 ? NtfyServerBox.Text.Trim() : AlertSettings.DefaultNtfyServer;
        s.DiscordWebhookUrl = DiscordUrlBox.Text.Trim();
        s.CustomWebhookUrl = WebhookUrlBox.Text.Trim();
        s.OnlyProblems = OnlyProblemsRadio.IsChecked == true;
        s.CheckInUrl = CheckInBox.Text.Trim();

        var problem = s.Service switch
        {
            AlertService.Ntfy when s.NtfyTopic.Length < 12 =>
                "Use a long topic name (at least 12 characters) so others can't guess it.",
            AlertService.Ntfy => AlertSender.ValidateUrl(s.NtfyServer, "ntfy server"),
            AlertService.Discord when !s.DiscordWebhookUrl.Contains("/api/webhooks/", StringComparison.OrdinalIgnoreCase) =>
                "That doesn't look like a Discord webhook address. In Discord, use Copy Webhook URL and paste it here.",
            AlertService.Webhook => AlertSender.ValidateUrl(s.CustomWebhookUrl, "webhook address"),
            _ => null,
        };
        if (problem is null && s.CheckInUrl.Length > 0)
            problem = AlertSender.ValidateUrl(s.CheckInUrl, "check-in address");

        if (problem is not null)
        {
            ShowStatus(problem, isError: true);
            return null;
        }
        return s;
    }

    void ShowStatus(string text, bool isError)
    {
        StatusText.Text = text;
        StatusText.Foreground = isError ? new SolidColorBrush(Color.FromRgb(0xC4, 0x2B, 0x1C)) : Brushes.DimGray;
    }
}
