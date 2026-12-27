using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

partial class Guard
{
    // Disk data is limited to numeric LeiGod IDs and validated platform IDs. Resolve each
    // platform ID against this machine's current manifests before reusing any association.
    static readonly Dictionary<string, string> learned = new Dictionary<string, string>();
    static int LearnedCount
    {
        get {
            return learned.Count;
        }
    }
    static string LearningFile
    {
        get {
#if TEST
            return testLearningFile;
#else
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                "LeiTimeGuard", "learned.tsv");
#endif
        }
    }

    static bool ValidGameId(string id)
    {
        return id != null && id != "109" && Regex.IsMatch(id, @"\A[1-9][0-9]{0,11}\z");
    }

    static void RestoreLearning()
    {
        learned.Clear();
        if (String.IsNullOrEmpty(LearningFile))
            return;
        string data = ReadMetadata(LearningFile, 65536);
        if (data == null)
            return;
        foreach (var line in data.Split('\n'))
        {
            if (learned.Count >= 512)
                break;
            var pair = line.TrimEnd('\r').Split('\t');
            if (pair.Length != 2 || !ValidGameId(pair[0]) || learned.ContainsKey(pair[0]) ||
                ambiguousCatalog.Contains(pair[0]))
                continue;
            string[] entry;
            if (!installs.TryGetValue(pair[1], out entry))
                continue;
            string[] assigned;
            if (games.TryGetValue(pair[0], out assigned))
            {
                // A fresh mapping from the client always wins.
                if (assigned.Length < 4 || !PathComparer.Equals(assigned[3], entry[3]))
                    continue;
            }
            else
                games[pair[0]] = entry;
            learned[pair[0]] = entry[3];
        }
    }

    static long nextLearningAttempt;
    static void RememberVerified(string id, string[] entry)
    {
        if (!ValidGameId(id) || entry.Length < 4 || entry[3] == "" || ambiguousCatalog.Contains(id) ||
            String.IsNullOrEmpty(LearningFile) || discoveryClock.ElapsedMilliseconds < nextLearningAttempt)
            return;
        string previous;
        if (learned.TryGetValue(id, out previous) && previous == entry[3])
            return;
        if (previous == null && learned.Count >= 512)
            return;
        string[] current;
        if (!installs.TryGetValue(entry[3], out current) || !PathComparer.Equals(current[1], entry[1]))
            return;
        string file = LearningFile;
        string temporary = null;
        try
        {
            var folder = Path.GetDirectoryName(file);
            if (LocalPath(Path.GetDirectoryName(folder)) == null)
                return;
            Directory.CreateDirectory(folder);
            if (LocalPath(folder) == null || (File.Exists(file) && LocalPath(file) == null))
                return;
            var rows = learned.Where(pair => pair.Key != id)
                           .Select(pair => pair.Key + "\t" + pair.Value)
                           .Concat(new[] { id + "\t" + entry[3] });
            temporary = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
            using (var output = new FileStream(
                       temporary, FileMode.CreateNew, FileAccess.Write,
                       FileShare.None)) using (var writer =
                                                   new StreamWriter(
                                                       output,
                                                       new UTF8Encoding(false))) foreach (string row in rows)
                writer.WriteLine(row);
            if (File.Exists(file))
                File.Replace(temporary, file, null);
            else
                File.Move(temporary, file);
            learned[id] = entry[3];
        }
        catch (Exception ex)
        {
            if (!Unavailable(ex))
                throw;
            // Persistence is optional. Keep monitoring even if storage is unavailable.
            nextLearningAttempt = discoveryClock.ElapsedMilliseconds + 30000;
        }
        finally
        {
            try
            {
                if (temporary != null && File.Exists(temporary))
                    File.Delete(temporary);
            }
            catch (Exception ex)
            {
                if (!Unavailable(ex))
                    throw;
            }
        }
    }

    static bool ClearLearning()
    {
        try
        {
            string file = LearningFile;
            if (!String.IsNullOrEmpty(file) && File.Exists(file))
            {
                if (LocalPath(file) == null)
                    return false;
                File.Delete(file);
            }
            learned.Clear();
            nextLearningAttempt = 0;
            // Preserve the monitor's live session and independently discovered associations.
            return true;
        }
        catch (Exception ex)
        {
            if (!Unavailable(ex))
                throw;
            return false;
        }
    }

#if TEST
    static string testLearningFile;
    static void TestDiscovery()
    {
        string tmp = Path.Combine(Path.GetTempPath(), "LeiDiscovery-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        testLearningFile = Path.Combine(tmp, "state", "learned.tsv");
        try
        {
            games.Clear();
            ResetIndex();
            Check(LocalPath(@"\\host\share") == null && LocalPath("//host/share") == null &&
                      LocalPath(@"\\?\C:\Windows") == null && LocalPath("D:relative") == null &&
                      LocalPath(@"..\relative") == null,
                  "reject UNC/device/relative paths");
            string root = Directory.CreateDirectory(Path.Combine(tmp, "Example")).FullName;
            string other = Directory.CreateDirectory(Path.Combine(tmp, "Second")).FullName;
            AddGame("567", "A Game", root);
            AddGame("568", "A Game", other);
            Check(byName[Normalize("A Game")] == null, "ambiguous titles need an explicit match");
            string client = Path.Combine(other, "Actual.exe");
            File.WriteAllText(client, "");
            var serializer = new JavaScriptSerializer();
            MapEpic(serializer.Serialize(new { CatalogItemId = "testcatalog", DisplayName = "Another Game",
                                               InstallLocation = other, LaunchExecutable = "Actual.exe" }));
            MapEpic(serializer.Serialize(new { CatalogItemId = "outside", DisplayName = "Unrelated",
                                               InstallLocation = root,
                                               LaunchExecutable = @"..\Second\Actual.exe" }));
            Check(installs.ContainsKey("E:testcatalog") && !installs.ContainsKey("E:outside"),
                  "Epic launch boundary");
            RememberVerified("67", bySteam["567"]);
            RememberVerified("68", installs["E:testcatalog"]);
            Check(LearnedCount == 2 && !File.ReadAllText(testLearningFile).Contains(tmp),
                  "cache platform IDs only");
            RestoreLearning();
            Check(games["67"][1] == root + "\\" && games["68"][1] == other + "\\", "restore verified " +
                                                                                       "matches");
            games.Clear();
            installs.Remove("S:567");
            File.AppendAllText(testLearningFile, "69\tC:\\fake.exe\n109\tE:testcatalog\n");
            RestoreLearning();
            Check(!games.ContainsKey("67") && !games.ContainsKey("69") && !games.ContainsKey("109"),
                  "ignore missing installs and invalid storage");
            games.Clear();
            games["68"] = bySteam["568"];
            RestoreLearning();
            Check(games["68"][2] == "568" && LearnedCount == 0, "catalog wins over old learning");
            Check(ClearLearning() && !File.Exists(testLearningFile), "clear learned IDs");
        }
        finally
        {
            testLearningFile = null;
            learned.Clear();
            games.Clear();
            ResetIndex();
            Directory.Delete(tmp, true);
        }
    }
#endif
}
