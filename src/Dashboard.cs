using System;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

partial class Guard
{
    sealed partial class Dashboard : Form
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", Brand = "LeiTimeGuard";
        static readonly string prefs = Path.Combine(home, "settings.ini"),
                               stats = Path.Combine(home, "stats.txt");
        static readonly int[] seconds = { 10, 30, 60, 120 };
        readonly List<string> history = new List<string>();
        readonly NotifyIcon tray = new NotifyIcon();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 1000 };
        readonly Icon logo;
        bool showOnFollow;
        bool adminNext, english, waitingForLegacy, updating, notify = true, listen = true, live, ocr, started,
                                                               online, closing, busy, preview;
        int wait = 30, score, lastScore, page;
        string error = "", banner = "";
        DateTime until, lastSeen;
        Report data = new Report();
        Bridge channel;
        static EventWaitHandle open;
        string T(string cn, string en)
        {
            return english ? en : cn;
        }
        static string Tidy(string s)
        {
            return (s ?? "").Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
        }
        static string TrimText(string s, int n)
        {
            s = Tidy(s);
            return s.Length > n ? s.Substring(0, n - 1) + "…" : s;
        }
        internal static bool Startup()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RunKey)) return key != null &&
                String.Equals(key.GetValue(Brand) as string, "\"" + Application.ExecutablePath + "\" --auto",
                              StringComparison.OrdinalIgnoreCase);
        }
        bool SetStartup(bool value)
        {
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value && !Startup())
                        key.SetValue(Brand, "\"" + Application.ExecutablePath + "\" --auto");
                    else if (!value && Startup())
                        key.DeleteValue(Brand, false);
                }
                if (value)
                    Follow.EnsureListener();
                return true;
            }
            catch (Exception)
            {
                Hint(T("无法更改开机启动设置，请检查 Windows 启动项", "Could not change the sign-in listener"), true);
                return false;
            }
        }
        void LoadOptions()
        {
            if (File.Exists(prefs))
                foreach (string s in File.ReadAllLines(prefs))
                {
                    if (s == "en")
                        english = true;
                    if (s == "quiet")
                        notify = false;
                    if (s == "showOnFollow")
                        showOnFollow = true;
                    if (s == "manual")
                        listen = false;
                    int n;
                    if (int.TryParse(s, out n) && ValidDelay(n))
                        wait = n;
                }
            if (File.Exists(stats))
                int.TryParse(File.ReadAllText(stats), out score);
            if (File.Exists(log))
                history.AddRange(File.ReadLines(log).Reverse().Take(100));
        }
        void Save()
        {
            if (preview)
                return;
            File.WriteAllLines(prefs,
                               new[] { english ? "en" : "zh", notify ? "notify" : "quiet",
                                       listen ? "follow" : "manual",
                                       showOnFollow ? "showOnFollow" : "trayOnly",
                                       wait.ToString() },
                               Encoding.UTF8);
        }
        void Record(string text)
        {
            history.Insert(0, DateTime.Now.ToString("MM-dd HH:mm:ss") + "  " + TrimText(text, 180));
            if (history.Count > 100)
                history.RemoveRange(100, history.Count - 100);
            try
            {
                File.WriteAllLines(log, history.AsEnumerable().Reverse(), Encoding.UTF8);
            }
            catch
            {
            }
        }
        void Hint(string s, bool balloon = false)
        {
            banner = s;
            until = DateTime.UtcNow.AddSeconds(6);
            Invalidate();
            if (balloon && !preview)
                tray.ShowBalloonTip(6000, DisplayName, s, ToolTipIcon.Info);
        }
        void ShowPanel()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
            Invalidate();
        }
        internal static void Run(bool hidden)
        {
            bool created;
            using (var singleton = new Mutex(true, Follow.PanelMutex, out created)) using (
                open = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\LeiTimeGuard.Open"))
            {
                if (!created)
                {
                    if (!hidden)
                        open.Set();
                    return;
                }
                try
                {
                    Directory.CreateDirectory(home);
                    using (var panel = new Dashboard(false))
                    {
                        if (hidden && (!panel.listen || !Startup() || !Follow.Has("leigod")))
                        {
                            panel.tray.Visible = false;
                            panel.tray.Dispose();
                            return;
                        }
                        if (!hidden)
                        {
                            panel.ShowPanel();
                            panel.SetStartup(panel.listen);
                        }
                        panel.timer.Start();
                        Application.Run();
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show("启动失败 / Unable to start · " + ex.GetType().Name, Brand);
                }
            }
        }
        string DisplayName
        {
            get { return T("雷神加速器时长守护", "Auto-pause for LeiGod Game Accelerator"); }
        }

        void RefreshTitle()
        {
            Text = DisplayName + " · " + Brand + " · v" + Updates.Version;
            tray.Text = DisplayName;
        }

        Dashboard(bool sample)
        {
            preview = sample;
            DoubleBuffered = true;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            BackColor = Canvas;
            logo = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Shield;
            Icon = logo;
            if (sample)
                return;
            LoadOptions();
            RefreshTitle();
            using (var g = CreateGraphics())
            {
                var area = Screen.FromControl(this).WorkingArea;
                float scale =
                    Math.Min(g.DpiX / 96f, Math.Min((area.Height - 100f) / H, (area.Width - 20f) / W));
                ClientSize = new Size((int)(W * scale), (int)(H * scale));
            }
            ocr = OcrReady();
            tray.Icon = logo;
            tray.DoubleClick += delegate
            {
                ShowPanel();
            };
            tray.Visible = true;
            MenuForTray();
            FormClosing += delegate(object sender, FormClosingEventArgs e)
            {
                if (e.CloseReason == CloseReason.UserClosing && !closing)
                {
                    e.Cancel = true;
                    if (!Follow.Has("leigod") || !listen)
                    {
                        e.Cancel = false;
                        closing = true;
                        timer.Stop();
                        if (channel != null)
                            channel.Stop = true;
                        tray.Visible = false;
                        tray.Dispose();
                        Application.ExitThread();
                    }
                    else
                        Hide();
                }
                else
                {
                    closing = true;
                    if (channel != null)
                        channel.Stop = true;
                    tray.Visible = false;
                }
            };
            timer.Tick += delegate
            {
                try
                {
                    Poll();
                }
                catch (Exception ex)
                {
                    Hint(ex.GetType().Name);
                }
            };
            if (!ocr)
                Hint(T("缺少简体中文文字识别组件，保护无法启动",
                       "Install Simplified Chinese OCR to enable protection"),
                     true);
        }
        void MenuForTray()
        {
            var m = new ContextMenuStrip();
            m.Items.Add(T("打开面板", "Show dashboard"), null, delegate { ShowPanel(); });
            m.Items.Add(T("查看时长状态", "Check billing"), null, delegate { Send(Request.Check); });
            m.Items.Add(T("退出保护", "Quit guard"), null, delegate { QuitProtection(); });
            var old = tray.ContextMenuStrip;
            tray.ContextMenuStrip = m;
            if (old != null)
                old.Dispose();
        }
        void QuitProtection()
        {
            if (live && listen &&
                !Confirm(T("退出后，本次将不再自动暂停时长。请先核对雷神是否还在计时。\r\n\r\n设置和记录会保留，下次启动雷神时自动恢复保护。确定退出？",
                           "Auto-pause will stop for this session. Check billing in LeiGod first.\r\n\r\nSettings and history will be kept. Protection resumes next time LeiGod starts. Quit?")))
                return;
            Quit();
        }
        void Quit()
        {
            closing = true;
            timer.Stop();
            if (channel != null)
                channel.Stop = true;
            tray.Visible = false;
            tray.Dispose();
            Application.Exit();
        }
        void Later(Action action)
        {
            if (closing || IsDisposed)
                return;
            try
            {
                BeginInvoke(new Action(delegate {
                    if (!closing)
                        action();
                }));
            }
            catch (InvalidOperationException)
            {
            }
        }
        void Connect(bool elevate)
        {
            if (channel != null || !live || !ocr)
                return;
            if (Follow.Has("LeiGuardV2"))
            {
                waitingForLegacy = true;
                error = T("旧版仍在运行，请先从旧版托盘退出", "Exit the previous guard from its tray first");
                started = true;
                return;
            }
            started = true;
            error = "";
            busy = true;
            lastScore = 0;
            lastSeen = DateTime.UtcNow;
            data = new Report();
            var link = new Bridge { Wait = wait };
            channel = link;
            link.Listen(elevate, report => Later(delegate {
                                     if (channel != link)
                                         return;
                                     online = true;
                                     busy = false;
                                     lastSeen = DateTime.UtcNow;
                                     bool changed = report.Message != data.Message;
                                     data = report;
                                     if (changed)
                                     {
                                         Record(report.Message);
                                         tray.Text = TrimText(DisplayName + " · " + Local(report.Message), 60);
                                         if (report.Alert)
                                             Hint(Local(report.Message), notify || report.Review);
                                     }
                                     if (report.Successes > lastScore)
                                     {
                                         score += report.Successes - lastScore;
                                         lastScore = report.Successes;
                                         try
                                         {
                                             File.WriteAllText(stats, score.ToString());
                                         }
                                         catch
                                         {
                                         }
                                     }
                                     if (changed)
                                         Invalidate();
                                 }),
                        reason => Later(delegate {
                            if (channel != link)
                                return;
                            channel = null;
                            online = false;
                            busy = false;
                            if (!link.Stop && Follow.Has("leigod"))
                            {
                                if (ShouldElevate(reason, elevate, listen))
                                {
                                    Record(reason);
                                    adminNext = true;
                                    return;
                                }
                                error = Local(reason);
                                Record(reason);
                                Hint(error, true);
                            }
                            tray.Text = DisplayName;
                            Invalidate();
                        }));
        }
        static bool ShouldShowOnFollow(bool enabled, bool following, bool wasLive, bool now, bool visible)
        {
            return enabled && following && !wasLive && now && !visible;
        }
        static bool ShouldElevate(string reason, bool elevated, bool listening)
        {
            return reason == ElevationRequired && !elevated && listening;
        }
        void Poll()
        {
            if (open.WaitOne(0))
                ShowPanel();
            bool now = Follow.Has("leigod");
            if (ShouldShowOnFollow(showOnFollow, listen, live, now, Visible))
                ShowPanel();
            if (!now)
            {
                started = false;
                adminNext = false;
                error = "";
            }
            bool wasLive = live;
            live = now;
            if (waitingForLegacy && !Follow.Has("LeiGuardV2"))
            {
                waitingForLegacy = false;
                started = false;
                error = "";
            }
            if (wasLive && !now && listen)
                Hide();
            if (!now && !Visible && channel == null && !busy)
            {
                Quit();
                return;
            }
            if (adminNext && channel == null)
            {
                adminNext = false;
                if (now && listen)
                    Connect(true);
            }
            if (now && listen && !started && channel == null && ocr)
                Connect(false);
            if (!live && !online && !busy)
                data = new Report();
            if (Visible)
                Invalidate();
        }
        void Send(Request request)
        {
            if (channel == null || !online || channel.Stop || !live)
            {
                Hint(T("尚未连接雷神", "Guard is not connected"), true);
                return;
            }
            if (!channel.Send(request))
            {
                Hint(T("正在处理上一项操作", "Previous request pending"));
                return;
            }
            Hint(T("已发出操作请求", "Request sent"));
        }
        void UpdateCheck()
        {
            if (updating)
                return;
            updating = true;
            ThreadPool.QueueUserWorkItem(delegate {
                string version = null;
                try
                {
                    version = Updates.Check();
                }
                catch
                {
                }
                Later(delegate {
                    updating = false;
                    if (String.IsNullOrEmpty(version))
                    {
                        Hint(version == null ? T("暂时无法检查更新，请稍后再试",
                                                 "Could not check for updates. Try again later.")
                                             : T("未发现更新", "No newer releases"));
                        return;
                    }
                    if (Confirm(T("发现新版，打开 GitHub 发布页？", "Open the GitHub releases page?") +
                                     "  " + version))
                        Process.Start(new ProcessStartInfo(
                            "https://github.com/magic-molmol/LeiTimeGuard/releases") { UseShellExecute =
                                                                                           true });
                });
            });
        }
        void OpenProject()
        {
            try
            {
                Process.Start(new ProcessStartInfo("https://github.com/magic-molmol/LeiTimeGuard")
                              { UseShellExecute = true });
            }
            catch (System.ComponentModel.Win32Exception)
            {
                Hint(T("无法打开浏览器，请在 GitHub 搜索 magic-molmol/LeiTimeGuard",
                       "Browser unavailable. Search GitHub for magic-molmol/LeiTimeGuard."));
            }
        }
        bool Confirm(string text)
        {
            return MessageBox.Show(this, text, Brand, MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                                   MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }
        string Diagnostic()
        {
            return String.Join(
                Environment.NewLine,
                new[] { "LeiTimeGuard " + Updates.Version, "Windows " + Environment.OSVersion.Version,
                        "x64=" + Environment.Is64BitProcess, "ChineseOCR=" + ocr, "ClientRunning=" + live,
                        "GuardConnected=" + online, "WindowAttached=" + data.Attached,
                        "Matches=" + data.Mappings, "Learned=" + data.Learned, "Tracked=" + data.Count,
                        "NeedsReview=" + data.Review, "DelaySeconds=" + wait });
        }
        void Export()
        {
            using (var box = new SaveFileDialog { Filter = "Text (*.txt)|*.txt",
                                                  FileName = "LeiTimeGuard-diagnostic.txt" })
            {
                if (box.ShowDialog(this) == DialogResult.OK)
                {
                    File.WriteAllText(box.FileName, Diagnostic(), Encoding.UTF8);
                    Hint(T("检查结果已保存到本机", "Diagnostic saved"));
                }
            }
        }
        void Clean()
        {
            if (listen || channel != null)
            {
                Hint(T("请先关闭自动跟随，等保护停止后再试",
                       "Turn off auto-follow and wait for the worker to exit"));
                return;
            }
            if (!Confirm(
                    T("确定永久删除本工具的设置、游戏匹配记录、暂停次数和使用记录？\r\n\r\n删除后工具会退出。游戏、存档和程序文件不受影响。",
                      "Permanently delete settings, game matches, pause count and history, then quit? Games, saves and the EXE will be kept.")))
                return;
            if (!SetStartup(false))
                return;
            foreach (string f in new[] { prefs, log, stats, Path.Combine(home, "learned.tsv") })
                if (File.Exists(f))
                    File.Delete(f);
            Quit();
        }
    }
}
