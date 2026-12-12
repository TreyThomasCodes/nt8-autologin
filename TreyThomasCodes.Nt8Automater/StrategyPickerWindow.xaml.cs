/*
 * SPDX-FileCopyrightText: © 2026 Trey Thomas <trey@treythomas.codes>
 *
 * SPDX-License-Identifier: MPL-2.0
 */

using System.Windows;
using TreyThomasCodes.Nt8Automater.Settings;

namespace TreyThomasCodes.Nt8Automater;

/// <summary>Lets the user choose which strategies a run turns on, from NinjaTrader's saved strategies.</summary>
public partial class StrategyPickerWindow : Window
{
    public sealed class StrategyItem(StrategyKey key, string label, bool isChecked)
    {
        public StrategyKey Key { get; } = key;
        public string Label { get; } = label;
        public bool IsChecked { get; set; } = isChecked;
    }

    readonly List<StrategyItem> _items = [];

    public StrategySelection Selection { get; private set; }
    public List<StrategyKey> Chosen { get; private set; } = [];

    public StrategyPickerWindow(StrategySelection selection, IReadOnlyCollection<StrategyKey> chosen)
    {
        InitializeComponent();
        Selection = selection;
        AllRadio.IsChecked = selection == StrategySelection.All;
        ChosenRadio.IsChecked = selection == StrategySelection.Chosen;

        List<SavedStrategy> saved;
        try
        {
            saved = NinjaTraderStrategies.Read();
        }
        catch (AutomationException ex)
        {
            saved = [];
            StatusText.Text = ex.Message + (ex.Hint is null ? "" : " " + ex.Hint);
        }

        var chosenSet = chosen.ToHashSet();

        // The same name, instrument and account can only be told apart in NinjaTrader by their settings,
        // so treat such strategies as one entry: choosing it turns all of them on.
        foreach (var group in saved.GroupBy(s => s.Key))
        {
            var workspaces = string.Join(", ", group.Select(s => s.Workspace).Where(w => w.Length > 0).Distinct());
            var label = group.Key.ToString()
                        + (group.Count() > 1 ? $" (×{group.Count()})" : "")
                        + (workspaces.Length > 0 ? $"  [workspace: {workspaces}]" : "");
            _items.Add(new StrategyItem(group.Key, label, chosenSet.Contains(group.Key)));
        }

        // Keep previously chosen strategies NinjaTrader no longer has, so the user can see and untick them.
        foreach (var key in chosen.Where(k => _items.All(i => i.Key != k)))
            _items.Add(new StrategyItem(key, $"{key}  (not found in NinjaTrader)", isChecked: true));

        StrategyList.ItemsSource = _items;
        if (_items.Count == 0 && StatusText.Text.Length == 0)
            StatusText.Text = "NinjaTrader has no saved strategies. Add your strategies in NinjaTrader's Strategies tab first.";
        else if (StatusText.Text.Length == 0)
            StatusText.Text = "Only strategies in workspaces NinjaTrader opens will be found when it runs.";
    }

    void OkButton_Click(object sender, RoutedEventArgs e)
    {
        if (ChosenRadio.IsChecked == true)
        {
            var ticked = _items.Where(i => i.IsChecked).Select(i => i.Key).ToList();
            if (ticked.Count == 0)
            {
                MessageBox.Show(this, "Tick at least one strategy, or choose \"All strategies\".", "Choose strategies",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            Selection = StrategySelection.Chosen;
            Chosen = ticked;
        }
        else
        {
            Selection = StrategySelection.All;
            Chosen = _items.Where(i => i.IsChecked).Select(i => i.Key).ToList(); // kept for if they switch back
        }

        DialogResult = true;
    }
}
