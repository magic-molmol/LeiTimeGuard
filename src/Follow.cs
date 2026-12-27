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
    // Retry elevation only on an explicit user action.
    internal static bool NeedsAdmin()
    {
        if (new System.Security.Principal
                .WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent())
                .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator))
            return false;
        foreach (var p in Process.GetProcessesByName("leigod"))
            using (p)
            {
                try
                {
                    if (p.SessionId == session && p.MainWindowHandle != IntPtr.Zero)
                        return String.IsNullOrEmpty(p.MainModule.FileName);
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    return true;
                }
                catch (InvalidOperationException)
                {
                }
            }
        return false;
    }
}
