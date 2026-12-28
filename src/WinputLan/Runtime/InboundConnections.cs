using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using WinputLan.Core;

namespace WinputLan.Runtime
{
    // Everything that connects to this PC. Several peers may be proving themselves at once, within a total and a
    // per-address cap and a deadline, so one that stalls never keeps another out. Only a peer that proved the code
    // or its stored key becomes the Session: first the request waiting for the user, then the active control.
    public sealed class InboundConnections : IDisposable
    {
        public const int MaxConnections = 12;
        public const int MaxPerAddress = 3;
        public static readonly TimeSpan DefaultProofDeadline = TimeSpan.FromSeconds(15);
        // A request left unanswered ends with the lifetime of the code it came with.
        private static readonly TimeSpan PromptDeadline = TimeSpan.FromMinutes(10);

        private sealed class Peer
        {
            public string Address;
            public TcpClient Client;
            public PeerTransport Transport;
            public PairingCoordinator Coordinator;
            public CancellationTokenSource Deadline;
            public Task Served;
            public bool Accepted;
        }

        private readonly object _gate = new object();
        private readonly WinputConfig _config;
        private readonly X509Certificate2 _certificate;
        private readonly bool _allowOwnAddresses;
        private readonly TimeSpan _proofDeadline;
        private readonly AccessDesk _desk = new AccessDesk();
        private readonly List<Peer> _peers = new List<Peer>();
        private readonly CancellationTokenSource _lifetime = new CancellationTokenSource();
        private Peer _session;

        public InboundConnections(WinputConfig config, X509Certificate2 certificate) : this(config, certificate, false, DefaultProofDeadline) { }

        // Tests run both peers on this PC and use a short deadline.
        public InboundConnections(WinputConfig config, X509Certificate2 certificate, bool allowOwnAddresses, TimeSpan proofDeadline)
        {
            _config = config ?? throw new ArgumentNullException("config");
            _certificate = certificate ?? throw new ArgumentNullException("certificate");
            _allowOwnAddresses = allowOwnAddresses;
            _proofDeadline = proofDeadline;
            _desk.CodeChanged += code => AccessCodeChanged?.Invoke(code);
        }

        public event Action<string> AccessCodeChanged;
        public event Action<AccessRequest> AccessRequestReceived;
        public event Action PendingRequestCancelled;
        // Raised by AcceptPending before the peer learns it was accepted, so its first input finds a receiver.
        public event Action<PeerTransport> SessionStarting;
        public event Action<PinRecord, string> PairingCompleted;
        public event Action<string> PairingFailed;
        public event Action OutdatedPeerRejected;
        public event Action<PeerTransport, PeerConnectionState> SessionStateChanged;
        public Func<string, string, byte[]> TrustLookup { get; set; }
        public string AccessCode { get { return _desk.Code; } }
        // The connection waiting for the user's answer or in control; null when there is none.
        public PeerTransport Session { get { lock (_gate) return _session == null ? null : _session.Transport; } }
        public int ConnectionCount { get { lock (_gate) return _peers.Count; } }

        // Accepts peers until cancelled. Throws when the port cannot be opened.
        public async Task RunAsync(int port, CancellationToken cancellationToken)
        {
            using (var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token))
            {
                var listener = new TcpListener(IPAddress.Any, port);
                listener.Start(MaxConnections);
                using (stop.Token.Register(listener.Stop))
                try
                {
                    while (true)
                    {
                        var client = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                        // While this PC is being controlled a new peer waits for the end of that session.
                        await WhenSessionEndsAsync(stop.Token).ConfigureAwait(false);
                        if (stop.IsCancellationRequested) { client.Close(); break; }
                        Admit(client, stop.Token);
                    }
                }
                catch (Exception) when (stop.IsCancellationRequested) { }
                finally { listener.Stop(); }
                stop.Token.ThrowIfCancellationRequested();
            }
        }

        // The request identifies what the user was shown: another one that took its place meanwhile is not accepted.
        public void AcceptPending(AccessRequest request)
        {
            Peer peer;
            List<Peer> others;
            lock (_gate)
            {
                peer = _session;
                if (peer == null || peer.Accepted || request == null || !ReferenceEquals(peer.Coordinator.PendingRequest, request)) throw new InvalidOperationException("Este pedido de acesso não está mais ativo.");
                peer.Accepted = true;
                peer.Deadline.CancelAfter(Timeout.Infinite);
                others = _peers.Where(other => !ReferenceEquals(other, peer)).ToList();
            }
            foreach (var other in others) other.Transport.Disconnect("another session started");
            try { SessionStarting?.Invoke(peer.Transport); peer.Coordinator.AcceptPending(); }
            catch { peer.Transport.Disconnect("accept failed"); throw; }
        }

        public void DenyPending()
        {
            Peer peer;
            lock (_gate) peer = _session;
            if (peer != null && !peer.Accepted) peer.Coordinator.DenyPending();
        }

