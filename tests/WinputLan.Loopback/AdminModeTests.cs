using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Xml.Linq;
using WinputLan.Core;
using WinputLan.Runtime;

namespace WinputLan.Loopback
{
    // Administrator mode without administrator rights: the native programs run in temporary folders against a stub
    // (this executable under the app's name), and nothing is registered, installed or elevated. The test builds of
    // the native programs skip only what needs an administrator; the shipped launcher is checked for its refusals.
    internal static class AdminModeTests
    {
        private const string StubFile = "stub.txt";

        // True when this process is the stub: writes what it was given and leaves.
        public static bool RunStub(string[] args)
        {
            var exe = Process.GetCurrentProcess().MainModule.FileName;
            var name = Path.GetFileName(exe);
            if (name != "WinputLan.Hosted.exe" && name != "WinputLan.exe") return false;
            var lines = args.Select(a => "arg:" + a).Concat(Environment.GetEnvironmentVariables().Cast<DictionaryEntry>().Select(e => "env:" + e.Key + "=" + e.Value))
                .Concat(new[] { "dir:" + Environment.CurrentDirectory, "exe:" + exe });
            var folder = Environment.GetEnvironmentVariable("WINPUTLAN_TEST_ROOT");
            File.WriteAllLines(Path.Combine(folder ?? Path.GetDirectoryName(exe), StubFile), lines);
            Environment.ExitCode = 42;
            return true;
        }

        public static void Run(string root)
        {
            Directory.CreateDirectory(root);
            StateTests(Path.Combine(root, "state"));
            TaskDefinitionTests();
            InstallerLockTests(Path.Combine(root, "ota"));
            ModuleTests();
            Console.WriteLine("ADMIN STATE PASS: settings are seeded only in the confirmed setup, taken over by the normal app, never copied unchecked; tasks run the launcher with fixed arguments; a verified installer stays locked");

            var native = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "native");
            if (!File.Exists(Path.Combine(native, "launcher-test.exe")))
            {
                Console.WriteLine("LAUNCHER SKIPPED: native programs not built (scripts/build-launcher.ps1)");
                return;
            }
            LauncherTests(native, Path.Combine(root, "launcher"));
            SetupTests(native, Path.Combine(root, "setup"));
            Console.WriteLine("LAUNCHER PASS: only the fixed command lines, a clean environment, no start from a folder users can change; the setup installs only the files it knows");
        }

        private static void LauncherTests(string native, string root)
        {
            Directory.CreateDirectory(root);
            var launcher = Path.Combine(root, HostedOptions.LauncherName);
            File.Copy(Path.Combine(native, "launcher-test.exe"), launcher);
            foreach (var name in new[] { "WinputLan.Hosted.exe", "WinputLan.exe" }) File.Copy(typeof(AdminModeTests).Assembly.Location, Path.Combine(root, name));

            Equal("--hosted --admin-state --parent 1234 --show", StubArguments(launcher, root, "--task 1234 --show"));
            Equal("--hosted --admin-state --parent 4294967295 --hidden", StubArguments(launcher, root, "--task 4294967295 --hidden"));
            Equal("--admin-state --startup", StubArguments(launcher, root, "--logon"));
            // Does not wait: the exit code says that the app started.
            Equal("--admin-state --elevated-relaunch --handover-from 77 --startup --setup-state", StubArguments(launcher, root, "--relaunch 77 --startup --setup", 0));

            foreach (var arguments in new[] { "", "--task", "--task 1234", "--task 1234 --other", "--task 0 --show", "--task -5 --show", "--task 4294967296 --show", "--task 12x --show",
                "--task \"1234 --data C:\\x\" --show", "--task 1234 --show --data C:\\x", "--task $(Arg0) $(Arg1)", "--task --hosted-admin enable", "--hosted-admin enable --data C:\\x",
                "--logon --data C:\\x", "--relaunch", "--relaunch x", "--relaunch 5 --other", "--relaunch 5 --startup --setup --setup", "--setup 5", "enable C:\\x" })
            {
                var code = Start(launcher, arguments);
                if (code != 2 || File.Exists(Path.Combine(root, StubFile))) throw new Exception("Launcher accepted '" + arguments + "' (" + code + ").");
            }

            // The real folder check: Windows' own folders pass, a user's folder does not.
            if (Start(launcher, "--check-path \"" + Path.Combine(Environment.SystemDirectory, @"drivers\etc") + "\"") != 0) throw new Exception("An admin-only folder was refused.");
            if (Start(launcher, "--check-path \"" + root + "\"") != 5) throw new Exception("A folder users can change was accepted.");

            // The shipped launcher starts nothing from a folder users can change.
            var shipped = Path.Combine(root, "shipped"); Directory.CreateDirectory(shipped);
            var real = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\..\..\src\WinputLan\bin", new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory).Parent.Name, "net48", HostedOptions.LauncherName);
            File.Copy(real, Path.Combine(shipped, HostedOptions.LauncherName));
            foreach (var name in new[] { "WinputLan.Hosted.exe", "WinputLan.exe" }) File.Copy(typeof(AdminModeTests).Assembly.Location, Path.Combine(shipped, name));
            foreach (var arguments in new[] { "--check", "--task 1234 --show", "--logon" })
                if (Start(Path.Combine(shipped, HostedOptions.LauncherName), arguments) != 5 || File.Exists(Path.Combine(shipped, StubFile))) throw new Exception("Shipped launcher started from a user folder: " + arguments);
        }

