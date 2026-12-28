using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using WinputLan.Core;
using WinputLan.Runtime;

namespace WinputLan.Loopback
{
    // Settings and identity through passing and lasting file problems, in temporary folders.
    internal static class PersistenceTests
    {
        public static void Run(string root)
        {
            Settings(Path.Combine(root, "settings"));
            Identity(Path.Combine(root, "identity"));
            KeyContainers(Path.Combine(root, "containers"));
            PublishedProcess(root);
            Console.WriteLine("PERSISTENCE PASS: locked files are waited for and never replaced, invalid ones come back from the backup, 16 trusted PCs fit, no key container stays behind");
        }

        private static void Settings(string directory)
        {
            var path = Path.Combine(directory, "config.json");
            var store = new AppConfigStore(directory);
            var config = store.LoadOrCreate();
            Check(store.CreatedNew && File.Exists(path), "a missing file gets the defaults");

            // As large as it gets: every trusted PC, with long names and real protected keys.
            var key = new byte[32];
            config.TrustedControllers = Enumerable.Range(0, TrustedPeerList.MaxControllers).Select(i => new TrustedPeer
            {
                DeviceId = Guid.NewGuid().ToString("N"), Fingerprint = new string('A', 64), DisplayName = new string('N', 64), Address = "192.168.100." + i,
                ProtectedKey = new DpapiSecretProtector().Protect(key), CreatedUtcTicks = i
            }).ToList();
            store.Save(config);
            Check(new FileInfo(path).Length > 16384, "the sample must be larger than the earlier limit");
            Check(Load(directory).TrustedControllers.Count == TrustedPeerList.MaxControllers, "every trusted PC is read back");

            // Held for a moment by another program: waits. Held for longer: an error, and the file is untouched.
            var before = File.ReadAllBytes(path);
            using (Hold(path, 300)) Check(Load(directory).DeviceId == config.DeviceId, "a passing lock is waited for");
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                try { new AppConfigStore(directory).LoadOrCreate(); throw new InvalidOperationException("An unreadable file was replaced."); }
                catch (IOException) { }
                var admin = Path.Combine(Path.GetDirectoryName(directory), "settings-admin");
                try { ElevatedState.Seed(directory, admin, true); throw new InvalidOperationException("Elevated settings were created without reading the user's."); }
                catch (IOException) { }
                Check(!ElevatedState.Exists(admin), "no elevated settings from an unreadable file");
            }
            Check(File.ReadAllBytes(path).SequenceEqual(before), "an unreadable file is left alone");

            // Invalid: the previous version comes back, and the invalid file is kept for a look.
            store.Save(config);
            foreach (var content in new[] { "", "{ \"DeviceId\": ", "{}", new string(' ', 2 * 1024 * 1024) })
            {
                File.WriteAllText(path, content);
                var reader = new AppConfigStore(directory);
                Check(reader.LoadOrCreate().DeviceId == config.DeviceId && !reader.CreatedNew, "the backup is used");
                Check(Load(directory).DeviceId == config.DeviceId, "the backup becomes the settings");
                Check(File.ReadAllText(path + ".invalid") == content, "the invalid file is kept");
            }
            File.WriteAllText(path, "x"); File.WriteAllText(path + ".bak", "x");
            var fresh = new AppConfigStore(directory);
            Check(fresh.LoadOrCreate().DeviceId != config.DeviceId && fresh.CreatedNew, "without a valid copy the defaults are used");
            Check(!File.Exists(path + ".tmp"), "no temporary file is left");
        }

        private static WinputConfig Load(string directory) { return new AppConfigStore(directory).LoadOrCreate(); }

