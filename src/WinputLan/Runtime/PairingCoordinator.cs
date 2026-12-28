using System;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using WinputLan.Core;

namespace WinputLan.Runtime
{
    public enum PairingRole { Controller, Target }
    public sealed class AccessRequest { public string DeviceId { get; set; } public string DisplayName { get; set; } public string RemoteFingerprint { get; set; } public string RemoteEndpoint { get; set; } public bool Recognized { get; set; } }

    // Two request kinds, both bound to the TLS certificates and fresh nonces of this connection:
    //   pair3  - runs a password-authenticated key exchange over the target's current access code (CodePairing),
    //            and derives a trust key for later. The code itself never influences a single message on its own;
    //   resume - proves possession of the trust key from an earlier pairing with this exact device and certificate.
    // In both, the controller proves its key first and the target answers only after an explicit accept.
    public sealed class PairingCoordinator : IDisposable
    {
        // Error frame payloads. Versions before 0.8.0 know only the first and read any other as a denied request.
        public const string UntrustedReason = "untrusted";
        public const string DeniedReason = "access denied";
        public const string LaterReason = "later";
        public const string BusyReason = "busy";
        public const string OutdatedReason = "outdated";
        public const string OutdatedPeerMessage = "O Winput LAN do outro PC é de uma versão antiga ou diferente. Atualize o Winput LAN no outro PC e tente de novo.";
        private readonly PeerTransport _transport; private readonly WinputConfig _config; private readonly X509Certificate2 _certificate; private readonly PairingRole _role;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private AccessRequest _pending; private string _submittedCode; private readonly AccessDesk _desk;
        private byte[] _controllerNonce; private byte[] _targetNonce; private byte[] _transcript; private string _remoteDeviceId; private string _remoteFingerprint; private string _remoteName; private bool _offerSent; private bool _completed; private bool _disposed; private bool _peerAnswered;
        // Controller resume: stored key plus the identity it belongs to. Target resume: key of the matched controller.
        private byte[] _resumeKey; private string _expectedTargetId; private string _expectedTargetFingerprint; private byte[] _inboundTrustKey;
        // Code pairing. Target: exchange made for this one attempt, and the code it was made from. Both: keys of the finished exchange.
        private SrpServer _srpServer; private string _srpCode; private CodePairingKeys _codeKeys;

        public PairingCoordinator(PeerTransport transport, WinputConfig config, X509Certificate2 certificate, PairingRole role) : this(transport, config, certificate, role, role == PairingRole.Target ? new AccessDesk() : null) { }
        public PairingCoordinator(PeerTransport transport, WinputConfig config, X509Certificate2 certificate, PairingRole role, AccessDesk desk)
        {
            _transport = transport ?? throw new ArgumentNullException("transport"); _config = config ?? throw new ArgumentNullException("config"); _certificate = certificate ?? throw new ArgumentNullException("certificate"); _role = role;
            if (role == PairingRole.Target) { _desk = desk ?? throw new ArgumentNullException("desk"); _desk.CodeChanged += Desk_CodeChanged; }
            _transport.StateChanged += Transport_StateChanged; _transport.FrameReceived += Transport_FrameReceived;
        }
        public event Action<string> AccessCodeChanged;
        public event Action<AccessRequest> AccessRequestReceived;
        public event Action PendingRequestCancelled;
        public event Action<PinRecord> PairingCompleted;
        public event Action<string> PairingFailed;
        // Controller: the target says it no longer recognises this PC (code renewed); a new code is required.
        public event Action TrustRejected;
        // Controller: the machine at this address is not the one the stored key belongs to. The key is kept: only a
        // new pairing the user decides to make may replace it.
        public event Action IdentityChanged;
        // Target: a peer that does not speak this version's pairing was turned away.
        public event Action OutdatedPeerRejected;
        // Target: decides whether a proven request may be shown now; false answers "busy".
        public Func<AccessRequest, bool> ClaimPrompt { get; set; }
        // Target: returns the trust key for a controller whose device id and TLS fingerprint match a trusted record.
        public Func<string, string, byte[]> TrustLookup { get; set; }
        public string AccessCode { get { return _desk == null ? null : _desk.Code; } }
        public AccessRequest PendingRequest { get { return _pending; } }