        private static string StubArguments(string launcher, string root, string arguments, int expectedCode = 42)
        {
            var report = Path.Combine(root, StubFile);
            var code = Start(launcher, arguments);
            if (code != expectedCode) throw new Exception("Launcher '" + arguments + "' exited with " + code + ".");
            string[] lines = null;
            for (var i = 0; lines == null && i < 100; i++)
            {
                try { lines = File.ReadAllLines(report); if (!lines.Any(l => l.StartsWith("exe:"))) lines = null; } catch (IOException) { }
                if (lines == null) System.Threading.Thread.Sleep(50);
            }
            if (lines == null) throw new Exception("The app was not started by '" + arguments + "'.");
            for (var i = 0; i < 100 && File.Exists(report); i++) { try { File.Delete(report); } catch (IOException) { System.Threading.Thread.Sleep(50); } }

            var environment = lines.Where(l => l.StartsWith("env:")).Select(l => l.Substring(4)).ToDictionary(l => l.Substring(0, l.IndexOf('=', 1)), l => l.Substring(l.IndexOf('=', 1) + 1), StringComparer.OrdinalIgnoreCase);
            var allowed = new HashSet<string>(new[] { "ALLUSERSPROFILE", "APPDATA", "CommonProgramFiles", "CommonProgramFiles(x86)", "CommonProgramW6432", "COMPUTERNAME", "ComSpec", "HOMEDRIVE", "HOMEPATH",
                "LOCALAPPDATA", "NUMBER_OF_PROCESSORS", "OS", "Path", "PATHEXT", "PROCESSOR_ARCHITECTURE", "PROCESSOR_IDENTIFIER", "PROCESSOR_LEVEL", "PROCESSOR_REVISION", "ProgramData", "ProgramFiles",
                "ProgramFiles(x86)", "ProgramW6432", "PUBLIC", "SystemDrive", "SystemRoot", "TEMP", "TMP", "USERNAME", "USERPROFILE", "windir" }, StringComparer.OrdinalIgnoreCase);
            var extra = environment.Keys.Where(k => !allowed.Contains(k)).ToArray();
            if (extra.Length > 0) throw new Exception("Unexpected variables reached the app: " + string.Join(", ", extra));
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            Equal(windows, environment["SystemRoot"]); Equal(windows, environment["windir"]);
            Equal(windows + @"\Temp", environment["TEMP"]);
            Equal(windows + @"\System32;" + windows + ";" + windows + @"\System32\Wbem", environment["Path"]);
            Equal(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), environment["LOCALAPPDATA"]);
            Equal(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), environment["ProgramFiles"]);
            Equal(root, lines.Single(l => l.StartsWith("dir:")).Substring(4));
            return string.Join(" ", lines.Where(l => l.StartsWith("arg:")).Select(l => l.Substring(4)));
        }

        private static void SetupTests(string native, string root)
        {
            var package = Path.Combine(root, "package"); var programs = Path.Combine(root, "programs"); var data = Path.Combine(root, "data dir");
            CopyFolder(Path.Combine(native, "package"), package);
            Directory.CreateDirectory(programs); Directory.CreateDirectory(data);
            var setup = Path.Combine(package, HostedOptions.SetupName);
            File.Copy(Path.Combine(native, "setup-test.exe"), setup);
            File.WriteAllText(Path.Combine(package, "extra.dll"), "not in the list");
            var secure = Path.Combine(programs, HostedOptions.SecureFolderName); var app = Path.Combine(secure, HostedOptions.SecureAppFolder);

            // What an earlier version left there: its files go, the settings stay.
            Directory.CreateDirectory(Path.Combine(secure, "data", "user")); File.WriteAllText(Path.Combine(secure, "data", "user", "config.json"), "kept");
            File.WriteAllText(Path.Combine(secure, "WinputLan.Hosted.exe"), "old"); Directory.CreateDirectory(app); File.WriteAllText(Path.Combine(app, "old.dll"), "old");

            if (Start(setup, "enable \"" + data + "\"", programs, package) == 0) throw new Exception("setup-test must report the exit code of the app.");
            // The clean environment has no test variable, so the stub reports next to its own copy.
            var report = Path.Combine(app, StubFile);
            var lines = File.ReadAllLines(report);
            Equal("--hosted-admin enable --data " + data, string.Join(" ", lines.Where(l => l.StartsWith("arg:")).Select(l => l.Substring(4))));
            Equal(Path.Combine(app, "WinputLan.Hosted.exe"), lines.Single(l => l.StartsWith("exe:")).Substring(4));
            File.Delete(report);
            Equal(@"sub\folder\file.txt;WinputLan.Hosted.exe", Tree(app));
            Equal("app;data", string.Join(";", Directory.GetFileSystemEntries(secure).Select(Path.GetFileName).OrderBy(n => n)));
            Equal("kept", File.ReadAllText(Path.Combine(secure, "data", "user", "config.json")));
            if (File.GetLastWriteTimeUtc(Path.Combine(app, "WinputLan.Hosted.exe")) != File.GetLastWriteTimeUtc(Path.Combine(package, "WinputLan.Hosted.exe"))) throw new Exception("The copy lost its date.");

            // One changed file: nothing is installed and nothing runs.
            File.WriteAllText(Path.Combine(package, @"sub\folder\file.txt"), "package File");
            if (Start(setup, "enable \"" + data + "\"", programs, package) != 8) throw new Exception("A changed package was accepted.");
            Equal(@"sub\folder\file.txt;WinputLan.Hosted.exe", Tree(app));
            Equal("package file", File.ReadAllText(Path.Combine(app, @"sub\folder\file.txt")));
            File.WriteAllText(Path.Combine(package, @"sub\folder\file.txt"), "package file");

            // The network action uses a verified copy too, and leaves nothing behind.
            Directory.Delete(secure, true);
            Start(setup, "network \"" + data + "\"", programs, package);
            if (Directory.Exists(secure)) throw new Exception("The network action left files behind.");
            foreach (var arguments in new[] { "", "enable", "format \"" + data + "\"", "enable relative", "enable C:\\", "enable \"C:\\a\\\" b\"", "enable \"" + data + "\" more", "enable \\\\server\\share" })
                if (Start(setup, arguments, programs, package) != 2 || Directory.Exists(secure)) throw new Exception("Setup accepted: " + arguments);
        }

        private static int Start(string exe, string arguments, string testRoot = null, string directory = null)
        {
            var start = new ProcessStartInfo(exe, arguments) { UseShellExecute = false, CreateNoWindow = true };
            if (directory != null) start.WorkingDirectory = directory;
            // Values of a user account that must not reach the app.
            start.EnvironmentVariables["COR_ENABLE_PROFILING"] = "0";
            start.EnvironmentVariables["COR_PROFILER"] = "{00000000-0000-0000-0000-000000000000}";
            start.EnvironmentVariables["CORECLR_ENABLE_PROFILING"] = "0";
            start.EnvironmentVariables["COMPlus_Test"] = "1";
            start.EnvironmentVariables["DOTNET_Test"] = "1";
            start.EnvironmentVariables["WEBVIEW2_BROWSER_EXECUTABLE_FOLDER"] = @"C:\none";
            start.EnvironmentVariables["TEMP"] = start.EnvironmentVariables["TMP"] = @"C:\none";
            start.EnvironmentVariables["LOCALAPPDATA"] = @"C:\none";
            start.EnvironmentVariables["windir"] = @"C:\none";
            start.EnvironmentVariables["PATH"] = @"C:\none;" + Environment.GetEnvironmentVariable("PATH");
            if (testRoot != null) start.EnvironmentVariables["WINPUTLAN_TEST_ROOT"] = testRoot;
            using (var process = Process.Start(start))
            {
                if (!process.WaitForExit(20000)) { process.Kill(); throw new TimeoutException(exe + " " + arguments); }
                return process.ExitCode;
            }
        }

        private static void StateTests(string root)
        {
            var user = Path.Combine(root, "user"); var admin = Path.Combine(root, "admin");
            Directory.CreateDirectory(user); Directory.CreateDirectory(admin);
            var protector = new DpapiSecretProtector();
            string fingerprint;
            using (var certificate = new CertificateManager(user, protector).LoadOrCreate()) fingerprint = CertificateManager.Fingerprint(certificate);

            Save(user, "first", false, 1);
            ElevatedState.Seed(user, admin, false);
            var seeded = AppConfigStore.TryRead(admin);
            Equal("first", seeded.RemoteAddress); if (!seeded.RunElevated) throw new Exception("The seeded settings must keep the mode on.");
            using (var certificate = new CertificateManager(admin, protector).LoadOrCreate()) Equal(fingerprint, CertificateManager.Fingerprint(certificate));

            // Later changes of the user's file do not reach the elevated app by themselves.
            Save(user, "changed", true, 5);
            ElevatedState.Seed(user, admin, false);
            Equal("first", AppConfigStore.TryRead(admin).RemoteAddress);
            // The setup step takes the newer settings over, and keeps the elevated ones when those are newer.
            ElevatedState.Seed(user, admin, true);
            Equal("changed", AppConfigStore.TryRead(admin).RemoteAddress);
            Save(admin, "elevated", true, 10);
            ElevatedState.Seed(user, admin, true);
            Equal("elevated", AppConfigStore.TryRead(admin).RemoteAddress);
            // Turned off in the elevated app: the normal app takes over, and the next setup starts from its settings.
            Save(admin, "off", false, 15);
            ElevatedState.Import(admin, user);
            Equal("off", AppConfigStore.TryRead(user).RemoteAddress);
            Save(user, "newer", false, 20);
            ElevatedState.Import(admin, user);
            Equal("newer", AppConfigStore.TryRead(user).RemoteAddress);
            ElevatedState.Seed(user, admin, false);
            Equal("newer", AppConfigStore.TryRead(admin).RemoteAddress);

            // Contents that are not settings or an identity are not taken over.
            var other = Path.Combine(root, "other"); Directory.CreateDirectory(other);
            File.WriteAllText(Path.Combine(user, "config.json"), "not settings"); File.WriteAllText(Path.Combine(user, "identity.pfx.dpapi"), "not an identity");
            ElevatedState.Seed(user, other, true);
            if (File.Exists(Path.Combine(other, "identity.pfx.dpapi"))) throw new Exception("An invalid identity was copied.");
            Equal(WinputConfig.CreateDefault().ListenPort.ToString(), AppConfigStore.TryRead(other).ListenPort.ToString());

            var security = ElevatedState.FolderSecurity();
            var administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null); var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
            if (!security.AreAccessRulesProtected || !administrators.Equals(security.GetOwner(typeof(SecurityIdentifier)))) throw new Exception("Settings folder permissions.");
            foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
                if (!administrators.Equals(rule.IdentityReference) && !system.Equals(rule.IdentityReference) && (rule.FileSystemRights & ~(FileSystemRights.ReadAndExecute | FileSystemRights.Synchronize)) != 0)
                    throw new Exception("Settings folder can be changed by " + rule.IdentityReference);
        }

        // Each step gets a later date than anything written before it.
        private static void Save(string directory, string name, bool elevated, int minute)
        {
            var config = WinputConfig.CreateDefault(); config.RemoteAddress = name; config.RunElevated = elevated;
            new AppConfigStore(directory).Save(config);
            File.SetLastWriteTimeUtc(Path.Combine(directory, "config.json"), DateTime.UtcNow.AddMinutes(minute));
        }

        private static void TaskDefinitionTests()
        {
            const string launcher = @"C:\Program Files\Winput LAN (SwissTechKnife)\app\WinputLan.Launcher.exe";
            var hosted = XDocument.Parse(HostedAdmin.BuildTaskXml(launcher, "S-1-5-21-1").Substring(HostedAdmin.BuildTaskXml(launcher, "S-1-5-21-1").IndexOf("<Task", StringComparison.Ordinal)));
            Equal(launcher, Value(hosted, "Command")); Equal("--task $(Arg0) $(Arg1)", Value(hosted, "Arguments"));
            var logon = StartupRegistration.BuildElevatedTaskXml(launcher, "S-1-5-21-1");
            var standalone = XDocument.Parse(logon.Substring(logon.IndexOf("<Task", StringComparison.Ordinal)));
            Equal(launcher, Value(standalone, "Command")); Equal("--logon", Value(standalone, "Arguments"));
        }

        private static string Value(XDocument document, string name) { return document.Descendants().Single(e => e.Name.LocalName == name).Value; }

        private static void InstallerLockTests(string directory)
        {
            var content = new byte[] { 1, 2, 3, 4 };
            string hash; using (var sha = SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(content)).Replace("-", string.Empty);
            string path;
            using (var installer = VerifiedInstaller.Store(content, hash, directory, "setup.exe"))
            {
                path = installer.Path;
                Refused(() => File.WriteAllBytes(path, new byte[1]), "the verified installer was overwritten");
                Refused(() => File.Delete(path), "the verified installer was deleted");
                Refused(() => File.Move(path, path + ".old"), "the verified installer was renamed");
                Refused(() => Directory.Move(directory, directory + "-old"), "the installer folder was renamed");
                if (!File.ReadAllBytes(path).SequenceEqual(content)) throw new Exception("The installer must stay readable.");
            }
            File.WriteAllBytes(path, new byte[1]);
            try { VerifiedInstaller.Open(path, hash).Dispose(); throw new Exception("A changed installer was accepted."); } catch (InvalidDataException) { }
        }

        private static void Refused(Action action, string message)
        {
            try { action(); } catch (IOException) { return; } catch (UnauthorizedAccessException) { return; }
            throw new Exception(message);
        }

        // The module duplicates the names of WinputLan.Core and starts the task only when it runs the launcher.
        private static void ModuleTests()
        {
            var folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\..\..\src\WinputLan.Module");
            var configuration = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory).Parent.Name;
            Assembly.LoadFrom(Path.GetFullPath(Path.Combine(folder, @"lib\SwissTechKnife.Sdk.dll")));
            var module = Assembly.LoadFrom(Path.GetFullPath(Path.Combine(folder, "bin", configuration, @"net48\WinputLan.Module.dll")));
            var contract = module.GetType("WinputLan.Module.HostedContract", true);
            foreach (var name in new[] { "ExecutableName", "RuntimeFolder", "SecureFolderName", "SecureAppFolder", "SecureDataFolder", "LauncherName", "SetupName", "PidFileName", "ElevatedTaskName", "FirewallRuleName", "ExitEventName" })
                Equal((string)typeof(HostedOptions).GetField(name).GetRawConstantValue(), (string)contract.GetField(name).GetRawConstantValue());
            Equal(HostedOptions.SecureLauncher(HostedAdmin.ProgramFilesDirectory), (string)contract.GetProperty("SecureLauncher").GetValue(null));
            Equal(Path.Combine(ElevatedState.DirectoryFor(true), HostedOptions.PidFileName), (string)contract.GetProperty("ElevatedPidFile").GetValue(null));

            var runsLauncher = module.GetType("WinputLan.Module.AppDeployment", true).GetMethod("RunsLauncher", BindingFlags.Static | BindingFlags.NonPublic);
            const string launcher = @"C:\Program Files\Winput LAN (SwissTechKnife)\app\WinputLan.Launcher.exe";
            Func<string, bool> current = task => (bool)runsLauncher.Invoke(null, new object[] { task, launcher });
            if (!current(launcher.ToUpperInvariant())) throw new Exception("The current task was refused.");
            if (current(@"C:\Program Files\Winput LAN (SwissTechKnife)\WinputLan.Hosted.exe") || current(@"C:\Program Files\Winput LAN (SwissTechKnife)\app\WinputLan.Hosted.exe"))
                throw new Exception("A task that runs the app directly was accepted.");
        }

        private static string Tree(string folder)
        {
            return string.Join(";", Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Select(f => f.Substring(folder.Length + 1)).OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
        }

        private static void CopyFolder(string source, string target)
        {
            Directory.CreateDirectory(target);
            foreach (var file in Directory.GetFiles(source)) File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
            foreach (var folder in Directory.GetDirectories(source)) CopyFolder(folder, Path.Combine(target, Path.GetFileName(folder)));
        }

        private static void Equal(string expected, string actual)
        {
            if (!string.Equals(expected, actual, StringComparison.Ordinal)) throw new Exception("Expected '" + expected + "', got '" + actual + "'.");
        }
    }
}
