# Security model

## Pairing

Each instance has a self-signed RSA identity certificate. The private key is
stored only as a DPAPI CurrentUser-protected PFX; while the app runs, Windows
holds it in a key container that is deleted when the app closes.

A new controller proves the six-character access code with SRP-6a (RFC 5054,
3072-bit group, SHA-256), a password-authenticated key exchange: each connection
allows one guess, and neither a wrong nor a fake peer learns anything it could
test later. The key confirmation covers the protocol version, both device ids,
both certificate fingerprints and fresh nonces, and the controller proves first.
Three wrong codes from one address pause that address for 30 seconds. The user
of the controlled PC still has to accept the request. The key for later
reconnects comes from the exchange, never from the code, and is stored
DPAPI-protected with the other PC's certificate fingerprint. See `PROTOCOL.md`.

Reconnects of trusted PCs do not depend on the code or its limit. If the other
PC's identity or proof does not match, the connection is refused, the stored
trust stays, and the app says that the identity changed; pairing again is always
a deliberate action.

A connection has 15 seconds to deliver a valid proof (longer while the user is
being asked), with at most 3 connections per address and 12 in total.
Connections from this PC's own addresses are refused.

## Transport

TLS 1.2 is mutual: each side presents its certificate. Pairing mode accepts a
new certificate only for the explicit first pairing flow. Normal reconnects
require the pinned SHA-256 certificate fingerprint. Frames have a magic,
version, bounded length, type, and sequence number; malformed input is rejected
before allocation beyond the 64 KiB cap.

## Input and privacy

Injected events carry a private `dwExtraInfo` marker and are ignored by the
low-level hooks. The in-memory log stores UTC time, origin, destination, event
kind, and status only. It has no payload field and is bounded to 500 entries.
There is no clipboard, text extraction, screen capture, or background telemetry.
The optional report window prepares a local diagnostic snapshot and sends it,
together with the user's report text, only on an explicit submission. Operational
metadata and log events use an allowlist; machine names, network addresses,
pairing secrets and input payloads are excluded. Opening the verification loads
Cloudflare Turnstile, which receives normal connection and browser information.

Reports use HTTPS and an unpredictable retry secret held only in memory.
The Worker validates Turnstile and binds it to the hostname, action and report ID.
Missing, empty or malformed tokens are rejected before consuming verification
budgets. An atomic 20-verifications/IP/day budget precedes the shared daily
ceiling, including invalid tokens; stored receipt confirmations bypass both.
Atomic D1 triggers enforce acceptance quotas and commit the report/outbox together;
retries compare fixed-size secret hashes in constant time and preserve identity.
Notifications have fixed headers/recipient and a diagnostic JSON attachment.
Distributed attacks or free-tier limits can still interrupt availability; the app
keeps unconfirmed attempts only until the report window closes.
See `BUG_REPORTS_SETUP.md` for limits and retention.

## Firewall and updater

The installer adds one visible inbound TCP rule: `Winput LAN (LAN TCP)`, scoped to
the installed program path, the configured port and remote addresses on the local
subnet, on every network profile. A Private-only rule does nothing on a network
Windows marks Public, which makes Windows offer its own alert and allow every port,
TCP and UDP, from any address; the installer deletes that earlier rule. The
updater accepts only pinned HTTPS GitHub URLs, a newer SemVer, an exact setup
filename, a valid SHA-256, and a PKCS#1 v1.5 SHA-256 RSA signature over the
canonical manifest fields. The matching private PEM exists only in the GitHub
release secret; the public key is pinned in the application. Redirects are
host-pinned and bounded. Authenticode remains optional for SmartScreen/reputation,
but is not an OTA trust dependency.

The verified installer stays open without write or delete sharing until it has
started.

## Administrator mode

While the app runs with administrator rights, no program without them may decide
what it runs, with which settings, or who controls it:

- the scheduled tasks start a native launcher in a folder that only
  administrators can change. It accepts a process id and a show flag, checks the
  folder, and starts the app with fixed arguments and an environment taken from
  Windows, not from the user's variables;
- the UAC prompt of the SwissTechKnife module confirms a native setup, which
  installs only files that match the SHA-256 list built into it;
- settings, trusted PCs, identity, temporary files and the WebView2 profile are in
  an admin-only folder. They are seeded in the step the user confirms, after
  validation;
- the report window uses the WebView2 runtime installed for the whole machine.

`SWISSTECHKNIFE.md` has the details. The binaries are not signed, so a UAC prompt
cannot show whether the file about to start was replaced by a program that already
runs as the user. Only confirm a prompt that you have just asked for.

## Saved files

Settings and identity are written to a temporary file first and keep a backup. A
file that cannot be read at the moment is never replaced; one that is not valid is
kept as `.invalid`, and the backup takes its place.

## Known boundaries

UIPI/UAC and the secure desktop can prevent low-level hooks or `SendInput` from
crossing integrity levels. `Ctrl+Alt+Del` and password prompts are not
automated. Users should stop the app if an unexpected input route appears;
disconnect cleanup releases tracked keys/buttons and defaults to local input.
