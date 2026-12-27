using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

partial class Guard
{
    // Directory entries keep the legacy first three fields for the game monitor.
    // The fourth value is a stable platform identifier, never a local file path.
    static readonly StringComparer PathComparer = StringComparer.OrdinalIgnoreCase;
    static readonly Dictionary<string, string[]> installs = new Dictionary<string, string[]>(PathComparer);
    static readonly HashSet<string> duplicateInstalls = new HashSet<string>(PathComparer);
    static readonly HashSet<string> ambiguousCatalog = new HashSet<string>();
    static readonly Dictionary<string, string[]> catalog = new Dictionary<string, string[]>();
    static readonly Stopwatch discoveryClock = Stopwatch.StartNew();
    static readonly Regex steamLink = new Regex(@"^(?:steam app |steam://(?:rungameid|run)/)([0-9]{1,12})$",
                                                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // Skip unavailable drives, mapped drives, device paths and redirected folders before reading files.
    static string LocalPath(string input)
    {
        if (String.IsNullOrWhiteSpace(input) || !Regex.IsMatch(input, @"^[a-zA-Z]:[\\/]") ||
            input.IndexOf(':', 2) >= 0 || input.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            return null;
        try
        {
            var root = new DriveInfo(input.Substring(0, 1));
            if (root.DriveType != DriveType.Fixed && root.DriveType != DriveType.Removable &&
                root.DriveType != DriveType.Ram)
                return null;
            string path = Path.GetFullPath(input);
            if (path.Length > 3)
                path = path.TrimEnd('\\');
            // Reject redirected ancestors before accessing any child.
            string current = path.Substring(0, 3);
            foreach (var segment in path.Substring(3).Split('\\'))
            {
                if (segment.Length == 0)
                    continue;
                current = Path.Combine(current, segment);
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    return null;
            }
            return path;
        }
        catch (Exception ex)
        {
            if (!Unavailable(ex))
                throw;
            return null;
        }
    }

    static bool Unavailable(Exception ex)
    {
        return ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException ||
               ex is System.Security.SecurityException || ex is NotSupportedException ||
               ex is InvalidOperationException || ex is FormatException || ex is OverflowException ||
               ex is InvalidCastException;
    }

    static string FindLogs()
    {
        var clients = Process.GetProcessesByName("leigod");
        try
        {
            foreach (var client in clients)
            {
                string exe = LocalPath(ImagePath(client));
                if (exe == null)
                    continue;
                string logs = LocalPath(Path.Combine(Path.GetDirectoryName(exe), "resources", "llogs"));
                if (logs != null && Directory.Exists(logs))
                    return logs;
            }
        }
        finally
        {
            foreach (var client in clients)
                client.Dispose();
        }

        // Elevated clients might not expose the executable path to a standard user.
        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
            foreach (string path in new[] { @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
                                            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall" })
            {
                try
                {
                    using (var key = hive.OpenSubKey(path))
                    {
                        if (key == null)
                            continue;
                        foreach (var name in key.GetSubKeyNames())
                        {
                            var entry = hive.Name + "\\" + path + "\\" + name;
                            if (Reg(entry, "DisplayName", "") as string != "雷神加速器")
                                continue;
                            var folder = LocalPath(Reg(entry, "InstallLocation", "") as string);
                            if (folder == null || !File.Exists(Path.Combine(folder, "leigod.exe")))
                                continue;
                            var logs = LocalPath(Path.Combine(folder, "resources", "llogs"));
                            if (logs != null && Directory.Exists(logs))
                                return logs;
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (!Unavailable(ex))
                        throw;
                }
            }
        return null;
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
        catch (Exception ex)
        {
            if (!Unavailable(ex))
                throw;
            return fallback;
        }
    }

    static string Value(string text, string key)
    {
        return Regex.Match(text, "\"" + key + "\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase)
            .Groups[1]
            .Value.Replace(@"\\", @"\");
    }

    static string ReadMetadata(string path, int limit)
    {
        try
        {
            string local = LocalPath(path);
            if (local == null)
                return null;
            using (var stream = new FileStream(local, FileMode.Open, FileAccess.Read,
                                               FileShare.ReadWrite | FileShare.Delete))
            {
                if (stream.Length <= 0 || stream.Length > limit)
                    return null;
                using (var reader = new StreamReader(stream)) return reader.ReadToEnd();
            }
        }
        catch (Exception ex)
        {
            if (!Unavailable(ex))
                throw;
            return null;
        }
    }

    static string[] FilesIn(string path, string pattern)
    {
        try
        {
            if (LocalPath(path) != null)
                return Directory.GetFiles(path, pattern, SearchOption.TopDirectoryOnly);
        }
        catch (Exception ex)
        {
            if (!Unavailable(ex))
                throw;
        }
        return new string[0];
    }

    static void AddAlias(string title, string[] entry)
    {
        if (String.IsNullOrWhiteSpace(title) || title.Length > 300 || title.Any(Char.IsControl))
            return;
        string key = Normalize(title);
        string[] previous;
        if (key.Length < 2)
            return;
        // Two different installations with the same title need explicit launch evidence.
        if (byName.TryGetValue(key, out previous) &&
            (previous == null || !PathComparer.Equals(previous[1], entry[1])))
            byName[key] = null;
        else
            byName[key] = entry;
    }

    static void AddGame(string app, string name, string folder, string epicId = "")
    {
        if (String.IsNullOrWhiteSpace(name) || name.Length > 300 || name.Any(Char.IsControl) ||
            app == "228980" || (app != "" && !Regex.IsMatch(app, @"^[0-9]{1,12}$")))
            return;
        string path = LocalPath(folder);
        if (path == null || path.Length <= 3 || !Directory.Exists(path))
            return;
        path += "\\";
        string token = app != "" ? "S:" + app
                                 : (Regex.IsMatch(epicId ?? "", @"^[a-zA-Z0-9_-]{1,96}$") ? "E:" + epicId : "");
        var entry = new[] { "@" + name, path, app, token };
        if (token != "")
        {
            string[] existing;
            if (installs.TryGetValue(token, out existing) && !PathComparer.Equals(existing[1], path))
            {
                duplicateInstalls.Add(token);
                installs.Remove(token);
                if (app != "")
                    bySteam.Remove(app);
            }
            if (!duplicateInstalls.Contains(token))
            {
                installs[token] = entry;
                if (app != "")
                    bySteam[app] = entry;
            }
        }
        AddAlias(name, entry);
    }

    static void ScanLibrary(string steam)
    {
        string local = LocalPath(steam);
        if (local == null)
            return;
        string root = Path.Combine(local, "steamapps");
        foreach (string file in FilesIn(root, "appmanifest_*.acf"))
        {
            string data = ReadMetadata(file, 2 * 1024 * 1024);
            if (data == null)
                continue;
            string folder = Value(data, "installdir");
            string app = Value(data, "appid");
            string flags = Value(data, "StateFlags");
            int mask;
            if (flags != "" && (!Int32.TryParse(flags, out mask) || (mask & 4) == 0))
                continue;
            if (!Regex.IsMatch(app, @"^[0-9]{1,12}$") ||
                !PathComparer.Equals(Path.GetFileName(file), "appmanifest_" + app + ".acf") ||
                String.IsNullOrWhiteSpace(folder) || folder == "." || folder == ".." ||
                folder.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                continue;
            AddGame(app, Value(data, "name"), Path.Combine(root, "common", folder));
        }
    }

    static void ScanSteam()
    {
        var libraries = new HashSet<string>(PathComparer);
        foreach (string candidate in new[] {
                     Reg(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", "") as string,
                     Reg(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", "") as string,
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                                  "Steam")
                 })
        {
            string steam = LocalPath(candidate);
            if (steam == null || !libraries.Add(steam))
                continue;
            var text = ReadMetadata(Path.Combine(steam, "steamapps", "libraryfolders.vdf"), 2 * 1024 * 1024);
            if (text == null)
                continue;
            foreach (var row in text.Split('\n'))
            {
                string library = LocalPath(Value(row, "path"));
                if (library != null)
                    libraries.Add(library);
            }
        }
        foreach (string library in libraries)
            ScanLibrary(library);
        foreach (var game in bySteam)
        {
            var localized = Reg(
                @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App " + game.Key,
                "DisplayName", "") as string;
            AddAlias(localized, game.Value);
        }
    }

    static string JsonText(Dictionary<string, object> row, string field)
    {
        object value;
        return row.TryGetValue(field, out value) ? value as string : null;
    }

    static void MapEpic(string text)
    {
        var obj =
            new JavaScriptSerializer { MaxJsonLength = 4194304 }.Deserialize<Dictionary<string, object>>(text);
        if (obj == null)
            return;
        object incomplete;
        if (obj.TryGetValue("bIsIncompleteInstall", out incomplete) && !Object.Equals(incomplete, false))
            return;
        string folder = LocalPath(JsonText(obj, "InstallLocation"));
        string launch = JsonText(obj, "LaunchExecutable");
        if (folder == null || String.IsNullOrWhiteSpace(launch) || Path.IsPathRooted(launch) ||
            launch.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || launch.Contains(":") ||
            !launch.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return;
        string file = Path.GetFullPath(Path.Combine(folder, launch));
        if (!file.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase) || LocalPath(file) == null ||
            !File.Exists(file))
            return;
        AddGame("", JsonText(obj, "DisplayName"), folder, JsonText(obj, "CatalogItemId"));
    }

    static void ResetIndex()
    {
        byName.Clear();
        bySteam.Clear();
        installs.Clear();
        catalog.Clear();
        duplicateInstalls.Clear();
        ambiguousCatalog.Clear();
    }

    static void Discover()
    {
        ResetIndex();
        ScanSteam();
        var epic = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                                @"Epic\EpicGamesLauncher\Data\Manifests");
        foreach (var item in FilesIn(epic, "*.item"))
        {
            var text = ReadMetadata(item, 4194304);
            if (text == null)
                continue;
            try
            {
                MapEpic(text);
            }
            catch (Exception ex)
            {
                if (!Unavailable(ex))
                    throw;
            }
        }
        if (dir == null || Directory.GetParent(dir) == null)
            return;
        string sdk = Path.Combine(Directory.GetParent(dir).FullName, "leishenSdk");
        foreach (var file in new[] { "game_path_updated.json", "game_path.json" })
        {
            var text = ReadMetadata(Path.Combine(sdk, file), 16000000);
            if (text == null)
                continue;
            try
            {
                MapCatalog(text);
            }
            catch (Exception ex)
            {
                if (!Unavailable(ex))
                    throw;
            }
        }
        RestoreLearning();
    }

    static void MapCatalog(string text)
    {
        var json = new JavaScriptSerializer { MaxJsonLength = 16000000 };
        var rows = json.Deserialize<Dictionary<string, object>[]>(text);
        if (rows == null)
            return;
        foreach (var row in rows)
        {
            if (row == null || !row.ContainsKey("game_id") || !row.ContainsKey("info"))
                continue;
            string id = Convert.ToString(row["game_id"]);
            var info = row["info"] as Dictionary<string, object>;
            if (info == null || !ValidGameId(id) || ambiguousCatalog.Contains(id))
                continue;
            string[] entry = null;
            bool hasSteamId = false;
            foreach (var key in new[] { "reg_name", "reg_localpath" })
            {
                var val = JsonText(info, key);
                if (String.IsNullOrEmpty(val))
                    continue;
                var m = steamLink.Match(val);
                if (!m.Success)
                    continue;
                hasSteamId = true;
                if (bySteam.TryGetValue(m.Groups[1].Value, out entry))
                    break;
            }
            var title = JsonText(info, "display_name");
            if (entry == null && !hasSteamId && !String.IsNullOrWhiteSpace(title))
                byName.TryGetValue(Normalize(title), out entry);
            if (entry == null)
                continue;
            string[] previous;
            if (catalog.TryGetValue(id, out previous) && !PathComparer.Equals(previous[1], entry[1]))
            {
                ambiguousCatalog.Add(id);
                catalog.Remove(id);
                string[] current;
                if (games.TryGetValue(id, out current) && Object.ReferenceEquals(current, previous))
                    games.Remove(id);
                continue;
            }
            if (!catalog.ContainsKey(id))
                catalog[id] = entry;
            if (!games.ContainsKey(id))
                games[id] = entry;
        }
    }

    static readonly Regex helperName = new Regex(
        @"crashreport|crashhandler|crashpad|^unins|redist|^setup|dedicated_server|anticheat|beservice|" +
            @"webhelper|subprocess|launcher|updater|^steam$|^leigod$|^iigw_server$|^winmtr$|editor$|uploader$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    static bool IsGameFile(string file, string root)
    {
        if (String.IsNullOrEmpty(file) || String.IsNullOrEmpty(root))
            return false;
        if (!root.EndsWith("\\"))
            root += "\\";
        return file.StartsWith(root, StringComparison.OrdinalIgnoreCase) &&
               file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
               !helperName.IsMatch(Path.GetFileNameWithoutExtension(file));
    }

    // Only query executable paths. No module enumeration or process memory access is required.
    [DllImport("kernel32.dll", EntryPoint = "OpenProcess")]
    static extern IntPtr OpenForImage(int access, bool inherit, int pid);
    [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", CharSet = CharSet.Unicode,
               ExactSpelling = true)]
    static extern bool GetImageName(IntPtr handle, int flags, StringBuilder name, ref int length);
    [DllImport("kernel32.dll", EntryPoint = "CloseHandle")]
    static extern bool CloseImageHandle(IntPtr handle);

    static readonly int sessionId = Process.GetCurrentProcess().SessionId;
    static string ImagePath(Process p)
    {
        try
        {
            if (p.SessionId != sessionId)
                return null;
            IntPtr h = OpenForImage(0x1000, false, p.Id); // PROCESS_QUERY_LIMITED_INFORMATION
            if (h == IntPtr.Zero)
                return null;
            try
            {
                var path = new StringBuilder(1024);
                int len = path.Capacity;
                return GetImageName(h, 0, path, ref len) ? path.ToString() : null;
            }
            finally
            {
                CloseImageHandle(h);
            }
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    static long snapshotTime = -1000;
    static List<string> snapshot = new List<string>();
    static bool steamAlive;
    static void UpdateSnapshot()
    {
        // One short-lived snapshot is shared by all games in a polling cycle.
        if (discoveryClock.ElapsedMilliseconds - snapshotTime < 300)
            return;
        var paths = new List<string>();
        bool steam = false;
        foreach (var p in Process.GetProcesses())
            using (p)
            {
                string file = ImagePath(p);
                if (String.IsNullOrEmpty(file))
                    continue;
                if (file.EndsWith(@"\steam.exe", StringComparison.OrdinalIgnoreCase))
                    steam = true;
                paths.Add(file);
            }
        steamAlive = steam;
        snapshot = paths;
        snapshotTime = discoveryClock.ElapsedMilliseconds;
    }

    static bool FolderRunning(string[] entry)
    {
        return CheckFolderAndLearn(null, entry);
    }

    static bool CheckFolderAndLearn(string id, string[] entry)
    {
        if (entry == null || entry.Length < 3 || String.IsNullOrEmpty(entry[1]))
            return false;
        UpdateSnapshot();
        if (snapshot.Any(file => IsGameFile(file, entry[1])))
        {
            RememberVerified(id, entry);
            return true;
        }
        // The Steam flag also covers clients whose protected executable cannot be queried.
        // A flag alone is never enough to persist an association.
        if (!steamAlive || entry[2] == "")
            return false;
        var value = Reg(@"HKEY_CURRENT_USER\Software\Valve\Steam\Apps\" + entry[2], "Running", 0);
        return Object.Equals(value, 1) || Object.Equals(value, 1L) || Object.Equals(value, "1");
    }
}
