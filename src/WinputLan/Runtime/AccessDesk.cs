using System;
using WinputLan.Core;

namespace WinputLan.Runtime
{
    // The access code shown on this PC and its attempt limit, shared by every inbound connection.
    public sealed class AccessDesk
    {
        private static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(10);
        private readonly object _gate = new object();
        // Key exchange math of unauthenticated peers runs one at a time, so it can never take more than one core.
        internal readonly object MathGate = new object();
        private string _code = AccessCode.Generate();
        private DateTime _issuedUtc = DateTime.UtcNow;

        public event Action<string> CodeChanged;
        public string Code { get { lock (_gate) return _code; } }
        public AttemptLimiter Attempts { get; } = new AttemptLimiter();

        public void Renew()
        {
            string code;
            lock (_gate) { _code = code = AccessCode.Generate(); _issuedUtc = DateTime.UtcNow; }
            CodeChanged?.Invoke(code);
        }

        public void RefreshExpired()
        {
            lock (_gate) if (DateTime.UtcNow - _issuedUtc <= CodeLifetime) return;
            Renew();
        }
    }
}