        public void StartRequest(string accessCode)
        {
            if (_role != PairingRole.Controller) throw new InvalidOperationException("Only a controller may request access.");
            _submittedCode = WinputLan.Core.AccessCode.Normalize(accessCode);
            if (!WinputLan.Core.AccessCode.IsValid(_submittedCode)) throw new InvalidOperationException("Informe o código de acesso de " + WinputLan.Core.AccessCode.Length + " caracteres.");
            _resumeKey = null; _expectedTargetId = null; _expectedTargetFingerprint = null;
            NewNonce(out _controllerNonce); if (_transport.State == PeerConnectionState.Pairing) _ = SendOfferAsync();
        }
        public void StartResume(byte[] trustKey, string targetDeviceId, string targetFingerprint)
        {
            if (_role != PairingRole.Controller) throw new InvalidOperationException("Only a controller may request access.");
            if (trustKey == null || trustKey.Length != TrustKey.Length || string.IsNullOrWhiteSpace(targetDeviceId) || string.IsNullOrWhiteSpace(targetFingerprint)) throw new InvalidOperationException("Esta máquina não tem um vínculo reconhecido.");
            _submittedCode = null; _resumeKey = trustKey; _expectedTargetId = targetDeviceId; _expectedTargetFingerprint = targetFingerprint;
            NewNonce(out _controllerNonce); if (_transport.State == PeerConnectionState.Pairing) _ = SendOfferAsync();
        }
        public void CancelRequest() { if (_role == PairingRole.Controller) { _submittedCode = null; _resumeKey = null; _offerSent = false; _transcript = null; _targetNonce = null; _codeKeys = null; _completed = false; } }
        public void RenewAccessCode() { if (_role != PairingRole.Target) throw new InvalidOperationException("Only a target has an access code."); if (_pending != null) throw new InvalidOperationException("Não renove o código enquanto um pedido está aguardando."); _desk.Attempts.Reset(); _desk.Renew(); }
        public void AcceptPending()
        {
            if (_role != PairingRole.Target || _pending == null || _transport.State != PeerConnectionState.Pairing || _transcript == null) throw new InvalidOperationException("No active access request is pending.");
            var request = _pending; _pending = null;
            byte[] acceptProof; byte[] trustKey;
            if (request.Recognized) { trustKey = _inboundTrustKey; acceptProof = TrustKey.Prove(trustKey, _transcript, "resume-accept"); }
            else
            {
                var keys = _codeKeys ?? throw new InvalidOperationException("No active access request is pending.");
                trustKey = keys.TrustKey; acceptProof = keys.TargetProof; _codeKeys = null;
                // A code is single-use: rotate it so a second request needs the new one.
                _desk.Renew();
            }
            _transport.SetInputDirection(false, true); _transport.MarkPaired(); _completed = true;
            _ = SendAcceptAsync(acceptProof); PairingCompleted?.Invoke(CreatePin(request.DeviceId, request.RemoteFingerprint, request.DisplayName, trustKey, request.Recognized));
        }
        public void DenyPending() { if (_role != PairingRole.Target || _pending == null) return; var recognized = _pending.Recognized; _pending = null; if (!recognized) _desk.Renew(); _ = SendDenyAsync(DeniedReason); }
        public void Dispose() { if (_disposed) return; _disposed = true; if (_desk != null) _desk.CodeChanged -= Desk_CodeChanged; _cts.Cancel(); _transport.StateChanged -= Transport_StateChanged; _transport.FrameReceived -= Transport_FrameReceived; _cts.Dispose(); }

        private void Desk_CodeChanged(string code) { AccessCodeChanged?.Invoke(code); }
        private bool HasRequest { get { return !string.IsNullOrWhiteSpace(_submittedCode) || _resumeKey != null; } }

