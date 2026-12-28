using System;
using System.IO;
using System.IO.Pipes;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
using Windows.Media.Ocr;
using Windows.Globalization;

partial class Guard
{
    const string ElevationRequired = "雷神窗口需要管理员权限";
    static bool elevationRequired;
    [DllImport("kernel32.dll")]
    static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle h, out int id);
    [DllImport("kernel32.dll")]
    static extern bool GetNamedPipeClientProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle h, out int id);

    // The elevated side accepts only this fixed command set, never paths, URLs or executable text.
    enum Request
    {
        Poll,
        Pause,
        Check,
        Cancel,
        Scan,
        Stop,
        Forget
    }
    sealed class Report
    {
        public string Message = "", Names = "";
        public int Remaining = -1, Count, Learned, Mappings, Successes;
        public bool Alert, Review, Paused, Charging, Attached;
        public void Write(BinaryWriter w)
        {
            w.Write(Message);
            w.Write(Names);
            w.Write(Remaining);
            w.Write(Count);
            w.Write(Learned);
            w.Write(Mappings);
            w.Write(Successes);
            w.Write(Alert);
            w.Write(Review);
            w.Write(Paused);
            w.Write(Charging);
            w.Write(Attached);
            w.Flush();
        }
        public static Report Read(BinaryReader r)
        {
            return new Report { Message = r.ReadString(),   Names = r.ReadString(),
                                Remaining = r.ReadInt32(),  Count = r.ReadInt32(),
                                Learned = r.ReadInt32(),    Mappings = r.ReadInt32(),
                                Successes = r.ReadInt32(),  Alert = r.ReadBoolean(),
                                Review = r.ReadBoolean(),   Paused = r.ReadBoolean(),
                                Charging = r.ReadBoolean(), Attached = r.ReadBoolean() };
        }
    }
    static int verified;
    static Process controller;
    static bool SessionConnected()
    {
        return controller == null || !controller.HasExited;
    }
    static bool signal;
    static void OnState(string text, bool alert)
    {
        signal |= alert;
    }
    static partial void OnPauseVerified()
    {
        verified++;
    }
    static bool OcrReady()
    {
        try
        {
            return OcrEngine.TryCreateFromLanguage(new Language("zh-Hans-CN")) != null;
        }
        catch
        {
            return false;
        }
    }
    static bool ValidDelay(int n)
    {
        return n == 10 || n == 30 || n == 60 || n == 120;
    }
    static void Worker(string name, string parent)
    {
        int pid;
        Guid token;
        if (!Guid.TryParseExact(name, "N", out token) || !int.TryParse(parent, out pid))
            return;
        try
        {
            using (var server = Process.GetProcessById(pid)) using (
                var pipe = new NamedPipeClientStream(".", "LeiTimeGuard-" + name, PipeDirection.InOut,
                                                     PipeOptions.None, TokenImpersonationLevel.Identification))
            {
                if (server.SessionId != Process.GetCurrentProcess().SessionId ||
                    !String.Equals(server.MainModule.FileName, Application.ExecutablePath,
                                   StringComparison.OrdinalIgnoreCase))
                    return;
                controller = server;
                pipe.Connect(8000);
                int actual;
                if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out actual) || actual != pid)
                    return;
                bool created;
#if TEST
                using (var guard = new Mutex(true, @"Local\LeiTimeGuardTest." + name, out created))
#else
                using (var guard = new Mutex(true, @"Local\LeiTimeGuard202612", out created))
#endif
                    using (var r = new BinaryReader(pipe)) using (var w = new BinaryWriter(pipe))
                {
                    if (!created)
                    {
                        new Report { Message = "已有保护程序运行", Alert = true }.Write(w);
                        return;
                    }
#if TEST
                    new Report { Message = "Simulation", Count = 2, Attached = true }.Write(w);
                    if ((Request)r.ReadByte() != Request.Stop || r.ReadInt32() != 30)
                        throw new IOException();
                    return;
#else
                    dir = FindLogs();
                    if (dir == null || !OcrReady())
                    {
                        new Report { Message = dir == null ? "未找到雷神日志" : "缺少简体中文 OCR",
                                     Alert = true }
                            .Write(w);
                        return;
                    }
                    Load();
                    Status("等待雷神主窗口");
                    var due = DateTime.MinValue;
                    while (!server.HasExited)
                    {
                        if (elevationRequired)
                        {
                            new Report { Message = ElevationRequired, Alert = true }.Write(w);
                            return;
                        }
                        var snapshot = new Report {
                            Message = state,
                            Names = currentGames,
                            Review = needsReview,
                            Paused = justConfirmed,
                            Count = protectedCount,
                            Learned = LearnedCount,
                            Mappings = games.Count,
                            Successes = verified,
                            Alert = signal,
                            Attached = ownerPid > 0,
                            Charging = active != "",
                            Remaining = missing == DateTime.MinValue
                                            ? -1
                                            : Math.Max(0, delay - (int)(DateTime.UtcNow - missing).TotalSeconds)
                        };
                        snapshot.Write(w);
                        signal = false;
                        var command = (Request)r.ReadByte();
                        int n = r.ReadInt32();
                        if (command == Request.Stop || server.HasExited)
                            return;
                        if (ValidDelay(n))
                            delay = n;
                        try
                        {
                            if (command == Request.Check)
                                Status(RecheckTime(), true);
                            if (command == Request.Pause)
                                ManualPause();
                            if (command == Request.Cancel)
                                CancelCountdown();
                            if (command == Request.Forget)
                            {
                                if (tracked != "" || missing != DateTime.MinValue)
                                    Status("请等本次保护结束后再试", true);
                                else
                                    Status(ClearLearning() ? "已清除游戏匹配记录" : "未能清除游戏匹配记录", true);
                            }
                            if (command == Request.Scan)
                            {
                                if (tracked != "")
                                    Status("正在保护游戏，请稍后重新扫描", true);
                                else
                                {
                                    Load();
                                    Status("已重新扫描游戏", true);
                                }
                            }
                            if (DateTime.UtcNow >= due && command == Request.Poll)
                            {
                                if (ShouldExit(Follow.Has("leigod"), ref absent))
                                    return;
                                if (absent == 0)
                                    Tick();
                                due = DateTime.UtcNow.AddSeconds(2);
                            }
                        }
                        catch (Exception ex)
                        {
                            MonitoringError(ex);
                        }
                    }
#endif
                }
            }
        }
        catch (Exception ex)
        {
#if TEST
            Console.Error.WriteLine("Worker " + ex.GetType().Name + " " + ex.Message);
#endif
            Environment.ExitCode = ex.HResult != 0 ? 2 : 1;
        }
    }
    // UI runs as the signed-in user. A fresh local pipe is bound to the exact worker PID.
    sealed class Bridge
    {
        public volatile bool Stop;
        public volatile int Wait;
        int command;
        public bool Send(Request action)
        {
            return Interlocked.CompareExchange(ref command, (int)action, 0) == 0;
        }
        public void Listen(bool admin, Action<Report> update, Action<string> done)
        {
            var thread = new Thread(delegate() {
                string reason = "保护进程已退出";
                try
                {
                    string key = Guid.NewGuid().ToString("N");
                    using (var pipe =
                               new NamedPipeServerStream("LeiTimeGuard-" + key, PipeDirection.InOut, 1,
                                                         PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
                    {
                        var connected = pipe.BeginWaitForConnection(null, null);
                        var info =
                            new ProcessStartInfo(Application.ExecutablePath,
                                                 "--worker " + key + " " + Process.GetCurrentProcess().Id) {
                                UseShellExecute = true, WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory
                            };
                        if (admin)
                            info.Verb = "runas";
#if TEST
                        info.UseShellExecute = false;
                        info.CreateNoWindow = true;
#endif
                        using (var child = Process.Start(info))
                        {
                            for (int i = 0; !connected.AsyncWaitHandle.WaitOne(100); i++)
                            {
                                if (child == null || child.HasExited)
                                    throw new IOException("Worker exited");
                                if (Stop)
                                    return;
                                if (i >= 119)
                                    throw new TimeoutException();
                            }
                            pipe.EndWaitForConnection(connected);
                            int peer;
                            if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out peer) || child == null ||
                                peer != child.Id)
                                throw new IOException();
                            using (var r = new BinaryReader(pipe)) using (var w = new BinaryWriter(pipe))
                            {
                                while (true)
                                {
                                    var msg = Report.Read(r);
                                    if (msg.Message == ElevationRequired ||
                                        msg.Message == "已有保护程序运行" || msg.Message == "未找到雷神日志" ||
                                        msg.Message == "缺少简体中文 OCR")
                                    {
                                        reason = msg.Message;
                                        return;
                                    }
                                    update(msg);
                                    Thread.Sleep(350);
                                    int action =
                                        Stop ? (int)Request.Stop : Interlocked.Exchange(ref command, 0);
                                    w.Write((byte)action);
                                    w.Write(Wait);
                                    w.Flush();
                                    if (action == (int)Request.Stop)
                                        break;
                                }
                            }
                        }
                    }
                }
                catch (System.ComponentModel.Win32Exception e)
                {
                    reason = e.NativeErrorCode == 1223 ? "已取消授权，保护未启动" : "无法启动保护进程";
                }
                catch (Exception ex)
                {
#if TEST
                    Console.Error.WriteLine("Panel " + ex.GetType().Name + " " + ex.Message);
#endif
                    reason = ex is TimeoutException ? "保护连接超时" : "保护进程已断开";
                }
                finally
                {
                    done(reason);
                }
            });
            thread.IsBackground = true;
            thread.Start();
        }
    }
