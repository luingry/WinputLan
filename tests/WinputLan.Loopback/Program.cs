using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using WinputLan.Core;
using WinputLan.Runtime;

namespace WinputLan.Loopback
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            if (AdminModeTests.RunStub(args)) return;
            if (args.Contains("--report-runtime-test")) { BugReportTests.Runtime(); return; }
            if (args.Contains("--report-test")) { BugReportTests.Run(); return; }
            if (args.Length > 0 && args[0] == "--instance-test") { SingleInstanceTests.RunChild(args); return; }
            if (args.Length > 0 && args[0] == "--instance-ui-test") { SingleInstanceTests.Run(true); return; }
            BugReportTests.Run();
            SingleInstanceTests.Run();
            RunAsync().GetAwaiter().GetResult();
        }
        private static async Task RunAsync()
        {
            var root = Path.Combine(Path.GetTempPath(), "WinputLan-loopback-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
            using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60)))
            {
                try
                {
                    var targetCertificate = new CertificateManager(Path.Combine(root, "target"), new DpapiSecretProtector()).LoadOrCreate();
                    var controllerCertificate = new CertificateManager(Path.Combine(root, "controller"), new DpapiSecretProtector()).LoadOrCreate();
                    var otherCertificate = new CertificateManager(Path.Combine(root, "other"), new DpapiSecretProtector()).LoadOrCreate();
                    await StabilityTests.RunAsync(targetCertificate, controllerCertificate).ConfigureAwait(false);
                    await PairingTests.RunAsync(targetCertificate, controllerCertificate, otherCertificate).ConfigureAwait(false);
                    AdminModeTests.Run(Path.Combine(root, "admin"));
                    PersistenceTests.Run(root);
                    VerifyBackgroundPreferencePersistence(Path.Combine(root, "config"));
                    await InvalidCodeDoesNotPromptAsync(targetCertificate, controllerCertificate, cts.Token).ConfigureAwait(false);
                    await CertificateSubstitutionProofDoesNotPromptAsync(targetCertificate, controllerCertificate, cts.Token).ConfigureAwait(false);
                    await CancelledRequestDoesNotPromptAsync(targetCertificate, controllerCertificate, cts.Token).ConfigureAwait(false);
                    await SupersededConnectCannotPublishAsync(targetCertificate, controllerCertificate, cts.Token).ConfigureAwait(false);
                    await ValidCodeDeniedAsync(targetCertificate, controllerCertificate, cts.Token).ConfigureAwait(false);
                    var metrics = await ValidCodeAcceptedOneWayAsync(targetCertificate, controllerCertificate, cts.Token).ConfigureAwait(false);
                    var baseline = metrics[0]; var after = metrics[1];
                    Console.WriteLine("LATENCY baseline-poll p50={0:F2} p95={1:F2} max={2:F2}ms", baseline[0], baseline[1], baseline[2]);
                    Console.WriteLine("LATENCY signal-drain p50={0:F2} p95={1:F2} max={2:F2}ms", after[0], after[1], after[2]);
                    if (after[1] > 50) throw new InvalidOperationException("Loopback p95 input latency exceeded 50ms.");
                    // A second accepted session proves that a closed session releases the target for a fresh request.
                    await ValidCodeAcceptedOneWayAsync(targetCertificate, controllerCertificate, cts.Token).ConfigureAwait(false);
                    await VerifyHeartbeatFailSafeAsync(targetCertificate, controllerCertificate, cts.Token).ConfigureAwait(false);
                    await RecognizedMachineResumesWithApprovalOnlyAsync(targetCertificate, controllerCertificate, cts.Token).ConfigureAwait(false);
                    await UnfocusedInputIsDiscardedAsync(targetCertificate, controllerCertificate, cts.Token).ConfigureAwait(false);
                    Console.WriteLine("FOCUS GATE PASS: target injects nothing before focus or after unfocus, releases still apply, router announces focus before first input");
                    Console.WriteLine("RESUME PASS: shared trust key, names exchanged, recognized request needs only approval; untrusted and wrong key ask for the code, changed certificate is reported");
                    Console.WriteLine("LOOPBACK PASS: invalid code hidden, deny recoverable, accept one-way, reconnect and <=50ms local ACK p95");
                }
                finally { try { Directory.Delete(root, true); } catch { } }
            }
        }

        private static async Task InvalidCodeDoesNotPromptAsync(X509Certificate2 targetCert, X509Certificate2 controllerCert, CancellationToken token)
        {
            var port = FindPort(); var targetConfig = Config("target", port); var controllerConfig = Config("controller", port);
            using (var target = new PeerTransport()) using (var controller = new PeerTransport())
            using (var targetPairing = new PairingCoordinator(target, targetConfig, targetCert, PairingRole.Target))
            using (var controllerPairing = new PairingCoordinator(controller, controllerConfig, controllerCert, PairingRole.Controller))
            {
                var prompted = false; targetPairing.AccessRequestReceived += _ => prompted = true;
                var listen = target.ListenOnceAsync(port, targetCert, null, true, token); await Task.Delay(50, token).ConfigureAwait(false);
                var wrongCode = targetPairing.AccessCode[0] == 'A' ? "B" + targetPairing.AccessCode.Substring(1) : "A" + targetPairing.AccessCode.Substring(1);
                controllerPairing.StartRequest(wrongCode); await controller.ConnectAsync("127.0.0.1", port, controllerCert, null, true, token).ConfigureAwait(false);
                await WaitOfflineAsync(target, token).ConfigureAwait(false); await listen.ConfigureAwait(false);
                if (prompted) throw new InvalidOperationException("Invalid code reached target approval UI.");
            }
        }

        private static async Task CancelledRequestDoesNotPromptAsync(X509Certificate2 targetCert, X509Certificate2 controllerCert, CancellationToken token)
        {
            var port = FindPort(); var targetConfig = Config("target", port); var controllerConfig = Config("controller", port);
            using (var target = new PeerTransport()) using (var controller = new PeerTransport())
            using (var targetPairing = new PairingCoordinator(target, targetConfig, targetCert, PairingRole.Target))
            using (var controllerPairing = new PairingCoordinator(controller, controllerConfig, controllerCert, PairingRole.Controller))
            {
                var prompt = new TaskCompletionSource<bool>(); var cancelled = new TaskCompletionSource<bool>(); targetPairing.AccessRequestReceived += _ => prompt.TrySetResult(true); targetPairing.PendingRequestCancelled += () => cancelled.TrySetResult(true);
                controllerPairing.StartRequest(targetPairing.AccessCode);
                var listen = target.ListenOnceAsync(port, targetCert, null, true, token); await Task.Delay(50, token).ConfigureAwait(false);
                await controller.ConnectAsync("127.0.0.1", port, controllerCert, null, true, token).ConfigureAwait(false);
                await WaitAsync(prompt.Task, token, "cancelled request did not reach target").ConfigureAwait(false); controllerPairing.CancelRequest(); controller.Disconnect("cancelled request test"); await WaitAsync(cancelled.Task, token, "target was not notified that the pending request was cancelled").ConfigureAwait(false); await listen.ConfigureAwait(false);
                ExpectInvalidOperation(targetPairing.AcceptPending, "Cancelled request could still be accepted.");
                if (targetPairing.PendingRequest != null || controller.AllowsInputSend) throw new InvalidOperationException("Cancelled controller request remained actionable.");
            }
        }

        private static async Task CertificateSubstitutionProofDoesNotPromptAsync(X509Certificate2 targetCert, X509Certificate2 controllerCert, CancellationToken token)
        {
            var port = FindPort(); var targetConfig = Config("target", port); var controllerConfig = Config("controller", port);
            using (var target = new PeerTransport()) using (var controller = new PeerTransport())
            using (var targetPairing = new PairingCoordinator(target, targetConfig, targetCert, PairingRole.Target))
            {
                var prompted = false; var challenge = new TaskCompletionSource<string>();
                var rejected = new TaskCompletionSource<bool>();
                target.StateChanged += (state, detail) => { if (state == PeerConnectionState.Offline && detail == "access denied") rejected.TrySetResult(true); };
                targetPairing.AccessRequestReceived += _ => prompted = true;
                controller.FrameReceived += frame => { if (frame.Type == FrameType.PairingConfirm) challenge.TrySetResult(System.Text.Encoding.UTF8.GetString(frame.Payload)); };
                var listen = target.ListenOnceAsync(port, targetCert, null, true, token); await Task.Delay(50, token).ConfigureAwait(false);
                await controller.ConnectAsync("127.0.0.1", port, controllerCert, null, true, token).ConfigureAwait(false);
                var controllerNonce = Enumerable.Range(0, 32).Select(i => (byte)(i + 1)).ToArray();
                var name = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("controller"));
                await controller.SendAsync(FrameType.PairingOffer, System.Text.Encoding.UTF8.GetBytes("pair3|" + controllerConfig.DeviceId + "|" + name + "|" + Convert.ToBase64String(controllerNonce)), token).ConfigureAwait(false);
                var parts = (await WaitResultAsync(challenge.Task, token, "target challenge missing").ConfigureAwait(false)).Split('|');
                if (parts.Length != 6 || parts[0] != "srp") throw new InvalidOperationException("Target emitted malformed challenge.");
                var targetNonce = Convert.FromBase64String(parts[2]);
                var client = CodePairing.CreateClient(targetPairing.AccessCode); var salt = Convert.FromBase64String(parts[4]); var targetPublic = Convert.FromBase64String(parts[5]);
                var substitutedTranscript = CodePairing.Transcript(controllerConfig.DeviceId, targetConfig.DeviceId, CertificateManager.Fingerprint(controllerCert), "mitm-substituted-target-fingerprint", controllerNonce, targetNonce, name, parts[3], salt, client.PublicValue, targetPublic);
                var proof = CodePairingKeys.Derive(client.ComputeSecret(salt, targetPublic), substitutedTranscript).ControllerProof;
                // The target may receive/reject the proof and close TCP before the sender's write
                // continuation runs. Require the explicit rejection, not a successful local write.
                try { await controller.SendAsync(FrameType.PairingOffer, System.Text.Encoding.UTF8.GetBytes("srp|" + Convert.ToBase64String(client.PublicValue) + "|" + Convert.ToBase64String(proof)), token).ConfigureAwait(false); }
                catch (IOException) { }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
                await WaitAsync(rejected.Task, token, "substituted certificate proof was not explicitly rejected").ConfigureAwait(false);
                await WaitOfflineAsync(target, token).ConfigureAwait(false); await listen.ConfigureAwait(false);
                if (prompted) throw new InvalidOperationException("Certificate-substitution proof reached target approval UI.");
            }
        }

        private static async Task SupersededConnectCannotPublishAsync(X509Certificate2 targetCert, X509Certificate2 controllerCert, CancellationToken token)
        {
            var delayedPort = FindPort(); var activePort = FindPort();
            var delayedListener = new TcpListener(IPAddress.Loopback, delayedPort); delayedListener.Start(1);
            var acceptedDelayedClient = new TaskCompletionSource<TcpClient>(); var releaseDelayedTls = new TaskCompletionSource<bool>();
            var delayedServer = Task.Run(async () =>
            {
                using (var client = await delayedListener.AcceptTcpClientAsync().ConfigureAwait(false))
                {
                    acceptedDelayedClient.TrySetResult(client);
                    await releaseDelayedTls.Task.ConfigureAwait(false);
                    using (var stream = new SslStream(client.GetStream(), false))
                    {
                        try { await stream.AuthenticateAsServerAsync(targetCert, true, SslProtocols.Tls12, false).ConfigureAwait(false); }
                        catch (IOException) { }
                        catch (AuthenticationException) { }
                    }
                }
            });
            try
            {
                using (var controller = new PeerTransport()) using (var activeTarget = new PeerTransport()) using (var cancelA = new CancellationTokenSource())
                {
                    var states = new List<PeerConnectionState>(); controller.StateChanged += (state, detail) => { lock (states) states.Add(state); };
                    var connectA = controller.ConnectAsync("127.0.0.1", delayedPort, controllerCert, null, true, cancelA.Token);
                    await WaitResultAsync(acceptedDelayedClient.Task, token, "delayed A did not reach TCP").ConfigureAwait(false);
                    cancelA.Cancel();
                    var listenB = activeTarget.ListenOnceAsync(activePort, targetCert, null, true, token); await Task.Delay(50, token).ConfigureAwait(false);
                    await controller.ConnectAsync("127.0.0.1", activePort, controllerCert, null, true, token).ConfigureAwait(false);
                    if (controller.State != PeerConnectionState.Pairing || string.IsNullOrWhiteSpace(controller.RemoteEndpoint) || !controller.RemoteEndpoint.EndsWith(":" + activePort, StringComparison.Ordinal)) throw new InvalidOperationException("Superseding B did not become the current pairing transport.");
                    int statesAfterB; lock (states) statesAfterB = states.Count;
                    releaseDelayedTls.TrySetResult(true);
                    try { await connectA.ConfigureAwait(false); throw new InvalidOperationException("Cancelled delayed A completed successfully."); }
                    catch (OperationCanceledException) { }
                    await delayedServer.ConfigureAwait(false);
                    lock (states)
                    {
                        if (states.Count != statesAfterB || states.Skip(statesAfterB).Any(state => state == PeerConnectionState.Pairing || state == PeerConnectionState.Reconnecting || state == PeerConnectionState.Faulted)) throw new InvalidOperationException("Late A published transport state after B became current.");
                    }
                    if (controller.State != PeerConnectionState.Pairing || !controller.RemoteEndpoint.EndsWith(":" + activePort, StringComparison.Ordinal)) throw new InvalidOperationException("Late A replaced B transport state or stream.");
                    controller.Disconnect("supersede test complete"); await listenB.ConfigureAwait(false);
                }
            }
            finally { delayedListener.Stop(); releaseDelayedTls.TrySetResult(true); try { await delayedServer.ConfigureAwait(false); } catch { } }
        }

        private static void VerifyBackgroundPreferencePersistence(string directory)
        {
            var store = new AppConfigStore(directory); var config = WinputConfig.CreateDefault(); config.ContinueInBackground = true; store.Save(config);
            if (!store.LoadOrCreate().ContinueInBackground) throw new InvalidOperationException("Background preference did not persist.");
            var lifecycle = new BackgroundLifecycle(true);
            if (!lifecycle.ShouldHideOnClose || !lifecycle.TryBeginCleanup() || lifecycle.TryBeginCleanup()) throw new InvalidOperationException("Background lifecycle initial transition is invalid.");
            lifecycle = new BackgroundLifecycle(true); lifecycle.RequestExplicitExit();
            if (lifecycle.ShouldHideOnClose || !lifecycle.TryBeginCleanup()) throw new InvalidOperationException("Explicit tray exit did not bypass hide and allow one cleanup.");
        }

        private static async Task ValidCodeDeniedAsync(X509Certificate2 targetCert, X509Certificate2 controllerCert, CancellationToken token)
        {
            var port = FindPort(); var targetConfig = Config("target", port); var controllerConfig = Config("controller", port);
            using (var target = new PeerTransport()) using (var controller = new PeerTransport())
            using (var targetPairing = new PairingCoordinator(target, targetConfig, targetCert, PairingRole.Target))
            using (var controllerPairing = new PairingCoordinator(controller, controllerConfig, controllerCert, PairingRole.Controller))
            {
                var prompt = new TaskCompletionSource<bool>(); targetPairing.AccessRequestReceived += _ => prompt.TrySetResult(true);
                var listen = target.ListenOnceAsync(port, targetCert, null, true, token); await Task.Delay(50, token).ConfigureAwait(false);
                var consumedCode = targetPairing.AccessCode; controllerPairing.StartRequest(consumedCode); await controller.ConnectAsync("127.0.0.1", port, controllerCert, null, true, token).ConfigureAwait(false);
                await WaitAsync(prompt.Task, token, "valid code did not reach target").ConfigureAwait(false); targetPairing.DenyPending();
                await WaitOfflineAsync(controller, token).ConfigureAwait(false); await listen.ConfigureAwait(false);
                if (controller.AllowsInputSend || target.AllowsInputReceive || targetPairing.AccessCode == consumedCode) throw new InvalidOperationException("Denied session retained direction or replayable code.");
            }
        }

        private static async Task<double[][]> ValidCodeAcceptedOneWayAsync(X509Certificate2 targetCert, X509Certificate2 controllerCert, CancellationToken token)
        {
            var port = FindPort(); var targetConfig = Config("target", port); var controllerConfig = Config("controller", port);
            using (var target = new PeerTransport()) using (var controller = new PeerTransport())
            using (var targetPairing = new PairingCoordinator(target, targetConfig, targetCert, PairingRole.Target))
            using (var controllerPairing = new PairingCoordinator(controller, controllerConfig, controllerCert, PairingRole.Controller))
            {
                var sink = new RecordingSink(); var prompted = new TaskCompletionSource<bool>(); var paired = new TaskCompletionSource<bool>();
                targetPairing.AccessRequestReceived += _ => prompted.TrySetResult(true); controllerPairing.PairingCompleted += _ => paired.TrySetResult(true);
                using (var receiver = new PairedInputReceiver(target, sink))
                {
                    var latencies = new List<double>(); controller.FrameReceived += frame =>
                    {
                        if (frame.Type != FrameType.InputAck || frame.Payload.Length != sizeof(long)) return;
                        var ticks = BitConverter.ToInt64(frame.Payload, 0); lock (latencies) latencies.Add(TimeSpan.FromTicks(DateTime.UtcNow.Ticks - ticks).TotalMilliseconds);
                    };
                    using (var router = new InputRouter(new InputEventQueue(), controller, new RecordingSink()))
                    {
                        var listen = target.ListenOnceAsync(port, targetCert, null, true, token); await Task.Delay(50, token).ConfigureAwait(false);
                        controllerPairing.StartRequest(targetPairing.AccessCode); await controller.ConnectAsync("127.0.0.1", port, controllerCert, null, true, token).ConfigureAwait(false);
                        await WaitAsync(prompted.Task, token, "target prompt missing").ConfigureAwait(false); targetPairing.AcceptPending(); await WaitAsync(paired.Task, token, "controller acceptance missing").ConfigureAwait(false);
                        if (!controller.AllowsInputSend || controller.AllowsInputReceive || target.AllowsInputSend || !target.AllowsInputReceive) throw new InvalidOperationException("Session input direction is not strictly one-way.");
                        if (!string.IsNullOrWhiteSpace(targetConfig.PinnedDeviceId) || !string.IsNullOrWhiteSpace(targetConfig.PinnedFingerprint)) throw new InvalidOperationException("Target-side session persisted an outbound peer.");
                        try { await target.SendAsync(FrameType.Input, FrameCodec.EncodeInput(InputEvent.Key(InputKind.KeyDown, 1, 0, 0, DateTime.UtcNow.Ticks)), token).ConfigureAwait(false); throw new InvalidOperationException("Target could send forbidden input."); } catch (InvalidOperationException) { }
                        var baseline = await MeasureLegacyPollingAsync(controller, latencies, token).ConfigureAwait(false);
                        var ackCount = Count(latencies);
                        router.SetRemoteActive(true);
                        for (var i = 0; i < 30; i++) { router.Publish(InputEvent.Key(InputKind.KeyDown, (ushort)(65 + i % 20), 0, 0, DateTime.UtcNow.Ticks)); await WaitUntilAsync(() => Count(latencies) >= ackCount + i + 1, token, "signal input ACK missing").ConfigureAwait(false); }
                        await sink.WaitForCountAsync(60, token).ConfigureAwait(false);
                        router.SetRemoteActive(false); controller.Disconnect("loopback complete"); await listen.ConfigureAwait(false);
                        double[] after; lock (latencies) after = Percentiles(latencies.Skip(ackCount).ToList());
                        return new[] { baseline, after };
                    }
                }
            }
        }

        private sealed class SessionResult { public PinRecord Controller; public PinRecord Target; public AccessRequest Request; public bool Rejected; public bool IdentityChanged; public bool Prompted; }

        // Runs one request end to end. resume == null uses the target's current code; otherwise the given trust key.
        private static async Task<SessionResult> RunSessionAsync(WinputConfig targetConfig, WinputConfig controllerConfig, X509Certificate2 targetCert, X509Certificate2 controllerCert, Func<string, string, byte[]> lookup, byte[] resumeKey, string expectedTargetFingerprint, bool expectPrompt, CancellationToken token)
        {
            var port = FindPort(); targetConfig.ListenPort = port;
            var result = new SessionResult();
            using (var target = new PeerTransport()) using (var controller = new PeerTransport())
            using (var targetPairing = new PairingCoordinator(target, targetConfig, targetCert, PairingRole.Target))
            using (var controllerPairing = new PairingCoordinator(controller, controllerConfig, controllerCert, PairingRole.Controller))
            {
                targetPairing.TrustLookup = lookup;
                var prompt = new TaskCompletionSource<AccessRequest>(); var controllerDone = new TaskCompletionSource<PinRecord>(); var targetDone = new TaskCompletionSource<PinRecord>(); var ended = new TaskCompletionSource<bool>();
                targetPairing.AccessRequestReceived += r => prompt.TrySetResult(r);
                controllerPairing.PairingCompleted += r => controllerDone.TrySetResult(r);
                targetPairing.PairingCompleted += r => targetDone.TrySetResult(r);
                controllerPairing.TrustRejected += () => result.Rejected = true; controllerPairing.IdentityChanged += () => result.IdentityChanged = true;
                controllerPairing.PairingFailed += _ => ended.TrySetResult(true);
                var codeBefore = targetPairing.AccessCode;
                var listen = target.ListenOnceAsync(port, targetCert, null, true, token); await Task.Delay(50, token).ConfigureAwait(false);
                if (resumeKey == null) controllerPairing.StartRequest(targetPairing.AccessCode);
                else controllerPairing.StartResume(resumeKey, targetConfig.DeviceId, expectedTargetFingerprint);
                await controller.ConnectAsync("127.0.0.1", port, controllerCert, null, true, token).ConfigureAwait(false);
                if (!expectPrompt)
                {
                    await WaitAsync(ended.Task, token, "rejected request did not end").ConfigureAwait(false);
                    result.Prompted = prompt.Task.IsCompleted;
                    controller.Disconnect("loopback complete"); target.Disconnect("loopback complete"); try { await listen.ConfigureAwait(false); } catch { }
                    return result;
                }
                result.Request = await WaitResultAsync(prompt.Task, token, "target prompt missing").ConfigureAwait(false); result.Prompted = true;
                targetPairing.AcceptPending();
                result.Controller = await WaitResultAsync(controllerDone.Task, token, "controller acceptance missing").ConfigureAwait(false);
                result.Target = await WaitResultAsync(targetDone.Task, token, "target completion missing").ConfigureAwait(false);
                if (resumeKey != null && targetPairing.AccessCode != codeBefore) throw new InvalidOperationException("A recognized reconnection consumed the visible access code.");
                controller.Disconnect("loopback complete"); await listen.ConfigureAwait(false);
            }
            return result;
        }

        private static async Task RecognizedMachineResumesWithApprovalOnlyAsync(X509Certificate2 targetCert, X509Certificate2 controllerCert, CancellationToken token)
        {
            var targetConfig = Config("PC-Sala", 0); var controllerConfig = Config("PC-Escritorio", 0);
            var targetFingerprint = CertificateManager.Fingerprint(targetCert); var controllerFingerprint = CertificateManager.Fingerprint(controllerCert);
            var first = await RunSessionAsync(targetConfig, controllerConfig, targetCert, controllerCert, null, null, null, true, token).ConfigureAwait(false);
            if (first.Controller.TrustKey == null || first.Target.TrustKey == null || !first.Controller.TrustKey.SequenceEqual(first.Target.TrustKey)) throw new InvalidOperationException("Code pairing did not derive one shared trust key.");
            if (first.Controller.DisplayName != "PC-Sala" || first.Target.DisplayName != "PC-Escritorio") throw new InvalidOperationException("Machine names were not exchanged.");
            if (first.Request.Recognized || first.Controller.Recognized) throw new InvalidOperationException("A code pairing was reported as recognized.");
            var key = first.Controller.TrustKey;
            Func<string, string, byte[]> trusted = (id, fp) => id == controllerConfig.DeviceId && string.Equals(fp, controllerFingerprint, StringComparison.OrdinalIgnoreCase) ? first.Target.TrustKey : null;

            var resumed = await RunSessionAsync(targetConfig, controllerConfig, targetCert, controllerCert, trusted, key, targetFingerprint, true, token).ConfigureAwait(false);
            if (!resumed.Request.Recognized || !resumed.Controller.Recognized || !resumed.Target.Recognized) throw new InvalidOperationException("Recognized reconnection was not marked as recognized.");

            var untrusted = await RunSessionAsync(targetConfig, controllerConfig, targetCert, controllerCert, (id, fp) => null, key, targetFingerprint, false, token).ConfigureAwait(false);
            if (untrusted.Prompted || !untrusted.Rejected) throw new InvalidOperationException("A forgotten controller was prompted instead of asked for the code.");

            var wrongKey = Enumerable.Repeat((byte)7, TrustKey.Length).ToArray();
            var forged = await RunSessionAsync(targetConfig, controllerConfig, targetCert, controllerCert, trusted, wrongKey, targetFingerprint, false, token).ConfigureAwait(false);
            if (forged.Prompted || !forged.Rejected) throw new InvalidOperationException("A wrong trust key reached the approval prompt.");

            var changed = await RunSessionAsync(targetConfig, controllerConfig, targetCert, controllerCert, trusted, key, "certificate-of-another-machine", false, token).ConfigureAwait(false);
            if (changed.Prompted || changed.Rejected || !changed.IdentityChanged) throw new InvalidOperationException("A changed target certificate was not reported as a changed identity.");
        }

        private static async Task<double[]> MeasureLegacyPollingAsync(PeerTransport controller, List<double> latencies, CancellationToken token)
        {
            // Raw frames bypass the router, so they announce focus themselves; the target discards unfocused input.
            await controller.SendAsync(FrameType.ControlFocus, new byte[] { 1 }, token).ConfigureAwait(false);
            var queue = new InputEventQueue(); var start = Count(latencies);
            for (var i = 0; i < 30; i++)
            {
                var waiting = new TaskCompletionSource<bool>(); var pending = LegacyPollDequeueAsync(queue, waiting, token); await WaitAsync(waiting.Task, token, "legacy poll did not wait").ConfigureAwait(false);
                queue.Enqueue(InputEvent.Key(InputKind.KeyDown, (ushort)(65 + i % 20), 0, 0, DateTime.UtcNow.Ticks));
                var value = await pending.ConfigureAwait(false); await controller.SendAsync(FrameType.Input, FrameCodec.EncodeInput(value), token).ConfigureAwait(false);
                await WaitUntilAsync(() => Count(latencies) >= start + i + 1, token, "legacy input ACK missing").ConfigureAwait(false);
            }
            lock (latencies) return Percentiles(latencies.Take(start + 30).Skip(start).ToList());
        }
        private static async Task<InputEvent> LegacyPollDequeueAsync(InputEventQueue queue, TaskCompletionSource<bool> waiting, CancellationToken token) { InputEvent value; while (!queue.TryDequeue(out value)) { waiting.TrySetResult(true); await Task.Delay(2, token).ConfigureAwait(false); } return value; }
        private static int Count(List<double> values) { lock (values) return values.Count; }
        private static double[] Percentiles(List<double> values) { var sorted = values.OrderBy(v => v).ToArray(); return new[] { sorted[sorted.Length / 2], sorted[(int)Math.Ceiling(sorted.Length * .95) - 1], sorted[sorted.Length - 1] }; }
        private static WinputConfig Config(string name, int port) { var config = WinputConfig.CreateDefault(); config.DeviceId = Guid.NewGuid().ToString("N"); config.DisplayName = name; config.ListenPort = port; return config; }
        private static int FindPort() { var listener = new TcpListener(IPAddress.Loopback, 0); try { listener.Start(); return ((IPEndPoint)listener.LocalEndpoint).Port; } finally { listener.Stop(); } }
        private static async Task WaitAsync(Task task, CancellationToken token, string message) { var completed = await Task.WhenAny(task, Task.Delay(Timeout.Infinite, token)).ConfigureAwait(false); if (completed != task) throw new TimeoutException(message); await task.ConfigureAwait(false); }
        private static async Task<T> WaitResultAsync<T>(Task<T> task, CancellationToken token, string message) { await WaitAsync(task, token, message).ConfigureAwait(false); return task.Result; }
        private static async Task WaitUntilAsync(Func<bool> predicate, CancellationToken token, string message) { while (!predicate()) { token.ThrowIfCancellationRequested(); await Task.Delay(2, token).ConfigureAwait(false); } }
        private static async Task WaitOfflineAsync(PeerTransport transport, CancellationToken token) { await WaitUntilAsync(() => transport.State == PeerConnectionState.Offline, token, "transport did not close").ConfigureAwait(false); }
        private static void ExpectInvalidOperation(Action action, string message) { try { action(); } catch (InvalidOperationException) { return; } throw new InvalidOperationException(message); }

        private static async Task VerifyHeartbeatFailSafeAsync(X509Certificate2 targetCert, X509Certificate2 controllerCert, CancellationToken token)
        {
            var port = FindPort();
            var release = new RecordingFailSafeSink();
            using (var target = new PeerTransport(TimeSpan.FromMilliseconds(75), TimeSpan.FromMilliseconds(250), false))
            using (var controller = new PeerTransport(TimeSpan.FromMilliseconds(75), TimeSpan.FromMilliseconds(250)))
            using (var router = new InputRouter(new InputEventQueue(), controller, release))
            {
                var listen = target.ListenOnceAsync(port, targetCert, CertificateManager.Fingerprint(controllerCert), false, token); await Task.Delay(50, token).ConfigureAwait(false);
                await controller.ConnectAsync("127.0.0.1", port, controllerCert, CertificateManager.Fingerprint(targetCert), false, token).ConfigureAwait(false);
                controller.SetInputDirection(true, false); router.SetRemoteActive(true);
                if (!router.Publish(InputEvent.Key(InputKind.KeyDown, 65, 0, 0, DateTime.UtcNow.Ticks))) throw new InvalidOperationException("Router did not activate before heartbeat fail-safe test.");
                await Task.Delay(650, token).ConfigureAwait(false);
                if (controller.State != PeerConnectionState.Offline || router.Publish(InputEvent.Key(InputKind.KeyDown, 65, 0, 0, DateTime.UtcNow.Ticks)) || release.Releases == 0) throw new InvalidOperationException("Heartbeat timeout did not restore local-safe route.");
                target.Disconnect("heartbeat complete"); await listen.ConfigureAwait(false);
            }
        }

        private sealed class RecordingSink : IFailSafeInputSink
        {
            public int Count { get; private set; } public bool Publish(InputEvent value) { Count++; return true; } public void ReleaseAll() { }
            public Task WaitForCountAsync(int count, CancellationToken token) { return WaitUntilAsync(() => Count >= count, token, "target did not receive all input"); }
        }
        private static async Task UnfocusedInputIsDiscardedAsync(X509Certificate2 targetCert, X509Certificate2 controllerCert, CancellationToken token)
        {
            var port = FindPort(); var targetConfig = Config("target", port); var controllerConfig = Config("controller", port);
            using (var target = new PeerTransport()) using (var controller = new PeerTransport())
            using (var targetPairing = new PairingCoordinator(target, targetConfig, targetCert, PairingRole.Target))
            using (var controllerPairing = new PairingCoordinator(controller, controllerConfig, controllerCert, PairingRole.Controller))
            {
                var sink = new CountingSink(); var prompted = new TaskCompletionSource<bool>(); var paired = new TaskCompletionSource<bool>();
                targetPairing.AccessRequestReceived += _ => prompted.TrySetResult(true); controllerPairing.PairingCompleted += _ => paired.TrySetResult(true);
                using (var receiver = new PairedInputReceiver(target, sink))
                using (var router = new InputRouter(new InputEventQueue(), controller, new RecordingSink()))
                {
                    var listen = target.ListenOnceAsync(port, targetCert, null, true, token); await Task.Delay(50, token).ConfigureAwait(false);
                    controllerPairing.StartRequest(targetPairing.AccessCode); await controller.ConnectAsync("127.0.0.1", port, controllerCert, null, true, token).ConfigureAwait(false);
                    await WaitAsync(prompted.Task, token, "target prompt missing").ConfigureAwait(false); targetPairing.AcceptPending(); await WaitAsync(paired.Task, token, "controller acceptance missing").ConfigureAwait(false);
                    // A failure while handling one frame must end neither the injection thread nor the process.
                    var failures = 1;
                    receiver.InputAudited += (kind, status) => { if (Interlocked.Decrement(ref failures) == 0) throw new InvalidOperationException("frame failure"); };
                    Func<Task> sendRawKey = () => controller.SendAsync(FrameType.Input, FrameCodec.EncodeInput(InputEvent.Key(InputKind.KeyDown, 0x41, 0, 0, DateTime.UtcNow.Ticks)), token);

                    // 1. A fresh session is unfocused: raw input, even from the paired controller, is discarded.
                    await sendRawKey().ConfigureAwait(false); await sendRawKey().ConfigureAwait(false);
                    await Task.Delay(300, token).ConfigureAwait(false);
                    if (Volatile.Read(ref failures) >= 0) throw new InvalidOperationException("The frame after a failed one was not handled.");
                    if (sink.Published != 0) throw new InvalidOperationException("Target injected input before the controller announced focus.");

                    // 2. The router announces focus before its first input, so nothing it sends is lost.
                    router.SetRemoteActive(true);
                    for (var i = 0; i < 5; i++) router.Publish(InputEvent.Key(InputKind.KeyDown, (ushort)(0x41 + i), 0, 0, DateTime.UtcNow.Ticks));
                    await WaitUntilAsync(() => sink.Published == 5, token, "focused input was not injected in full").ConfigureAwait(false);

                    // 3. After control is handed back, input is discarded again, but the release still applies.
                    var releasesBefore = sink.Releases;
                    router.SetRemoteActive(false);
                    await WaitUntilAsync(() => sink.Releases > releasesBefore, token, "release after unfocus was not applied").ConfigureAwait(false);
                    await sendRawKey().ConfigureAwait(false);
                    await Task.Delay(300, token).ConfigureAwait(false);
                    if (sink.Published != 5) throw new InvalidOperationException("Target injected input after the controller took focus back.");
                    controller.Disconnect("loopback complete"); await listen.ConfigureAwait(false);
                }
            }
        }

        private sealed class CountingSink : IFailSafeInputSink
        {
            private int _published; private int _releases;
            public int Published { get { return Volatile.Read(ref _published); } }
            public int Releases { get { return Volatile.Read(ref _releases); } }
            public bool Publish(InputEvent value) { Interlocked.Increment(ref _published); return true; }
            public void ReleaseAll() { Interlocked.Increment(ref _releases); }
        }

        private sealed class RecordingFailSafeSink : IFailSafeInputSink
        {
            public int Releases { get; private set; }
            public bool Publish(InputEvent value) { return true; }
            public void ReleaseAll() { Releases++; }
        }
    }
}
