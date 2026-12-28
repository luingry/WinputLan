using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using WinputLan.Core;
using WinputLan.Runtime;

namespace WinputLan.Loopback
{
    // Pairing and inbound connections over the real transport, both peers in this process on free loopback ports.
    internal static class PairingTests
    {
        public static async Task RunAsync(X509Certificate2 targetCert, X509Certificate2 controllerCert, X509Certificate2 otherCert)
        {
            using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60)))
            {
                await CodePairingSharesOneKeyAsync(targetCert, controllerCert, cts.Token).ConfigureAwait(false);
                await RelayedPairingIsRefusedAsync(targetCert, controllerCert, otherCert, cts.Token).ConfigureAwait(false);
                await TargetMustProveTheCodeAsync(targetCert, controllerCert, cts.Token).ConfigureAwait(false);
                await OlderPeersAreToldToUpdateAsync(targetCert, controllerCert, cts.Token).ConfigureAwait(false);
                await TrustedReconnectIgnoresCodeLimitAsync(targetCert, controllerCert, cts.Token).ConfigureAwait(false);
                await StalledPeersDoNotBlockAsync(targetCert, controllerCert, cts.Token).ConfigureAwait(false);
                await OneRequestAtATimeAsync(targetCert, controllerCert, otherCert, cts.Token).ConfigureAwait(false);
                await OwnAddressesAreRefusedAsync(targetCert, cts.Token).ConfigureAwait(false);
            }
            Console.WriteLine("PAIRING PASS: shared key, relay and unproven target refused, older peers told to update, trusted reconnect during code limit, stalled peers, single request, own addresses refused");
        }

        // An inbound side with the hub the app uses, and the events the app reacts to.
        private sealed class Host : IDisposable
        {
            private readonly CancellationTokenSource _stop = new CancellationTokenSource();
            private readonly Task _run;
            public readonly WinputConfig Config = NewConfig("target");
            public readonly InboundConnections Inbound;
            public readonly int Port = FreePort();
            public readonly List<AccessRequest> Requests = new List<AccessRequest>();
            public readonly List<PinRecord> Paired = new List<PinRecord>();
            public int Cancelled;
            public int Outdated;

            public Host(X509Certificate2 certificate, bool allowOwnAddresses = true, TimeSpan? deadline = null)
            {
                Inbound = new InboundConnections(Config, certificate, allowOwnAddresses, deadline ?? InboundConnections.DefaultProofDeadline);
                Inbound.AccessRequestReceived += request => { lock (Requests) Requests.Add(request); };
                Inbound.PairingCompleted += (record, address) => { lock (Paired) Paired.Add(record); };
                Inbound.PendingRequestCancelled += () => Interlocked.Increment(ref Cancelled);
                Inbound.OutdatedPeerRejected += () => Interlocked.Increment(ref Outdated);
                _run = Inbound.RunAsync(Port, _stop.Token);
            }

            public int RequestCount { get { lock (Requests) return Requests.Count; } }
            public AccessRequest LastRequest { get { lock (Requests) return Requests.Last(); } }
            public void Dispose() { _stop.Cancel(); Inbound.Dispose(); try { _run.Wait(3000); } catch (AggregateException) { } }
        }

        private sealed class Guest : IDisposable
        {
            public readonly PeerTransport Transport = new PeerTransport();
            public readonly PairingCoordinator Pairing;
            public readonly WinputConfig Config;
            private readonly X509Certificate2 _certificate;
            public readonly TaskCompletionSource<PinRecord> Paired = new TaskCompletionSource<PinRecord>();
            public readonly TaskCompletionSource<string> Failed = new TaskCompletionSource<string>();
            public bool IdentityChanged;
            public bool TrustRejected;

            public Guest(X509Certificate2 certificate, WinputConfig config = null)
            {
                _certificate = certificate; Config = config ?? NewConfig("controller");
                Pairing = new PairingCoordinator(Transport, Config, certificate, PairingRole.Controller);
                Pairing.PairingCompleted += record => Paired.TrySetResult(record);
                Pairing.PairingFailed += reason => Failed.TrySetResult(reason);
                Pairing.IdentityChanged += () => IdentityChanged = true;
                Pairing.TrustRejected += () => TrustRejected = true;
            }

            public async Task RequestAsync(string code, int port, CancellationToken token) { Pairing.StartRequest(code); await ConnectAsync(port, token).ConfigureAwait(false); }
            public async Task ResumeAsync(byte[] key, WinputConfig target, X509Certificate2 targetCert, int port, CancellationToken token) { Pairing.StartResume(key, target.DeviceId, CertificateManager.Fingerprint(targetCert)); await ConnectAsync(port, token).ConfigureAwait(false); }
            private async Task ConnectAsync(int port, CancellationToken token)
            {
                // The answer may arrive, and end the connection, before the connect call returns.
                try { await Transport.ConnectAsync("127.0.0.1", port, _certificate, null, true, token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
            }
            public void Dispose() { Pairing.Dispose(); Transport.Dispose(); }
        }

        private static async Task CodePairingSharesOneKeyAsync(X509Certificate2 targetCert, X509Certificate2 controllerCert, CancellationToken token)
        {
            using (var host = new Host(targetCert)) using (var guest = new Guest(controllerCert))
            {
                var code = host.Inbound.AccessCode;
                PeerTransport starting = null; host.Inbound.SessionStarting += transport => { if (transport.State == PeerConnectionState.Pairing) starting = transport; };
                var watch = Stopwatch.StartNew();
                await guest.RequestAsync(code, host.Port, token).ConfigureAwait(false);
                await Until(() => host.RequestCount == 1, "right code did not reach the user").ConfigureAwait(false);
                Console.WriteLine("PAIRING TIME: connection, key exchange on both sides and proof in {0} ms", watch.ElapsedMilliseconds);
                if (guest.Paired.Task.IsCompleted || guest.Transport.State == PeerConnectionState.Connected) throw new Exception("controller was connected before the user's approval");
                host.Inbound.AcceptPending(host.LastRequest);
                var record = await Result(guest.Paired.Task, "controller did not complete").ConfigureAwait(false);
                await Until(() => { lock (host.Paired) return host.Paired.Count == 1; }, "target did not complete").ConfigureAwait(false);
                if (starting == null || !ReferenceEquals(starting, host.Inbound.Session)) throw new Exception("the session was not announced before it was accepted");
                if (record.TrustKey == null || !record.TrustKey.SequenceEqual(host.Paired[0].TrustKey)) throw new Exception("both sides must derive the same trust key");
                if (host.Inbound.AccessCode == code) throw new Exception("an accepted code must be replaced");
                if (record.DisplayName != "target" || host.Paired[0].DisplayName != "controller") throw new Exception("names were not exchanged");
                // A peer that arrives during the session is served when it ends.
                using (var next = new Guest(controllerCert, guest.Config))
                {
                    var request = next.RequestAsync(host.Inbound.AccessCode, host.Port, token);
                    await Task.Delay(200, token).ConfigureAwait(false);
                    if (host.RequestCount != 1) throw new Exception("a second request appeared during a session");
                    guest.Transport.Disconnect("done");
                    await request.ConfigureAwait(false);
                    await Until(() => host.RequestCount == 2, "the target did not serve the next peer after the session").ConfigureAwait(false);
                    host.Inbound.DenyPending();
                    var reason = await Result(next.Failed.Task, "denied controller was not told").ConfigureAwait(false);
                    if (reason != "Pedido de acesso negado.") throw new Exception("denied request reported: " + reason);
                }
            }
        }

        // Someone between the two PCs has to present its own certificate, so forwarding every message is not enough.
        private static async Task RelayedPairingIsRefusedAsync(X509Certificate2 targetCert, X509Certificate2 controllerCert, X509Certificate2 relayCert, CancellationToken token)
        {
            using (var host = new Host(targetCert)) using (var guest = new Guest(controllerCert))
            using (var near = new PeerTransport()) using (var far = new PeerTransport())
            {
                near.FrameReceived += frame => { if (frame.Type != FrameType.Heartbeat) Forward(far, frame); };
                far.FrameReceived += frame => { if (frame.Type != FrameType.Heartbeat) Forward(near, frame); };
                await far.ConnectAsync("127.0.0.1", host.Port, relayCert, null, true, token).ConfigureAwait(false);
                var port = FreePort(); var listen = near.ListenOnceAsync(port, relayCert, null, true, token);
                await guest.RequestAsync(host.Inbound.AccessCode, port, token).ConfigureAwait(false);
                await Result(guest.Failed.Task, "relayed pairing did not fail").ConfigureAwait(false);
                if (host.RequestCount != 0 || guest.Paired.Task.IsCompleted) throw new Exception("a relayed pairing reached the user");
                near.Disconnect("done"); await Ended(listen).ConfigureAwait(false);
            }
        }

        private static async Task TargetMustProveTheCodeAsync(X509Certificate2 targetCert, X509Certificate2 controllerCert, CancellationToken token)
        {
            using (var guest = new Guest(controllerCert)) using (var fake = new PeerTransport())
            {
                var config = NewConfig("fake"); var server = CodePairing.CreateServer("AAAAAA");
                var name = Convert.ToBase64String(Encoding.UTF8.GetBytes("fake")); var proofs = 0;
                fake.FrameReceived += frame =>
                {
                    if (frame.Type != FrameType.PairingOffer) return;
                    var text = Encoding.UTF8.GetString(frame.Payload);
                    if (text.StartsWith("pair3|", StringComparison.Ordinal)) Send(fake, FrameType.PairingConfirm, "srp|" + config.DeviceId + "|" + Convert.ToBase64String(new byte[32]) + "|" + name + "|" + Convert.ToBase64String(server.Salt) + "|" + Convert.ToBase64String(server.PublicValue));
                    else { proofs++; Send(fake, FrameType.PairingConfirm, "accept|" + config.DeviceId + "|" + Convert.ToBase64String(new byte[32])); }
                };
                var port = FreePort(); var listen = fake.ListenOnceAsync(port, targetCert, null, true, token);
                await guest.RequestAsync("BBBBBB", port, token).ConfigureAwait(false);
                await Result(guest.Failed.Task, "unproven target was not refused").ConfigureAwait(false);
                if (proofs != 1 || guest.Paired.Task.IsCompleted || guest.Transport.AllowsInputSend) throw new Exception("controller trusted a target that did not prove the code");
                fake.Disconnect("done"); await Ended(listen).ConfigureAwait(false);
            }
            // A public value that would fix the shared secret ends the attempt before any proof is sent.
            using (var guest = new Guest(controllerCert)) using (var fake = new PeerTransport())
            {
                var proofs = 0;
                fake.FrameReceived += frame =>
                {
                    if (frame.Type != FrameType.PairingOffer) return;
                    if (Encoding.UTF8.GetString(frame.Payload).StartsWith("srp|", StringComparison.Ordinal)) { proofs++; return; }
                    Send(fake, FrameType.PairingConfirm, "srp|" + Guid.NewGuid().ToString("N") + "|" + Convert.ToBase64String(new byte[32]) + "|" + Convert.ToBase64String(Encoding.UTF8.GetBytes("fake")) + "|" + Convert.ToBase64String(new byte[16]) + "|" + Convert.ToBase64String(new byte[384]));
                };
                var port = FreePort(); var listen = fake.ListenOnceAsync(port, targetCert, null, true, token);
                await guest.RequestAsync("BBBBBB", port, token).ConfigureAwait(false);
                await Result(guest.Failed.Task, "invalid public value was not refused").ConfigureAwait(false);
                if (proofs != 0) throw new Exception("controller answered an invalid public value");
                fake.Disconnect("done"); await Ended(listen).ConfigureAwait(false);
            }
        }

        private static async Task OlderPeersAreToldToUpdateAsync(X509Certificate2 targetCert, X509Certificate2 controllerCert, CancellationToken token)
        {
            // Older controller, this target: refused with a reason, never answered with the old exchange.
            using (var host = new Host(targetCert)) using (var old = new PeerTransport())
            {
                var error = new TaskCompletionSource<string>(); var challenged = false;
                old.FrameReceived += frame => { if (frame.Type == FrameType.Error) error.TrySetResult(Encoding.UTF8.GetString(frame.Payload)); if (frame.Type == FrameType.PairingConfirm) challenged = true; };
                await old.ConnectAsync("127.0.0.1", host.Port, controllerCert, null, true, token).ConfigureAwait(false);
                Send(old, FrameType.PairingOffer, "offer|" + Guid.NewGuid().ToString("N") + "|" + Convert.ToBase64String(Encoding.UTF8.GetBytes("old")) + "|" + Convert.ToBase64String(new byte[32]));
                if (await Result(error.Task, "older controller got no answer").ConfigureAwait(false) != PairingCoordinator.OutdatedReason || challenged || host.Outdated != 1 || host.RequestCount != 0) throw new Exception("older controller was not turned away");
            }
            // This controller, older target: it closes the connection on an offer it does not know, or answers with its own challenge.
            foreach (var answersChallenge in new[] { false, true })
                using (var guest = new Guest(controllerCert)) using (var old = new PeerTransport())
                {
                    var proofs = 0;
                    old.FrameReceived += frame =>
                    {
                        if (frame.Type != FrameType.PairingOffer) return;
                        if (!Encoding.UTF8.GetString(frame.Payload).StartsWith("pair3|", StringComparison.Ordinal)) { proofs++; return; }
                        if (!answersChallenge) old.Disconnect("access request failed");
                        else Send(old, FrameType.PairingConfirm, "challenge|" + Guid.NewGuid().ToString("N") + "|" + Convert.ToBase64String(new byte[32]) + "|" + Convert.ToBase64String(Encoding.UTF8.GetBytes("old")));
                    };
                    var port = FreePort(); var listen = old.ListenOnceAsync(port, targetCert, null, true, token);
                    await guest.RequestAsync("AAAAAA", port, token).ConfigureAwait(false);
                    var reason = await Result(guest.Failed.Task, "older target was not reported").ConfigureAwait(false);
                    if (reason != PairingCoordinator.OutdatedPeerMessage || proofs != 0) throw new Exception("older target reported: " + reason);
                    old.Disconnect("done"); await Ended(listen).ConfigureAwait(false);
                }
        }

        private static async Task TrustedReconnectIgnoresCodeLimitAsync(X509Certificate2 targetCert, X509Certificate2 controllerCert, CancellationToken token)
        {
            using (var host = new Host(targetCert))
            {
                var known = NewConfig("known"); var key = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray(); var fingerprint = CertificateManager.Fingerprint(controllerCert);
                host.Inbound.TrustLookup = (id, observed) => id == known.DeviceId && string.Equals(observed, fingerprint, StringComparison.OrdinalIgnoreCase) ? key : null;
                var wrong = host.Inbound.AccessCode[0] == 'A' ? "B" + host.Inbound.AccessCode.Substring(1) : "A" + host.Inbound.AccessCode.Substring(1);
                for (var i = 0; i < AttemptLimiter.MaxFailures; i++)
                    using (var guest = new Guest(controllerCert))
                    {
                        await guest.RequestAsync(wrong, host.Port, token).ConfigureAwait(false);
                        if (await Result(guest.Failed.Task, "wrong code was not refused").ConfigureAwait(false) != "Pedido de acesso negado.") throw new Exception("wrong code got another answer");
                    }
                using (var guest = new Guest(controllerCert))
                {
                    // Even the right code waits now, and is told so.
                    await guest.RequestAsync(host.Inbound.AccessCode, host.Port, token).ConfigureAwait(false);
                    var reason = await Result(guest.Failed.Task, "limited address got no answer").ConfigureAwait(false);
                    if (!reason.Contains("Aguarde 30 segundos") || host.RequestCount != 0) throw new Exception("limited address was told: " + reason);
                }
                using (var guest = new Guest(controllerCert, known))
                {
                    await guest.ResumeAsync(key, host.Config, targetCert, host.Port, token).ConfigureAwait(false);
                    await Until(() => host.RequestCount == 1, "trusted reconnect was held by the code limit").ConfigureAwait(false);
                    if (!host.LastRequest.Recognized) throw new Exception("trusted reconnect was not recognized");
                    host.Inbound.AcceptPending(host.LastRequest);
                    await Result(guest.Paired.Task, "trusted reconnect did not complete").ConfigureAwait(false);
                }
            }
            // A target whose identity is not the stored one: warned about, key untouched, nothing proved to it.
            using (var host = new Host(targetCert)) using (var guest = new Guest(controllerCert))
            {
                host.Inbound.TrustLookup = (id, observed) => new byte[32];
                await guest.ResumeAsync(new byte[32], host.Config, controllerCert, host.Port, token).ConfigureAwait(false);
                await Result(guest.Failed.Task, "changed identity did not end the attempt").ConfigureAwait(false);
                if (!guest.IdentityChanged || guest.TrustRejected || host.RequestCount != 0) throw new Exception("changed identity was not reported as such");
            }
        }

        private static async Task StalledPeersDoNotBlockAsync(X509Certificate2 targetCert, X509Certificate2 controllerCert, CancellationToken token)
        {
            using (var host = new Host(targetCert, true, TimeSpan.FromSeconds(2)))
            {
                var stalled = new List<TcpClient>();
                try
                {
                    for (var i = 0; i < 6; i++)
                    {
                        var client = new TcpClient(new IPEndPoint(IPAddress.Parse("127.0.0.2"), 0));
                        stalled.Add(client);
                        await client.ConnectAsync("127.0.0.1", host.Port).ConfigureAwait(false);
                    }
                    await Until(() => host.Inbound.ConnectionCount > 0, "stalled peers were not admitted").ConfigureAwait(false);
                    await Task.Delay(200, token).ConfigureAwait(false);
                    if (host.Inbound.ConnectionCount != InboundConnections.MaxPerAddress) throw new Exception("one address holds " + host.Inbound.ConnectionCount + " connections");
                    using (var guest = new Guest(controllerCert)) using (var silent = new PeerTransport())
                    {
                        // This one finishes TLS and then says nothing.
                        await silent.ConnectAsync("127.0.0.1", host.Port, controllerCert, null, true, token).ConfigureAwait(false);
                        await guest.RequestAsync(host.Inbound.AccessCode, host.Port, token).ConfigureAwait(false);
                        await Until(() => host.RequestCount == 1, "a stalled peer kept another one out").ConfigureAwait(false);
                        await Until(() => host.Inbound.ConnectionCount == 1, "stalled peers outlived the deadline").ConfigureAwait(false);
                        // The user may take longer than the deadline to answer.
                        await Task.Delay(500, token).ConfigureAwait(false);
                        host.Inbound.AcceptPending(host.LastRequest);
                        await Result(guest.Paired.Task, "request did not survive the user's delay").ConfigureAwait(false);
                    }
                }
                finally { foreach (var client in stalled) client.Close(); }
            }
        }

        private static async Task OneRequestAtATimeAsync(X509Certificate2 targetCert, X509Certificate2 controllerCert, X509Certificate2 otherCert, CancellationToken token)
        {
            using (var host = new Host(targetCert)) using (var first = new Guest(controllerCert)) using (var second = new Guest(otherCert))
            {
                await first.RequestAsync(host.Inbound.AccessCode, host.Port, token).ConfigureAwait(false);
                await Until(() => host.RequestCount == 1, "first request missing").ConfigureAwait(false);
                await second.RequestAsync(host.Inbound.AccessCode, host.Port, token).ConfigureAwait(false);
                var reason = await Result(second.Failed.Task, "second machine got no answer").ConfigureAwait(false);
                if (!reason.Contains("outro pedido") || host.RequestCount != 1) throw new Exception("second machine was told: " + reason);
                // The same machine asking again replaces its own request; the one shown before can no longer be accepted.
                var shown = host.LastRequest;
                using (var again = new Guest(controllerCert, first.Config))
                {
                    await again.RequestAsync(host.Inbound.AccessCode, host.Port, token).ConfigureAwait(false);
                    await Until(() => host.RequestCount == 2, "repeated request missing").ConfigureAwait(false);
                    if (host.Cancelled != 1) throw new Exception("the replaced request was not withdrawn from the user");
                    try { host.Inbound.AcceptPending(shown); throw new Exception("a replaced request was accepted"); } catch (InvalidOperationException) { }
                    host.Inbound.AcceptPending(host.LastRequest);
                    await Result(again.Paired.Task, "repeated request did not complete").ConfigureAwait(false);
                }
            }
        }

        private static async Task OwnAddressesAreRefusedAsync(X509Certificate2 targetCert, CancellationToken token)
        {
            using (var host = new Host(targetCert, false)) using (var client = new TcpClient())
            {
                await client.ConnectAsync("127.0.0.1", host.Port).ConfigureAwait(false);
                var closed = client.GetStream().ReadAsync(new byte[1], 0, 1);
                if (await Task.WhenAny(closed, Task.Delay(3000, token)).ConfigureAwait(false) != closed) throw new Exception("a connection from this PC was kept open");
                var read = 0; try { read = await closed.ConfigureAwait(false); } catch (IOException) { }
                if (read != 0 || host.Inbound.ConnectionCount != 0) throw new Exception("a connection from this PC was admitted");
            }
        }

        private static void Send(PeerTransport transport, FrameType type, string payload) { Forward(transport, new Frame(type, 0, Encoding.UTF8.GetBytes(payload))); }
        private static void Forward(PeerTransport transport, Frame frame) { _ = Task.Run(async () => { try { await transport.SendAsync(frame.Type, frame.Payload, CancellationToken.None).ConfigureAwait(false); } catch (Exception) { } }); }
        private static async Task Ended(Task task) { try { await task.ConfigureAwait(false); } catch (IOException) { } catch (OperationCanceledException) { } }
        private static async Task<T> Result<T>(Task<T> task, string message) { if (await Task.WhenAny(task, Task.Delay(5000)).ConfigureAwait(false) != task) throw new TimeoutException(message); return await task.ConfigureAwait(false); }
        private static async Task Until(Func<bool> condition, string message) { var watch = Stopwatch.StartNew(); while (!condition()) { if (watch.ElapsedMilliseconds > 5000) throw new TimeoutException(message); await Task.Delay(10).ConfigureAwait(false); } }
        private static WinputConfig NewConfig(string name) { var config = WinputConfig.CreateDefault(); config.DeviceId = Guid.NewGuid().ToString("N"); config.DisplayName = name; return config; }
        private static int FreePort() { var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start(); try { return ((IPEndPoint)listener.LocalEndpoint).Port; } finally { listener.Stop(); } }
    }
}
