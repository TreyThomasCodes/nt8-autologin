/*
 * SPDX-FileCopyrightText: © 2026 Trey Thomas <trey@treythomas.codes>
 *
 * SPDX-License-Identifier: MPL-2.0
 */

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using TreyThomasCodes.Nt8Automater.Automation;
using TreyThomasCodes.Nt8Automater.Settings;

namespace TreyThomasCodes.Nt8Automater;

public sealed record LogLine(string Text, Brush Brush);

public partial class MainWindow : Window
{
    const int AutoCloseSeconds = 15;

    static readonly Brush InfoBrush = Frozen(Color.FromRgb(0x20, 0x20, 0x20));
    static readonly Brush WarnBrush = Frozen(Color.FromRgb(0x9A, 0x5B, 0x00));
    static readonly Brush ErrorBrush = Frozen(Color.FromRgb(0xC4, 0x2B, 0x1C));
    static readonly Brush HintBrush = Frozen(Color.FromRgb(0x0B, 0x5C, 0xAD));

    readonly ObservableCollection<LogLine> _lines = [];
    readonly bool _autorun;
    CancellationTokenSource? _cts;
    DispatcherTimer? _closeTimer;
    int _closeIn;

    public MainWindow(bool autorun)
    {
        InitializeComponent();
        _autorun = autorun;
        LogList.ItemsSource = _lines;

        Log.Message += OnLogMessage;
        Closed += (_, _) => Log.Message -= OnLogMessage;

        LoadForm();
        WindowsStartup.RefreshPathIfEnabled();
        Loaded += OnLoaded;
    }

