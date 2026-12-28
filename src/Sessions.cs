using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Drawing;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Collections.Generic;

partial class Guard
{
    // Only game IDs, timestamps and the client PID are retained. Never copy account fields.
    sealed class Target
    {
        internal DateTime Beat;
        internal string Token;
        internal bool WasRunning, Stopped;
    }

    static readonly Dictionary<string, Target> targets = new Dictionary<string, Target>();
    static readonly Dictionary<string, DateTime> pending = new Dictionary<string, DateTime>();
    static int ownerPid, revision, protectedCount;
    static DateTime epoch, previousPoll;
    static bool needsReview, justConfirmed;
    static string currentGames = "", tracked = "", active = "", warned = "", state = "";
    static DateTime missing = DateTime.MinValue;
    static int delay = 30;
    static partial void OnPauseVerified();

    static void Status(string msg, bool alert = false)
    {
        if (msg == state)
            return;
        state = msg;
#if TEST
        Console.WriteLine(msg);
#else
        OnState(msg, alert);
#endif
    }

    static void Reset()
    {
        targets.Clear();
        pending.Clear();
        missing = DateTime.MinValue;
        currentGames = active = tracked = warned = "";
        protectedCount = 0;
        revision++;
    }

    static void Review(string message)
    {
        needsReview = true;
        justConfirmed = false;
        Status(message, true);
    }

    static void Interrupt(string reason)
    {
        justConfirmed = false;
        bool inUse = tracked != "" || missing != DateTime.MinValue;
        Reset();
        if (inUse)
            Review(reason + "，请手动检查时长");
    }

    static bool CancelCountdown()
    {
        if (missing == DateTime.MinValue)
            return false;
        Reset();
        Review("已取消本次倒计时，请手动检查时长");
        return true;
    }

    static void MonitoringError(Exception ex)
    {
        Reset();
        Review("检测异常，请手动检查时长 · " + ex.GetType().Name);
    }

    // A PID alone is insufficient: rotating logs, login changes and new boosts all
    // invalidate a previously armed click. New accelerations require a fresh heartbeat.
    static readonly Regex prefix = new Regex(@"^\[(\d+)\]\[(\d{4}-\d\d-\d\d [\d:.]+)\]", RegexOptions.Compiled);
    static bool Stamp(string line, int pid, out DateTime stamp)
    {
        stamp = DateTime.MinValue;
        var m = prefix.Match(line);
        int source;
        return m.Success && int.TryParse(m.Groups[1].Value, out source) && source == pid &&
               DateTime.TryParse(m.Groups[2].Value, CultureInfo.InvariantCulture, DateTimeStyles.None,
                                 out stamp);
    }

    static void Parse(string line, DateTime now)
    {
        DateTime stamp;
        if (!Stamp(line, ownerPid, out stamp) || stamp < epoch || stamp > now.AddSeconds(2))
            return;
        if (line.Contains("ipc handle login ") || line.Contains("ipc handle logout ") ||
            line.Contains("ipc handle switch-account ") || line.Contains("ipc handle recover-user-time ") ||
            line.Contains("ipc handle pause-user-time "))
        {
            // Drop only earlier messages. Main log events are processed before socket events.
            epoch = stamp;
            if (line.Contains("pause-user-time "))
                Reset();
            else
                Interrupt("雷神登录或计时状态已变化");
            return;
        }
        if (line.Contains("\"game_process\"") || line.Contains("steam://") ||
            line.Contains("handle start-acc with"))
            Learn(line);
        string id = Field(line, "game_id");
        if (!Regex.IsMatch(id, @"^[1-9]\d{0,10}$"))
            return;
        if (line.Contains("ipc handle start-acc with"))
        {
            justConfirmed = false;
            pending[id] = stamp;
            targets.Remove(id);
            missing = DateTime.MinValue;
            revision++;
            return;
        }
        if (line.Contains("\"method\":100007") && line.Contains("send message"))
        {
            if (Field(line, "_reason") == "timePause")
            {
                epoch = stamp;
                Reset();
                return;
            }
            Target old;
            if (targets.TryGetValue(id, out old) && stamp >= old.Beat)
            {
                // Explicit stop is distinct from a dropped log stream.
                if (old.WasRunning)
                    old.Stopped = true;
                else
                    targets.Remove(id);
                revision++;
            }
            return;
        }
        if (!line.Contains("\"method\":100008") || !line.Contains("\"notify\":7") ||
            !line.Contains("\"code\":200") || !line.Contains("[socket]: receive"))
            return;
        DateTime start;
        if (pending.TryGetValue(id, out start) && stamp < start)
            return;
        var token = Field(line, "timestamp");
        Target existing;
        if (targets.TryGetValue(id, out existing) && stamp <= existing.Beat)
            return;
        if (existing == null || existing.Stopped || existing.Token != token)
        {
            justConfirmed = false;
            targets[id] = new Target { Token = token };
            missing = DateTime.MinValue;
            revision++;
        }
        pending.Remove(id);
        targets[id].Beat = stamp;
    }

