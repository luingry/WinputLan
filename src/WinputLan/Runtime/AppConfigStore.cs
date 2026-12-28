using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using WinputLan.Core;

namespace WinputLan.Runtime
{
    public sealed class AppConfigStore
    {
        // Far above any real configuration (16 trusted PCs take about 20 KB); only keeps a wrong file out of memory.
        private const int MaxBytes = 1024 * 1024;
        private readonly string _directory;
        private readonly string _path;

        public AppConfigStore(string directory)
        {
            _directory = directory ?? throw new ArgumentNullException("directory");
            _path = System.IO.Path.Combine(directory, "config.json");
        }

        public string Path { get { return _path; } }
        // Set when LoadOrCreate found no usable config file and wrote the defaults.
        public bool CreatedNew { get; private set; }

        // A missing file gets the defaults and an invalid one falls back to the backup, then to the defaults. A file
        // that cannot be read throws: replacing it would lose the trusted PCs over a passing error.
        public WinputConfig LoadOrCreate()
        {
            var content = DurableFile.Read(_path, MaxBytes);
            var config = Parse(content);
            if (config != null) return config;
            var backup = Parse(DurableFile.Read(_path + DurableFile.BackupSuffix, MaxBytes));
            CreatedNew = backup == null;
            config = backup ?? WinputConfig.CreateDefault();
            if (content != null) DurableFile.KeepInvalid(_path);
            Write(config, false);
            return config;
        }

        // The settings in a folder, or null when there are none or they are not valid. Never writes.
        // Throws like LoadOrCreate when they cannot be read, so that nobody takes them for missing.
        public static WinputConfig TryRead(string directory)
        {
            return Parse(DurableFile.Read(System.IO.Path.Combine(directory, "config.json"), MaxBytes));
        }

        public void Save(WinputConfig config) { Write(config, true); }

        private void Write(WinputConfig config, bool keepBackup)
        {
            if (ConfigValidator.Validate(config).Count != 0) throw new InvalidDataException("Configuration is invalid.");
            var content = Encoding.UTF8.GetBytes(Serialize(config));
            if (content.Length > MaxBytes) throw new InvalidDataException("Configuration is too large.");
            Directory.CreateDirectory(_directory);
            DurableFile.Write(_path, content, keepBackup);
        }

        // Null for a missing or invalid configuration.
        private static WinputConfig Parse(byte[] content)
        {
            if (content == null || content.Length == 0) return null;
            try
            {
                using (var stream = new MemoryStream(content))
                {
                    var config = (WinputConfig)new DataContractJsonSerializer(typeof(WinputConfig)).ReadObject(stream);
                    return ConfigValidator.Validate(config).Count == 0 ? config : null;
                }
            }
            catch (Exception ex) when (ex is SerializationException || ex is FormatException || ex is ArgumentException) { return null; }
        }

        private static string Serialize(WinputConfig config)
        {
            var serializer = new DataContractJsonSerializer(typeof(WinputConfig));
            using (var stream = new MemoryStream()) { serializer.WriteObject(stream, config); return Encoding.UTF8.GetString(stream.ToArray()); }
        }
    }
}
