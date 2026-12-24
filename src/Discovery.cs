using System;
using System.Linq;
using System.IO;
using System.Diagnostics;
using Microsoft.Win32;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

partial class Guard
{
    static string FindLogs()
    {
        foreach (var p in Process.GetProcessesByName("leigod"))
            using (p)
            {
                try
                {
                    if (p.SessionId != Process.GetCurrentProcess().SessionId)
                        continue;
                    var location =
                        Path.Combine(Path.GetDirectoryName(p.MainModule.FileName), "resources", "llogs");
                    if (Directory.Exists(location))
                        return location;
                }
                catch (System.ComponentModel.Win32Exception)
                {
                }
                catch (InvalidOperationException)
                {
                }
            }
        // A lower-integrity diagnostic process may not see the elevated client's executable.
        foreach (var hive in new[] {Registry.LocalMachine, Registry.CurrentUser})
        foreach (var path in new[] {@"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
                                     @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"})
        {
            try
            {
                using (var key = hive.OpenSubKey(path))
                {
                    if (key == null) continue;
                    foreach (var name in key.GetSubKeyNames())
                    {
                        var entry = hive.Name + "\\" + path + "\\" + name;
                        if ((string)Reg(entry,"DisplayName","") != "雷神加速器") continue;
                        var folder = Reg(entry,"InstallLocation","") as string;
                        if (String.IsNullOrEmpty(folder) || folder.StartsWith(@"\\") ||
                            !Path.IsPathRooted(folder)) continue;
                        var logs = Path.Combine(folder,"resources","llogs");
                        if (Directory.Exists(logs) && File.Exists(Path.Combine(folder,"leigod.exe")))
                            return logs;
                    }
                }
            }
            catch (System.Security.SecurityException) {}
            catch (UnauthorizedAccessException) {}
        }
        return null;
    }
    static string Value(string text, string key)
    {
        return Regex.Match(text, "\"" + key + "\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase)
            .Groups[1]
            .Value.Replace(@"\\", @"\");
    }
    static void AddGame(string app, string name, string folder)
    {
        if (String.IsNullOrWhiteSpace(name) || !Directory.Exists(folder) || folder.StartsWith(@"\\") ||
            !Path.IsPathRooted(folder))
            return;
        var path = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
        if (path.Length <= 3 || app == "228980")
            return;
        var entry = new[] { "@" + name, path, app };
        if (app != "")
            bySteam[app] = entry;
        string key = Normalize(name);
        string[] previous;
        if (key.Length > 1)
        {
            if (byName.TryGetValue(key, out previous) &&
                (previous == null || !String.Equals(previous[1], path, StringComparison.OrdinalIgnoreCase)))
                byName[key] = null;
            else
                byName[key] = entry;
        }
    }
    static void ScanLibrary(string steam)
    {
        if (String.IsNullOrEmpty(steam) || steam.StartsWith(@"\\"))
            return;
        string root = Path.Combine(steam, "steamapps");
        if (!Directory.Exists(root))
            return;
        foreach (string file in Directory.GetFiles(root, "appmanifest_*.acf"))
        {
            try
            {
                string data = File.ReadAllText(file);
                string folder = Value(data, "installdir");
                string app = Value(data, "appid");
                if (!Regex.IsMatch(app, @"^\d+$") || String.IsNullOrEmpty(folder) || folder.Contains("..") ||
                    folder.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                    continue;
                AddGame(app, Value(data, "name"), Path.Combine(root, "common", folder));
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
    static object Reg(string key, string name, object fallback)
    {
        try
        {
            using (var hive =
                       (key.StartsWith("HKEY_CURRENT_USER") ? Registry.CurrentUser : Registry.LocalMachine)
                           .OpenSubKey(key.Substring(key.IndexOf('\\') + 1), false)) return hive == null
                ? fallback
                : hive.GetValue(name, fallback);
        }
        catch (System.Security.SecurityException)
        {
            return fallback;
        }
        catch (UnauthorizedAccessException)
        {
            return fallback;
        }
        catch (IOException)
        {
            return fallback;
        }
    }
    static void Discover()
    {
        string steam = Reg(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", "") as string;
        if (String.IsNullOrEmpty(steam))
            steam = Reg(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", "") as string;
        if (String.IsNullOrEmpty(steam))
            steam = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
        if (!String.IsNullOrEmpty(steam))
        {
            ScanLibrary(steam);
            string vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (File.Exists(vdf))
                foreach (string row in File.ReadLines(vdf))
                {
                    string library = Value(row, "path");
                    if (library != "")
                        try
                        {
                            ScanLibrary(library);
                        }
                        catch (IOException)
                        {
                        }
                        catch (UnauthorizedAccessException)
                        {
                        }
                }
        }
        // The Steam uninstall entry can have a localized title while the manifest uses English.
        foreach (var app in bySteam.Keys)
        {
            var localized =
                Reg(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App " + app,
                    "DisplayName", "") as string;
            if (!String.IsNullOrEmpty(localized))
                AddGame("", localized, bySteam[app][1]);
        }
        var json = new JavaScriptSerializer { MaxJsonLength = 16000000 };
        var epic = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                                @"Epic\EpicGamesLauncher\Data\Manifests");
        if (Directory.Exists(epic))
            foreach (string item in Directory.GetFiles(epic, "*.item"))
            {
                try
                {
                    var obj = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(item));
                    if (obj.ContainsKey("LaunchExecutable") && obj.ContainsKey("InstallLocation") &&
                        obj.ContainsKey("DisplayName"))
                        AddGame("", obj["DisplayName"] as string, obj["InstallLocation"] as string);
                }
                catch (Exception)
                {
                    continue;
                }
            }
        string sdk = Path.Combine(Directory.GetParent(dir).FullName, "leishenSdk");
        foreach (var file in new[] { "game_path_updated.json", "game_path.json" })
        {
            var path = Path.Combine(sdk, file);
            if (!File.Exists(path))
                continue;
            try
            {
                MapCatalog(File.ReadAllText(path));
            }
            catch (ArgumentException)
            {
            }
            catch (InvalidOperationException)
            {
            }
        }
    }
    static void MapCatalog(string text)
    {
        var json = new JavaScriptSerializer { MaxJsonLength = 16000000 };
        foreach (var row in json.Deserialize<Dictionary<string, object>[]>(text))
        {
            if (!row.ContainsKey("game_id") || !row.ContainsKey("info"))
                continue;
            string id = Convert.ToString(row["game_id"]);
            var info = row["info"] as Dictionary<string, object>;
            if (info == null || id == "109" || games.ContainsKey(id))
                continue;
            foreach (string key in new[] { "reg_name", "reg_localpath", "display_name" })
            {
                if (!info.ContainsKey(key))
                    continue;
                var val = Convert.ToString(info[key]);
                var m = Regex.Match(val, @"^(?:steam app |steam://(?:rungameid|run)/)(\d+)$",
                                    RegexOptions.IgnoreCase);
                string[] entry;
                if ((m.Success && bySteam.TryGetValue(m.Groups[1].Value, out entry)) ||
                    (key == "display_name" && byName.TryGetValue(Normalize(val), out entry) && entry != null))
                {
                    games[id] = entry;
                    break;
                }
            }
        }
    }
    static bool IsGameFile(string file, string root)
    {
        if (!file.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            return false;
        return !Regex.IsMatch(
            Path.GetFileNameWithoutExtension(file),
            @"crash|reporter|unins|redist|setup|dedicated_server|anticheat|beservice|webhelper|subprocess|" +
            @"launcher|updater|^steam$|^leigod$|^iigw_server$|^winmtr$|editor$|uploader$",
            RegexOptions.IgnoreCase);
    }
    static int sessionId = Process.GetCurrentProcess().SessionId;
    static bool FolderRunning(string[] entry)
    {
        // Steam tracks the whole launch chain, including games whose executable is protected.
        if (entry[2] != "" &&
            Convert.ToInt32(Reg(@"HKEY_CURRENT_USER\Software\Valve\Steam\Apps\" + entry[2], "Running", 0)) == 1)
            return true;
        var all = Process.GetProcesses();
        try
        {
            foreach (var p in all)
            {
                try
                {
                    if (p.SessionId != sessionId)
                        continue;
                    var module = p.MainModule;
                    if (module != null && IsGameFile(module.FileName, entry[1]))
                        return true;
                }
                catch (System.ComponentModel.Win32Exception)
                {
                }
                catch (InvalidOperationException)
                {
                }
                catch (NotSupportedException)
                {
                }
            }
        }
        finally
        {
            foreach (var p in all)
                p.Dispose();
        }
        return false;
    }
}