    sealed class Cursor
    {
        string file = "";
        long offset;
        public void Poll(string mask, DateTime now)
        {
            var f = new DirectoryInfo(dir)
                        .GetFiles(mask)
                        .OrderByDescending(x => x.LastWriteTimeUtc)
                        .FirstOrDefault();
            if (f == null)
                throw new IOException("Missing client log");
            using (var stream = f.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (file != f.FullName || offset > stream.Length)
                {
                    file = f.FullName;
                    offset = 0;
                }
                const int limit = 1024 * 1024;
                if (stream.Length - offset > limit)
                {
                    if (offset != 0)
                        Interrupt("雷神日志出现间断");
                    offset = stream.Length - limit;
                }
                if (offset == stream.Length)
                    return;
                stream.Position = offset;
                byte[] buf = new byte[stream.Length - offset];
                int n = 0;
                while (n < buf.Length)
                {
                    int read = stream.Read(buf, n, buf.Length - n);
                    if (read == 0)
                        break;
                    n += read;
                }
                int end = n == 0 ? 0 : Array.LastIndexOf(buf, (byte)10, n - 1) + 1;
                if (end == 0)
                    return;
                foreach (var row in Encoding.UTF8.GetString(buf, 0, end).Split('\n'))
                    Parse(row, now);
                offset += end;
            }
        }
    }
    static Cursor mainCursor = new Cursor(), socketCursor = new Cursor();
    static bool BindClient(int pid, DateTime now)
    {
        if (pid <= 0 || ownerPid != pid || previousPoll > now.AddSeconds(2) ||
            (previousPoll != DateTime.MinValue && (now - previousPoll).TotalMinutes > 1))
        {
            Interrupt("雷神会话已变化");
            ownerPid = pid;
            epoch = now.AddSeconds(-25);
            mainCursor = new Cursor();
            socketCursor = new Cursor();
        }
        previousPoll = now;
        return pid > 0;
    }

    static int ClientPid(IntPtr w)
    {
        int pid;
        if (w == IntPtr.Zero || GetWindowThreadProcessId(w, out pid) == 0)
            return 0;
        return pid;
    }

    static bool Refresh()
    {
        var now = DateTime.Now;
        int pid = ClientPid(Window());
        if (pid != ownerPid && Follow.NeedsAdmin(pid))
        {
            elevationRequired = true;
            return false;
        }
        if (!BindClient(pid, now))
            return false;
        mainCursor.Poll("main-*.log", now);
        socketCursor.Poll("socket-*.log", now);
        return true;
    }

