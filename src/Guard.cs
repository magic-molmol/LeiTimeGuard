using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Diagnostics;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Windows.Forms;
using Windows.Media.Ocr;
using Windows.Graphics.Imaging;
using Windows.Globalization;
partial class Guard
{
    [DllImport("user32.dll")]
    static extern bool PrintWindow(IntPtr w, IntPtr dc, int flags);
    [DllImport("user32.dll")]
    static extern IntPtr ChildWindowFromPointEx(IntPtr w, Point pt, int flags);
    static bool direct;
    static string dir;
    static string home =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LeiTimeGuard");
    static string log = Path.Combine(home, "guard.log");
    [DllImport("user32.dll")]
    static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")]
    static extern bool ShowWindowAsync(IntPtr w, int n);
    [DllImport("user32.dll")]
    static extern bool IsIconic(IntPtr w);
    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll")]
    static extern bool GetClientRect(IntPtr w, out Rectangle rect);
    [DllImport("user32.dll")]
    static extern bool ClientToScreen(IntPtr w, ref Point pt);
    [DllImport("user32.dll")]
    static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr w, out int pid);
    [DllImport("user32.dll")]
    static extern bool PostMessage(IntPtr w, int msg, int a, int b);
    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr w);
    [DllImport("user32.dll")]
    static extern bool EnumWindows(Visitor fn, IntPtr data);
    delegate bool Visitor(IntPtr w, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetWindowText(IntPtr w, System.Text.StringBuilder buf, int cap);
    static IntPtr Window()
    {
        IntPtr result = IntPtr.Zero;
        EnumWindows(delegate(IntPtr w, IntPtr unused) {
            var b = new System.Text.StringBuilder(128);
            GetWindowText(w, b, 128);
            if (b.ToString() != "雷神加速器")
                return true;
            int id;
            GetWindowThreadProcessId(w, out id);
            try
            {
                using (var p = Process.GetProcessById(
                           id)) if (p.ProcessName.Equals("leigod", StringComparison.OrdinalIgnoreCase))
                {
                    result = w;
                    return false;
                }
            }
            catch
            {
            }
            return true;
        }, IntPtr.Zero);
        return result;
    }
    static OcrEngine engine;
    static Dictionary<string, Point> Read(IntPtr w, bool top)
    {
        if (engine == null)
            engine = OcrEngine.TryCreateFromLanguage(new Language("zh-Hans-CN"));
        if (engine == null)
            throw new Exception("请安装 Windows 简体中文 OCR");
        Rectangle rc;
        GetClientRect(w, out rc);
        int width = rc.Width, height = rc.Height;
        if (width < 650 || height < 400 || width > 5000)
            throw new Exception("窗口尺寸异常");
        var result = new Dictionary<string, Point>();
        using (var bmp = new Bitmap(width, height))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                direct = false;
                if (GetForegroundWindow() != w)
                {
                    var dc = g.GetHdc();
                    direct = PrintWindow(w, dc, 3);
                    g.ReleaseHdc(dc);
                    if (!direct)
                        throw new Exception("无法读取雷神窗口");
                }
                else
                {
                    Point start = new Point();
                    ClientToScreen(w, ref start);
                    g.CopyFromScreen(start, Point.Empty, bmp.Size);
                }
            }
            var crop = top ? new Rectangle(width * 7 / 10, 0, width / 4, height / 12)
                           : new Rectangle(width / 5, height / 5, width * 3 / 5, height * 3 / 5);
            int scale = top ? 4 : 2;
            using (var dst = new Bitmap(crop.Width * scale, crop.Height * scale))
            {
                using (var g = Graphics.FromImage(dst))
                    g.DrawImage(bmp, new Rectangle(0, 0, dst.Width, dst.Height), crop, GraphicsUnit.Pixel);
                var data = dst.LockBits(new Rectangle(0, 0, dst.Width, dst.Height), ImageLockMode.ReadOnly,
                                        PixelFormat.Format32bppArgb);
                byte[] pixels = new byte[data.Stride * dst.Height];
                Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
                dst.UnlockBits(data);
                for (int i = 3; i < pixels.Length; i += 4)
                    pixels[i] = 255;
                using (var sb = new SoftwareBitmap(BitmapPixelFormat.Bgra8, dst.Width, dst.Height,
                                                   BitmapAlphaMode.Ignore))
                {
                    typeof(SoftwareBitmap)
                        .GetMethod("CopyFromBuffer")
                        .Invoke(sb, new object[] { typeof(WindowsRuntimeBufferExtensions)
                                                       .GetMethod("AsBuffer", new[] { typeof(byte[]) })
                                                       .Invoke(null, new object[] { pixels }) });
                    var op = engine.RecognizeAsync(sb);
                    for (int n = 0; n < 100 && op.Status == Windows.Foundation.AsyncStatus.Started; n++)
                        Thread.Sleep(30);
                    var o = op.GetResults();
                    foreach (var line in o.Lines)
                    {
                        string t = "";
                        var boxes = new List<Windows.Foundation.Rect>();
                        foreach (var word in line.Words)
                        {
                            foreach (char c in word.Text)
                                if (!char.IsWhiteSpace(c))
                                {
                                    t += c;
                                    boxes.Add(word.BoundingRect);
                                }
                        }
                        foreach (string key in new[] { "暂停时长", "开启时长", "是否暂停", "暂停时长会停止",
                                                       "确定", "确认", "确认暂停", "确定暂停", "取消",
                                                       "停止加速", "暂停" })
                        {
                            int j = t.IndexOf(key, StringComparison.Ordinal);
                            if (j < 0)
                                continue;
                            if (!top && key.Length <= 4 && t != key && t != "取消确定" && t != "取消确认" &&
                                t != "确定取消" && t != "确认取消" && key != "是否暂停")
                                continue;
                            var a = boxes[j];
                            var z = boxes[j + key.Length - 1];
                            result[key] = new Point(crop.X + (int)((a.X + z.X + z.Width) / 2 / scale),
                                                    crop.Y + (int)((a.Y + a.Height / 2) / scale));
                        }
                    }
                }
            }
        }
        return result;
    }
    static bool Click(IntPtr w, Point pt)
    {
        Point screen = pt;
        ClientToScreen(w, ref screen);
        var child = direct ? ChildWindowFromPointEx(w, pt, 3) : WindowFromPoint(screen);
        int a, b;
        GetWindowThreadProcessId(child, out a);
        GetWindowThreadProcessId(w, out b);
        if (child == IntPtr.Zero || a != b || w != Window() || (!direct && GetForegroundWindow() != w))
            return false;
        Point origin = new Point();
        ClientToScreen(child, ref origin);
        int pos = ((screen.Y - origin.Y) << 16) | (screen.X - origin.X);
        return PostMessage(child, 512, 0, pos) && PostMessage(child, 513, 1, pos) &&
               PostMessage(child, 514, 0, pos);
    }

    [DllImport("user32.dll")]
    static extern IntPtr GetForegroundWindow();
    static Dictionary<string, string[]> games =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
    static string Field(string x, string k)
    {
        var m = Regex.Match(x, "\"" + k + "\"\\s*:\\s*(?:\"([^\"]*)\"|([^,}\\s]+))");
        return m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
    }
    static Dictionary<string, string[]> byName = new Dictionary<string, string[]>(),
                                        bySteam = new Dictionary<string, string[]>();
    static HashSet<string> pinned = new HashSet<string>();
    static string Normalize(string s)
    {
        return Regex.Replace(s.ToLowerInvariant(), @"[^\p{L}\p{N}]", "");
    }
    static void MatchLaunch(string line)
    {
        if (!line.Contains("\"game_id\""))
            return;
        var id = Field(line, "game_id");
        if (id == "" || id == "109" || pinned.Contains(id))
            return;
        string[] names;
        var app = Regex.Match(line, @"steam://(?:rungameid|run)/(\d+)");
        if ((app.Success && bySteam.TryGetValue(app.Groups[1].Value, out names)) ||
            (line.Contains("handle start-acc with") &&
             byName.TryGetValue(Normalize(Field(line, "game_name")), out names)))
        {
            if (names != null)
            {
                games[id] = names;
                pinned.Add(id);
            }
        }
    }
    static void Learn(string line)
    {
        MatchLaunch(line);
        if (!line.Contains("\"game_process\""))
            return;
        string id = Field(line, "game_id");
        var names = Enumerable.ToArray(
            Field(line, "game_process")
                .Split(',', ';', '|')
                .Select(x => x.Trim())
                .Where(
                    x => Regex.IsMatch(x, @"^[\w .()+-]+\.exe$", RegexOptions.IgnoreCase) &&
                         !Regex.IsMatch(
                             x,
                             @"^(steam|EpicGamesLauncher|leigod|explorer|Battle.net|RiotClientServices)\.exe$",
                             RegexOptions.IgnoreCase))
                .Select(x => Path.GetFileNameWithoutExtension(x)));
        if (id != "" && id != "109" && !games.ContainsKey(id) && names.Length > 0)
            games[id] = names;
    }
    static string Tail(string file, int count)
    {
        using (var f =
                   new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            f.Position = Math.Max(0, f.Length - count);
            using (var sr = new StreamReader(f)) return sr.ReadToEnd();
        }
    }
    static void Load()
    {
        games.Clear();
        byName.Clear();
        bySteam.Clear();
        pinned.Clear();
        Discover();
        foreach (var f in new DirectoryInfo(dir)
                     .GetFiles("main-*.log")
                     .OrderByDescending(x => x.LastWriteTime)
                     .Take(6)
                     .Reverse())
            foreach (string line in Tail(f.FullName, 4000000).Split('\n'))
                Learn(line);
    }
    static DateTime lookup, scanTime;
    static void ResolveUnknown()
    {
        if ((DateTime.UtcNow - lookup).TotalSeconds < 6)
            return;
        lookup = DateTime.UtcNow;
        if ((lookup - scanTime).TotalMinutes >= 1)
        {
            scanTime = lookup;
            Discover();
        }
        var f = new DirectoryInfo(dir)
                    .GetFiles("main-*.log")
                    .OrderByDescending(x => x.LastWriteTime)
                    .FirstOrDefault();
        if (f != null)
            foreach (var line in Tail(f.FullName, 262144).Split('\n'))
                Learn(line);
    }
    static string tracked = "", state = "", warned = "";
    static DateTime missing = DateTime.MinValue;
    static bool Watching(string game, bool running, DateTime now)
    {
        if (game != "" && game != tracked)
        {
            tracked = "";
            missing = DateTime.MinValue;
        }
        if (running && game != "")
            tracked = game;
        if (running || tracked == "")
        {
            missing = DateTime.MinValue;
            return false;
        }
        if (missing == DateTime.MinValue)
            missing = now;
        return (now - missing).TotalSeconds >= delay;
    }
    static int delay = 30;
    static NotifyIcon icon = null;
    static ToolStripMenuItem label = null;
    static void Status(string msg, bool alert = false)
    {
        if (msg == state)
            return;
        state = msg;
        if (icon == null)
        {
            Console.WriteLine(msg);
            return;
        }
        label.Text = msg;
        icon.Text = "雷神时长保护 · " + msg.Substring(0, Math.Min(48, msg.Length));
        try
        {
            File.AppendAllText(log, DateTime.Now.ToString("MM-dd HH:mm:ss ") + msg + Environment.NewLine);
        }
        catch
        {
        }
        if (alert)
            icon.ShowBalloonTip(8000, "雷神时长保护", msg, ToolTipIcon.Info);
    }
    static void Reset()
    {
        tracked = "";
        missing = DateTime.MinValue;
    }
    static string active = "";
    static DateTime lastBeat;
    static void Parse(string line)
    {
        if (line.Contains("\"game_process\"") || line.Contains("steam://"))
            Learn(line);
        if (!line.Contains("\"method\":10000"))
            return;
        string id = Field(line, "game_id");
        if (id == "")
            return;
        if (line.Contains("\"method\":100007") && line.Contains("send message"))
        {
            active = "";
            if (line.Contains("timePause"))
                Reset();
            return;
        }
        if (line.Contains("\"method\":100008") && line.Contains("\"notify\":7") &&
            line.Contains("\"code\":200"))
        {
            DateTime t;
            var m = Regex.Match(line, @"\[(\d{4}-\d\d-\d\d [\d:.]+)\]");
            if (!DateTime.TryParse(m.Groups[1].Value, out t))
                return;
            if (tracked != "" && tracked != id)
                Reset();
            lastBeat = t;
            active = id;
        }
    }
    static string previousFile = "";
    static long offset;
    static void Refresh()
    {
        var f = new DirectoryInfo(dir)
                    .GetFiles("socket-*.log")
                    .OrderByDescending(x => x.LastWriteTimeUtc)
                    .FirstOrDefault();
        if (f == null)
            throw new IOException();
        if (previousFile != f.FullName || offset > f.Length)
        {
            previousFile = f.FullName;
            offset = Math.Max(0, f.Length - 131072);
        }
        if (offset == f.Length)
            return;
        using (var stream = f.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            stream.Position = offset;
            var buf = new byte[stream.Length - offset];
            int n = stream.Read(buf, 0, buf.Length);
            if (n == 0)
                return;
            int end = Array.LastIndexOf(buf, (byte)10, n - 1) + 1;
            if (end <= 0)
                return;
            foreach (var line in System.Text.Encoding.UTF8.GetString(buf, 0, end).Split('\n'))
                Parse(line);
            offset += end;
        }
    }
    static bool Running(string id)
    {
        if (!games.ContainsKey(id))
            return false;
        if (games[id][0].StartsWith("@"))
            return FolderRunning(games[id]);
        foreach (var name in games[id])
        {
            var ps = Process.GetProcessesByName(name);
            foreach (var p in ps)
                p.Dispose();
            if (ps.Length > 0)
                return true;
        }
        return false;
    }
    static bool Safe(string id)
    {
        Refresh();
        return tracked == id && (active == "" || active == id) && !Running(id);
    }
    static bool Pause(string id)
    {
        var w = Window();
        if (w == IntPtr.Zero)
            return false;
        if (IsIconic(w))
            ShowWindowAsync(w, 9);
        else if (!IsWindowVisible(w))
            ShowWindowAsync(w, 5);
        Thread.Sleep(250);
        SetForegroundWindow(w);
        Thread.Sleep(550);
        if (Window() != w)
            return false;
        var first = Read(w, true);
        if (first.ContainsKey("开启时长") && !first.ContainsKey("暂停时长"))
            return true;
        if (!first.ContainsKey("暂停时长"))
            return false;
        var second = Read(w, true);
        if (!second.ContainsKey("暂停时长") || second.ContainsKey("开启时长") || !Safe(id) ||
            !Click(w, second["暂停时长"]))
            return false;
        bool confirmed = false;
        for (int i = 0; i < 9; i++)
        {
            Thread.Sleep(550);
            if (Window() != w)
                return false;
            var top = Read(w, true);
            if (top.ContainsKey("开启时长") && !top.ContainsKey("暂停时长"))
                return true;
            if (!confirmed && i < 4)
            {
                var d = Read(w, false);
                if (!d.ContainsKey("是否暂停") && !d.ContainsKey("暂停时长会停止"))
                    continue;
                foreach (string k in new[] { "确定", "确认", "确认暂停", "确定暂停", "暂停" })
                {
                    if (!d.ContainsKey(k) || !Safe(id))
                        continue;
                    if (!Click(w, d[k]))
                        return false;
                    confirmed = true;
                    break;
                }
            }
        }
        Status("等待雷神更新时长状态，5 秒后复查");
        return FinalCheck(delegate { return Window() == w; }, delegate { return Read(w, true); });
    }
    static bool FinalCheck(Func<bool> sameWindow, Func<Dictionary<string, Point>> read)
    {
        Thread.Sleep(5000);
        if (!sameWindow())
            return false;
        var top = read();
        return top.ContainsKey("开启时长") && !top.ContainsKey("暂停时长");
    }
    // A plain stop-acc does not pause billing. Only accept a fresh timePause for this game.
    static bool PauseEvent(string line, string id, DateTime since)
    {
        if (!line.Contains("send message") || !line.Contains("\"method\":100007") ||
            Field(line, "game_id") != id || Field(line, "_reason") != "timePause")
            return false;
        DateTime stamp;
        return DateTime.TryParse(Regex.Match(line, @"\[(\d{4}-\d\d-\d\d [\d:.]+)\]").Groups[1].Value,
                                 out stamp) &&
               stamp >= since && stamp <= DateTime.Now;
    }
    static bool LoggedPause(string id, DateTime since)
    {
        try
        {
            foreach (var f in new DirectoryInfo(dir)
                         .GetFiles("socket-*.log")
                         .OrderByDescending(x => x.LastWriteTimeUtc)
                         .Take(2))
                foreach (var row in Tail(f.FullName, 65536).Split('\n'))
                    if (PauseEvent(row, id, since))
                        return true;
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        return false;
    }
    static void Tick()
    {
        Refresh();
        string id = active;
        if (id != "" && (DateTime.Now - lastBeat).Duration().TotalSeconds > 25)
            id = "";
        if (id == "" && tracked == "")
        {
            warned = "";
            if (state.StartsWith("已核实") || state.StartsWith("未确认"))
                return;
            Status("等待雷神加速游戏");
            return;
        }
        if (id == "")
            id = tracked;
        if (tracked != "" && Process.GetProcessesByName("leigod").Length == 0)
        {
            Reset();
            Status("雷神窗口已关闭，无法核实时长，请手动检查", true);
            return;
        }
        if (!games.ContainsKey(id))
            ResolveUnknown();
        if (!games.ContainsKey(id))
        {
            if (warned != id)
            {
                warned = id;
                Status("未识别游戏 " + id + "，尚未接管，正在等待雷神启动记录", true);
            }
            return;
        }
        bool running = Running(id);
        if (Watching(id, running, DateTime.UtcNow))
        {
            Status("正在检查雷神时长");
            var since = DateTime.Now;
            bool ok = false;
            try
            {
                ok = Pause(id);
            }
            catch (Exception e)
            {
                Status("窗口核验异常 · " + e.GetType().Name);
            }
            finally
            {
                if (Running(id))
                    missing = DateTime.MinValue;
                else
                {
                    Reset();
                    bool logged = !ok && LoggedPause(id, since);
                    Status(logged ? "雷神已记录时长暂停 · 界面未核实"
                           : ok   ? "已核实暂停 · 当前显示开启时长"
                                  : "未确认暂停，请立即手动检查雷神时长",
                           true);
                    if (!ok && !logged)
                        new Thread(delegate() {
                            MessageBox.Show("没有核实到“开启时长”。请立即检查雷神右上角，必要时手动暂停时长。",
                                            "雷神时长保护", MessageBoxButtons.OK, MessageBoxIcon.Warning,
                                            MessageBoxDefaultButton.Button1,
                                            MessageBoxOptions.DefaultDesktopOnly);
                        }) { IsBackground = true }
                            .Start();
                }
            }
            return;
        }
        string name = games[id][0].TrimStart('@');
        if (running)
            Status("保护中 · " + name);
        else if (tracked != "")
            Status(name + " 已退出，等待 " + delay + " 秒后暂停", true);
        else
            Status("已加速 · 等待 " + name + " 运行");
    }

#if TEST
    static void Check(bool ok, string s)
    {
        if (!ok)
            throw new Exception(s);
        Console.WriteLine("PASS " + s);
    }
    static void Test()
    {
        var eventTime = DateTime.Now.AddSeconds(-1);
        string evidence =
            "[" + eventTime.ToString("yyyy-MM-dd HH:mm:ss.fff") +
            "] send message {\"method\":100007,\"param\":{\"game_id\":42,\"_reason\":\"timePause\"}}";
        Check(PauseEvent(evidence, "42", eventTime.AddSeconds(-1)) &&
                  !PauseEvent(evidence, "43", eventTime.AddSeconds(-1)) &&
                  !PauseEvent(evidence, "42", DateTime.Now) &&
                  !PauseEvent(evidence.Replace("timePause", "other"), "42", eventTime.AddSeconds(-1)),
              "pause event scope");
        var watch = Stopwatch.StartNew();
        int reads = 0;
        bool later = FinalCheck(() => true, delegate {
            reads++;
            var buttons = new Dictionary<string, Point>();
            buttons[watch.ElapsedMilliseconds >= 4000 ? "开启时长" : "暂停时长"] = Point.Empty;
            return buttons;
        });
        Check(later && reads == 1 && watch.ElapsedMilliseconds >= 5000,
              "single delayed read " + watch.ElapsedMilliseconds + "ms");
        bool sent = false;
        int n = 0;
        Check(!Follow.StartNeeded(false, false, ref sent) && Follow.StartNeeded(true, false, ref sent) &&
                  !Follow.StartNeeded(true, false, ref sent),
              "single launch");
        Check(!Follow.StartNeeded(false, false, ref sent) && !Follow.StartNeeded(true, true, ref sent) &&
                  Follow.StartNeeded(true, false, ref sent),
              "reopen and old guard handoff");
        Check(!ShouldExit(false, ref n) && !ShouldExit(true, ref n) && !ShouldExit(false, ref n) &&
                  !ShouldExit(false, ref n) && ShouldExit(false, ref n),
              "exit after three misses");

        string tmp = Path.Combine(Path.GetTempPath(), "LeiTest-" + Guid.NewGuid());
        var apps = Path.Combine(tmp, "steamapps");
        var root = Directory.CreateDirectory(Path.Combine(apps, "common", "Alpha")).FullName;
        try
        {
            File.WriteAllText(Path.Combine(apps, "appmanifest_123.acf"),
                              "\"appid\" \"123\" \"installdir\" \"Alpha\" \"name\" \"Alpha Game\"");
            ScanLibrary(tmp);
            MapCatalog("[{\"game_id\":42,\"info\":{\"reg_name\":\"Steam App 123\"}}]");
            Check(games["42"][0] == "@Alpha Game", "automatic catalog");
            MatchLaunch("handle start-acc with [{\"game_id\":43,\"game_name\":\"Alpha Game\"}]");
            MatchLaunch("{\"game_id\":44,\"launch_path\":\"steam://rungameid/123\"}");
            Check(games.ContainsKey("43") && games.ContainsKey("44"), "title and URI");
            Learn("{\"game_id\":45,\"game_process\":\"one.exe,two.exe,steam.exe\"}");
            Check(games["45"].Length == 2, "multi-process and launcher exclusion");
            Check(IsGameFile(root + @"\bin\game.exe", root + "\\") &&
                      !IsGameFile(root + @"2\game.exe", root + "\\") &&
                      !IsGameFile(root + @"\CrashReporter.exe", root + "\\"),
                  "path boundaries");
        }
        finally
        {
            Directory.Delete(tmp, true);
        }
        var now = DateTime.UtcNow;
        Check(!Watching("106", false, now) && !Watching("106", false, now.AddMinutes(2)), "no launch");
        Watching("106", true, now);
        Watching("106", false, now);
        Check(!Watching("106", false, now.AddSeconds(29)), "grace");
        Check(!Watching("106", true, now.AddSeconds(31)), "restart");
        Watching("106", false, now);
        Check(!Watching("99", false, now.AddSeconds(35)), "switch");
        Watching("106", true, now);
        Parse("send message {\"method\":100007,\"game_id\":106}");
        Watching("", false, now);
        Check(Watching("", false, now.AddSeconds(31)), "manual stop still protects");
        Parse("send message {\"method\":100007,\"game_id\":106,\"reason\":\"timePause\"}");
        Check(tracked == "", "timePause resets");
        Parse("[10][2026-01-01 10:00:00.000] {\"game_id\":42,\"code\":200,\"method\":100008,\"notify\":7}");
        Check(active == "42", "heartbeat");
        games["test"] = new[] { Process.GetCurrentProcess().ProcessName };
        Check(Running("test"), "live process");
    }
#endif
    static int absent = 0;
    static bool ShouldExit(bool live, ref int count)
    {
        count = live ? 0 : count + 1;
        return count >= 3;
    }
    static void FollowClient()
    {
        if (ShouldExit(Follow.Has("leigod"), ref absent))
        {
            Status("雷神已退出，保护结束");
            Application.Exit();
            return;
        }
        if (absent == 0)
            Tick();
    }
    [STAThread]
    static void Main(string[] args)
    {
        SetProcessDPIAware();
#if TEST
        if (args.Contains("--scan"))
        {
            try
            {
                dir = FindLogs();
                if (dir == null && args.Length > 1)
                    dir = args[1];
                Load();
                Console.WriteLine("Steam " + bySteam.Count + " | IDs " + games.Count);
                foreach (var g in games)
                    Console.WriteLine(g.Key + " " + g.Value[0]);
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex.GetType().Name + " " + ex.Message);
                Environment.ExitCode = 1;
            }
            return;
        }
        Test();
        return;
#else
        bool created;
        using (var mutex = new Mutex(true, @"Local\LeiTimeGuard202612", out created))
        {
            if (!created)
            {
                MessageBox.Show("时长保护已在运行，请查看任务栏托盘。");
                return;
            }
            Application.EnableVisualStyles();
            var menu = new ContextMenuStrip();
            label = new ToolStripMenuItem("初始化中");
            label.Enabled = false;
            menu.Items.Add(label);
            menu.Items.Add("只读检查时长按钮", null, delegate {
                try
                {
                    var w = Window();
                    if (w == IntPtr.Zero || IsIconic(w) || !IsWindowVisible(w))
                    {
                        MessageBox.Show("请先展开雷神主窗口。");
                        return;
                    }
                    SetForegroundWindow(w);
                    Thread.Sleep(500);
                    var r = Read(w, true);
                    MessageBox.Show(r.ContainsKey("开启时长")   ? "检测到“开启时长”，当前已暂停。"
                                    : r.ContainsKey("暂停时长") ? "检测到“暂停时长”，当前仍在计时。"
                                                                : "无法识别，请手动检查。",
                                    "只读检查 · 未点击任何按钮");
                }
                catch
                {
                    MessageBox.Show("无法读取，请手动检查。");
                }
            });
            var wait = new ToolStripMenuItem("退出等待 · 30 秒");
            menu.Items.Add(wait);
            foreach (int n in new[] { 10, 30, 60, 120 })
                wait.DropDownItems.Add(n + " 秒", null, delegate {
                    delay = n;
                    wait.Text = "退出等待 · " + n + " 秒";
                });
            menu.Items.Add("取消本次倒计时", null, delegate {
                if (missing != DateTime.MinValue)
                {
                    Reset();
                    Status("已取消，请自行检查时长", true);
                }
            });
            menu.Items.Add("重新扫描游戏", null, delegate {
                try
                {
                    if (tracked != "")
                    {
                        Status("游戏保护中，退出游戏后可重扫", true);
                        return;
                    }
                    Load();
                    warned = "";
                    Status("已重新读取");
                }
                catch
                {
                    Status("扫描失败", true);
                }
            });
            menu.Items.Add("退出保护", null, delegate { Application.Exit(); });
            icon = new NotifyIcon { Icon = SystemIcons.Shield, Visible = true, ContextMenuStrip = menu,
                                    Text = "雷神时长保护" };
            icon.DoubleClick += delegate
            {
                MessageBox.Show(state +
                                    "\n默认等待 30 秒，右键托盘可调整。\n只有显示“开启时长”才视为已暂停。",
                                "雷神时长保护");
            };
            try
            {
                Directory.CreateDirectory(home);
                dir = FindLogs();
                if (dir == null)
                    throw new Exception("请先启动雷神并检查客户端日志目录。");
                if (OcrEngine.TryCreateFromLanguage(new Language("zh-Hans-CN")) == null)
                    throw new Exception("请安装 Windows 简体中文 OCR");
                Load();
                Status("保护已启动 · 自动识别版", true);
                var timer = new System.Windows.Forms.Timer { Interval = 2000 };
                timer.Tick += delegate
                {
                    timer.Stop();
                    try
                    {
                        FollowClient();
                    }
                    catch (Exception e)
                    {
                        missing = DateTime.MinValue;
                        Status("检测异常，请手动检查时长 · " + e.GetType().Name, true);
                    }
                    finally
                    {
                        timer.Start();
                    }
                };
                timer.Start();
                Application.Run();
            }
            catch (Exception e)
            {
                MessageBox.Show("无法启动保护：" + e.Message);
            }
            finally
            {
                icon.Visible = false;
                icon.Dispose();
            }
        }
#endif
    }
}
