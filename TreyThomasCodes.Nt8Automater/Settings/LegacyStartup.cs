/*
 * SPDX-FileCopyrightText: © 2026 Trey Thomas <trey@treythomas.codes>
 *
 * SPDX-License-Identifier: MPL-2.0
 */

namespace TreyThomasCodes.Nt8Automater.Settings;

/// <param name="Description">What it is, e.g. "the shortcut \"NT8.lnk\" in your Startup folder".</param>
/// <param name="ManualAdvice">How the user removes it themselves, if <paramref name="Remove"/> is null or fails.</param>
/// <param name="Remove">Removes it, or null if this app can't or shouldn't.</param>
public sealed record LegacyStartupItem(string Description, string ManualAdvice, Action? Remove);

/// <summary>
/// Finds ways a v1 setup may have been started automatically: Startup-folder shortcuts and scripts,
/// and scheduled tasks. In v2, launching without arguments opens the settings window instead of
/// logging in, so these no longer do what the user expects.
/// </summary>
public static class LegacyStartup
{
    // v1 shipped as TreyThomasCodes.Nt8Automater.exe; v2 is NT8Automater.exe.
    static readonly string[] ExeNames = ["TreyThomasCodes.Nt8Automater.exe", "NT8Automater.exe"];
    static readonly string[] ScriptExtensions = [".bat", ".cmd", ".ps1", ".vbs"];

    public static List<LegacyStartupItem> Find()
    {
        var items = new List<LegacyStartupItem>();
        FindInStartupFolder(items, Environment.GetFolderPath(Environment.SpecialFolder.Startup), allUsers: false);
        FindInStartupFolder(items, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), allUsers: true);
        FindScheduledTasks(items);
        return items;
    }

    static void FindInStartupFolder(List<LegacyStartupItem> items, string folder, bool allUsers)
    {
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            return;

        var where = allUsers ? "the all-users Startup folder" : "your Startup folder";
        foreach (var file in SafeEnumerate(folder))
        {
            var name = Path.GetFileName(file);
            var ext = Path.GetExtension(file).ToLowerInvariant();
            try
            {
                if (ext == ".lnk")
                {
                    var (target, arguments) = ReadShortcut(file);
                    if (!IsOurExe(target) || IsV2Style(arguments))
                        continue;
                    items.Add(new LegacyStartupItem(
                        $"the shortcut \"{name}\" in {where}",
                        $"Delete the shortcut \"{name}\" from {where} ({folder}).",
                        allUsers ? null : () => File.Delete(file))); // all-users folder needs an administrator
                }
                else if (ScriptExtensions.Contains(ext)
                         && File.ReadAllText(file).Contains("Nt8Automater", StringComparison.OrdinalIgnoreCase)
                         && !IsV2Style(File.ReadAllText(file)))
                {
                    // A script may do other things too, so never delete it automatically.
                    items.Add(new LegacyStartupItem(
                        $"the script \"{name}\" in {where}",
                        $"Edit or delete the script \"{name}\" in {where} ({folder}) so it no longer starts NT8 Automater.",
                        null));
                }
            }
            catch (Exception ex)
            {
                Log.FileOnly($"Couldn't inspect startup item {file}: {ex.Message}");
            }
        }
    }

    static void FindScheduledTasks(List<LegacyStartupItem> items)
    {
        try
        {
            var serviceType = Type.GetTypeFromProgID("Schedule.Service");
            if (serviceType is null)
                return;
            dynamic service = Activator.CreateInstance(serviceType)!;
            service.Connect();
            WalkTaskFolder(service.GetFolder("\\"), items);
        }
        catch (Exception ex)
        {
            Log.FileOnly($"Couldn't search scheduled tasks: {ex.Message}");
        }
    }

    static void WalkTaskFolder(dynamic folder, List<LegacyStartupItem> items)
    {
        try
        {
            const int TASK_ENUM_HIDDEN = 1;
            const int TASK_ACTION_EXEC = 0;
            dynamic tasks = folder.GetTasks(TASK_ENUM_HIDDEN);
            for (int i = 1; i <= (int)tasks.Count; i++)
            {
                try
                {
                    dynamic task = tasks[i];
                    dynamic actions = task.Definition.Actions;
                    for (int j = 1; j <= (int)actions.Count; j++)
                    {
                        dynamic action = actions[j];
                        if ((int)action.Type != TASK_ACTION_EXEC)
                            continue;
                        string path = action.Path ?? "";
                        string arguments = action.Arguments ?? "";
                        var mentionsUs = IsOurExe(path.Trim('"'))
                                         || arguments.Contains("Nt8Automater", StringComparison.OrdinalIgnoreCase);
                        if (!mentionsUs || IsV2Style(arguments))
                            continue;

                        string taskName = task.Name;
                        string taskPath = task.Path;
                        items.Add(new LegacyStartupItem(
                            $"the scheduled task \"{taskName}\"",
                            $"In Task Scheduler, delete the task \"{taskPath}\", or add --headless to its arguments to keep using it.",
                            null)); // tasks often need an administrator and may be shared; leave them to the user
                        break;
                    }
                }
                catch (Exception ex)
                {
                    Log.FileOnly($"Couldn't inspect a scheduled task: {ex.Message}");
                }
            }

            dynamic subfolders = folder.GetFolders(0);
            for (int i = 1; i <= (int)subfolders.Count; i++)
                WalkTaskFolder(subfolders[i], items);
        }
        catch (Exception ex)
        {
            Log.FileOnly($"Couldn't read a scheduled task folder: {ex.Message}");
        }
    }

    static (string Target, string Arguments) ReadShortcut(string lnkPath)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell")
            ?? throw new InvalidOperationException("WScript.Shell is not available.");
        dynamic shell = Activator.CreateInstance(shellType)!;
        dynamic shortcut = shell.CreateShortcut(lnkPath); // reads only; nothing is written without Save()
        return ((string)shortcut.TargetPath ?? "", (string)shortcut.Arguments ?? "");
    }

    static bool IsOurExe(string path) =>
        ExeNames.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>Already set up for v2, so not a leftover.</summary>
    static bool IsV2Style(string text) =>
        text.Contains("--autorun", StringComparison.OrdinalIgnoreCase)
        || text.Contains("--headless", StringComparison.OrdinalIgnoreCase);

    static IEnumerable<string> SafeEnumerate(string folder)
    {
        try { return Directory.GetFiles(folder); }
        catch { return []; }
    }
}