    static string NameOf(string id)
    {
        string[] game;
        return games.TryGetValue(id, out game) ? game[0].TrimStart('@') : id;
    }
    static bool Assess(DateTime now, Func<string, bool> running)
    {
        bool blocked = false;
        var names = new List<string>();
        var live = new List<string>();
        active = "";
        string warning = "";
        foreach (var pair in pending.ToList())
        {
            if ((now - pair.Value).TotalSeconds > 25)
            {
                Interrupt("雷神未确认新的加速状态");
                return false;
            }
            blocked = true;
        }
        foreach (var pair in targets.ToList())
        {
            string id = pair.Key;
            var target = pair.Value;
            if (!target.Stopped && (now - target.Beat).TotalSeconds > 25)
            {
                if (target.WasRunning || tracked != "")
                {
                    Interrupt("加速心跳已中断");
                    return false;
                }
                targets.Remove(id);
                revision++;
                continue;
            }
            if (!target.Stopped)
                active = id;
            if (!games.ContainsKey(id))
            {
                blocked = true;
                warning = id == "109" ? "检测到 Steam 平台加速，未接管时长"
                                      : "未识别游戏 " + id + "，等待雷神启动记录";
                continue;
            }
            if (running(id))
            {
                target.WasRunning = true;
                live.Add(NameOf(id));
            }
            if (!target.WasRunning)
                blocked = true;
            else
                names.Add(NameOf(id));
        }

        tracked = targets.Where(pair => pair.Value.WasRunning).Select(pair => pair.Key).FirstOrDefault() ?? "";
        protectedCount = names.Count;
        currentGames = string.Join("、", names.Distinct());
        if (blocked || live.Count > 0 || tracked == "")
        {
            missing = DateTime.MinValue;
            if (needsReview && live.Count == 0)
                return false;
            if (warning != "")
            {
                Status(warning, warned != warning);
                warned = warning;
            }
            else if (pending.Count > 0)
                Status("等待新的加速状态");
            else if (blocked)
                Status("已加速 · 等待游戏运行");
            else if (live.Count > 0)
            {
                justConfirmed = false;
                if (!needsReview)
                    Status("保护中 · " + string.Join("、", live.Distinct()));
            }
            else if (!justConfirmed)
                Status("等待雷神加速游戏");
            return false;
        }
        if (needsReview)
            return false;
        if (missing == DateTime.MinValue)
        {
            missing = now.ToUniversalTime();
            Status(currentGames + " 已退出，等待 " + delay + " 秒后暂停", true);
        }
        return (now.ToUniversalTime() - missing).TotalSeconds >= delay;
    }

    static bool Safe(IntPtr w, int expectedRevision, bool manual)
    {
        if (!SessionConnected())
            return false;
        if (w == IntPtr.Zero || w != Window() || ClientPid(w) != ownerPid)
            return false;
        if (!Refresh() || revision != expectedRevision || pending.Count > 0)
            return false;
        if (manual)
            return true;
        if (missing == DateTime.MinValue || tracked == "" || !targets.ContainsKey(tracked))
            return false;
        foreach (var pair in targets)
        {
            var t = pair.Value;
            if (!t.WasRunning || !games.ContainsKey(pair.Key) || Running(pair.Key) ||
                (!t.Stopped && (DateTime.Now - t.Beat).TotalSeconds > 25))
                return false;
        }
        return true;
    }

    static bool Paused(Dictionary<string, Point> buttons)
    {
        Point pt;
        return buttons.TryGetValue("开启时长", out pt) && pt.X >= 0 && pt.Y >= 0 &&
               !buttons.ContainsKey("暂停时长");
    }

    static string RecheckTime()
    {
        try
        {
            IntPtr w = Window();
            if (w == IntPtr.Zero || IsIconic(w) || !IsWindowVisible(w))
            {
                Status("请先展开雷神主窗口再检查时长", true);
                return state;
            }
            var top = Read(w, true);
            if (w == Window() && Paused(top))
            {
                needsReview = false;
                Reset();
                justConfirmed = true;
                Status("已核实暂停 · 当前显示开启时长", true);
                return state;
            }
            if (w == Window() && top.ContainsKey("暂停时长") && !top.ContainsKey("开启时长"))
            {
                needsReview = false;
                justConfirmed = false;
                Status("当前仍在计时 · 检测到暂停时长", true);
                return state;
            }
        }
        catch (Exception)
        {
        }
        Review("无法核实时长，请手动查看雷神窗口");
        return state;
    }

    static bool ManualPause()
    {
        try
        {
            if (Refresh())
                return Attempt(true);
            Review("未找到雷神窗口，请手动检查时长");
        }
        catch (Exception e)
        {
            MonitoringError(e);
        }
        return false;
    }

    static bool Attempt(bool manual)
    {
        Status("正在检查雷神时长");
        DateTime since = DateTime.Now;
        int pid = ownerPid;
        string[] ids = Enumerable.ToArray(targets.Keys);
        bool clicked = false;
        bool ok = false;
        string reason;
        try
        {
            ok = Pause(manual, out clicked, out reason);
        }
        catch (Exception e)
        {
            reason = "窗口核验异常 · " + e.GetType().Name;
        }
        // No automatic retry after an uncertain click. Preserve an explicit review marker.
        if (!ok && !clicked && !manual && tracked != "" && Running(tracked))
        {
            missing = DateTime.MinValue;
            Status("游戏已重新运行，取消暂停");
            return false;
        }
        Reset();
        if (ok)
        {
            needsReview = false;
            justConfirmed = true;
            Status("已核实暂停 · 当前显示开启时长", true);
            if (clicked)
                OnPauseVerified();
            return true;
        }
        bool logged = clicked && ownerPid == pid && ids.Any(id => LoggedPause(id, since));
        Review(logged ? "雷神已发送暂停请求，界面未核实，请手动检查" : reason + "，请立即手动检查雷神时长");
        return false;
    }

