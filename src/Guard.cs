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
    [DllImport("user32.dll", SetLastError = true)]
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
    [DllImport("user32.dll")]
    static extern bool IsChild(IntPtr parent, IntPtr child);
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
                using (var p = Process.GetProcessById(id))
                {
                    if (p.SessionId != sessionId ||
                        !p.ProcessName.Equals("leigod", StringComparison.OrdinalIgnoreCase))
                        return true;
                    // A coincidentally matching window title is not enough to permit clicks.
                    var image = ImagePath(p);
                    if (String.IsNullOrEmpty(image) || String.IsNullOrEmpty(dir) ||
                        !PathComparer.Equals(Path.Combine(Path.GetDirectoryName(image), "resources", "llogs"),
                                             dir))
                        return true;
                    if (result != IntPtr.Zero)
                    {
                        result = IntPtr.Zero;
                        return false;
                    }
                    result = w;
                    return true;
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
    static Rectangle capturedSize;
    static Dictionary<string, Point> Read(IntPtr w, bool top)
    {
        if (engine == null)
            engine = OcrEngine.TryCreateFromLanguage(new Language("zh-Hans-CN"));
        if (engine == null)
            throw new Exception("请安装 Windows 简体中文 OCR");
        Rectangle rc;
        if (!GetClientRect(w, out rc))
            throw new InvalidOperationException();
        capturedSize = rc;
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
                    try
                    {
                        direct = PrintWindow(w, dc, 3);
                    }
                    finally
                    {
                        g.ReleaseHdc(dc);
                    }
                    if (!direct)
                        throw new Exception("无法读取雷神窗口");
                }
                else
                {
                    Point start = new Point();
                    if (!ClientToScreen(w, ref start))
                        throw new InvalidOperationException();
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
                    var dialogText = new System.Text.StringBuilder();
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
                        if (!top)
                            dialogText.Append(t);
                        if (top && (t.Contains("不可暂停") || t.Contains("无法暂停")))
                            continue;
                        foreach (string key in new[] { "暂停时长", "开启时长", "是否暂停", "暂停时长会停止",
                                                       "确定", "确认", "确认暂停", "确定暂停", "取消",
                                                       "停止加速", "暂停" })
                        {
                            int j = t.IndexOf(key, StringComparison.Ordinal);
                            if (j < 0)
                                continue;
                            if (!top && key != "停止加速" && key.Length <= 4 && t != key && t != "取消确定" &&
                                t != "取消确认" && t != "确定取消" && t != "确认取消" && key != "是否暂停")
                                continue;
                            var a = boxes[j];
                            var z = boxes[j + key.Length - 1];
                            result[key] = result.ContainsKey(key)
                                              ? new Point(-1, -1)
                                              : new Point(crop.X + (int)((a.X + z.X + z.Width) / 2 / scale),
                                                          crop.Y + (int)((a.Y + a.Height / 2) / scale));
                        }
                    }
                    // High DPI can wrap the warning over two OCR lines.
                    if (!top && dialogText.ToString().Contains("暂停时长会停止加速"))
                        result["暂停时长会停止"] = Point.Empty;
                }
            }
        }
        return result;
    }
    static bool Click(IntPtr w, Point pt)
    {
        Rectangle current;
        if (!GetClientRect(w, out current) || current != capturedSize || !current.Contains(pt) ||
            !IsWindowVisible(w) || IsIconic(w))
            return false;
        Point screen = pt;
        if (!ClientToScreen(w, ref screen))
            return false;
        var child = direct ? ChildWindowFromPointEx(w, pt, 3) : WindowFromPoint(screen);
        int a, b;
        GetWindowThreadProcessId(child, out a);
        GetWindowThreadProcessId(w, out b);
        if (child == IntPtr.Zero || (child != w && !IsChild(w, child)) || a != b || w != Window() ||
            (!direct && GetForegroundWindow() != w))
            return false;
        Point origin = new Point();
        if (!ClientToScreen(child, ref origin) || b != ownerPid)
            return false;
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
    static bool Running(string id)
    {
        if (!games.ContainsKey(id))
            return false;
        if (games[id][0].StartsWith("@"))
            return CheckFolderAndLearn(id, games[id]);
        foreach (var name in games[id])
        {
            if (Follow.Has(name))
                return true;
        }
        return false;
    }
    enum ButtonState { Waiting, AlreadyPaused, Ready }
    sealed class ButtonProbe
    {
        Point? previous;
        internal Point Position;
        internal ButtonState Observe(Dictionary<string, Point> top)
        {
            Point pt;
            if (top == null || top.ContainsKey("开启时长") || !top.TryGetValue("暂停时长", out pt) ||
                pt.X < 0 || pt.Y < 0)
            {
                previous = null;
                return top != null && Paused(top) ? ButtonState.AlreadyPaused : ButtonState.Waiting;
            }
            bool stable = previous.HasValue && Stable(previous.Value, pt);
            previous = Position = pt;
            return stable ? ButtonState.Ready : ButtonState.Waiting;
        }
    }
    static bool SameClient(IntPtr w)
    {
        return w != IntPtr.Zero && ClientPid(w) == ownerPid && Window() == w && SessionConnected();
    }
    // Restore and observe only. A slow Electron repaint must never cause a second click.
    static ButtonState Prepare(IntPtr w, Func<bool> valid, ButtonProbe probe, out string reason)
    {
        reason = "雷神窗口已变化";
        if (!valid())
            return ButtonState.Waiting;
        int show = IsIconic(w) ? 9 : !IsWindowVisible(w) ? 5 : 0;
        if (show != 0 && !ShowWindowAsync(w, show) && Marshal.GetLastWin32Error() == 5)
        {
            reason = "权限不足，无法展开雷神";
            return ButtonState.Waiting;
        }
        bool activated = false;
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < 6000)
        {
            Thread.Sleep(250);
            if (!valid())
            {
                reason = "雷神窗口已变化";
                break;
            }
            Rectangle rc;
            if (IsIconic(w) || !IsWindowVisible(w) || !GetClientRect(w, out rc) ||
                rc.Width < 650 || rc.Height < 400)
            {
                reason = "雷神窗口未能展开";
                probe.Observe(null);
                continue;
            }
            if (!activated)
            {
                activated = true;
                SetForegroundWindow(w);
                continue;
            }
            reason = "未能识别时长按钮";
            Dictionary<string, Point> top;
            try { top = Read(w, true); }
            catch (Exception)
            {
                reason = "无法读取雷神窗口";
                probe.Observe(null);
                continue;
            }
            var result = probe.Observe(top);
            if (!valid())
            {
                reason = "雷神窗口已变化";
                break;
            }
            if (IsIconic(w) || !IsWindowVisible(w))
                probe.Observe(null);
            else if (result != ButtonState.Waiting)
                return result;
        }
        return ButtonState.Waiting;
    }
    static bool Pause(bool manual, out bool clicked, out string reason)
    {
        clicked = false;
        int expected = revision;
        var w = Window();
        var probe = new ButtonProbe();
        var result = Prepare(w, () => SameClient(w), probe, out reason);
        if (result == ButtonState.AlreadyPaused)
            return true;
        if (result != ButtonState.Ready)
            return false;
        reason = "加速状态已变化，已取消暂停";
        if (!Safe(w, expected, manual))
            return false;
        reason = "未能点击暂停时长";
        if (!Click(w, probe.Position))
            return false;
        clicked = true;
        reason = "未确认暂停";
        bool confirmed = false;
        for (int i = 0; i < 9; i++)
        {
            Thread.Sleep(550);
            if (Window() != w || ClientPid(w) != ownerPid)
                return false;
            try
            {
                var top = Read(w, true);
                if (Paused(top))
                    return true;
                if (confirmed || i >= 4)
                    continue;
                var dlg = Read(w, false);
                if (!IsPauseDialog(dlg))
                    continue;
                foreach (string key in new[] { "确认暂停", "确定暂停", "确定", "确认", "暂停" })
                {
                    if (!dlg.ContainsKey(key))
                        continue;
                    var next = Read(w, false);
                    if (!IsPauseDialog(next) || !next.ContainsKey(key) || !Stable(dlg[key], next[key]) ||
                        !Safe(w, expected, manual) || !Click(w, next[key]))
                        return false;
                    confirmed = true;
                    break;
                }
            }
            // After any exception only check state, never resend a partially completed click.
            catch (Exception)
            {
                break;
            }
        }
        Status("等待雷神更新时长状态，5 秒后复查");
        return FinalCheck(delegate { return Window() == w && ClientPid(w) == ownerPid; },
                          delegate { return Read(w, true); });
    }
    static bool Stable(Point a, Point b)
    {
        return Math.Abs(a.X - b.X) <= 5 && Math.Abs(a.Y - b.Y) <= 5;
    }
    static bool IsPauseDialog(Dictionary<string, Point> dialog)
    {
        return dialog.ContainsKey("暂停时长会停止") ||
               (dialog.ContainsKey("是否暂停") && dialog.ContainsKey("停止加速"));
    }
    static bool FinalCheck(Func<bool> sameWindow, Func<Dictionary<string, Point>> read)
    {
        Thread.Sleep(5000);
        if (!sameWindow())
            return false;
        var top = read();
        return Paused(top);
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
                    if (row.StartsWith("[" + ownerPid + "]") && PauseEvent(row, id, since))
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
#if TEST
    static void TestButtons()
    {
        var probe = new ButtonProbe();
        var pause = new Dictionary<string, Point> { { "暂停时长", new Point(120, 24) } };
        var duplicate = new Dictionary<string, Point> { { "暂停时长", new Point(-1, -1) } };
        var conflict = new Dictionary<string, Point> { { "暂停时长", new Point(120, 24) },
                                                       { "开启时长", new Point(120, 24) } };
        Check(probe.Observe(null) == ButtonState.Waiting &&
              probe.Observe(new Dictionary<string, Point>()) == ButtonState.Waiting &&
              probe.Observe(pause) == ButtonState.Waiting && probe.Observe(null) == ButtonState.Waiting &&
              probe.Observe(pause) == ButtonState.Waiting && probe.Observe(pause) == ButtonState.Ready,
              "delayed restore needs two consecutive reads");
        Check(probe.Observe(conflict) == ButtonState.Waiting &&
              probe.Observe(duplicate) == ButtonState.Waiting && probe.Observe(duplicate) == ButtonState.Waiting &&
              probe.Observe(pause) == ButtonState.Waiting, "ambiguous controls reset stability");
        pause["暂停时长"] = new Point(155, 25);
        Check(probe.Observe(pause) == ButtonState.Waiting &&
              probe.Observe(new Dictionary<string, Point> { { "开启时长", new Point(155, 25) } }) ==
                  ButtonState.AlreadyPaused, "moving control and already paused");
        string reason;
        Check(Prepare(IntPtr.Zero, () => false, probe, out reason) == ButtonState.Waiting &&
              reason == "雷神窗口已变化", "changed client aborts before restore");
    }
    static void Check(bool ok, string s)
    {
        if (!ok)
            throw new Exception(s);
        Console.WriteLine("PASS " + s);
    }
    static void Test()
    {
        TestButtons();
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
        Check(later && reads == 1 && watch.ElapsedMilliseconds >= 4975,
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
        TestSessions();
        TestDiscovery();
        games["test"] = new[] { Process.GetCurrentProcess().ProcessName };
        Check(Running("test"), "live process");
    }
#endif
#if !TEST
    static int absent = 0;
#endif
    static bool ShouldExit(bool live, ref int count)
    {
        count = live ? 0 : count + 1;
        return count >= 3;
    }
    [STAThread]
    static void Main(string[] args)
    {
        SetProcessDPIAware();
#if TEST
        if (args.Length == 3 && args[0] == "--worker")
        {
            Worker(args[1], args[2]);
            return;
        }
        if (args.Contains("--pipe-test"))
        {
            TestPipe();
            return;
        }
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
        try
        {
            if (args.Length > 0 && args[0] == "--preview")
            {
                Dashboard.Preview();
                return;
            }
            Test();
            TestBridge();
            Dashboard.TestPanel();
            Updates.Test();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e.GetType().Name + " " + e.Message);
            Environment.ExitCode = 1;
        }
        return;
#else
        if (args.Contains("--auto"))
        {
            Follow.Watch(Dashboard.Startup);
            return;
        }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if (args.Length == 3 && args[0] == "--worker")
            Worker(args[1], args[2]);
        else
            Dashboard.Run(args.Contains("--followed"));
#endif
    }
}
