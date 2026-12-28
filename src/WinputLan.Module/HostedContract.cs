using System.IO;
using System.Security.Principal;

namespace WinputLan.Module;

/// <summary>
/// Names and codes shared with the app's hosted mode. Must match WinputLan.Core.HostedOptions
/// (not referenced so that this assembly depends on nothing but the SDK).
/// </summary>
internal static class HostedContract
{
    public const string AppFolder = "app";
    public const string ExecutableName = "WinputLan.Hosted.exe";
    public const string RuntimeFolder = "runtime";
    public const string SecureFolderName = "Winput LAN (SwissTechKnife)";
    public const string SecureAppFolder = "app";
    public const string SecureDataFolder = "data";
    /// <summary>What the elevated task runs; a task that runs anything else is from an older version.</summary>
    public const string LauncherName = "WinputLan.Launcher.exe";
    /// <summary>What the user confirms in the UAC prompt. Copies the verified package and registers the task.</summary>
    public const string SetupName = "WinputLan.AdminSetup.exe";
    public const string PidFileName = "hosted.pid";

    public const string ElevatedTaskName = "Winput LAN (SwissTechKnife)";
    // Must equal WinputLan.Core.FirewallRule.HostedName. Renamed from the Private-only rule, so the module asks once
    // to recreate it with the local-subnet, all-profile scope.
    public const string FirewallRuleName = "Winput LAN (SwissTechKnife, LAN TCP)";

    public const string ExitEventName = @"Local\WinputLan.Hosted.Exit";

    public const int AlreadyRunningExitCode = 3;
    public const int RestartExitCode = 4;

    /// <summary>Process name of the standalone app (installed WinputLan.exe and dev builds).</summary>
    public const string StandaloneProcessName = "WinputLan";

    /// <summary>Activation event of the app's single-instance gate (same for standalone and hosted).</summary>
    public static string ActivateEventName
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return @"Local\WinputLan." + identity.User!.Value + ".Activate";
        }
    }

    public static string RuntimeExecutable(string dataDirectory) => Path.Combine(dataDirectory, RuntimeFolder, ExecutableName);

    /// <summary>Admin-only copy started by the elevated task.</summary>
    public static string SecureExecutable => Path.Combine(SecureRoot, SecureAppFolder, ExecutableName);

    public static string SecureLauncher => Path.Combine(SecureRoot, SecureAppFolder, LauncherName);

    /// <summary>
    /// Written by the elevated app, whose settings folder only administrators can change; everyone else reads.
    /// </summary>
    public static string ElevatedPidFile
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return Path.Combine(SecureRoot, SecureDataFolder, identity.User!.Value, PidFileName);
        }
    }

    // The 64-bit Program Files, as the app and its setup compute it. Read-only use: a wrong value here only means
    // that no elevated copy is found.
    private static string SecureRoot
    {
        get
        {
            var programFiles = System.Environment.Is64BitProcess ? null : System.Environment.GetEnvironmentVariable("ProgramW6432");
            if (string.IsNullOrWhiteSpace(programFiles))
                programFiles = System.Environment.GetFolderPath(System.Environment.SpecialFolder.ProgramFiles);
            return Path.Combine(programFiles, SecureFolderName);
        }
    }
}