        private void Transport_StateChanged(PeerConnectionState state, string detail)
        {
            if (state == PeerConnectionState.Pairing && string.Equals(detail, "TLS ativo", StringComparison.Ordinal) && _role == PairingRole.Controller && !_offerSent && HasRequest) _ = SendOfferAsync();
            if ((state == PeerConnectionState.Faulted || state == PeerConnectionState.Offline) && _pending != null) { _pending = null; PendingRequestCancelled?.Invoke(); }
            if ((state == PeerConnectionState.Faulted || state == PeerConnectionState.Offline) && !_completed && (_offerSent || _transcript != null))
                // An older version closes the connection without a word when it is offered this version's code pairing.
                PairingFailed?.Invoke(state == PeerConnectionState.Faulted && _submittedCode != null && _offerSent && !_peerAnswered ? OutdatedPeerMessage : detail);
            if (state == PeerConnectionState.Offline || state == PeerConnectionState.Faulted) { _offerSent = false; _completed = false; _transcript = null; _targetNonce = null; _remoteDeviceId = null; _remoteFingerprint = null; _inboundTrustKey = null; _srpServer = null; _srpCode = null; _codeKeys = null; _peerAnswered = false; }
        }
        private async Task SendOfferAsync()
        {
            if (_offerSent || !HasRequest || _controllerNonce == null) return; _offerSent = true; _peerAnswered = false;
            var kind = _resumeKey != null ? "resume" : CodePairing.OfferToken;
            try { await _transport.SendAsync(FrameType.PairingOffer, Encoding.UTF8.GetBytes(kind + "|" + _config.DeviceId + "|" + EncodeName(_config.DisplayName) + "|" + Convert.ToBase64String(_controllerNonce)), _cts.Token).ConfigureAwait(false); }
            catch (Exception ex) { Fail(ex.Message); }
        }
        private void Transport_FrameReceived(Frame frame)
        {
            try
            {
                if (_role == PairingRole.Target && frame.Type == FrameType.PairingOffer) HandleTargetOffer(Encoding.UTF8.GetString(frame.Payload));
                else if (_role == PairingRole.Controller && frame.Type == FrameType.PairingConfirm) HandleControllerConfirm(Encoding.UTF8.GetString(frame.Payload));
                else if (frame.Type == FrameType.Error) HandleError(Encoding.UTF8.GetString(frame.Payload));
            }
            catch (Exception ex) { Fail(ex.Message); }
        }
        private void HandleError(string reason)
        {
            _peerAnswered = true;
            if (_role != PairingRole.Controller) { Fail("Pedido de acesso negado."); return; }
            if (reason == UntrustedReason) { TrustRejected?.Invoke(); Fail("A outra máquina não reconhece mais este PC. Informe o código atual."); }
            else if (reason == LaterReason) Fail("Foram muitas tentativas com o código errado. Aguarde 30 segundos e tente de novo.");
            else if (reason == BusyReason) Fail("A outra máquina está respondendo a outro pedido. Tente de novo em instantes.");
            else if (reason == OutdatedReason) Fail(OutdatedPeerMessage);
            else Fail("Pedido de acesso negado.");
        }
        private void HandleTargetOffer(string payload)
        {
            var parts = payload.Split('|');
            if (parts[0] == "resume" || parts[0] == CodePairing.OfferToken) { HandleOffer(parts, parts[0] == "resume"); return; }
            if (parts[0] == "proof") { HandleResumeProof(parts); return; }
            if (parts[0] == CodePairing.ExchangeToken) { HandleCodeProof(parts); return; }
            // Code pairing of another version: there is no fallback, both PCs need the same one.
            if (_transcript == null && _srpServer == null) { OutdatedPeerRejected?.Invoke(); _ = SendDenyAsync(OutdatedReason); return; }
            throw new InvalidDataException("Access request is invalid.");
        }
        private void HandleOffer(string[] parts, bool resume)
        {
            Guid ignored; if (parts.Length != 4 || !Guid.TryParse(parts[1], out ignored) || _pending != null || _transcript != null || _srpServer != null) throw new InvalidDataException("Access offer is invalid.");
            var nonce = Convert.FromBase64String(parts[3]); if (nonce.Length != 32) throw new InvalidDataException("Access nonce is invalid.");
            var fingerprint = _transport.ObservedRemoteFingerprint; if (string.IsNullOrWhiteSpace(fingerprint)) throw new InvalidDataException("TLS peer fingerprint is unavailable.");
            DecodeName(parts[2]);
            _inboundTrustKey = null; _codeKeys = null;
            if (resume)
            {
                // Only a controller with the same device id and certificate as a trusted record may skip the code.
                // The attempt limit is about codes and does not apply here.
                var key = TrustLookup == null ? null : TrustLookup(parts[1], fingerprint);
                if (key == null || key.Length != TrustKey.Length) { _ = SendDenyAsync(UntrustedReason); return; }
                _inboundTrustKey = key;
            }
            else
            {
                if (_desk.Attempts.IsBlocked(RemoteAddress, DateTime.UtcNow)) { _ = SendDenyAsync(LaterReason); return; }
                _desk.RefreshExpired();
                _srpCode = _desk.Code;
                lock (_desk.MathGate) _srpServer = CodePairing.CreateServer(_srpCode);
            }
            _remoteDeviceId = parts[1]; _remoteFingerprint = fingerprint; _pendingName = parts[2]; _controllerNonce = nonce; NewNonce(out _targetNonce);
            if (resume) _transcript = AccessProof.CanonicalTranscript(_remoteDeviceId, _config.DeviceId, _remoteFingerprint, CertificateManager.Fingerprint(_certificate), _controllerNonce, _targetNonce);
            _ = SendChallengeAsync();
        }
        private void HandleResumeProof(string[] parts)
        {
            if (parts.Length != 2 || _transcript == null || _inboundTrustKey == null || _pending != null) throw new InvalidDataException("Access proof is invalid.");
            if (!TrustKey.Verify(_inboundTrustKey, _transcript, "resume-request", Convert.FromBase64String(parts[1]))) { _ = SendDenyAsync(UntrustedReason); return; }
            RaiseRequest(true);
        }
        private void HandleCodeProof(string[] parts)
        {
            var server = _srpServer; _srpServer = null;
            if (parts.Length != 3 || server == null || _pending != null) throw new InvalidDataException("Access proof is invalid.");
            var controllerPublic = Convert.FromBase64String(parts[1]); var proof = Convert.FromBase64String(parts[2]);
            _transcript = CodePairing.Transcript(_remoteDeviceId, _config.DeviceId, _remoteFingerprint, CertificateManager.Fingerprint(_certificate), _controllerNonce, _targetNonce,
                _pendingName, EncodeName(_config.DisplayName), server.Salt, controllerPublic, server.PublicValue);
            CodePairingKeys keys;
            lock (_desk.MathGate) keys = CodePairingKeys.Derive(server.ComputeSecret(controllerPublic), _transcript);
            var verdict = _desk.Attempts.Judge(RemoteAddress, ConstantTime.Equal(keys.ControllerProof, proof), DateTime.UtcNow);
            // A code replaced while this exchange was running no longer opens a request.
            if (verdict != true || _desk.Code != _srpCode) { _ = SendDenyAsync(verdict == null ? LaterReason : DeniedReason); return; }
            _codeKeys = keys;
            RaiseRequest(false);
        }
        private void RaiseRequest(bool recognized)
        {
            var request = new AccessRequest { DeviceId = _remoteDeviceId, DisplayName = DecodeName(_pendingName), RemoteFingerprint = _remoteFingerprint, RemoteEndpoint = _transport.RemoteEndpoint, Recognized = recognized };
            if (ClaimPrompt != null && !ClaimPrompt(request)) { _ = SendDenyAsync(BusyReason); return; }
            _pending = request; AccessRequestReceived?.Invoke(request);
            // The connection may have ended just before the request was recorded.
            if (_transport.State == PeerConnectionState.Offline && ReferenceEquals(_pending, request)) { _pending = null; PendingRequestCancelled?.Invoke(); }
        }
        private string RemoteAddress
        {
            get { var endpoint = _transport.RemoteEndpoint; var colon = endpoint == null ? -1 : endpoint.LastIndexOf(':'); return colon > 0 ? endpoint.Substring(0, colon) : endpoint; }
        }
        private string _pendingName;
        private async Task SendChallengeAsync()
        {
            var server = _srpServer;
            var payload = (server == null ? "challenge" : CodePairing.ExchangeToken) + "|" + _config.DeviceId + "|" + Convert.ToBase64String(_targetNonce) + "|" + EncodeName(_config.DisplayName);
            if (server != null) payload += "|" + Convert.ToBase64String(server.Salt) + "|" + Convert.ToBase64String(server.PublicValue);
            try { await _transport.SendAsync(FrameType.PairingConfirm, Encoding.UTF8.GetBytes(payload), _cts.Token).ConfigureAwait(false); }
            catch (Exception ex) { Fail(ex.Message); }
        }
        private void HandleControllerConfirm(string payload)
        {
            _peerAnswered = true;
            var parts = payload.Split('|');
            var code = parts[0] == CodePairing.ExchangeToken;
            if (code || parts[0] == "challenge")
            {
                if (!HasRequest || _transcript != null || code != (_submittedCode != null)) throw new InvalidDataException(code ? "Access challenge is invalid." : OutdatedPeerMessage);
                Guid ignored; if ((code ? parts.Length != 6 : parts.Length != 3 && parts.Length != 4) || !Guid.TryParse(parts[1], out ignored) || _controllerNonce == null) throw new InvalidDataException("Access challenge is invalid.");
                _targetNonce = Convert.FromBase64String(parts[2]); if (_targetNonce.Length != 32) throw new InvalidDataException("Access challenge nonce is invalid.");
                _remoteDeviceId = parts[1]; _remoteFingerprint = _transport.ObservedRemoteFingerprint; if (string.IsNullOrWhiteSpace(_remoteFingerprint)) throw new InvalidDataException("TLS peer fingerprint is unavailable.");
                _remoteName = parts.Length >= 4 ? DecodeName(parts[3]) : null;
                if (code) { AnswerCodeChallenge(parts); return; }
                // The trust key is only ever used with the exact machine it was created with.
                if (!string.Equals(_remoteDeviceId, _expectedTargetId, StringComparison.Ordinal) || !string.Equals(_remoteFingerprint, _expectedTargetFingerprint, StringComparison.OrdinalIgnoreCase)) { RejectIdentity(); return; }
                _transcript = AccessProof.CanonicalTranscript(_config.DeviceId, _remoteDeviceId, CertificateManager.Fingerprint(_certificate), _remoteFingerprint, _controllerNonce, _targetNonce);
                _ = SendRequestProofAsync("proof|" + Convert.ToBase64String(TrustKey.Prove(_resumeKey, _transcript, "resume-request"))); return;
            }
            if (parts[0] == "accept")
            {
                if (parts.Length != 3 || _transcript == null || !HasRequest || !string.Equals(parts[1], _remoteDeviceId, StringComparison.Ordinal)) throw new InvalidDataException("Access approval proof is invalid.");
                var proof = Convert.FromBase64String(parts[2]);
                var resume = _resumeKey != null;
                var valid = resume ? TrustKey.Verify(_resumeKey, _transcript, "resume-accept", proof) : _codeKeys != null && ConstantTime.Equal(_codeKeys.TargetProof, proof);
                if (!valid && resume) { RejectIdentity(); return; }
                if (!valid) throw new InvalidDataException("O outro PC não provou que conhece o código. Confira o endereço e o código e tente de novo.");
                var trustKey = resume ? _resumeKey : _codeKeys.TrustKey;
                _codeKeys = null;
                _transport.SetInputDirection(true, false); _transport.MarkPaired(); _completed = true; PairingCompleted?.Invoke(CreatePin(_remoteDeviceId, _remoteFingerprint, _remoteName, trustKey, resume)); return;
            }
            Fail("Pedido de acesso negado.");
        }
        private void AnswerCodeChallenge(string[] parts)
        {
            var salt = Convert.FromBase64String(parts[4]); var targetPublic = Convert.FromBase64String(parts[5]);
            var client = CodePairing.CreateClient(_submittedCode);
            var secret = client.ComputeSecret(salt, targetPublic);
            _transcript = CodePairing.Transcript(_config.DeviceId, _remoteDeviceId, CertificateManager.Fingerprint(_certificate), _remoteFingerprint, _controllerNonce, _targetNonce,
                EncodeName(_config.DisplayName), parts[3], salt, client.PublicValue, targetPublic);
            var keys = _codeKeys = CodePairingKeys.Derive(secret, _transcript);
            _ = SendRequestProofAsync(CodePairing.ExchangeToken + "|" + Convert.ToBase64String(client.PublicValue) + "|" + Convert.ToBase64String(keys.ControllerProof));
        }
        private void RejectIdentity() { IdentityChanged?.Invoke(); Fail("A identidade da outra máquina mudou. O vínculo salvo foi mantido."); }
        private async Task SendRequestProofAsync(string payload)
        {
            try { await _transport.SendAsync(FrameType.PairingOffer, Encoding.UTF8.GetBytes(payload), _cts.Token).ConfigureAwait(false); }
            catch (Exception ex) { Fail(ex.Message); }
        }
        private async Task SendAcceptAsync(byte[] acceptProof)
        {
            try { await _transport.SendAsync(FrameType.PairingConfirm, Encoding.UTF8.GetBytes("accept|" + _config.DeviceId + "|" + Convert.ToBase64String(acceptProof)), _cts.Token).ConfigureAwait(false); }
            catch (Exception ex) { Fail(ex.Message); }
        }
        private async Task SendDenyAsync(string reason) { try { await _transport.SendAsync(FrameType.Error, Encoding.UTF8.GetBytes(reason), _cts.Token).ConfigureAwait(false); _transport.Disconnect(DeniedReason); } catch (Exception ex) { Fail(ex.Message); } }
        private PinRecord CreatePin(string deviceId, string fingerprint, string displayName, byte[] trustKey, bool recognized) { var material = Encoding.UTF8.GetBytes("winput-lan/access-v2|" + _config.DeviceId + "|" + deviceId + "|" + fingerprint); string digest; using (var sha = SHA256.Create()) digest = Convert.ToBase64String(sha.ComputeHash(material)); return new PinRecord { DeviceId = deviceId, CertificateFingerprint = fingerprint, TranscriptDigest = digest, CreatedUtc = DateTime.UtcNow, DisplayName = displayName, TrustKey = trustKey, Recognized = recognized }; }
        // The disconnection that follows must not report a second, less useful reason.
        private void Fail(string reason) { if (!_completed) PairingFailed?.Invoke(reason); _offerSent = false; _transcript = null; _transport.Disconnect("access request failed"); }
        private static void NewNonce(out byte[] value) { value = new byte[32]; using (var random = RandomNumberGenerator.Create()) random.GetBytes(value); }
        private static string EncodeName(string name) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(name ?? string.Empty)); }
        private static string DecodeName(string encoded)
        {
            string name; try { name = Encoding.UTF8.GetString(Convert.FromBase64String(encoded ?? string.Empty)); } catch { throw new InvalidDataException("Peer name is invalid."); }
            if (name.Length > 64 || name.IndexOfAny(new[] { '\r', '\n', '|' }) >= 0) throw new InvalidDataException("Peer name is invalid.");
            return name;
        }
    }
}
