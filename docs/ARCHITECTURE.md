# Architecture

```text
controller WH_*_LL hooks -> InputRouter -> signal-driven InputEventQueue -> TLS PeerTransport
                                                        ^                     |
                                                InputAck telemetry     target PairedInputReceiver -> SendInput

WPF UI -> target access code + PairingCoordinator -> TLS request/target approval -> DPAPI PinStore
```

`WinputLan.Core` is netstandard2.0 and contains deterministic protocol,
pairing, config validation, queue, hotkey, privacy log, SemVer, and backoff
logic. The WPF project is net48 and owns Win32 hooks, SendInput, DPAPI,
certificates, sockets, firewall, updater, and the UI.

There is no service process and no elevation requirement. The optional
administrator mode starts through `src/WinputLan.Launcher`, two small native
programs (see `SWISSTECHKNIFE.md`, *Elevation*). A listener uses the
single configured TCP port and serves several connections at a time, one of them
the session (`InboundConnections`). A connection is `TcpClient.NoDelay` plus `SslStream`
with TLS 1.2 and client certificates on both sides. Frame reading runs off the
connect caller; a three-second heartbeat is sent while connected and
the link drops after nine seconds without an acknowledgement. Access sessions
remain explicit: the controlled PC displays its IP above a renewable
six-character code. PairingCoordinator runs an SRP-6a exchange bound to both
certificate fingerprints and fresh nonces before exposing a passive
approval popup, then validates a distinct acceptance proof before authorizing
the controller. The displayed IP is selected from an Up,
routed Ethernet/Wi-Fi IPv4 interface; loopback and APIPA are excluded. Each
session has one input direction only:
controller sends and target injects. The background option uses one
notification-area icon with Restore, Reportar problema and Exit; Exit alone performs final cleanup.

Input events have fixed-size binary payloads. The queue refuses to reorder
keyboard/button events. Only a consecutive tail `MouseMove` is replaced; a
full queue never evicts a key or button. Any failed remote route clears the
queue, releases tracked state, and returns to local-safe behavior. Held
Ctrl/Shift/Alt follow a control switch; see `docs/INPUT.md`.

The UI is intentionally a compact operating surface: local machine, active
target, pairing, shortcuts, and a metadata-only log. The visual thesis is
neutral graphite grouping with a visible but non-neon green reserved for
active/success/action states. Focus, disabled, hover and pressed states are
defined in `App.xaml`; the app avoids decorative motion and is safe under a
reduced-motion system preference.

BugReportWindow captures bounded diagnostic metadata when opened and keeps report
text and retry identity only in memory until the window closes. Diagnostics are
not displayed. Native fields stay outside the WebView2 bridge, which receives
Turnstile tokens and interaction state. The challenge is visible only while
manual interaction is required; transient failures retry automatically. BugReportClient
posts to the fixed project HTTPS endpoint, with bounded responses and stable retry
identity. A Cloudflare Worker verifies requests and atomically persists reports
with a D1 email outbox. A scheduled worker claims pending notifications with leases
and retries delivery to the owner's verified inbox. This optional flow does not
participate in the LAN input path or initialize WebView2 at normal app startup.
