using System;
using System.IO;

namespace WinputLan.Core
{
    // Command line and shared names for running under the SwissTechKnife host (the winput-lan module).
    // The module (src/WinputLan.Module) duplicates these literals: keep both sides in sync.
    public sealed class HostedOptions
    {
        public const string HostedArgument = "--hosted";
        public const string DataArgument = "--data";
        public const string ParentArgument = "--parent";
        public const string ShowArgument = "--show";
        public const string HiddenArgument = "--hidden";
        // In place of --data: settings live in the admin-only folder (ElevatedState). Passed by WinputLan.Launcher.exe
        // only, in both modes.
        public const string AdminStateArgument = "--admin-state";
        // Standalone, with --admin-state: the user has just turned administrator mode on and confirmed it.
        public const string SetupStateArgument = "--setup-state";
        // Administrator setup: "--hosted-admin <enable|disable|network> --data <dir>", always the first argument.
        // Run by WinputLan.AdminSetup.exe only. Never acquires the instance gate.
        public const string AdminArgument = "--hosted-admin";

        // Another Winput LAN (standalone or hosted) owns the single-instance mutex.
        public const int AlreadyRunningExitCode = 3;
        // Elevation changed: the module relaunches at once (elevated through its task when registered).
        public const int RestartExitCode = 4;
        public const int AdminFailedExitCode = 5;

        // Session-local event the module sets to ask the hosted process to save and exit.
        public const string ExitEventName = @"Local\WinputLan.Hosted.Exit";
        // On-demand task (no trigger) that runs the hosted copy elevated without a UAC prompt.
        public const string ElevatedTaskName = "Winput LAN (SwissTechKnife)";
        public const string FirewallRuleName = FirewallRule.HostedName;
        // Stable, user-writable copy of the app inside the module data folder, refreshed by the module on update,
        // so the firewall rule survives module updates. Only ever run non-elevated.
        public const string RuntimeFolder = "runtime";
        // Admin-only copy under Program Files run by the elevated task. It must live where a normal process cannot
        // write or rename it, or the task would be a silent elevation path for anything running as the user.
        // Holds app\ (the verified copy) and data\<user sid>\ (the settings of the elevated app).
        public const string SecureFolderName = "Winput LAN (SwissTechKnife)";
        public const string SecureAppFolder = "app";
        public const string SecureDataFolder = "data";
        public const string ExecutableName = "WinputLan.Hosted.exe";
        // Native programs of src/WinputLan.Launcher: what the task runs, and what the user confirms in the UAC prompt.
        public const string LauncherName = "WinputLan.Launcher.exe";
        public const string SetupName = "WinputLan.AdminSetup.exe";
        public const string PidFileName = "hosted.pid";

        private HostedOptions(string dataDirectory, int parentId, bool show)
        {
            DataDirectory = dataDirectory;
            ParentId = parentId;
            ShowOnStart = show;
        }

        // Null when the settings are in the admin-only folder.
        public string DataDirectory { get; }
        public int ParentId { get; }
        public bool ShowOnStart { get; }

        public static string RuntimeExecutable(string dataDirectory) { return Path.Combine(dataDirectory, RuntimeFolder, ExecutableName); }
        public static string SecureExecutable(string programFiles) { return Path.Combine(programFiles, SecureFolderName, SecureAppFolder, ExecutableName); }
        public static string SecureLauncher(string programFiles) { return Path.Combine(programFiles, SecureFolderName, SecureAppFolder, LauncherName); }

        // Task action arguments; the module fills $(Arg0) with its process id and $(Arg1) with --show or --hidden.
        // The launcher accepts those two values and nothing else.
        public const string TaskArguments = "--task $(Arg0) $(Arg1)";

        // Null unless the command line has --hosted and either a rooted --data folder or --admin-state. Unknown
        // tokens are ignored.
        public static HostedOptions Parse(string[] args)
        {
            if (args == null) return null;
            var hosted = false; var show = false; var adminState = false; var parent = 0; string data = null;
            for (var i = 0; i < args.Length; i++)
            {
                var arg = args[i];
                if (Is(arg, HostedArgument)) hosted = true;
                else if (Is(arg, ShowArgument)) show = true;
                else if (Is(arg, AdminStateArgument)) adminState = true;
                else if (Is(arg, ParentArgument) && i + 1 < args.Length) { int value; if (int.TryParse(args[++i], out value) && value > 0) parent = value; }
                else if (Is(arg, DataArgument) && i + 1 < args.Length) data = args[++i];
            }
            if (!hosted) return null;
            if (adminState) return data == null ? new HostedOptions(null, parent, show) : null;
            if (!IsRootedPath(data)) return null;
            return new HostedOptions(data.TrimEnd('\\', '/'), parent, show);
        }

        // "--hosted-admin <action> --data <dir>": returns the action (enable, disable, network) or null.
        public static string ParseAdminAction(string[] args, out string dataDirectory)
        {
            dataDirectory = null;
            if (args == null) return null;
            if (args.Length != 4 || !Is(args[0], AdminArgument) || !Is(args[2], DataArgument)) return null;
            var action = args[1].ToLowerInvariant();
            dataDirectory = args[3];
            if (action != "enable" && action != "disable" && action != "network") { dataDirectory = null; return null; }
            if (!IsRootedPath(dataDirectory)) { dataDirectory = null; return null; }
            dataDirectory = dataDirectory.TrimEnd('\\', '/');
            return action;
        }

        private static bool Is(string arg, string name) { return string.Equals(arg, name, StringComparison.OrdinalIgnoreCase); }

        private static bool IsRootedPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return false;
            try { return Path.IsPathRooted(path) && path.Length > 3; } catch (ArgumentException) { return false; }
        }
    }
}