    async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_autorun)
            return;
        if (!IsFormComplete())
        {
            StatusText.Text = "Finish filling in your settings, then click \"Save and run now\".";
            return;
        }
        await StartRunAsync(closeWhenDone: true);
    }

    // ---------- Settings form ----------

    void LoadForm()
    {
        var settings = AppSettings.Load();
        var firstRun = !AppSettings.Exists;

        NinjaTraderCredentials? creds = null;
        try { creds = CredentialStore.Read(); }
        catch (Exception ex)
        {
            Log.Warn("Your saved login couldn't be read. Please enter your username and password again.");
            Log.FileOnly(ex.ToString());
        }

        UserBox.Text = creds?.UserName ?? (firstRun ? EnvironmentSettings.User : null) ?? "";
        PassBox.Password = creds?.Password ?? (firstRun ? EnvironmentSettings.Password : null) ?? "";

        var mode = settings.Mode;
        var path = settings.NinjaTraderPath;
        var delay = settings.ConnectionDelaySeconds;
        if (firstRun)
        {
            // Carry over a v1 (environment variable) setup so existing users don't start from scratch.
            try { if (EnvironmentSettings.Live is { } live) mode = EnvironmentSettings.ParseTradingMode(live); }
            catch (FriendlyException) { /* leave default */ }
            path = EnvironmentSettings.Path ?? path;
            if (EnvironmentSettings.ConnDelay is { } d && int.TryParse(d, out var parsed)
                && parsed is >= 0 and <= AppSettings.MaxConnectionDelaySeconds)
                delay = parsed;
        }

        ModeBox.SelectedItem = ModeBox.Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == mode.ToString());
        PathBox.Text = path;
        DelayBox.Text = delay.ToString();
        StartupBox.IsChecked = WindowsStartup.IsEnabled;
    }

    bool IsFormComplete() =>
        !string.IsNullOrWhiteSpace(UserBox.Text)
        && PassBox.Password.Length > 0
        && File.Exists(PathBox.Text.Trim())
        && int.TryParse(DelayBox.Text.Trim(), out _);

    /// <summary>Validates the form, saves it, and returns the options to run with; null (after telling the user why) if invalid.</summary>
    AutomationOptions? SaveForm()
    {
        var user = UserBox.Text.Trim();
        var pass = PassBox.Password;
        var path = PathBox.Text.Trim().Trim('"');
        var mode = Enum.Parse<TradingMode>((string)((ComboBoxItem)ModeBox.SelectedItem).Tag);

        if (user.Length == 0)
            return Invalid("Please enter your NinjaTrader username.", UserBox);
        if (pass.Length == 0)
            return Invalid("Please enter your NinjaTrader password.", PassBox);
        if (!File.Exists(path))
            return Invalid("NinjaTrader wasn't found at that location. Click Browse... to find NinjaTrader.exe.", PathBox);
        if (!int.TryParse(DelayBox.Text.Trim(), out var delay) || delay is < 0 or > AppSettings.MaxConnectionDelaySeconds)
            return Invalid($"\"Wait after login\" must be a whole number of seconds from 0 to {AppSettings.MaxConnectionDelaySeconds}.", DelayBox);

        try
        {
            new AppSettings { NinjaTraderPath = path, Mode = mode, ConnectionDelaySeconds = delay }.Save();
            CredentialStore.Write(new NinjaTraderCredentials(user, pass));
            WindowsStartup.SetEnabled(StartupBox.IsChecked == true);
        }
        catch (Exception ex)
        {
            Log.FileOnly(ex.ToString());
            MessageBox.Show(this, $"Your settings couldn't be saved:\n\n{ex.Message}", "NT8 Automater",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return null;
        }

        return new AutomationOptions(path, user, pass, mode, delay);
    }

    AutomationOptions? Invalid(string message, Control field)
    {
        MessageBox.Show(this, message, "NT8 Automater", MessageBoxButton.OK, MessageBoxImage.Warning);
        field.Focus();
        return null;
    }

    // ---------- Running ----------

    async Task StartRunAsync(bool closeWhenDone)
    {
        var options = SaveForm();
        if (options is null)
            return;

        StopCloseCountdown();
        _lines.Clear();
        SetRunning(true);
        StatusText.Text = "Working...";

        // Get out of the way: the automation clicks inside NinjaTrader and must not hit this window.
        WindowState = WindowState.Minimized;

        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        var exitCode = await Task.Run(() => AutomationRunner.Execute(() => options, token));
        _cts.Dispose();
        _cts = null;

        SetRunning(false);
        WindowState = WindowState.Normal;
        Activate();

        StatusText.Text = exitCode switch
        {
            ExitCodes.Success => "Finished successfully.",
            ExitCodes.Stopped => "Stopped.",
            _ => "Something went wrong. See the messages above.",
        };

        if (exitCode == ExitCodes.Success && closeWhenDone)
            StartCloseCountdown();
    }

    void SetRunning(bool running)
    {
        SettingsGroup.IsEnabled = !running;
        RunButton.IsEnabled = !running;
        SaveButton.IsEnabled = !running;
        StopButton.IsEnabled = running;
    }

    void OnLogMessage(LogLevel level, string message)
    {
        var brush = level switch
        {
            LogLevel.Warn => WarnBrush,
            LogLevel.Error => ErrorBrush,
            LogLevel.Hint => HintBrush,
            _ => InfoBrush,
        };
        Dispatcher.BeginInvoke(() =>
        {
            var line = new LogLine(message, brush);
            _lines.Add(line);
            LogList.ScrollIntoView(line);
        });
    }

    void StartCloseCountdown()
    {
        _closeIn = AutoCloseSeconds;
        KeepOpenButton.Visibility = Visibility.Visible;
        _closeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _closeTimer.Tick += (_, _) =>
        {
            if (--_closeIn <= 0)
            {
                StopCloseCountdown();
                Close();
                return;
            }
            StatusText.Text = $"Finished successfully. Closing in {_closeIn} seconds.";
        };
        StatusText.Text = $"Finished successfully. Closing in {_closeIn} seconds.";
        _closeTimer.Start();
    }

    void StopCloseCountdown()
    {
        _closeTimer?.Stop();
        _closeTimer = null;
        KeepOpenButton.Visibility = Visibility.Collapsed;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_cts is not null)
        {
            var answer = MessageBox.Show(this,
                "NT8 Automater is still working. Stop it and close?\n\nNinjaTrader will be left as it is; check it before trading.",
                "NT8 Automater", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes)
            {
                e.Cancel = true;
                return;
            }
            _cts.Cancel();
        }
        base.OnClosing(e);
    }

    // ---------- Buttons ----------

    async void RunButton_Click(object sender, RoutedEventArgs e) => await StartRunAsync(closeWhenDone: false);

    void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (SaveForm() is not null)
            StatusText.Text = "Settings saved.";
    }

    void StopButton_Click(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        StopButton.IsEnabled = false;
        StatusText.Text = "Stopping...";
    }

    void BrowseButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Find NinjaTrader.exe",
            Filter = "NinjaTrader|NinjaTrader.exe|Programs (*.exe)|*.exe",
        };
        var current = PathBox.Text.Trim().Trim('"');
        if (Path.GetDirectoryName(current) is { } dir && Directory.Exists(dir))
            dialog.InitialDirectory = dir;
        if (dialog.ShowDialog(this) == true)
            PathBox.Text = dialog.FileName;
    }

    void KeepOpenButton_Click(object sender, RoutedEventArgs e)
    {
        StopCloseCountdown();
        StatusText.Text = "Finished successfully.";
    }

    void OpenLogsButton_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(Log.LogDirectory);
        Process.Start(new ProcessStartInfo(Log.LogDirectory) { UseShellExecute = true });
    }

    static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