        private static void Identity(string directory)
        {
            var path = Path.Combine(directory, "identity.pfx.dpapi");
            var fingerprint = Fingerprint(directory, new DpapiSecretProtector());
            Check(Fingerprint(directory, new DpapiSecretProtector()) == fingerprint, "the identity is stable");

            using (Hold(path, 300)) Check(Fingerprint(directory, new DpapiSecretProtector()) == fingerprint, "a passing lock is waited for");
            var before = File.ReadAllBytes(path);
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                try { Fingerprint(directory, new DpapiSecretProtector()); throw new InvalidOperationException("An unreadable identity was replaced."); }
                catch (IOException) { }
            }
            // Windows could not decrypt it now (not "this is not valid"): also no new identity.
            try { Fingerprint(directory, new UnavailableProtector()); throw new InvalidOperationException("An identity that did not open was replaced."); }
            catch (CryptographicException) { }
            Check(File.ReadAllBytes(path).SequenceEqual(before), "the identity file is left alone");

            File.WriteAllText(path, "not an identity");
            Check(Fingerprint(directory, new DpapiSecretProtector()) == fingerprint, "an invalid identity comes back from the backup");
            File.Delete(path + ".bak");
            Check(Fingerprint(directory, new DpapiSecretProtector()) == fingerprint && File.Exists(path + ".bak"), "an identity of an earlier version gets a backup");
            File.WriteAllText(path, "x"); File.WriteAllText(path + ".bak", "x");
            Check(Fingerprint(directory, new DpapiSecretProtector()) != fingerprint, "without a valid copy there is a new identity");
        }

        private static string Fingerprint(string directory, ISecretProtector protector)
        {
            using (var certificate = new CertificateManager(directory, protector).LoadOrCreate())
            {
                Check(certificate.HasPrivateKey, "the identity has its private key");
                return CertificateManager.Fingerprint(certificate);
            }
        }

        private sealed class UnavailableProtector : ISecretProtector
        {
            public byte[] Protect(byte[] plaintext) { throw new NotSupportedException(); }
            public byte[] Unprotect(byte[] protectedData) { throw new CryptographicException(unchecked((int)0x800706BA)); } // RPC server unavailable
        }

        // Opens the identity as the app does at each start and counts the key files of this user. Only reads them.
        private static void KeyContainers(string directory)
        {
            using (new CertificateManager(directory, new DpapiSecretProtector()).LoadOrCreate()) { }
            var before = KeyFiles();
            for (var i = 0; i < 3; i++)
                using (var certificate = new CertificateManager(directory, new DpapiSecretProtector()).LoadOrCreate())
                using (var key = certificate.GetRSAPrivateKey()) key.SignData(new byte[1], HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            // Other programs may create keys meanwhile, so look for ones that stay and keep coming.
            Check(KeyFiles().Except(before).Count() < 3, "each start leaves a key container behind");
        }

        private static HashSet<string> KeyFiles()
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Crypto");
            return new HashSet<string>(Directory.Exists(folder) ? Directory.GetFiles(folder, "*", SearchOption.AllDirectories) : new string[0]);
        }

        // The module recognizes its own app by the published id and the file it runs from.
        private static void PublishedProcess(string directory)
        {
            var configuration = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory).Parent.Name;
            var module = Assembly.LoadFrom(Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\..\..\src\WinputLan.Module\bin", configuration, @"net48\WinputLan.Module.dll")));
            var open = module.GetType("WinputLan.Module.ProcessWatch", true).GetMethod("TryOpenPublished");
            var file = Path.Combine(directory, "hosted.pid");
            Func<string, bool> found = executable =>
            {
                var watch = (IDisposable)open.Invoke(null, new object[] { file, new[] { @"C:\other.exe", executable } });
                watch?.Dispose();
                return watch != null;
            };
            using (var self = Process.GetCurrentProcess())
            {
                var own = self.MainModule.FileName;
                Check(!found(own), "no published id");
                File.WriteAllText(file, self.Id.ToString());
                Check(found(own.ToUpperInvariant()), "a running app is found");
                Check(!found(@"C:\WinputLan.Hosted.exe"), "another program with that id is not the app");
                foreach (var text in new[] { "", "x", "0", "-1", "4294967295" }) { File.WriteAllText(file, text); Check(!found(own), "published id '" + text + "'"); }
            }
        }

        private static IDisposable Hold(string path, int milliseconds)
        {
            var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Task.Run(() => { Thread.Sleep(milliseconds); file.Dispose(); });
            return file;
        }

        private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException("Persistence: " + message + "."); }
    }
}
