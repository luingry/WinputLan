# Winput LAN protocol

The transport is a persistent TLS 1.2 stream. Every frame is little-endian:

| Offset | Size | Field |
|---:|---:|---|
| 0 | 2 | magic `WL` (`0x4C57` little-endian) |
| 2 | 1 | protocol version (`1`) |
| 3 | 1 | frame type |
| 4 | 4 | payload length, `0..65536` |
| 8 | 8 | monotonically increasing sequence |
| 16 | n | payload |

Types are `Hello`, `PairingOffer`, `PairingConfirm`, `Input`, `Heartbeat`,
`HeartbeatAck`, `Goodbye`, `Error`, `ReleaseAll`, `InputAck`, `ControlFocus`,
`EdgePortal`, `EdgeReached` and `MonitorLayout`.

The fixed input record is 32 bytes: kind, reserved byte, flags, X, Y,
mouse-data, virtual key, scan code, UTC ticks, and a reserved uint. Keyboard
down/up and mouse button down/up are never coalesced. While remote control is
active the controller pins its own cursor and sends `MouseDelta` (kind 7, X/Y are
pixel deltas); consecutive unsent deltas are summed, never dropped. The target
adds them to a tracked cursor and injects an exact absolute position in physical
pixels. Legacy absolute `MouseMove` (kind 1) is still accepted.

The controlled machine generates and displays a 6-character, unambiguous
Base32 CSPRNG access code (30 bits), formatted `XXX XXX`, below its
LAN IPv4 address. The code is never sent on the wire or written to logs/pins.

### Pairing by code (version 3, since 0.8.0)

A password-authenticated key exchange: SRP-6a exactly as in RFC 5054, with the
3072-bit group (generator 5), SHA-256, padded values and the `A % N`, `B % N` and
`u == 0` checks (`Srp6a.cs`; the unit tests check it against the appendix B vectors,
which use the 1024-bit group and SHA-1). The target makes a fresh salt, verifier and
key pair from its current code for every attempt. Fields are separated by `|`,
binary fields are base64:

1. Controller, `PairingOffer`: `pair3|controllerDeviceId|name|controllerNonce`
2. Target, `PairingConfirm`: `srp|targetDeviceId|targetNonce|name|salt|B`
3. Controller, `PairingOffer`: `srp|A|controllerProof`
4. Target, only after its user accepts, `PairingConfirm`: `accept|targetDeviceId|targetProof`

The transcript is `winput-lan/pairing/v3` followed by both device ids, both TLS
certificate fingerprints as each side observed them, both 32-byte nonces, both
names, the salt, A and B. Both proofs and the trust key are derived from the SRP
secret with HKDF-SHA256 salted by the transcript hash, each with its own context
(`CodePairingKeys`). So nothing on the wire can be used to check a code later, one
connection tests one code, and a peer presenting another certificate never gets a
valid proof. The controller proves first; the target shows its approval prompt only
after that proof, and the controller connects only after the target's.

Limits: three wrong codes from one address make that address wait 30 seconds
(`AttemptLimiter`, a bounded table; when it is full, unknown addresses wait too).
Codes expire after ten minutes, are replaced after an accepted or denied request, and
can be renewed by the target. The key exchange runs on the connection's own thread,
one at a time on the target, and takes well under a second.

There is no fallback to the exchange of versions before 0.8.0: an older controller
gets `Error` `outdated`, and a controller that reaches an older target tells its user to
update the other PC.

### Refusals

The `Error` payload is a reason: `access denied`, `untrusted` (the stored key is not
recognized), `later` (too many wrong codes), `busy` (another request is on screen)
or `outdated`. Older versions know only `untrusted` and read the others as a denied
request.

### Inbound connections

`InboundConnections` accepts up to 12 connections at once, 3 per address. Each has
15 seconds to deliver a valid proof; a proven request waits for the user for up to 10
minutes. Only one request is on screen at a time; the same machine asking again
replaces its own. When one is accepted, the others are closed and new peers wait until
that session ends. Connections from this PC's own addresses are refused.

### Session

