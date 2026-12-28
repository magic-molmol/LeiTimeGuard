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
            if (msg.Contains("未核实") || msg.Contains("未确认") || msg.Contains("手动") ||
                msg.Contains("无法核实"))
                return "Check billing in LeiGod now";
            if (msg.Contains("等待雷神主窗口"))
                return "Waiting for the client window";
            if (msg.Contains("重新扫描"))
                return "Game library refreshed";
            if (msg.Contains("展开"))
                return "Show the LeiGod window first";
            if (msg.Contains("断开") || msg.Contains("无法启动"))
                return "Guard disconnected · retry";
            if (msg.Contains("学习记录"))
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
                if (page == i)
                    Box(x, 20, 78, 34, White, 10);
                Txt(tabs[i], x, 20, 78, 34, 14, page == i ? Blue : Sub, page == i, 1);
                Hit(x, 20, 78, 34, () => Navigate(ix));
            }
            if (page == 0)
                Overview();
            else if (page == 1)
                History();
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
            Box(20, 604, 520, 48, White, 12);
            Txt(T("帮你省下了时长？来 GitHub 点个 Star 吧！",
                  "Saved you time? Give us a star on GitHub!"),
                36, 604, 340, 48, 13, Ink);
            Btn(T("去 GitHub 点星", "Star on GitHub"), 380, 612, 150, OpenProject, false, 32);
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
                                                              : T("等待接管", "Standing by");
            string detail = !ocr          ? T("请在 Windows 安装简体中文 OCR", "Install Simplified Chinese OCR")
                            : !listen     ? T("开启自动跟随即可恢复", "Turn on auto-follow to resume")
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
            string[] metrics = { T("雷神加速器", "LeiGod client"), T("保护游戏", "Games guarded"),
                                 T("累计核实暂停", "Verified pauses") };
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
            Toggle(T("自动跟随雷神加速器", "Auto-follow LeiGod"), 341, listen, SwitchFollow);
            Rule(40, 389, 478);
            Toggle(T("暂停成功通知", "Pause confirmation alerts"), 389, notify,
                   () =>
                   {
                       notify = !notify;
                       Save();
                   });
            Rule(40, 437, 478);
            Txt(T("退出等待", "Exit delay"), 40, 442, 171, 43, 14, Ink, true);
            for (int i = 0; i < 4; i++)
            {
                int n = seconds[i];
                Btn(n + " s", 235 + i * 73, 448, 65,
                    () =>
                    {
                        wait = n;
                        if (channel != null)
                            channel.Wait = n;
                        Save();
                    },
                    n == wait, 32);
            }
            Btn(T("检查时长", "Check billing"), 20, 508, 157,
                ready ? (Action)(() => Send(Request.Check)) : null, false, 44);
            Btn(T("重新扫描", "Rescan"), 187, 508, 149, ready ? (Action)(() => Send(Request.Scan)) : null,
                false, 44);
            if (!ready)
                Btn(T("重新连接", "Reconnect"), 346, 508, 194, busy ? null : (Action)Retry, true, 44);
            else if (countdown)
                Btn(T("取消本次倒计时", "Cancel countdown"), 346, 508, 194, () => Send(Request.Cancel), true,
                    44);
            else if (data.Review)
                Btn(T("重新核验", "Recheck status"), 346, 508, 194, () => Send(Request.Check), true, 44);
            else
                Btn(T("立即暂停时长", "Pause billing now"), 346, 508, 194,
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
                Hint(T("请安装简体中文 OCR", "Install Simplified Chinese OCR"));
                return;
            }
            if (!listen)
            {
                listen = true;
                Save();
            }
            if (!live)
            {
                Hint(T("请先打开雷神加速器", "Start LeiGod first"));
                return;
            }
            if (channel == null)
                Connect(Follow.NeedsAdmin() || error != "");
            else
                Hint(T("请等待当前操作结束", "Wait for current action to finish"));
        }
        void SwitchFollow()
        {
            if (listen && data.Count > 0 &&
                !Confirm(T("游戏保护将停止，仍要关闭跟随？", "Disable protection during this session?")))
                return;
            listen = !listen;
            Save();
            started = false;
            error = "";
            if (!listen && channel != null)
                channel.Stop = true;
        }
        void Settings()
        {
            Box(20, 72, 520, 145, White);
            Toggle(T("登录 Windows 后启动", "Start at Windows sign-in"), 74, autorun,
                   () => SetStartup(!autorun));
            Rule(40, 122, 478);
            Toggle(T("每天检查 GitHub 更新", "Check GitHub daily"), 122, automatic,
                   () =>
                   {
                       automatic = !automatic;
                       Save();
                   });
            Rule(40, 170, 478);
            Txt("语言  /  Language", 40, 170, 213, 45, 14, Ink, true);
            Btn("中文", 326, 177, 88, () => LanguageMode(false), !english, 31);
            Btn("English", 423, 177, 96, () => LanguageMode(true), english, 31);
            Box(20, 230, 520, 190, White);
            Txt(T("运行检查", "System checks"), 40, 237, 235, 36, 16, Ink, true);
            Txt(T("简体中文 OCR", "Chinese OCR"), 40, 278, 195, 25, 13, Sub);
            Txt(ocr ? T("已就绪", "Available") : T("未安装", "Missing"), 255, 278, 262, 25, 13, Ink, true, 2);
            Txt(T("识别规则 / 已学习", "Matches / learned"), 40, 306, 195, 25, 13, Sub);
            Txt(online ? data.Mappings + " / " + data.Learned : "—", 255, 306, 262, 25, 13, Ink, true, 2);
            Txt(T("保护进程", "Worker"), 40, 334, 195, 25, 13, Sub);
            Txt(online ? T("已连接", "Connected") : T("未连接", "Disconnected"), 255, 334, 262, 25, 13, Ink,
                true, 2);
            Btn(T("导出诊断", "Export report"), 40, 370, 150, Export, false, 34);
            Btn(T("清除学习记录", "Forget matches"), 199, 370, 153,
                online ? (Action)(() => Send(Request.Forget)) : null, false, 34);
            Btn(T("管理员重试", "Retry as admin"), 361, 370, 156,
                live && !busy ? (Action)(() =>
                                         {
                                             listen = true;
                                             Save();
                                             if (channel == null)
                                                 Connect(true);
                                             else if (data.Count == 0)
                                             {
                                                 channel.Stop = true;
                                                 started = true;
                                                 adminNext = true;
                                             }
                                             else
                                                 Hint(T("游戏退出后再试", "Retry after the game exits"));
                                         })
                              : null,
                false, 34);
            Btn(updating ? "…" : T("检查更新", "Check updates"), 20, 436, 166, () => UpdateCheck(true));
            Btn(T("关于与免责", "About & terms"), 196, 436, 166, About);
            Btn(T("清理并退出", "Reset & quit"), 372, 436, 168, Clean, false, 38, true);
            Txt(T("更新检查会连接 GitHub，不会自动下载安装。",
                  "Update checks contact GitHub. Nothing installs automatically."),
                22, 482, 515, 28, 13, Sub);
            Txt(T("清理前请先在概览中关闭自动跟随。", "Turn off auto-follow on Home before resetting."), 22,
                508, 515, 28, 13, Sub);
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
                Hide();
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
                d.english = true;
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