    static void Tick()
    {
        if (!SessionConnected())
            return;
        if (!Refresh())
        {
            if (!needsReview)
                Status("等待雷神主窗口");
            return;
        }
        if (targets.Keys.Any(id => !games.ContainsKey(id) && id != "109"))
            ResolveUnknown();
        if (Assess(DateTime.Now, Running))
            Attempt(false);
    }

#if TEST
    static void TestSessions()
    {
        var now = DateTime.Now;
        ownerPid = 701;
        previousPoll = now;
        var live = new HashSet<string>();
        games["81"] = new[] { "Example" };
        games["82"] = new[] { "Another" };
        Func<string, string> beat = id =>
            "[701][" + now.ToString("yyyy-MM-dd HH:mm:ss.fff") +
            "] [socket]: receive {\"code\":200,\"method\":100008,\"notify\":7,\"game_id\":" + id + "}";
        Parse(beat("81").Replace("[701]", "[123]"), now);
        Check(targets.Count == 0, "ignore foreign PID");
        Parse(beat("81"), now);
        Check(!Assess(now, live.Contains) && tracked == "", "no launch");
        live.Add("81");
        Check(!Assess(now, live.Contains) && protectedCount == 1, "heartbeat and running process");
        live.Clear();
        Assess(now, live.Contains);
        live.Add("81");
        Check(!Assess(now.AddSeconds(4), live.Contains) && missing == DateTime.MinValue, "restart");
        Parse(beat("82"), now);
        live.Add("82");
        Assess(now, live.Contains);
        live.Remove("81");
        Check(!Assess(now, live.Contains) && protectedCount == 2 && missing == DateTime.MinValue,
              "two games / one exits");
        live.Clear();
        Assess(now, live.Contains);
        now = now.AddSeconds(20);
        Parse(beat("81"), now);
        Parse(beat("82"), now);
        Check(!Assess(now.AddSeconds(9), live.Contains) && Assess(now.AddSeconds(11), live.Contains),
              "all game grace");
        Parse(beat("99"), now);
        Check(!Assess(now, live.Contains) && missing == DateTime.MinValue, "unknown game blocks pause");
        Reset();
        Parse(beat("81"), now);
        live.Add("81");
        Assess(now, live.Contains);
        live.Clear();
        Check(!Assess(now.AddSeconds(26), live.Contains) && needsReview && tracked == "", "lost heartbeat");
        var stopped = "[701][" + now.AddSeconds(1).ToString("yyyy-MM-dd HH:mm:ss.fff") +
                      "] [socket]: send message {\"method\":100007,\"game_id\":81,\"_reason\":\"manual\"}";
        needsReview = false;
        Parse(beat("81"), now);
        live.Add("81");
        Assess(now, live.Contains);
        Parse(stopped, now.AddSeconds(1));
        live.Clear();
        Assess(now.AddSeconds(2), live.Contains);
        Check(Assess(now.AddSeconds(33), live.Contains), "explicit stop still protects");
        Check(CancelCountdown() && needsReview && tracked == "", "cancel countdown");
        needsReview = false;
        live.Add("81");
        Parse(beat("81"), now);
        Assess(now, live.Contains);
        Parse("[701][" + now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "] ipc handle login with []", now);
        Check(tracked == "" && needsReview, "account login invalidates timer");
        Parse(beat("82"), now);
        BindClient(702, now);
        Check(targets.Count == 0, "new process invalidates session");
        Check(Paused(new Dictionary<string, Point> { { "开启时长", Point.Empty } }) &&
                  !Paused(new Dictionary<string, Point> { { "开启时长", Point.Empty },
                                                          { "暂停时长", Point.Empty } }),
              "ambiguous status never accepted");
        Check(!IsPauseDialog(new Dictionary<string, Point> { { "确定", Point.Empty } }) &&
                  IsPauseDialog(new Dictionary<string, Point> { { "是否暂停", Point.Empty },
                                                                { "停止加速", Point.Empty } }),
              "unrelated confirmation rejected");
        Check(!Stable(new Point(18, 12), new Point(90, 40)) && Stable(new Point(18, 12), new Point(19, 12)),
              "unstable button rejected");
        Reset();
        needsReview = false;
    }
#endif
}