After approval the controller transport is send-only for `Input` and the target
is receive-only. Forbidden input frames are rejected before injection. Every
accepted key, button and wheel input is answered by `InputAck` carrying its
original UTC ticks for lightweight latency telemetry; motion is sampled at most
once per 100 ms. The benchmark compares its signal-driven drain
against a test-only 2ms polling drain under the same TLS/ACK load. `WriteAsync`
is not followed by a redundant flush, but no latency causality is claimed for
that removal. Failed TLS, code, framing, sequence, or
direction checks close the transport and release remote input state.


## Recognized machines (resume)

A completed code pairing also derives a 32-byte trust key on both sides (context
`winput-lan/trust/v2`; keys made by earlier versions stay valid, and this exchange is the
same in all versions, so an updated PC reconnects to one that is not). The controller stores it
with the target's device id, certificate fingerprint and name; the target stores it per
controller. Both are DPAPI-protected. The target answers with
`challenge|targetDeviceId|targetNonce|name`.

To reconnect, the controller sends `PairingOffer` `resume|controllerDeviceId|base64(name)|nonce`.
The target answers only if that device id and the observed TLS fingerprint match a
trusted record; otherwise it sends `Error` `untrusted` and the controller asks its user for
the code. The controller also refuses to prove anything to a target whose device id or
fingerprint differs from its record, and warns that the identity changed. In both cases it
keeps the stored key: only a new pairing replaces it. The limit on wrong codes does not apply
to these requests. Proofs are `HMAC-SHA256(trustKey, "winput-lan/resume/v1\n" + purpose + "\n" + transcript)`
over a fresh transcript (new nonces, both fingerprints), with purposes `resume-request`
and `resume-accept`. The target still requires an explicit accept, and a resume does not
consume the visible access code. Renewing the code on the target forgets every trusted
controller.

## Control focus

`ControlFocus` (11) carries one byte: 1 when the controller starts directing mouse and
keyboard to the target, 0 when it takes them back. The target uses it only to show which
machine is receiving input.

## Edge switching (0.3.22)

Only sent while the controller has "Trocar computador pelas extremidades da tela" on. Peers older than 0.3.22 close the session on these frame types, so both PCs must be updated before the option is turned on.

- `EdgePortal` (12), controller to target, right after `ControlFocus(1)`. Four bytes: the target's edge (0 none, 1 left, 2 top, 3 right, 4 bottom), a placement flag (0 or 1), and a little-endian `uint16` fraction along that edge. With the flag set (control arrived through the controller's edge), the target moves its cursor to that fraction of its edge on its primary monitor, `EdgePortal.SpawnInset` pixels inside. Without it (shortcut switch), the cursor stays where it was. Every `ControlFocus` clears the target's edge first.
- Since 0.3.23 the controller also sends `EdgePortal` without a placement outside focus: when the session becomes connected with the option on, and whenever the option or the target edge changes (edge 0 when turned off, only if an edge was announced before). Any `EdgePortal` with an edge locks the option on the target for the session (`PairedInputReceiver.ControllerEdgeSwitchingChanged`); edge 0 or the end of the session unlocks it. Unfocused, it does not arm the target edge.
- `EdgeReached` (13), target to controller. Two bytes: the little-endian `uint16` fraction where the target's tracked cursor touched its edge. The controller ignores it unless it is directing input at the target with edge switching on; otherwise it switches back and puts its own cursor at that fraction of its own edge.

A touch counts only when the cursor was on the edge's monitor before the motion, has been off the edge since control arrived, no mouse button is held and the cursor is not confined by `ClipCursor`. The primary monitor is the one at the virtual-screen origin. Positions use physical pixels on both sides.

### Monitors (0.7.0)

- Layout query: `EdgePortal` with the single byte `0xFF`, controller to target, when the session becomes connected with the option on and when the settings window opens. Peers older than 0.7.0 drop an `EdgePortal` payload they cannot decode and never answer.
- `MonitorLayout` (14), target to controller, only in answer to that query, because older peers close the session on this type. One count byte (1 to 16), then 17 bytes per monitor: left, top, right and bottom as little-endian `int32`, and flags (bit 0 primary, bit 1 built-in panel). The controller keeps the list to show it while disconnected.
- `EdgePortal` with an edge may be 20 bytes: the four above, then the bounds of the target's monitor that owns the edge. The primary monitor uses the short form. A monitor that no longer has those bounds falls back to the primary. Only a target that answered a query can have a monitor chosen.
