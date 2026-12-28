using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace WinputLan.Runtime
{
    // An update installer on disk whose content matched the signed manifest. The file stays open without write or
    // delete sharing until Dispose, so what starts is what was verified: dispose only after starting it.
    public sealed class VerifiedInstaller : IDisposable
    {
        private readonly FileStream _file;

        private VerifiedInstaller(FileStream file, string path) { _file = file; Path = path; }

        // Resolved through the open file: no folder link on the way can point it elsewhere afterwards.
        public string Path { get; }

        public static VerifiedInstaller Store(byte[] content, string sha256, string directory, string fileName)
        {
            Directory.CreateDirectory(directory);
            var target = System.IO.Path.Combine(directory, fileName);
            var temp = target + ".download";
            try
            {
                File.WriteAllBytes(temp, content);
                if (File.Exists(target)) File.Delete(target);
                File.Move(temp, target);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
            return Open(target, sha256);
        }

        public static VerifiedInstaller Open(string path, string sha256)
        {
            var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            try
            {
                using (var sha = SHA256.Create())
                {
                    var hash = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", string.Empty);
                    if (!string.Equals(hash, sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Installer SHA-256 does not match the manifest.");
                }
                return new VerifiedInstaller(file, FinalPath(file.SafeFileHandle));
            }
            catch { file.Dispose(); throw; }
        }

        public void Dispose() { _file.Dispose(); }

        private static string FinalPath(SafeFileHandle handle)
        {
            var buffer = new StringBuilder(1024);
            var length = GetFinalPathNameByHandle(handle, buffer, buffer.Capacity, 0);
            if (length == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
            if (length >= buffer.Capacity) throw new PathTooLongException();
            var path = buffer.ToString();
            if (path.StartsWith(@"\\?\UNC\", StringComparison.Ordinal)) return @"\\" + path.Substring(8);
            return path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path.Substring(4) : path;
        }

        [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int GetFinalPathNameByHandle(SafeFileHandle file, StringBuilder path, int length, uint flags);
    }
}
