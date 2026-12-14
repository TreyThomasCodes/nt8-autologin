/*
 * SPDX-FileCopyrightText: © 2026 Trey Thomas <trey@treythomas.codes>
 *
 * SPDX-License-Identifier: MPL-2.0
 */

using System.Xml.Linq;
using Microsoft.Data.Sqlite;

namespace TreyThomasCodes.Nt8Automater.Settings;

/// <summary>
/// Identifies a strategy the way NinjaTrader's Strategies tab shows it: its name, instrument and account
/// ("Sample MA crossover", "MNQ 12-26", "Sim101"). Used both for the saved selection and to match grid rows.
/// </summary>
public sealed record StrategyKey(string Name, string Instrument, string Account)
{
    public override string ToString() => $"{Name} ({Instrument}, {Account})";
}

/// <summary>A strategy as saved by NinjaTrader.</summary>
/// <param name="Workspace">The NinjaTrader workspace it belongs to.</param>
public sealed record SavedStrategy(StrategyKey Key, string Workspace);

/// <summary>
/// Reads the strategies NinjaTrader has saved, from its database (Documents\NinjaTrader 8\db\NinjaTrader.sqlite),
/// so they can be chosen without starting NinjaTrader. The database format is NinjaTrader's own and
/// undocumented: anything unexpected is reported as unreadable rather than guessed at.
/// </summary>
public static class NinjaTraderStrategies
{
    public static string DatabasePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "NinjaTrader 8", "db", "NinjaTrader.sqlite");

    /// <exception cref="AutomationException">The database is missing or couldn't be read.</exception>
    public static List<SavedStrategy> Read()
    {
        if (!File.Exists(DatabasePath))
            throw new AutomationException(
                "NinjaTrader's saved strategies couldn't be found.",
                $"Make sure NinjaTrader 8 has been run at least once on this computer (looked for {DatabasePath}).");

        try
        {
            // Read-only, and closed straight away. NinjaTrader uses SQLite's rollback journal, where a reader
            // briefly holds up NinjaTrader's writes, so keep this to one quick query. "Default Timeout" is how
            // long to wait if NinjaTrader is in the middle of writing. No pooling, so the file isn't kept open.
            // Never copy the file to read it instead: a copy made without the lock can be torn mid-write.
            var connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = DatabasePath,
                Mode = SqliteOpenMode.ReadOnly,
                DefaultTimeout = 2,
                Pooling = false,
            }.ToString();

            using var connection = new SqliteConnection(connectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT s.Name, s.Workspace, s.Userdata, a.DisplayName
                FROM Strategies s
                LEFT JOIN Strategy2Account sa ON sa.Strategy = s.Id
                LEFT JOIN Accounts a ON a.Id = sa.Account
                """;

            var result = new List<SavedStrategy>();
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var name = reader.IsDBNull(0) ? "" : reader.GetString(0);
                var workspace = reader.IsDBNull(1) ? "" : reader.GetString(1);
                var instrument = reader.IsDBNull(2) ? null : ReadInstrument((byte[])reader.GetValue(2));
                var account = reader.IsDBNull(3) ? "" : reader.GetString(3);
                if (name.Length == 0 || instrument is null)
                    continue; // not something the Strategies tab can show

                result.Add(new SavedStrategy(new StrategyKey(name, instrument, account), workspace));
            }

            return result
                .OrderBy(s => s.Key.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(s => s.Key.Instrument, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(s => s.Key.Account, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
        catch (Exception ex) when (ex is SqliteException or InvalidCastException or InvalidOperationException)
        {
            Log.FileOnly($"Reading NinjaTrader's strategies failed: {ex}");
            throw new AutomationException(
                "NinjaTrader's saved strategies couldn't be read.",
                ex is SqliteException { SqliteErrorCode: 5 or 6 } // busy / locked
                    ? "NinjaTrader was busy saving. Try again in a moment."
                    : "If NinjaTrader closed unexpectedly, open it once and close it normally, then try again. " +
                      "A NinjaTrader update may also have changed how it saves strategies.",
                ex);
        }
    }

    /// <summary>
    /// The instrument as the Strategies tab shows it (e.g. "MNQ 12-26"), from the strategy's saved settings:
    /// UTF-16 XML whose &lt;_Impl&gt; element holds the strategy's own XML as escaped text.
    /// </summary>
    static string? ReadInstrument(byte[] userdata)
    {
        try
        {
            var outer = XDocument.Parse(System.Text.Encoding.Unicode.GetString(userdata));
            var impl = outer.Root?.Element("_Impl")?.Value;
            if (string.IsNullOrEmpty(impl))
                return null;
            var value = XDocument.Parse(impl).Descendants("InstrumentOrInstrumentList").FirstOrDefault()?.Value;
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
    }
}
