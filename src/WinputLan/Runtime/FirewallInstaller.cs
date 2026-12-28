using System;
using System.Diagnostics;
using System.IO;
using WinputLan.Core;

namespace WinputLan.Runtime
{
    public static class FirewallInstaller
    {
        public const string RuleName = FirewallRule.StandaloneName;
        public static readonly string NetshPath = Path.Combine(Environment.SystemDirectory, "netsh.exe");

        public static string BuildNetshArguments(string programPath, int port) { return BuildNetshArguments(programPath, port, RuleName); }

        public static string BuildNetshArguments(string programPath, int port, string ruleName)
        {
            return FirewallRule.BuildAddArguments(programPath, port, ruleName);
        }

        public static int Install(string programPath, int port)
        {
            var process = Process.Start(new ProcessStartInfo
            {
                FileName = NetshPath,
                Arguments = BuildNetshArguments(programPath, port),
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            });
            process.WaitForExit();
            return process.ExitCode;
        }
    }
}
