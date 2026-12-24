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
    [STAThread]
    static void Main(string[] args)
    {
        string exe = Application.ExecutablePath;
        if (args.Length == 0)
        {
            var choice =
                MessageBox.Show("是否在登录 Windows " +
                                "后自动监听雷神？\n\n是：启用登录启动\n否：仅本次运行，并取消本程序的登录启动" +
                                "\n取消：不更改设置并关闭此对话框\n\n雷神启动时仍需允许管理员提示。",
                                "雷神时长保护", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (choice == DialogResult.Cancel)
                return;
            try
            {
                using (var key =
                           Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                {
                    if (choice == DialogResult.Yes)
                        key.SetValue("LeiTimeGuardFollow", "\"" + exe + "\" --auto");
                    else
                        key.DeleteValue("LeiTimeGuardFollow", false);
                }
            }
            catch (Exception)
            {
                MessageBox.Show("无法更新登录启动项，本次仍会尝试监听。");
            }
        }
        if (!File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "LeiGuardV2.exe")))
        {
            MessageBox.Show("请解压整个压缩包，确保两个程序位于同一目录。");
            return;
        }

        bool created;
        using (var m = new Mutex(true, @"Local\LeiFollow202612", out created))
        {
            if (!created)
            {
                if (args.Length == 0)
                    MessageBox.Show("已有监听器在运行。本次设置将在下次登录时应用。");
                return;
            }
            string root = AppDomain.CurrentDomain.BaseDirectory;
            bool launched = false;
            while (File.Exists(root + "LeiGuardV2.exe"))
            {
                try
                {
                    bool on = Has("leigod");
                    if (StartNeeded(on, on && (Has("LeiTimeGuard") || Has("LeiGuardV2")), ref launched))
                    {
                        Process.Start(new ProcessStartInfo(root + "LeiGuardV2.exe") { WorkingDirectory = root,
                                                                                        UseShellExecute = true,
                                                                                        Verb = "runas" });
                    }
                }
                catch (Exception e)
                {
                    try
                    {
                        File.AppendAllText(Path.Combine(Environment.GetFolderPath(
                                                            Environment.SpecialFolder.LocalApplicationData),
                                                        "LeiTimeGuard-follow.log"),
                                           DateTime.Now + " 联动启动失败 " + e.Message + Environment.NewLine);
                    }
                    catch
                    {
                    }
                }
                Thread.Sleep(3000);
            }
        }
    }
}
