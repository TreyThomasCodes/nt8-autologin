/*
 * SPDX-FileCopyrightText: © 2026 Trey Thomas <trey@treythomas.codes>
 *
 * SPDX-License-Identifier: MPL-2.0
 */

namespace TreyThomasCodes.Nt8Automater;

public enum LogLevel { Debug, Info, Warn, Error, Hint }

/// <summary>
/// Writes to a timestamped log file under %LOCALAPPDATA%\NT8Automater\logs and raises
/// <see cref="Message"/> for anything the user should see. Never log the password.
/// </summary>
public static class Log
{
    const int KeepLogs = 20;
    static readonly object Gate = new();
    static StreamWriter? _file;

    /// <summary>Raised for every non-debug message, possibly from a background thread.</summary>
    public static event Action<LogLevel, string>? Message;

    public static string LogDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NT8Automater", "logs");

    public static string? FilePath { get; private set; }

    /// <summary>Starts a new log file (one per run) and prunes old ones.</summary>
    public static void StartNewFile()
    {
        lock (Gate)
        {
            _file?.Dispose();
            _file = null;
            FilePath = null;
            try
            {
                Directory.CreateDirectory(LogDirectory);

                // File names embed a sortable timestamp, so name order is age order.
                foreach (var old in new DirectoryInfo(LogDirectory).GetFiles("nt8automater-*.log")
                             .OrderByDescending(f => f.Name).Skip(KeepLogs - 1))
                {
                    try { old.Delete(); } catch { /* in use or locked; not important */ }
                }

                FilePath = Path.Combine(LogDirectory, $"nt8automater-{DateTime.Now:yyyyMMdd-HHmmss}.log");
                _file = new StreamWriter(FilePath, append: true) { AutoFlush = true };
            }
            catch
            {
                // Logging to a file is a convenience; never let it stop the run.
                FilePath = null;
                _file = null;
            }
        }
    }

    public static void Info(string message) => Write(LogLevel.Info, message);
    public static void Warn(string message) => Write(LogLevel.Warn, "WARNING: " + message.TrimStart());
    public static void Error(string message) => Write(LogLevel.Error, "ERROR: " + message);
    public static void Hint(string message) => Write(LogLevel.Hint, "What to try: " + message);
    public static void FileOnly(string message) => Write(LogLevel.Debug, message);

    static void Write(LogLevel level, string message)
    {
        lock (Gate)
        {
            try { _file?.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level.ToString().ToUpperInvariant()}] {message}"); }
            catch { /* ignore */ }
        }

        if (level != LogLevel.Debug)
            Message?.Invoke(level, message);
    }
}