#if TEST
    static void TestPipe()
    {
        var done = new ManualResetEvent(false);
        bool success = false;
        var link = new Bridge { Wait = 30 };
        link.Listen(false,
                    r =>
                    {
                        success = r.Count == 2 && r.Attached;
                        link.Stop = true;
                    },
                    reason => done.Set());
        if (!done.WaitOne(16000) || !success)
        {
            Console.Error.WriteLine("Worker handshake failed");
            Environment.ExitCode = 1;
            return;
        }
        Console.WriteLine("PASS cross-process pipe");
    }
    static void TestBridge()
    {
        using (var mem = new MemoryStream())
        {
            new Report { Names = "Alpha", Remaining = 9, Review = true,
                         Count = 2,       Learned = 3,   Attached = true }
                .Write(new BinaryWriter(mem));
            mem.Position = 0;
            var x = Report.Read(new BinaryReader(mem));
            Check(x.Names == "Alpha" && x.Remaining == 9 && x.Review && x.Count == 2 && x.Learned == 3 &&
                      x.Attached,
                  "panel protocol");
        }
        Check(!ValidDelay(0) && ValidDelay(30) && ValidDelay(120), "delay bounds");
        var bridge = new Bridge();
        Check(bridge.Send(Request.Pause) && !bridge.Send(Request.Pause), "prevent duplicate manual actions");
    }
#endif
}
