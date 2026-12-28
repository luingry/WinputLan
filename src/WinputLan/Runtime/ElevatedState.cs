using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using WinputLan.Core;

namespace WinputLan.Runtime
{
    // Settings, trusted PCs and identity of the app while it runs as administrator. They decide who may control
    // this PC with administrator rights, so they live in a folder under Program Files that only administrators
    // can change. The normal app keeps its own files and may read these, never the other way around, except in
    // the setup step the user confirms.
    public static class ElevatedState
    {
        private const string StandaloneFolder = "Winput LAN Data";
        private const string ConfigName = "config.json";

        public static string DirectoryFor(bool hosted)
        {
            var programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var root = hosted ? Path.Combine(programs, HostedOptions.SecureFolderName, HostedOptions.SecureDataFolder) : Path.Combine(programs, StandaloneFolder);
            using (var identity = WindowsIdentity.GetCurrent()) return Path.Combine(root, identity.User.Value);
        }

        // Creates the folder (and its parent) with fixed permissions. Program Files itself is admin-only, so nobody
        // else can have prepared either of them.
        public static void Prepare(string directory)
        {
            foreach (var path in new[] { Path.GetDirectoryName(directory), directory, TempDirectory(directory) })
            {
                var security = FolderSecurity();
                var info = new DirectoryInfo(path);
                if (!info.Exists) { info.Create(security); continue; }
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("The administrator settings folder is a link: " + path);
                info.SetAccessControl(security);
            }
        }

        // Administrators and SYSTEM change; users read (the module needs the process id, and the normal app takes
        // over the settings when administrator mode is turned off). OWNER RIGHTS limits whoever owns a file.
        public static DirectorySecurity FolderSecurity()
        {
            var security = new DirectorySecurity();
            security.SetSecurityDescriptorSddlForm("O:BAD:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1200a9;;;BU)(A;OICI;0x1200a9;;;OW)");
            return security;
        }

        // Temporary files of the elevated app (downloaded installer included) stay out of the user's own folder.
        public static string TempDirectory(string directory) { return Path.Combine(directory, "temp"); }

        public static bool Exists(string directory) { return File.Exists(Path.Combine(directory, ConfigName)); }

        // Runs with administrator rights right after the user confirmed. Contents are parsed and validated, never
        // copied blindly. Settings already here win, unless the mode had been turned off since or the user is
        // setting it up again after changing something in the normal app.
        public static void Seed(string userDirectory, string directory, bool setup)
        {
            var current = AppConfigStore.TryRead(directory);
            var user = AppConfigStore.TryRead(userDirectory);
            if (current != null && current.RunElevated && (user == null || !setup || !IsNewer(userDirectory, directory))) return;
            var config = user ?? current ?? WinputConfig.CreateDefault();
            config.RunElevated = true;
            new AppConfigStore(directory).Save(config);
            CertificateManager.CopyIdentity(userDirectory, directory, new DpapiSecretProtector());
        }

        // The normal app takes over what changed while it ran as administrator (new trusted PCs, preferences), so
        // nothing is lost when the mode is off or waits for a new confirmation.
        public static void Import(string directory, string userDirectory)
        {
            try
            {
                if (!Exists(directory) || !IsNewer(directory, userDirectory)) return;
                var config = AppConfigStore.TryRead(directory);
                if (config == null) return;
                new AppConfigStore(userDirectory).Save(config);
                CertificateManager.CopyIdentity(directory, userDirectory, new DpapiSecretProtector());
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException) { }
        }

        // A missing file counts as the year 1601.
        private static bool IsNewer(string directory, string other)
        {
            return File.GetLastWriteTimeUtc(Path.Combine(directory, ConfigName)) > File.GetLastWriteTimeUtc(Path.Combine(other, ConfigName));
        }
    }
}
