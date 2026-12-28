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
        bool adminNext, english, autorun, updating, automatic, notify = true, listen = true, live, ocr, started,
                                                               online, closing, busy, preview;
        int wait = 30, score, lastScore, page;
        long lastCheck;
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
        static bool Startup()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RunKey)) return key != null &&
                String.Equals(key.GetValue(Brand) as string, "\"" + Application.ExecutablePath + "\" --auto",
                              StringComparison.OrdinalIgnoreCase);
        }
        void SetStartup(bool value)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (value)
                    key.SetValue(Brand, "\"" + Application.ExecutablePath + "\" --auto");
                else if (Startup())
                    key.DeleteValue(Brand, false);
            }
            autorun = Startup();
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
                    if (s == "updates")
                        automatic = true;
                    if (s == "manual")
                        listen = false;
                    int n;
                    if (int.TryParse(s, out n) && ValidDelay(n))
                        wait = n;
                    if (s.StartsWith("checked="))
                        long.TryParse(s.Substring(8), out lastCheck);
                }
            if (File.Exists(stats))
                int.TryParse(File.ReadAllText(stats), out score);
            if (File.Exists(log))
                history.AddRange(File.ReadLines(log).Reverse().Take(100));
            try
            {
                autorun = Startup();
            }
            catch
            {
            }
        }
        void Save()
        {
            if (preview)
                return;
            File.WriteAllLines(prefs,
                               new[] { english ? "en" : "zh", notify ? "notify" : "quiet",
                                       automatic ? "updates" : "offline", listen ? "follow" : "manual",
                                       wait.ToString(), "checked=" + lastCheck },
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
            using (var singleton = new Mutex(true, @"Local\LeiTimeGuard.Panel", out created)) using (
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
                        if (!hidden)
                            panel.ShowPanel();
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
                Hint(T("未安装简体中文 OCR，保护无法启动",
                       "Install Simplified Chinese OCR to enable protection"),
                     true);
        }
        void MenuForTray()
        {
            var m = new ContextMenuStrip();
            m.Items.Add(T("打开面板", "Show dashboard"), null, delegate { ShowPanel(); });
            m.Items.Add(T("检查时长", "Check billing"), null, delegate { Send(Request.Check); });
            m.Items.Add(T("退出守护", "Quit guard"), null, delegate { Quit(); });
            var old = tray.ContextMenuStrip;
            tray.ContextMenuStrip = m;
            if (old != null)
                old.Dispose();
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
                                         if (report.Alert && (notify || report.Review))
                                             Hint(Local(report.Message), true);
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
                                error = Local(reason);
                                Record(reason);
                                Hint(error, true);
                            }
                            tray.Text = DisplayName;
                            Invalidate();
                        }));
        }
        void Poll()
        {
            if (open.WaitOne(0))
                ShowPanel();
            bool now = Follow.Has("leigod");
            if (!now)
            {
                started = false;
                error = "";
            }
            live = now;
            if (adminNext && channel == null)
            {
                adminNext = false;
                if (now && listen)
                    Connect(true);
            }
            if (now && listen && !started && channel == null && ocr)
                Connect(Follow.NeedsAdmin());
            if (!live && !online && !busy)
                data = new Report();
            if (automatic && !updating && DateTime.UtcNow.Ticks - lastCheck > TimeSpan.TicksPerDay)
                UpdateCheck(false);
            if (Visible)
                Invalidate();
        }
        void Send(Request request)
        {
            if (channel == null || !online || channel.Stop || !live)
            {
                Hint(T("保护进程尚未连接", "Guard is not connected"), true);
                return;
            }
            if (!channel.Send(request))
            {
                Hint(T("正在处理上一项操作", "Previous request pending"));
                return;
            }
            Hint(T("已发出操作请求", "Request sent"));
        }
        void UpdateCheck(bool manual)
        {
            if (updating)
                return;
            updating = true;
            lastCheck = DateTime.UtcNow.Ticks;
            try
            {
                Save();
            }
            catch
            {
            }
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
                        if (manual)
                            Hint(version == null ? T("无法访问发布页，私有仓库需在浏览器查看",
                                                     "Release check unavailable. Private repository?")
                                                 : T("未发现更新", "No newer releases"));
                        return;
                    }
                    if (!manual)
                        Hint(T("发现新版本 ", "New version ") + version, true);
                    else if (Confirm(T("发现新版，打开 GitHub 发布页？", "Open the GitHub releases page?") +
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
                    Hint(T("已导出脱敏诊断", "Diagnostic saved"));
                }
            }
        }
        void Clean()
        {
            if (channel != null)
            {
                Hint(T("请先关闭自动跟随并等待保护进程结束",
                       "Turn off auto-follow and wait for the worker to exit"));
                return;
            }
            if (!Confirm(
                    T("清除本工具的登录启动、偏好、缓存、统计和记录并退出？程序文件可自行删除。",
                      "Remove preferences, startup, cache and history, then quit? Delete the EXE separately.")))
                return;
            SetStartup(false);
            foreach (string f in new[] { prefs, log, stats, Path.Combine(home, "learned.tsv") })
                if (File.Exists(f))
                    File.Delete(f);
            Quit();
        }
    }
}
