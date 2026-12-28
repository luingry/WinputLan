using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using WinputLan.Core;

namespace WinputLan.Runtime
{
    // Administrator setup of hosted mode, after an explicit click and one UAC prompt. What the user confirms is
    // WinputLan.AdminSetup.exe (src/WinputLan.Launcher), which copies the verified package to Program Files and
    // runs "--hosted-admin <action> --data <dir>" from that copy. No other copy accepts the action.
    //   enable : prepares the admin-only settings, registers the on-demand elevated task, adds the firewall rules.
    //   disable: deletes the elevated task and its firewall rule (the Program Files copy stays inert without it).
    //   network: (re)creates the firewall rules for the hosted copies.
    public static class HostedAdmin
    {
        private const int ErrorCancelled = 1223;

        public static string ProgramFilesDirectory { get { return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles); } }

        public static string SecureExecutable { get { return HostedOptions.SecureExecutable(ProgramFilesDirectory); } }

        public static int Run(string action, string dataDirectory)
        {
            if (!ProcessElevation.IsCurrentElevated() || !RunsFromSecureFolder()) return HostedOptions.AdminFailedExitCode;
            try
            {
                switch (action)
                {
                    case "enable":
                        var state = ElevatedState.DirectoryFor(true);
                        ElevatedState.Prepare(state);
                        ElevatedState.Seed(dataDirectory, state, true);
                        if (!RegisterTask()) return HostedOptions.AdminFailedExitCode;
                        EnsureFirewall(dataDirectory);
                        return 0;
                    case "disable":
                        return DeleteTask() ? 0 : HostedOptions.AdminFailedExitCode;
                    case "network":
                        return EnsureFirewall(dataDirectory) ? 0 : HostedOptions.AdminFailedExitCode;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is Win32Exception || ex is InvalidOperationException) { }
            return HostedOptions.AdminFailedExitCode;
        }

        // Starts the administrator setup next to this executable. Returns null when the user declined the UAC prompt.
        public static int? RunElevated(string action, string dataDirectory)
        {
            try
            {
                var setup = Path.Combine(Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName), HostedOptions.SetupName);
                var start = new ProcessStartInfo(setup, action + " \"" + dataDirectory + "\"") { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
                using (var process = Process.Start(start))
                {
                    process.WaitForExit();
                    return process.ExitCode;
                }
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled) { return null; }
            catch (Win32Exception) { return HostedOptions.AdminFailedExitCode; }
        }

        // Also called by the elevated app itself when the user turns the option off.
        public static bool DeleteTask()
        {
            if (!WindowsTaskScheduler.Delete(HostedOptions.ElevatedTaskName)) return false;
            RunNetsh("advfirewall firewall delete rule name=\"" + HostedOptions.FirewallRuleName + "\" dir=in program=\"" + SecureExecutable + "\"");
            return true;
        }

        private static bool RunsFromSecureFolder()
        {
            var root = Path.Combine(ProgramFilesDirectory, HostedOptions.SecureFolderName) + "\\";
            return Path.GetFullPath(Process.GetCurrentProcess().MainModule.FileName).StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }

        private static bool RegisterTask()
        {
            using (var identity = WindowsIdentity.GetCurrent())
                return WindowsTaskScheduler.Register(HostedOptions.ElevatedTaskName, BuildTaskXml(HostedOptions.SecureLauncher(ProgramFilesDirectory), identity.User.Value));
        }

        public static string BuildTaskXml(string launcher, string userSid)
        {
            // No trigger: the module runs it on demand (RunEx) and passes its pid and the show flag as $(Arg0)/$(Arg1).
            // No time limit (the 72 h default would end the app) and normal priority (the default 7 is below normal).
            return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
                "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">" +
                "<RegistrationInfo><Description>Inicia o Winput LAN do SwissTechKnife com permissão de administrador, sem aviso do UAC.</Description></RegistrationInfo>" +
                "<Principals><Principal id=\"Author\"><UserId>" + userSid + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>" +
                "<Settings><MultipleInstancesPolicy>Parallel</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>" +
                "<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><AllowHardTerminate>true</AllowHardTerminate><StartWhenAvailable>false</StartWhenAvailable>" +
                "<AllowStartOnDemand>true</AllowStartOnDemand><Enabled>true</Enabled><Hidden>false</Hidden><ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Priority>4</Priority>" +
                "<IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings></Settings>" +
                "<Actions Context=\"Author\"><Exec><Command>" + SecurityElement.Escape(launcher) + "</Command>" +
                "<Arguments>" + SecurityElement.Escape(HostedOptions.TaskArguments) + "</Arguments>" +
                "<WorkingDirectory>" + SecurityElement.Escape(Path.GetDirectoryName(launcher)) + "</WorkingDirectory></Exec></Actions></Task>";
        }

        // One rule per hosted copy, all under the same name; also removes the block rules Windows adds when
        // someone dismisses its firewall alert for these programs (a block rule would override the allow rule).
        private static bool EnsureFirewall(string dataDirectory)
        {
            var port = ListenPort(dataDirectory);
            RunNetsh(FirewallRule.BuildDeleteByNameArguments(HostedOptions.FirewallRuleName));
            RunNetsh(FirewallRule.BuildDeleteByNameArguments(FirewallRule.LegacyHostedName));
            var ok = true;
            foreach (var exe in new[] { HostedOptions.RuntimeExecutable(dataDirectory), SecureExecutable })
            {
                RunNetsh("advfirewall firewall delete rule name=all dir=in program=\"" + exe + "\"");
                ok &= RunNetsh(FirewallInstaller.BuildNetshArguments(exe, port, HostedOptions.FirewallRuleName)) == 0;
            }
            return ok;
        }

        private static int ListenPort(string dataDirectory)
        {
            var config = AppConfigStore.TryRead(dataDirectory);
            return config != null && config.ListenPort > 0 && config.ListenPort <= 65535 ? config.ListenPort : WinputConfig.CreateDefault().ListenPort;
        }

        private static int RunNetsh(string arguments)
        {
            try
            {
                using (var process = Process.Start(new ProcessStartInfo(FirewallInstaller.NetshPath, arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true }))
                {
                    process.StandardOutput.ReadToEnd(); process.StandardError.ReadToEnd();
                    return process.WaitForExit(15000) ? process.ExitCode : -1;
                }
            }
            catch (Win32Exception) { return -1; }
        }
    }
}
