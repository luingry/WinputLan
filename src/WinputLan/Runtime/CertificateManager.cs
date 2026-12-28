using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using WinputLan.Core;

namespace WinputLan.Runtime
{
    public sealed class CertificateManager
    {
        private const string FileName = "identity.pfx.dpapi";
        private const int MaxBytes = 64 * 1024;
        // What DPAPI answers for content that will never open. Anything else may pass.
        private const int ErrorInvalidData = unchecked((int)0x8007000D);
        private const int ErrorInvalidParameter = unchecked((int)0x80070057);
        private const int BadData = unchecked((int)0x80090005);
        private const int BadKeyState = unchecked((int)0x8009000B);
        private readonly string _path;
        private readonly ISecretProtector _protector;

        public CertificateManager(string directory, ISecretProtector protector)
        {
            _path = Path.Combine(directory, FileName);
            _protector = protector ?? throw new ArgumentNullException("protector");
            Directory.CreateDirectory(directory);
        }

        // Other PCs trust this one by its identity, so a new one is created only when there is none, or when neither
        // the file nor its backup opens. A file that cannot be read, or decrypted right now, throws instead.
        // Dispose the certificate when done: its private key sits in a key container of Windows until then.
        public X509Certificate2 LoadOrCreate()
        {
            var content = DurableFile.Read(_path, MaxBytes);
            var certificate = Open(content);
            if (certificate != null)
            {
                if (!File.Exists(_path + DurableFile.BackupSuffix)) DurableFile.Write(_path + DurableFile.BackupSuffix, content, false);
                return certificate;
            }
            if (content != null) DurableFile.KeepInvalid(_path);
            var backup = DurableFile.Read(_path + DurableFile.BackupSuffix, MaxBytes);
            certificate = Open(backup);
            if (certificate != null) { DurableFile.Write(_path, backup, false); return certificate; }

            using (var rsa = RSA.Create(2048))
            {
                var request = new CertificateRequest("CN=WinputLan local identity", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
                request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, false));
                using (var created = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddYears(5)))
                {
                    var pfx = created.Export(X509ContentType.Pfx);
                    var identity = _protector.Protect(pfx);
                    DurableFile.Write(_path, identity, false);
                    DurableFile.Write(_path + DurableFile.BackupSuffix, identity, false);
                    return Import(pfx);
                }
            }
        }

        // Null when there is nothing or it is not an identity of this user.
        private X509Certificate2 Open(byte[] content)
        {
            if (content == null || content.Length == 0) return null;
            byte[] pfx;
            try { pfx = _protector.Unprotect(content); }
            catch (CryptographicException ex) when (ex.HResult == ErrorInvalidData || ex.HResult == ErrorInvalidParameter || ex.HResult == BadData || ex.HResult == BadKeyState) { return null; }
            try { return Import(pfx); }
            catch (CryptographicException) { return null; }
        }

        // Without PersistKeySet the key container goes away with the certificate. An ephemeral key would need none,
        // but Windows' TLS cannot use one here.
        private static X509Certificate2 Import(byte[] pfx) { return new X509Certificate2(pfx, (string)null, X509KeyStorageFlags.UserKeySet); }

        // Copies the device identity between the settings folders of the normal and the elevated app, only when it
        // opens as one. The certificate itself is not kept.
        public static void CopyIdentity(string sourceDirectory, string targetDirectory, ISecretProtector protector)
        {
            try
            {
                var bytes = DurableFile.Read(Path.Combine(sourceDirectory, FileName), MaxBytes);
                if (bytes == null) return;
                using (var certificate = new X509Certificate2(protector.Unprotect(bytes), (string)null, X509KeyStorageFlags.EphemeralKeySet))
                    if (!certificate.HasPrivateKey) return;
                var target = Path.Combine(targetDirectory, FileName);
                if (!(DurableFile.Read(target, MaxBytes) ?? new byte[0]).SequenceEqual(bytes)) DurableFile.Write(target, bytes, true);
            }
            catch (CryptographicException) { }
        }

        public static string Fingerprint(X509Certificate2 certificate)
        {
            if (certificate == null) throw new ArgumentNullException("certificate");
            using (var sha = SHA256.Create()) return string.Concat(sha.ComputeHash(certificate.RawData).Select(b => b.ToString("X2")));
        }
    }
}
