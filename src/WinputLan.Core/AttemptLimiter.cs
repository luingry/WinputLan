using System;
using System.Collections.Generic;
using System.Linq;

namespace WinputLan.Core
{
    // Online limit for access codes: three wrong codes from one address make it wait. Counted per source address,
    // so one machine's mistakes never lock out another. The table is bounded; when it is full of recent failures,
    // addresses that are not in it wait too, which keeps the limit effective whatever the number of sources.
    public sealed class AttemptLimiter
    {
        public const int MaxFailures = 3;
        public const int MaxAddresses = 64;
        public static readonly TimeSpan Delay = TimeSpan.FromSeconds(30);

        private sealed class Entry { public int Failures; public DateTime LastUtc; public DateTime BlockedUntilUtc; }
        private readonly object _gate = new object();
        private readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

        public bool IsBlocked(string address, DateTime nowUtc)
        {
            lock (_gate) return IsBlockedLocked(address ?? string.Empty, nowUtc);
        }

        // Judges one attempt atomically, so parallel connections cannot exceed the limit. Null: blocked, try later.
        public bool? Judge(string address, bool valid, DateTime nowUtc)
        {
            address = address ?? string.Empty;
            lock (_gate)
            {
                if (IsBlockedLocked(address, nowUtc)) return null;
                if (valid) { _entries.Remove(address); return true; }
                Entry entry;
                if (!_entries.TryGetValue(address, out entry)) _entries[address] = entry = new Entry();
                entry.LastUtc = nowUtc;
                if (++entry.Failures >= MaxFailures) { entry.Failures = 0; entry.BlockedUntilUtc = nowUtc + Delay; }
                return false;
            }
        }

        public void Reset() { lock (_gate) _entries.Clear(); }

        private bool IsBlockedLocked(string address, DateTime nowUtc)
        {
            Entry entry;
            if (_entries.TryGetValue(address, out entry)) return nowUtc < entry.BlockedUntilUtc;
            if (_entries.Count < MaxAddresses) return false;
            foreach (var old in _entries.Where(pair => nowUtc - pair.Value.LastUtc >= Delay).Select(pair => pair.Key).ToList()) _entries.Remove(old);
            return _entries.Count >= MaxAddresses;
        }
    }
}