        public void RenewAccessCode()
        {
            lock (_gate) if (_session != null && !_session.Accepted) throw new InvalidOperationException("Não renove o código enquanto um pedido está aguardando.");
            _desk.Attempts.Reset();
            _desk.Renew();
        }

        public void RefreshExpiredAccessCode()
        {
            lock (_gate) if (_session != null && !_session.Accepted) return;
            _desk.RefreshExpired();
        }

        public void Dispose()
        {
            List<Peer> peers;
            lock (_gate) peers = _peers.ToList();
            _lifetime.Cancel();
            foreach (var peer in peers) peer.Transport.Dispose();
        }

        private async Task WhenSessionEndsAsync(CancellationToken token)
        {
            Task served;
            lock (_gate) served = _session != null && _session.Accepted ? _session.Served : null;
            if (served != null) await Task.WhenAny(served, Task.Delay(Timeout.Infinite, token)).ConfigureAwait(false);
        }

        private void Admit(TcpClient client, CancellationToken token)
        {
            IPAddress address;
            try { address = ((IPEndPoint)client.Client.RemoteEndPoint).Address; }
            catch { client.Close(); return; }
            // Control always comes from another PC, so this PC's own addresses are refused before any handshake.
            if (!_allowOwnAddresses && IsOwnAddress(address)) { client.Close(); return; }
            var peer = new Peer { Address = address.ToString(), Client = client, Transport = new PeerTransport() };
            peer.Coordinator = new PairingCoordinator(peer.Transport, _config, _certificate, PairingRole.Target, _desk)
            {
                TrustLookup = (deviceId, fingerprint) => TrustLookup == null ? null : TrustLookup(deviceId, fingerprint),
                ClaimPrompt = request => ClaimPrompt(peer, request)
            };
            peer.Coordinator.AccessRequestReceived += request => AccessRequestReceived?.Invoke(request);
            peer.Coordinator.PendingRequestCancelled += () => PendingRequestCancelled?.Invoke();
            peer.Coordinator.PairingCompleted += record => PairingCompleted?.Invoke(record, peer.Address);
            peer.Coordinator.PairingFailed += reason => PairingFailed?.Invoke(reason);
            peer.Coordinator.OutdatedPeerRejected += () => OutdatedPeerRejected?.Invoke();
            peer.Transport.StateChanged += (state, detail) => Peer_StateChanged(peer, state);
            lock (_gate)
            {
                if (_peers.Count < MaxConnections && _peers.Count(other => other.Address == peer.Address) < MaxPerAddress)
                {
                    peer.Deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                    peer.Deadline.CancelAfter(_proofDeadline);
                    _peers.Add(peer);
                    peer.Served = Task.Run(() => ServeAsync(peer));
                    return;
                }
            }
            peer.Coordinator.Dispose(); peer.Transport.Dispose(); client.Close();
        }

        private async Task ServeAsync(Peer peer)
        {
            try { using (peer.Client) await peer.Transport.ServeAsync(peer.Client, _certificate, null, true, peer.Deadline.Token).ConfigureAwait(false); }
            // One peer's failure, whatever it is, ends only its own connection.
            catch { }
            finally
            {
                peer.Transport.Dispose();
                peer.Coordinator.Dispose();
                lock (_gate) { _peers.Remove(peer); if (ReferenceEquals(_session, peer)) _session = null; }
                peer.Deadline.Dispose();
            }
        }

        // One request at a time reaches the user. The same machine asking again replaces its own earlier request,
        // which it abandoned if it is connecting anew.
        private bool ClaimPrompt(Peer peer, AccessRequest request)
        {
            Peer replaced;
            lock (_gate)
            {
                if (!_peers.Contains(peer)) return false;
                replaced = _session;
                if (replaced != null)
                {
                    var shown = replaced.Coordinator.PendingRequest;
                    if (replaced.Accepted || shown == null || shown.DeviceId != request.DeviceId || !string.Equals(shown.RemoteFingerprint, request.RemoteFingerprint, StringComparison.OrdinalIgnoreCase)) return false;
                }
                _session = peer;
                peer.Deadline.CancelAfter(PromptDeadline);
            }
            replaced?.Transport.Disconnect("replaced by a new request");
            return true;
        }

        private void Peer_StateChanged(Peer peer, PeerConnectionState state)
        {
            lock (_gate)
            {
                if (!ReferenceEquals(_session, peer)) return;
                if (state == PeerConnectionState.Offline || state == PeerConnectionState.Faulted) { if (!peer.Accepted) _session = null; }
            }
            SessionStateChanged?.Invoke(peer.Transport, state);
        }

        private static bool IsOwnAddress(IPAddress address)
        {
            if (IPAddress.IsLoopback(address)) return true;
            try { return NetworkInterface.GetAllNetworkInterfaces().Any(network => network.GetIPProperties().UnicastAddresses.Any(own => own.Address.Equals(address))); }
            catch (NetworkInformationException) { return false; }
        }
    }
}
