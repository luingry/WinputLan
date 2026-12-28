using System;
using System.IO;
using Microsoft.Win32;

namespace WinputLan.Runtime
{
    // Which WebView2 runtime and profile folder the report window uses. With administrator rights both must be out
    // of the user's reach: the runtime installed for the whole machine and a profile in the admin-only folder.
    public static class ReportBrowser
    {
        private const string RuntimeKey = @"SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
        private const string ProfileFolder = "report-webview";

        // A null browser lets WebView2 find the installed runtime.
        public static void Locate(string dataDirectory, bool hosted, out string browser, out string profile)
        {
            browser = null;
            profile = Path.Combine(dataDirectory, ProfileFolder);
            if (!ProcessElevation.IsCurrentElevated()) return;
            var state = ElevatedState.DirectoryFor(hosted);
            ElevatedState.Prepare(state);
            profile = Path.Combine(state, ProfileFolder);
            browser = MachineRuntime() ?? throw new InvalidOperationException("The WebView2 runtime is not installed for all users.");
        }

        public static string MachineRuntime()
        {
            using (var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32))
            using (var key = machine.OpenSubKey(RuntimeKey))
            {
                var location = key?.GetValue("location") as string;
                var version = key?.GetValue("pv") as string;
                if (string.IsNullOrEmpty(location) || string.IsNullOrEmpty(version)) return null;
                var folder = Path.Combine(location, version);
                return File.Exists(Path.Combine(folder, "msedgewebview2.exe")) ? folder : null;
            }
        }
    }
}
