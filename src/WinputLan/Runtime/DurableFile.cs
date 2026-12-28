using System;
using System.IO;
using System.Threading;

namespace WinputLan.Runtime
{
    // Small files that must survive crashes and other programs holding them for a moment (antivirus, backup).
    // A file that cannot be read is an error, never "no file": the caller must not replace it.
    internal static class DurableFile
    {
        public const string BackupSuffix = ".bak";
        private const int Attempts = 10;
        private const int RetryDelayMs = 100;

        // Null when the file does not exist, empty when it is larger than anything valid. Throws IOException or UnauthorizedAccessException when it cannot be read.
        public static byte[] Read(string path, int maxBytes)
        {
            return Retry(() =>
            {
                try
                {
                    using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        if (file.Length > maxBytes) return new byte[0];
                        var content = new byte[file.Length];
                        for (var offset = 0; offset < content.Length;)
                        {
                            var read = file.Read(content, offset, content.Length - offset);
                            if (read == 0) throw new EndOfStreamException();
                            offset += read;
                        }
                        return content;
                    }
                }
                catch (FileNotFoundException) { return null; }
                catch (DirectoryNotFoundException) { return null; }
            });
        }

        // The old content stays complete until the new one is on disk; with keepBackup it then becomes the backup.
        public static void Write(string path, byte[] content, bool keepBackup)
        {
            var temp = path + ".tmp";
            Retry(() =>
            {
                using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None)) { file.Write(content, 0, content.Length); file.Flush(true); }
                if (File.Exists(path)) File.Replace(temp, path, keepBackup ? path + BackupSuffix : null, true); else File.Move(temp, path);
                return true;
            });
        }

        // Keeps a file that is not valid for a later look, before its replacement is written.
        public static void KeepInvalid(string path)
        {
            try { File.Copy(path, path + ".invalid", true); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        private static T Retry<T>(Func<T> action)
        {
            for (var attempt = 1; ; attempt++)
            {
                try { return action(); }
                catch (Exception ex) when ((ex is IOException || ex is UnauthorizedAccessException) && attempt < Attempts) { Thread.Sleep(RetryDelayMs); }
            }
        }
    }
}
