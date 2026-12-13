/*
 * SPDX-FileCopyrightText: © 2026 Trey Thomas <trey@treythomas.codes>
 *
 * SPDX-License-Identifier: MPL-2.0
 */

using System.Windows;
using System.Windows.Controls;
using TreyThomasCodes.Nt8Automater.Settings;

namespace TreyThomasCodes.Nt8Automater;

/// <summary>Choosing which strategies a run turns on, from NinjaTrader's saved strategies.</summary>
public partial class StrategiesPanel : UserControl
{
    public sealed class StrategyItem(StrategyKey key, string label, bool isChecked)
    {
        public StrategyKey Key { get; } = key;
        public string Label { get; } = label;
        public bool IsChecked { get; set; } = isChecked;
    }

    List<StrategyItem> _items = [];

    public StrategiesPanel() => InitializeComponent();

    public StrategySelection Selection =>
        AllRadio.IsChecked == true ? StrategySelection.All
        : NoneRadio.IsChecked == true ? StrategySelection.None
        : StrategySelection.Chosen;

    /// <summary>The ticked strategies (also kept while "All" or "None" is selected, for if the user switches back).</summary>
    public List<StrategyKey> Chosen => _items.Where(i => i.IsChecked).Select(i => i.Key).ToList();

    /// <summary>
    /// Shows the saved choice. With <paramref name="readNinjaTrader"/> false (automatic runs), NinjaTrader's database
    /// isn't touched: only the saved choices are listed, and Refresh loads the rest.
    /// </summary>
    public void Load(StrategySelection selection, IReadOnlyCollection<StrategyKey> chosen, bool readNinjaTrader)
    {
        AllRadio.IsChecked = selection == StrategySelection.All;
        ChosenRadio.IsChecked = selection == StrategySelection.Chosen;
        NoneRadio.IsChecked = selection == StrategySelection.None;
        if (readNinjaTrader)
            Fill(chosen);
        else
        {
            _items = chosen.Select(k => new StrategyItem(k, k.ToString(), isChecked: true)).ToList();
            StrategyList.ItemsSource = _items;
            StatusText.Text = "Click Refresh to see all of NinjaTrader's strategies.";
        }
    }

    void RefreshButton_Click(object sender, RoutedEventArgs e) => Fill(Chosen);

    /// <summary>Lists NinjaTrader's saved strategies, ticking <paramref name="chosen"/>.</summary>
    void Fill(IReadOnlyCollection<StrategyKey> chosen)
    {
        StatusText.Text = "";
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
        var items = new List<StrategyItem>();

        // The same name, instrument and account can only be told apart in NinjaTrader by their settings,
        // so treat such strategies as one entry: choosing it turns all of them on.
        foreach (var group in saved.GroupBy(s => s.Key))
        {
            var workspaces = string.Join(", ", group.Select(s => s.Workspace).Where(w => w.Length > 0).Distinct());
            var label = group.Key.ToString()
                        + (group.Count() > 1 ? $" (×{group.Count()})" : "")
                        + (workspaces.Length > 0 ? $"  [workspace: {workspaces}]" : "");
            items.Add(new StrategyItem(group.Key, label, chosenSet.Contains(group.Key)));
        }

        // Keep chosen strategies NinjaTrader no longer has, so the user can see and untick them.
        foreach (var key in chosen.Where(k => items.All(i => i.Key != k)))
            items.Add(new StrategyItem(key, $"{key}  (not found in NinjaTrader)", isChecked: true));

        _items = items;
        StrategyList.ItemsSource = _items;
        if (StatusText.Text.Length == 0)
            StatusText.Text = _items.Count == 0
                ? "NinjaTrader has no saved strategies. Add your strategies in NinjaTrader's Strategies tab first."
                : "Strategies you don't tick are left as they are. Only strategies in workspaces NinjaTrader opens are found when it runs.";
    }
}
