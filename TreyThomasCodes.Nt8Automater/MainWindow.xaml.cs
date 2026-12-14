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
    AlertSettings _alerts = new();
    CancellationTokenSource? _cts;
    DispatcherTimer? _closeTimer;
    int _closeIn;

    public MainWindow(bool autorun)
    {
        InitializeComponent();
        _autorun = autorun;
        LogList.ItemsSource = _lines;

        Log.Message += OnLogMessage;
        Action showWindow = () => Dispatcher.BeginInvoke(BringToFront);
        DesktopNotifier.ShowWindowRequested += showWindow;
        Closed += (_, _) =>
        {
            Log.Message -= OnLogMessage;
            DesktopNotifier.ShowWindowRequested -= showWindow;
        };

        VersionText.Text = AppUpdates.CurrentVersion is { } version ? $"Version {version}" : "Development build";
        if (AppUpdates.CurrentVersion is not null)
        {
            SetChannel(AppSettings.Load().BetaUpdates);
            UpdatesChoice.Visibility = Visibility.Visible;
        }
        if (AppUpdates.JustUpdatedTo is { } updatedTo)
            StatusText.Text = $"Updated to version {updatedTo}.";

        LoadForm();
        WindowsStartup.RefreshPathIfEnabled();
        Loaded += OnLoaded;
    }

    async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_autorun)
        {
            // Only offered when someone is at the keyboard; never block an automatic run with a question.
            OfferV1Migration();
            // Likewise updates: automatic runs never check, so an unattended start can't be held up or changed.
            await ShowUpdateIfAvailableAsync();
            return;
        }
        if (!IsFormComplete())
        {
            StatusText.Text = "Finish filling in your settings, then click \"Save and run now\".";
            return;
        }
        await StartRunAsync(closeWhenDone: true);
    }

    // ---------- Updates ----------

    UpdateOffer? _updateOffer;
    bool _updating;

    bool BetaUpdates => ChannelBox.SelectedIndex == 1;
    bool _settingChannel;

    /// <summary>Selects Stable or Beta without treating it as the user's choice.</summary>
    void SetChannel(bool beta)
    {
        _settingChannel = true;
        ChannelBox.SelectedIndex = beta ? 1 : 0;
        _settingChannel = false;
    }

    async Task ShowUpdateIfAvailableAsync()
    {
        // No toggling or installing mid-check, so the banner always matches the checkbox.
        ChannelBox.IsEnabled = UpdateButton.IsEnabled = false;
        try { _updateOffer = await AppUpdates.CheckAsync(BetaUpdates); }
        finally
        {
            ChannelBox.IsEnabled = !_updating;
            UpdateButton.IsEnabled = !_updating && _cts is null;
        }
        if (_updateOffer is null)
        {
            UpdateBanner.Visibility = Visibility.Collapsed;
            return;
        }

        UpdateText.Text = _updateOffer is UpdateOffer.ReadyToApply
            ? $"Version {_updateOffer.Version} is downloaded and ready to install."
            : $"A new version of NT8 Automater ({_updateOffer.Version}) is available.";
        UpdateBanner.Visibility = Visibility.Visible;
    }

    async void ChannelBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_settingChannel)
            return;

        var beta = BetaUpdates;
        if (beta && MessageBox.Show(this,
                "Beta versions let you try new features before everyone else, but they may have problems.\n\n" +
                "Don't use them on the computer you trade live with. Updates are still only installed when you click Update now.\n\n" +
                "Switch to beta updates?",
                "NT8 Automater", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            SetChannel(false);
            return;
        }

        try
        {
            var settings = AppSettings.Load();
            settings.BetaUpdates = beta;
            settings.Save();
        }
        catch (Exception ex)
        {
            Log.FileOnly(ex.ToString());
            MessageBox.Show(this, $"This setting couldn't be saved:\n\n{ex.Message}", "NT8 Automater",
                MessageBoxButton.OK, MessageBoxImage.Error);
            SetChannel(!beta);
            return;
        }

        // Switching back never downgrades, so say so rather than let "Stable" suggest it already happened.
        StatusText.Text = !beta && AppUpdates.CurrentVersion is { } current && current.Contains('-')
            ? $"You'll stay on {current} until the next stable version comes out."
            : "";
        await ShowUpdateIfAvailableAsync();
    }

    void WhatsNewButton_Click(object sender, RoutedEventArgs e)
    {
        if (_updateOffer is not null)
            OpenInBrowser(AppUpdates.ReleasePage(_updateOffer.Version));
    }

    async void UpdateButton_Click(object sender, RoutedEventArgs e)
    {
        if (_updateOffer is null || _cts is not null)
            return;

        _updating = true;
        RunButton.IsEnabled = SaveButton.IsEnabled = UpdateButton.IsEnabled = ChannelBox.IsEnabled = false;
        UpdateText.Text = "Downloading the update...";
        try
        {
            // Closes this window and starts the new version once it's installed.
            await AppUpdates.InstallAndRestartAsync(_updateOffer, BetaUpdates,
                percent => Dispatcher.BeginInvoke(() => UpdateText.Text = $"Downloading the update... {percent}%"));
        }
        catch (Exception ex)
        {
            Log.FileOnly("Update failed: " + ex);
            UpdateText.Text = "The update couldn't be installed. Check your internet connection and try again, " +
                              "or download the latest version from the website (What's new).";
            _updating = false;
            RunButton.IsEnabled = SaveButton.IsEnabled = UpdateButton.IsEnabled = ChannelBox.IsEnabled = true;
        }
    }

    static void OpenInBrowser(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { Log.FileOnly($"Couldn't open {url}: {ex.Message}"); }
    }

    // ---------- Moving a v1 setup ----------

    void OfferV1Migration()
    {
        bool needed;
        try { needed = V1Migration.IsNeeded; }
        catch (Exception ex)
        {
            Log.FileOnly($"Couldn't check for v1 settings: {ex}");
            return;
        }
        if (!needed)
            return;

        var answer = MessageBox.Show(this,
            "Settings from the previous version of NT8 Automater were found on this computer.\n\n" +
            "That version kept your password in plain text. Move your settings into secure storage " +
            "and remove the old copies? (Recommended)",
            "NT8 Automater: migrate settings", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
        {
            Log.Info("Your old settings were left as they are. You'll be asked again next time you open NT8 Automater.");
            return;
        }

        MigrationReport report;
        try
        {
            report = V1Migration.Migrate();
        }
        catch (Exception ex)
        {
            Log.FileOnly($"v1 migration failed: {ex}");
            MessageBox.Show(this,
                $"Your old settings couldn't be moved:\n\n{ex.Message}\n\nYou can enter them here and click Save instead.",
                "NT8 Automater", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        OfferStartupReplacement(report);
        LoadForm();

        foreach (var line in report.Done)
            Log.Info("✓ " + line);
        foreach (var line in report.ToDo)
            Log.Warn(line);

        var summary = "Your settings were moved.";
        if (report.ToDo.Count > 0)
            summary += "\n\nA few things still need your attention:\n\n" + string.Join("\n\n", report.ToDo.Select(t => "• " + t)) +
                       "\n\nThis list is also shown in the main window.";
        MessageBox.Show(this, summary, "NT8 Automater",
            MessageBoxButton.OK, report.ToDo.Count > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
    }

    /// <summary>
    /// A v1 auto-start (shortcut, script or task) now just opens this window, so offer to switch to the
    /// built-in "Run automatically when I sign in" setting and remove what we safely can.
    /// </summary>
    void OfferStartupReplacement(MigrationReport report)
    {
        List<LegacyStartupItem> items;
        try { items = LegacyStartup.Find(); }
        catch (Exception ex)
        {
            Log.FileOnly($"Couldn't look for old startup entries: {ex}");
            return;
        }
        if (items.Count == 0)
            return;

        var list = string.Join("\n", items.Select(i => "• " + Capitalize(i.Description)));
        var answer = MessageBox.Show(this,
            $"The previous version was set up to start automatically:\n\n{list}\n\n" +
            "This version starts differently, so that would now just open this window. " +
            "Switch to the new \"Run automatically when I sign in to Windows\" setting instead? (Recommended)",
            "NT8 Automater: automatic start", MessageBoxButton.YesNo, MessageBoxImage.Question);

        if (answer != MessageBoxResult.Yes)
        {
            foreach (var item in items)
                report.ToDo.Add(
                    $"{Capitalize(item.Description)} will now open this window instead of logging in. " +
                    "Tick \"Run automatically when I sign in to Windows\" and remove it, or change it to use --headless.");
            return;
        }

        try
        {
            WindowsStartup.SetEnabled(true);
            report.Done.Add("Turned on \"Run automatically when I sign in to Windows\".");
        }
        catch (Exception ex)
        {
            Log.FileOnly($"Couldn't enable startup: {ex}");
            report.ToDo.Add("\"Run automatically when I sign in to Windows\" couldn't be turned on. Tick it and click Save.");
        }

        foreach (var item in items)
        {
            if (item.Remove is { } remove)
            {
                try
                {
                    remove();
                    report.Done.Add($"Removed {item.Description}.");
                    continue;
                }
                catch (Exception ex)
                {
                    Log.FileOnly($"Couldn't remove {item.Description}: {ex}");
                }
            }
            report.ToDo.Add(item.ManualAdvice + " Until then, NT8 Automater may start twice when you sign in.");
        }
    }

    static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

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
            // In v1, leaving NT8A_LIVE out meant multi-provider mode.
            if (EnvironmentSettings.Live is null && EnvironmentSettings.AnyV1VariableSet)
                mode = TradingMode.MultiProvider;
            try { if (EnvironmentSettings.Live is { } live) mode = EnvironmentSettings.ParseTradingMode(live); }
            catch (AutomationException) { /* leave default */ }
            path = EnvironmentSettings.Path ?? path;
            if (EnvironmentSettings.ConnDelay is { } d && int.TryParse(d, out var parsed)
                && parsed is >= 0 and <= AppSettings.MaxConnectionDelaySeconds)
                delay = parsed;
        }

        // v1 turned on every strategy; keep that for v1 setups so their first v2 run doesn't turn nothing on.
        var selection = firstRun && EnvironmentSettings.AnyV1VariableSet ? StrategySelection.All : settings.Strategies;
        // Automatic runs don't read NinjaTrader's database while the window opens, so the boot path stays as short as it was.
        Strategies.Load(selection, settings.ChosenStrategies, readNinjaTrader: !_autorun);
        _alerts = settings.Alerts;
        UpdateAlertsSummary();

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


    void UpdateAlertsSummary()
    {
        var where = _alerts.Service switch
        {
            AlertService.Ntfy => "ntfy phone app",
            AlertService.Discord => "Discord",
            AlertService.Webhook => "custom webhook",
            _ => null,
        };
        var text = where is null ? "Off" : $"{where}, {(_alerts.OnlyProblems ? "when something goes wrong" : "after every run")}";
        if (_alerts.CheckInUrl.Length > 0)
            text += " · check-in on";
        AlertsSummary.Text = text;
    }

    void AlertsButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new AlertsWindow(_alerts) { Owner = this };
        if (dialog.ShowDialog() != true)
            return;
        _alerts = dialog.Result;
        UpdateAlertsSummary();
    }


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
        var selection = Strategies.Selection;
        var chosen = Strategies.Chosen;
        if (selection == StrategySelection.Chosen && chosen.Count == 0)
            return Invalid("Tick at least one strategy under \"Active Strategies\". To only start NinjaTrader and log in, choose \"None\".", Strategies);

        try
        {
            var settings = AppSettings.Load(); // keep fields the form doesn't show, such as V1MigrationDone
            settings.NinjaTraderPath = path;
            settings.Mode = mode;
            settings.ConnectionDelaySeconds = delay;
            settings.Strategies = selection;
            settings.ChosenStrategies = chosen;
            settings.Alerts = _alerts;
            settings.Save();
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

        return new AutomationOptions(path, user, pass, mode, delay,
            selection switch
            {
                StrategySelection.Chosen => chosen.ToHashSet(),
                StrategySelection.None => [], // empty: log in only
                _ => null,
            });
    }

    AutomationOptions? Invalid(string message, Control field)
    {
        MessageBox.Show(this, message, "NT8 Automater", MessageBoxButton.OK, MessageBoxImage.Warning);
        field.Focus();
        return null;
    }

    // ---------- Running ----------

    const int StartCountdownSeconds = 5;

    /// <summary>A few seconds' notice before a run takes over the keyboard and mouse. False if stopped meanwhile.</summary>
    async Task<bool> CountDownToStartAsync(CancellationToken ct)
    {
        _lines.Add(new LogLine(
            "Please don't use the mouse or keyboard until NT8 Automater has finished: it uses them in NinjaTrader.", HintBrush));
        // Bold amber so the countdown stands out from the usual status messages.
        StatusText.FontWeight = FontWeights.Bold;
        StatusText.Foreground = WarnBrush;
        try
        {
            for (var left = StartCountdownSeconds; left > 0; left--)
            {
                StatusText.Text = $"Starting in {left}... (click Stop to cancel)";
                await Task.Delay(TimeSpan.FromSeconds(1), ct);
            }
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            StatusText.ClearValue(TextBlock.FontWeightProperty);
            StatusText.ClearValue(TextBlock.ForegroundProperty);
        }
    }

    async Task StartRunAsync(bool closeWhenDone)
    {
        var options = SaveForm();
        if (options is null)
            return;

        StopCloseCountdown();
        _lines.Clear();
        SetRunning(true);
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        // Someone just clicked "Save and run now": warn them, while they can still see this window, that the
        // run needs the keyboard and mouse. Automatic runs (closeWhenDone) have nobody at the keyboard.
        if (!closeWhenDone && !await CountDownToStartAsync(token))
        {
            _cts.Dispose();
            _cts = null;
            SetRunning(false);
            StatusText.Text = "Stopped before starting.";
            return;
        }
        StatusText.Text = "Working...";

        // Get out of the way: the automation clicks inside NinjaTrader and must not hit this window.
        WindowState = WindowState.Minimized;

        var outcome = await Task.Run(() => AutomationRunner.Execute(() => options, token));
        _cts.Dispose();
        _cts = null;

        SetRunning(false);
        StatusText.Text = outcome.ExitCode switch
        {
            ExitCodes.Success => "Finished successfully.",
            ExitCodes.Stopped => "Stopped.",
            _ => "Something went wrong. See the messages above.",
        };

        if (outcome.ExitCode == ExitCodes.Success)
        {
            // Stay minimized so NinjaTrader stays in front; the notification says how it went.
            DesktopNotifier.ShowOutcome(outcome, logPath: null);
            if (closeWhenDone)
                StartCloseCountdown();
        }
        else
        {
            DesktopNotifier.ShowOutcome(outcome, logPath: null);
            BringToFront();
        }
    }

    /// <summary>Restores the window; if it was about to close by itself, the user clearly wants it kept open.</summary>
    void BringToFront()
    {
        if (_closeTimer is not null)
            KeepOpenButton_Click(this, new RoutedEventArgs());
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }

    void SetRunning(bool running)
    {
        SettingsGroup.IsEnabled = !running;
        StrategiesGroup.IsEnabled = !running;
        RunButton.IsEnabled = !running && !_updating;
        SaveButton.IsEnabled = !running && !_updating;
        StopButton.IsEnabled = running;
        // Installing an update restarts the app, so never during a run.
        UpdateButton.IsEnabled = !running && !_updating;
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
