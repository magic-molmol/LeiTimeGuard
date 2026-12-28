using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

partial class Guard
{
    sealed partial class Dashboard
    {
        const int W = 560, H = 666;
        static Color C(string s)
        {
            return ColorTranslator.FromHtml("#" + s);
        }
        static readonly Color Canvas = C("F3F6FC"), Ink = C("162542"), Sub = C("536581"), Light = C("E7EEFA"),
                              Blue = C("315EDB"), White = Color.White;
        readonly List<Tuple<Rectangle, Action>> actions = new List<Tuple<Rectangle, Action>>();
        int hover = -1, focus = -1, offset;
        Graphics g;
        string Local(string msg)
        {
            msg = msg.Replace("学习记录", "游戏匹配记录");
            if (!english)
                return msg;
            if (msg == "保护连接超时")
                return "Worker timed out";
            if (msg.StartsWith("保护中"))
                return "Protected · " + msg.Substring(3).Trim(' ', '·');
            if (msg.Contains("已退出，等待"))
                return "Game closed · waiting to pause";
            if (msg.Contains("已核实暂停"))
                return "Paused · verified in client";
            if (msg.Contains("当前仍在计时"))
                return "Billing is active";
            if (msg.Contains("检测到 Steam"))
                return "Steam store boost is not monitored";
            if (msg.Contains("未识别"))
                return "No matching game yet";
            if (msg.Contains("未找到雷神日志"))
                return "Client log directory missing";
            if (msg.Contains("缺少简体"))
                return "Simplified Chinese OCR is missing";
            if (msg.Contains("旧版") || msg.Contains("已有保护"))
                return "Exit the previous guard before retrying";
            if (msg.Contains("取消授权"))
                return "Permission declined · retry when ready";
            if (msg == ElevationRequired)
                return "LeiGod requires administrator permission";
            if (msg.Contains("未核实") || msg.Contains("未确认") || msg.Contains("手动") ||
                msg.Contains("无法核实"))
                return "Check billing in LeiGod now";
            if (msg.Contains("等待雷神主窗口"))
                return "Waiting for the client window";
            if (msg.Contains("请等本次保护") || msg.Contains("请稍后重新扫描"))
                return "Wait until protection ends";
            if (msg.Contains("重新扫描"))
                return "Game library refreshed";
            if (msg.Contains("展开"))
                return "Show the LeiGod window first";
            if (msg.Contains("断开") || msg.Contains("无法启动"))
                return "Guard disconnected · retry";
            if (msg.Contains("游戏匹配记录"))
                return msg.StartsWith("已") ? "Local matches cleared" : "Clear failed";
            if (msg.Contains("正在检查") || msg.Contains("复查"))
                return "Verifying billing status";
            if (msg.Contains("保护进程已退出"))
                return "Guard stopped";
            if (msg.Contains("已加速"))
                return "Waiting for the boosted game";
            return System.Text.RegularExpressions.Regex.IsMatch(msg, @"[\u4e00-\u9fff]")
                       ? "Waiting for a matching game"
                       : msg;
        }
        GraphicsPath Shape(int x, int y, int w, int h, int radius)
        {
            var p = new GraphicsPath();
            int d = radius * 2;
            p.AddArc(x, y, d, d, 180, 90);
            p.AddArc(x + w - d, y, d, d, 270, 90);
            p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            p.AddArc(x, y + h - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
        void Box(int x, int y, int w, int h, Color color, int r = 12)
        {
            using (var path = Shape(x, y, w, h, r)) using (var b = new SolidBrush(color)) g.FillPath(b, path);
        }
        void Txt(string text, int x, int y, int w, int h, int size, Color color, bool bold = false,
                 int align = 0)
        {
            using (var font =
                       new Font(english ? "Segoe UI" : "Microsoft YaHei UI", size,
                                bold ? FontStyle.Bold : FontStyle.Regular,
                                GraphicsUnit.Pixel)) using (var brush =
                                                                new SolidBrush(
                                                                    color)) using (var fmt = new StringFormat {
                FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter,
                LineAlignment = StringAlignment.Center, Alignment = (StringAlignment)align
            }) g.DrawString(text, font, brush, new RectangleF(x, y, w, h), fmt);
        }
        void Rule(int x, int y, int w)
        {
            using (var p = new Pen(Light)) g.DrawLine(p, x, y, x + w, y);
        }
        void Hit(int x, int y, int w, int h, Action call)
        {
            if (call == null)
                return;
            if (focus == actions.Count)
                using (var p = new Pen(Blue, 2))
                {
                    p.DashStyle = DashStyle.Dot;
                    g.DrawRectangle(p, x, y, w, h);
                }
            actions.Add(Tuple.Create(new Rectangle(x, y, w, h), call));
        }
        void Btn(string name, int x, int y, int w, Action call, bool primary = false, int h = 38,
                 bool danger = false)
        {
            bool hot = call != null && hover == actions.Count;
            Box(x, y, w, h,
                call == null ? C("EDF0F5")
                : primary    ? (hot ? C("234AB9") : Blue)
                : hot        ? C("D6E4FB")
                             : Light,
                9);
            Txt(name, x + 2, y, w - 4, h, 13,
                call == null ? C("8E9AAF")
                : primary    ? White
                : danger     ? C("A8333D")
                             : Blue,
                true, 1);
            Hit(x, y, w, h, call);
        }
        void Toggle(string title, int y, bool value, Action call)
        {
            Txt(title, 40, y, 423, 48, 14, Ink, true);
            Box(472, y + 12, 46, 24, value ? Blue : C("B2BED3"), 12);
            Box(value ? 497 : 475, y + 15, 18, 18, White, 9);
            Hit(34, y, 490, 48, call);
        }
        void Navigate(int index)
        {
            page = index;
            offset = 0;
            focus = hover = -1;
            Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Draw(e.Graphics, ClientSize.Width / (float)W);
        }
        void Draw(Graphics graphics, float scale)
        {
            g = graphics;
            g.Clear(Canvas);
            g.ScaleTransform(scale, scale);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            actions.Clear();
            g.DrawIcon(logo, new Rectangle(23, 21, 34, 34));
            Txt("LeiTimeGuard", 62, 14, 179, 44, 20, Ink, true);
            string[] tabs = { T("概览", "Home"), T("记录", "History"), T("设置", "Settings") };
            for (int i = 0; i < 3; i++)
            {
                int ix = i, x = 296 + i * 81;
                bool selected = page == i || (page > 2 && i == 2);
                if (selected)
                    Box(x, 20, 78, 34, White, 10);
                Txt(tabs[i], x, 20, 78, 34, 14, selected ? Blue : Sub, selected, 1);
                Hit(x, 20, 78, 34, () => Navigate(ix));
            }
            if (page == 0)
                Overview();
            else if (page == 1)
                History();
            else if (page == 3)
                Troubleshoot();
            else if (page == 4)
                MoreSettings();
            else
                Settings();
            if (DateTime.UtcNow < until)
            {
                Box(20, 562, 520, 37, Ink, 9);
                Txt(banner, 30, 562, 500, 37, 13, White, false, 1);
            }
            else
            {
                Txt("v" + Updates.Version + "   /   " + T("非官方工具", "Unofficial"), 23, 566, 200, 29, 12,
                    Sub);
                Txt(T("离开前请确认雷神加速器显示「开启时长」", "Verify “开启时长” in LeiGod before leaving"), 206,
                    566, 332, 29, 12, Sub, false, 2);
            }
            if (page == 0)
            {
                Box(20, 604, 520, 48, White, 12);
                Txt(T("帮你省下了时长？来 GitHub 点个 Star 吧！",
                      "Saved you time? Give us a star on GitHub!"),
                    36, 604, 340, 48, 13, Ink);
                Btn(T("去 GitHub 点星", "Star on GitHub"), 380, 612, 150, OpenProject, false, 32);
            }
            else if (page > 2)
                Btn(T("返回设置", "Back to settings"), 20, 610, 520, () => Navigate(2));
            else if (page == 2)
                Txt(T("只想隐藏窗口？点右上角的 ×，游戏保护会继续运行。",
                      "Close the window with × to keep protection running."),
                    20, 604, 520, 45, 13, Sub, false, 1);
            g.ResetTransform();
        }
        void Overview()
        {
            bool stalled = online && !preview && (DateTime.UtcNow - lastSeen).TotalSeconds > 23;
            bool ready = online && live && listen && !stalled;
            bool attention = !ocr || error != "" || stalled || data.Review;
            bool countdown = ready && data.Remaining >= 0;
            string head = !ocr                                ? T("缺少中文识别组件", "OCR missing")
                          : !listen                           ? T("跟随已关闭", "Follow is off")
                          : !live                             ? T("等待雷神加速器启动", "Waiting for LeiGod")
                          : error != ""                       ? T("保护未启动", "Guard inactive")
                          : stalled                           ? T("等待客户端响应", "No response")
                          : busy                              ? T("正在连接", "Connecting")
                          : data.Review                       ? T("请核对时长", "Check billing")
                          : !ready                            ? T("等待连接", "Waiting")
                          : countdown                         ? T("即将暂停时长", "Pause pending")
                          : data.Paused                       ? T("已暂停时长", "Billing paused")
                          : data.Message.StartsWith("保护中") ? T("正在保护", "Protected")
                                                              : T("等待识别游戏", "Standing by");
            string detail = !ocr          ? T("请在 Windows 安装简体中文文字识别组件", "Install Simplified Chinese OCR")
                            : !listen     ? T("在设置中打开自动跟随即可恢复", "Turn on auto-follow in Settings")
                            : !live       ? T("打开雷神加速器后，退出游戏可自动暂停时长", "Connects when LeiGod starts")
                            : error != "" ? error
                            : busy        ? T("如有权限提示，请核对程序来源", "Check the publisher if prompted")
                            : data.Review ? T("暂停未核实，请查看雷神右上角", "Check the button in LeiGod")
                            : countdown   ? T("重新打开游戏可取消倒计时", "Reopen the game to cancel")
                            : data.Names != "" ? data.Names
                                               : Local(data.Message);
            Color accent = attention ? C("FFCE83") : C("76ECD0");
            using (var path = Shape(20, 72, 520, 153, 18)) using (
                var bg =
                    new LinearGradientBrush(new Rectangle(20, 72, 520, 153), C("142344"), C("264A9A"), 20f))
            {
                g.FillPath(bg, path);
                var saved = g.Save();
                g.SetClip(path);
                using (var fine = new Pen(Color.FromArgb(26, 179, 212, 255), 1))
                {
                    for (int i = 0; i < 12; i++)
                        g.DrawBezier(fine, 171, 240 + i * 5, 332, 120 - i * 5, 421, 300 - i * 8, 565,
                                     54 + i * 6);
                }
                g.Restore(saved);
            }
            Box(44, 97, 9, 9, accent, 4);
            Txt(T("雷神加速器 · 退出游戏后自动暂停时长", "LeiGod Game Accelerator · Auto-pause"), 59, 87, 300, 28, 12, accent, true);
            Txt(head, 41, 118, 314, 48, english ? 25 : 28, White, true);
            Txt(detail, 42, 170, 316, 32, 14, C("DCE8FF"));
            using (var p = new Pen(Color.FromArgb(75, 177, 208, 255), 5)) g.DrawEllipse(p, 396, 95, 106, 106);
            using (var p = new Pen(accent, 5))
            {
                p.StartCap = p.EndCap = LineCap.Round;
                g.DrawArc(p, 396, 95, 106, 106, -90,
                          countdown ? Math.Max(2f, Math.Min(359f, 359f * data.Remaining / wait)) : 286f);
            }
            Txt((countdown ? data.Remaining : wait).ToString(), 395, 113, 108, 45, 30, White, true, 1);
            Txt(countdown ? T("剩余秒数", "SEC LEFT") : T("等待秒数", "SEC DELAY"), 395, 155, 108, 24, 11,
                C("D3E2FF"), true, 1);
            Box(20, 238, 520, 85, White);
            string[] metrics = { T("雷神加速器", "LeiGod client"), T("正在保护的游戏", "Games guarded"),
                                 T("成功暂停次数", "Verified pauses") };
            string[] values = { live ? (ready && data.Attached ? T("已连接", "Connected")
                                                               : T("运行中", "Running"))
                                     : T("未启动", "Offline"),
                                (ready ? data.Count : 0).ToString(), score.ToString() };
            for (int i = 0; i < 3; i++)
            {
                int x = 42 + 165 * i;
                Txt(metrics[i], x, 248, 153, 26, 13, Sub);
                Txt(values[i], x, 272, 152, 39, 20, Ink, true);
                if (i != 0)
                    using (var line = new Pen(Light)) g.DrawLine(line, x - 17, 256, x - 17, 305);
            }
            Box(20, 336, 520, 157, White);
            Txt(T("退出游戏后，等多久暂停时长？", "How long should we wait after you quit?"),
                40, 346, 480, 35, 16, Ink, true);
            Txt(T("在倒计时结束前重新打开游戏，就会取消这次暂停。",
                  "Reopen the game before the countdown ends to cancel the pause."),
                40, 382, 480, 27, 13, Sub);
            for (int i = 0; i < 4; i++)
            {
                int n = seconds[i];
                Btn(n + T(" 秒", " s"), 40 + i * 123, 428, 110,
                    () =>
                    {
                        wait = n;
                        if (channel != null)
                            channel.Wait = n;
                        Save();
                    },
                    n == wait, 42);
            }
            if (ready && !data.Review)
                Btn(T("查看时长状态", "Check billing"), 20, 508, 250, () => Send(Request.Check), false, 44);
            else
                Btn(T("排查问题", "Troubleshoot"), 20, 508, 250, () => Navigate(3), false, 44);
            if (!listen || !live)
                Btn(T("打开设置", "Open settings"), 280, 508, 260, () => Navigate(2), true, 44);
            else if (!ready)
                Btn(T("重新连接", "Reconnect"), 280, 508, 260, busy ? null : (Action)Retry, true, 44);
            else if (countdown)
                Btn(T("取消本次倒计时", "Cancel countdown"), 280, 508, 260, () => Send(Request.Cancel), true, 44);
            else if (data.Review)
                Btn(T("重新确认时长", "Recheck billing"), 280, 508, 260, () => Send(Request.Check), true, 44);
            else if (data.Paused)
                Btn(T("时长已暂停", "Billing paused"), 280, 508, 260, null, false, 44);
            else
                Btn(T("立即暂停时长", "Pause billing now"), 280, 508, 260,
                    () =>
                    {
                        if (Confirm(T("立即暂停时长可能中断当前游戏加速，是否继续？",
                                      "Pausing may interrupt active games. Continue?")))
                            Send(Request.Pause);
                    },
                    true, 44);
        }
        void Retry()
        {
            ocr = OcrReady();
            if (!ocr)
            {
                Hint(T("请安装简体中文文字识别组件", "Install Simplified Chinese OCR"));
                return;
            }
            if (!listen)
            {
                Hint(T("请先打开自动跟随", "Enable auto-follow first"));
                return;
            }
            if (!live)
            {
                Hint(T("请先打开雷神加速器", "Start LeiGod first"));
                return;
            }
            if (channel == null)
                Connect(error != "");
            else
                Hint(T("请等待当前操作结束", "Wait for current action to finish"));
        }
        void SwitchFollow()
        {
            if (listen && (data.Count > 0 || data.Remaining >= 0) &&
                !Confirm(T("关闭后将停止保护，电脑开机后也不会自动运行。确定关闭？", "Stop protection and turn off automatic startup?")))
                return;
            if (!SetStartup(!listen))
                return;
            listen = !listen;
            Save();
            started = false;
            error = "";
            if (!listen && channel != null)
                channel.Stop = true;
        }
        void Note(string cn, string en, int y, int width = 478)
        {
            Txt(T(cn, en), 40, y, width, 25, 13, Sub);
        }
        void Settings()
        {
            Box(20, 72, 520, 237, White);
            Toggle(T("自动跟随雷神加速器", "Auto-follow LeiGod"), 74, listen, SwitchFollow);
            Note(listen ? "电脑开机后，工具在后台等待。打开雷神时自动开始保护。"
                        : "已关闭。电脑开机后不会自动运行，退出游戏也不会自动暂停时长。",
                 listen ? "After startup, the tool waits in the background for LeiGod."
                        : "Off. The tool will not start with Windows or pause billing for you.", 114);
            Rule(40, 150, 478);
            Toggle(T("雷神启动时显示面板", "Show the panel when LeiGod starts"), 152, showOnFollow,
                   () =>
                   {
                       showOnFollow = !showOnFollow;
                       Save();
                   });
            Note(!listen ? "需要先打开上方的「自动跟随雷神加速器」。"
                         : showOnFollow ? "打开雷神时同时显示这个窗口。关掉窗口后仍会保护游戏。"
                                        : "不弹出面板。双击任务栏右下角的蓝色盾牌可查看保护状态。",
                 !listen ? "Turn on auto-follow above to use this option."
                         : showOnFollow ? "Show this window with LeiGod. Closing it keeps protection on."
                                        : "Double-click the blue shield in the system tray to open this window.", 192);
            Rule(40, 228, 478);
            Toggle(T("保护通知", "Protection notifications"), 230, notify,
                   () =>
                   {
                       notify = !notify;
                       Save();
                   });
            Note("倒计时开始或暂停成功时通知我。暂停未确认时始终提醒。",
                 "Get countdown and pause alerts. Unverified pauses always trigger a warning.", 270);
            Box(20, 322, 520, 145, White);
            Txt(T("游戏识别与修复", "Game detection and help"), 40, 330, 324, 31, 14, Ink, true);
            Note("没找到游戏、认错游戏或暂停失败时查看。", "Fix missed games or failed pauses.", 359, 330);
            Btn(T("排查问题", "Troubleshoot"), 383, 341, 137, () => Navigate(3), false, 35);
            Rule(40, 394, 478);
            Txt(T("其他选项", "Preferences"), 40, 402, 324, 31, 14, Ink, true);
            Note("本机记录、卸载和界面语言 / Language", "Language / 语言, local data and removal", 431, 330);
            Btn(T("更多设置", "More settings"), 383, 413, 137, () => Navigate(4), false, 35);
            Btn(updating ? "…" : T("检查更新", "Check updates"), 20, 484, 166, UpdateCheck);
            Btn(T("关于", "About"), 196, 484, 166, About);
            Btn(T("退出保护", "Quit guard"), 372, 484, 168, QuitProtection);
            Txt(T("退出保护会保留设置和记录，不会替你暂停雷神时长。",
                  "Quitting keeps your settings and history. It does not pause billing."),
                22, 528, 516, 26, 13, Sub, false, 1);
        }
        void Troubleshoot()
        {
            bool ready = online && listen && live && (preview || (channel != null && !channel.Stop));
            string reason = !listen ? T("请先开启自动跟随", "Turn on auto-follow first")
                          : !live ? T("请先打开雷神", "Open LeiGod first")
                                  : T("请先在概览中重新连接", "Reconnect on Home first");
            bool active = data.Count > 0 || data.Remaining >= 0;
            Box(20, 72, 520, 146, White);
            Txt(T("没找到游戏？", "Game not detected?"), 40, 82, 478, 33, 16, Ink, true);
            Note("先在雷神里加速，再打开游戏。新装的游戏可以重新扫描。",
                 "Start acceleration before the game. Scan again after installing a game.", 117);
            Btn(T("重新扫描游戏", "Scan for games"), 40, 157, 191,
                ready && !active ? (Action)(() => Send(Request.Scan)) : null);
            Txt(!ready ? reason
                     : active ? T("请等本次保护结束", "Wait until protection ends")
                     : T("游戏匹配记录：", "Saved matches: ") + data.Learned,
                244, 157, 276, 38, 13, Sub, false, 2);
            Box(20, 230, 520, 136, White);
            Txt(T("认错了游戏？", "Wrong game detected?"), 40, 238, 478, 33, 16, Ink, true);
            Note("只清除工具记住的游戏匹配关系，不会删除游戏或存档。",
                 "Forget saved matches. Your games and save files stay intact.", 272);
            Btn(T("清除游戏匹配记录", "Forget game matches"), 40, 310, 191,
                ready && !active && data.Learned > 0 ? (Action)ForgetGames : null);
            Txt(!ready ? reason
                     : active ? T("请等本次保护结束", "Wait until protection ends")
                     : data.Learned == 0 ? T("还没有匹配记录", "No matches saved") : "",
                244, 310, 276, 38, 13, Sub, false, 2);
            Box(20, 378, 520, 172, White);
            Txt(T("无法暂停时长？", "Could not pause billing?"), 40, 386, 478, 33, 16, Ink, true);
            Note(ocr ? "先展开雷神窗口。如果雷神以管理员身份运行，可用相同权限重试。"
                     : "请先在 Windows 语言设置中安装简体中文文字识别组件（OCR）。",
                 ocr ? "Open LeiGod. If it runs as administrator, try the same permissions."
                     : "Install Simplified Chinese OCR in Windows language settings.", 420);
            Note("需要反馈问题时，可保存一份检查结果。文件不会自动上传。",
                 "Save a report for support. No file is uploaded automatically.", 448);
            Btn(T("以管理员身份重试", "Retry as administrator"), 40, 495, 230,
                listen && live && !busy && !active ? (Action)RetryAsAdmin : null);
            Btn(T("保存检查结果", "Save report"), 282, 495, 238, Export);
        }
        void ForgetGames()
        {
            if (Confirm(T("确定清除所有游戏的匹配记录？游戏、存档和暂停记录都会保留。",
                          "Forget saved game matches? Your games, save files and pause history will be kept.")))
                Send(Request.Forget);
        }
        void RetryAsAdmin()
        {
            ocr = OcrReady();
            if (!ocr)
            {
                Hint(T("请先安装简体中文文字识别组件", "Install Simplified Chinese OCR first"));
                return;
            }
            if (channel == null)
                Connect(true);
            else if (data.Count == 0 && data.Remaining < 0)
            {
                channel.Stop = true;
                started = true;
                adminNext = true;
            }
            else
                Hint(T("请等本次保护结束后再试", "Wait until protection ends"));
        }
        void MoreSettings()
        {
            Box(20, 72, 520, 142, White);
            Txt(T("使用记录", "Local history"), 40, 82, 478, 33, 16, Ink, true);
            Note("只想删除使用记录？去「记录」页清空，保留设置和暂停次数。",
                 "Clear history separately to keep settings and the pause counter.", 117);
            Btn(T("查看记录", "View history"), 40, 157, 180, () => Navigate(1));
            Box(20, 226, 520, 114, White);
            Txt("界面语言  /  Language", 40, 237, 478, 32, 15, Ink, true);
            Btn("中文", 40, 283, 232, () => LanguageMode(false), !english);
            Btn("English", 284, 283, 236, () => LanguageMode(true), english);
            Box(20, 352, 520, 198, White);
            Txt(T("卸载前删除数据", "Remove data before uninstalling"), 40, 362, 478, 33, 16, Ink, true);
            Note("将删除本工具的设置、游戏匹配记录、暂停次数和使用记录。",
                 "Deletes settings, game matches, pause count and history.", 399);
            Note("不会删除游戏、存档或程序文件。退出后可自行删除 EXE。",
                 "Games and saves stay intact. Delete the EXE yourself after exiting.", 426);
            Note(listen ? "请先返回设置，关闭「自动跟随雷神加速器」。"
                        : channel != null ? "正在停止保护，请稍候。" : "删除后无法恢复。",
                 listen ? "Turn off auto-follow in Settings first."
                        : channel != null ? "Stopping protection. Please wait." : "This cannot be undone.", 454);
            Btn(T("删除本工具的数据并退出", "Delete app data and quit"), 40, 495, 240,
                !listen && channel == null ? (Action)Clean : null, false, 38, true);
        }
        void LanguageMode(bool en)
        {
            english = en;
            RefreshTitle();
            Save();
            MenuForTray();
        }
        void About()
        {
            MessageBox.Show(
                this,
                T("非官方工具，与雷神加速器无隶属关系。工具在本机读取客户端日志、游戏进程和窗口画面，无法保证暂停成" +
                  "功。请自行核对时长，尤其是锁屏、断网或客户端升级后。完整条款见随包文档。",
                  "Unofficial and unaffiliated with LeiGod. This app reads local logs, game processes and " +
                  "client window pixels. It cannot guarantee a billing pause. Check the client before " +
                  "leaving. See bundled terms.") +
                    "\r\n\r\nMIT · LeiTimeGuard contributors · " + Updates.Version,
                Brand);
        }
        void History()
        {
            Box(20, 72, 520, 414, White);
            Txt(T("最近 100 条记录", "Last 100 events"), 39, 83, 330, 33, 16, Ink, true);
            Txt(T("仅保存在本机", "Local only"), 360, 83, 155, 33, 12, Sub, false, 2);
            if (history.Count == 0)
                Txt(T("暂时没有记录", "No activity yet"), 40, 170, 480, 55, 16, Sub, false, 1);
            for (int i = 0; i < 10 && i + offset < history.Count; i++)
            {
                string s = history[i + offset];
                Rule(40, 123 + i * 35, 480);
                Txt(s.Substring(0, Math.Min(s.Length, 14)), 40, 124 + i * 35, 122, 34, 12, Sub);
                Txt(Local(s.Length > 15 ? s.Substring(15).Trim() : s), 171, 124 + i * 35, 347, 34, 13, Ink);
            }
            Btn(T("较新", "Newer"), 20, 508, 126, offset > 0 ? (Action)(() => offset -= 10) : null);
            Btn(T("较早", "Older"), 157, 508, 126,
                offset + 10 < history.Count ? (Action)(() => offset += 10) : null);
            Btn(T("清空记录", "Clear history"), 370, 508, 170,
                () =>
                {
                    if (Confirm(T("清空本地记录？", "Clear local history?")))
                    {
                        File.Delete(log);
                        history.Clear();
                        offset = 0;
                    }
                },
                false, 38, true);
        }
        int IndexAt(Point p)
        {
            return actions.FindIndex(
                x => x.Item1.Contains(p.X * W / ClientSize.Width, p.Y * H / ClientSize.Height));
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            int k = IndexAt(e.Location);
            if (k != hover)
            {
                hover = k;
                this.Cursor = k < 0 ? Cursors.Default : Cursors.Hand;
                Invalidate();
            }
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
                Execute(IndexAt(e.Location));
        }
        void Execute(int k)
        {
            if (k < 0 || k >= actions.Count)
                return;
            try
            {
                actions[k].Item2();
            }
            catch (Exception e)
            {
                Hint(T("操作失败 · ", "Action failed · ") + e.GetType().Name);
            }
            Invalidate();
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            if (key == Keys.Escape)
            {
                if (page > 2)
                    Navigate(2);
                else
                    Close();
                return true;
            }
            if ((key == Keys.Tab || key == (Keys.Shift | Keys.Tab)) && actions.Count > 0)
            {
                focus = (focus + (key == Keys.Tab ? 1 : -1) + actions.Count) % actions.Count;
                Invalidate();
                return true;
            }
            if (key == Keys.Enter || key == Keys.Space)
            {
                Execute(focus);
                return true;
            }
            return base.ProcessCmdKey(ref msg, key);
        }
#if TEST
        internal static void TestPanel()
        {
            Check(ShouldElevate(ElevationRequired, false, true) &&
                  !ShouldElevate(ElevationRequired, true, true) &&
                  !ShouldElevate(ElevationRequired, false, false) &&
                  !ShouldElevate("已取消授权，保护未启动", false, true), "one permission prompt per attach");
            Check(!ShouldShowOnFollow(false, true, false, true, false), "default follow stays in tray");
            Check(ShouldShowOnFollow(true, true, false, true, false), "opt-in shows on client start");
            Check(!ShouldShowOnFollow(true, true, true, true, false), "hidden panel stays hidden");
            Check(!ShouldShowOnFollow(true, false, false, true, false) &&
                  !ShouldShowOnFollow(true, true, false, true, true) &&
                  !ShouldShowOnFollow(true, true, true, false, false), "no unexpected activation");
            using (var panel = new Dashboard(true))
            using (var image = new Bitmap(W, H))
            using (var canvas = Graphics.FromImage(image))
            {
                panel.ClientSize = new Size(W, H);
                panel.Navigate(2);
                panel.Draw(canvas, 1);
                Check(panel.listen && !panel.showOnFollow, "silent defaults");
                panel.Execute(panel.IndexAt(new Point(450, 430)));
                panel.Draw(canvas, 1);
                Check(panel.page == 4 && panel.IndexAt(new Point(144, 510)) == -1,
                      "local data deletion unavailable while following");
                panel.listen = false;
                panel.Draw(canvas, 1);
                Check(panel.IndexAt(new Point(144, 510)) >= 0, "cleanup only after stopping protection");
                panel.Execute(panel.IndexAt(new Point(260, 626)));
                panel.Draw(canvas, 1);
                Check(panel.page == 2, "back to settings");
                panel.Execute(panel.IndexAt(new Point(450, 360)));
                panel.listen = panel.live = panel.online = true;
                panel.data.Learned = 1;
                panel.data.Count = 1;
                panel.Draw(canvas, 1);
                Check(panel.page == 3 && panel.IndexAt(new Point(100, 328)) == -1,
                      "no match reset while protecting a game");
                panel.data.Count = 0;
                panel.Draw(canvas, 1);
                Check(panel.IndexAt(new Point(100, 328)) >= 0, "saved match reset available when idle");
            }
            var fake = new Report { Names = "PrivateTitle", Message = "private path" };
            Check(fake.Count == 0 && fake.Remaining == -1, "no default claim of protection");
            Check(Tidy("a\nb") == "a b", "single-line status");
        }
        internal static void Preview()
        {
            using (var d = new Dashboard(true))
            {
                d.live = d.online = d.ocr = true;
                d.score = 8;
                d.data =
                    new Report { Count = 1,       Names = "Example Game", Message = "保护中 · Example Game",
                                 Attached = true, Charging = true,        Mappings = 16,
                                 Learned = 3 };
                Check(!d.Diagnostic().Contains("Example Game") && !d.Diagnostic().Contains(home),
                      "diagnostic excludes names and paths");
                d.PaintTo("docs/preview.png");
                for (int i = 0; i < 6; i++)
                {
                    if (i > 0 && i < 4)
                    {
                        d.data.Count = 0;
                        d.data.Remaining = (4 - i) * 10;
                        d.data.Message = "等待暂停";
                    }
                    if (i == 4)
                    {
                        d.score++;
                        d.data = new Report { Attached = true, Paused = true,
                                              Message = "已核实暂停 · 当前显示开启时长" };
                    }
                    if (i == 5)
                        d.page = 2;
                    d.PaintTo("bin/frame" + i + ".png");
                }
                d.data.Learned = 3;
                for (int i = 2; i <= 4; i++)
                {
                    d.page = i;
                    d.english = false;
                    d.PaintTo("bin/zh" + i + ".png");
                    d.english = true;
                    d.PaintTo("bin/en" + i + ".png");
                }
                d.page = 2;
                d.PaintTo("bin/en.png");
            }
        }
        void PaintTo(string path)
        {
            using (var b = new Bitmap(W * 2, H * 2)) using (var graphics = Graphics.FromImage(b))
            {
                Draw(graphics, 2);
                b.Save(path, ImageFormat.Png);
            }
        }
#endif
    }
}
