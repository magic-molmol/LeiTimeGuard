using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
class Follow
{
    static int session = Process.GetCurrentProcess().SessionId;
    internal static bool Has(string name)
    {
        bool found = false;
        foreach (var p in Process.GetProcessesByName(name))
            using (p)
            {
                try
                {
                    if (p.SessionId == session)
                        found = true;
                }
                catch
                {
                }
            }
        return found;
    }
    internal static bool StartNeeded(bool client, bool guard, ref bool launched)
    {
        if (!client)
        {
            launched = false;
            return false;
        }
        if (guard || launched)
            return false;
        launched = true;
        return true;
    }
    internal const string PanelMutex = @"Local\LeiTimeGuard.Panel";
    const string WatchMutex = @"Local\LeiTimeGuard.Listener";
    static bool Exists(string name)
    {
        Mutex m;
        if (!Mutex.TryOpenExisting(name, out m))
            return false;
        m.Dispose();
        return true;
    }
    static void Launch(string mode)
    {
        using (Process.Start(new ProcessStartInfo(Application.ExecutablePath, mode) {
            UseShellExecute = false, CreateNoWindow = true,
            WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory
        })) { }
    }
    internal static void EnsureListener()
    {
        if (!Exists(WatchMutex))
            Launch("--auto");
    }
    internal static void Watch(Func<bool> enabled)
    {
        bool created, launched = false;
        using (var mutex = new Mutex(true, WatchMutex, out created))
        {
            if (!created)
                return;
            while (true)
            {
                try
                {
                    if (!enabled())
                        return;
                    bool live = Has("leigod");
                    if (!live)
                        launched = false;
                    else if (Exists(PanelMutex))
                        launched = true;
                    else if (StartNeeded(true, Has("LeiGuardV2"), ref launched))
                    {
                        try { Launch("--followed"); }
                        catch { launched = false; throw; }
                    }
                }
                catch (Exception) { Thread.Sleep(5000); }
                Thread.Sleep(2500);
            }
        }
    }
    // The listener may see an Electron process long before the real window exists.
    // Check only the owner of the verified client window, even when it is hidden.
    internal static bool NeedsAdmin(int pid)
    {
        if (pid <= 0 || new System.Security.Principal
                .WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent())
                .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator))
            return false;
        try
        {
            using (var p = Process.GetProcessById(pid))
            {
                if (p.SessionId != session || !p.ProcessName.Equals("leigod", StringComparison.OrdinalIgnoreCase))
                    return false;
                var module = p.MainModule;
                return module == null || String.IsNullOrEmpty(module.FileName);
            }
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            return e.NativeErrorCode == 5 || e.NativeErrorCode == 299;
        }
        catch (InvalidOperationException) { }
        catch (ArgumentException) { }
        return false;
    }
}
