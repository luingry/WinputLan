using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Security;
using System.Security.Principal;
using Microsoft.Win32;

namespace WinputLan.Runtime
{
    // Normal mode uses the per-user Run key. Elevated mode uses a logon task with highest privileges instead,
    // because a Run entry would start unelevated and then show a UAC prompt at every sign-in.
    public static class StartupRegistration
    {
        public const string StartupArgument = "--startup";
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "WinputLan";
        private const string TaskName = "Winput LAN";

        public static void Apply(bool enabled, bool elevatedMode)
        {
            var exe = Process.GetCurrentProcess().MainModule.FileName;
            if (enabled && elevatedMode && TryCreateElevatedTask()) { SetRunValue(null); return; }
            SetRunValue(enabled ? "\"" + exe + "\" " + StartupArgument : null);
            // Removing an elevated task needs elevation; when unelevated this fails harmlessly and the task stays.
            WindowsTaskScheduler.Delete(TaskName);
        }

        private static void SetRunValue(string command)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(RunKeyPath))
            {
                if (command == null) key.DeleteValue(RunValueName, false);
                else key.SetValue(RunValueName, command, RegistryValueKind.String);
            }
        }

        // Only when nobody but an administrator can change what the task would run; otherwise the caller uses the Run
        // key, and Windows asks for confirmation at sign-in.
        private static bool TryCreateElevatedTask()
        {
            var launcher = ProcessElevation.LauncherPath;
            if (!LauncherFolderIsProtected(launcher)) return false;
            using (var identity = WindowsIdentity.GetCurrent()) return WindowsTaskScheduler.Register(TaskName, BuildElevatedTaskXml(launcher, identity.User.Value));
        }

        private static bool LauncherFolderIsProtected(string launcher)
        {
            try
            {
                using (var process = Process.Start(new ProcessStartInfo(launcher, "--check") { UseShellExecute = false, CreateNoWindow = true }))
                    return process.WaitForExit(10000) && process.ExitCode == 0;
            }
            catch (Win32Exception) { return false; }
        }

        // Same as "schtasks /SC ONLOGON /IT /RL HIGHEST", minus the defaults that hurt a long-running app:
        // a 72 h execution limit (ended the app after three days), priority 7 (below normal) and not starting
        // or being stopped on battery. InteractiveToken: runs only in this user's session, no stored password.
        public static string BuildElevatedTaskXml(string launcher, string userSid)
        {
            return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
                "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">" +
                "<Triggers><LogonTrigger><Enabled>true</Enabled><UserId>" + userSid + "</UserId></LogonTrigger></Triggers>" +
                "<Principals><Principal id=\"Author\"><UserId>" + userSid + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>" +
                "<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>" +
                "<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><AllowHardTerminate>true</AllowHardTerminate><StartWhenAvailable>false</StartWhenAvailable>" +
                "<AllowStartOnDemand>true</AllowStartOnDemand><Enabled>true</Enabled><Hidden>false</Hidden><ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Priority>4</Priority>" +
                "<IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings></Settings>" +
                "<Actions Context=\"Author\"><Exec><Command>" + SecurityElement.Escape(launcher) + "</Command><Arguments>--logon</Arguments></Exec></Actions></Task>";
        }

    }
}
