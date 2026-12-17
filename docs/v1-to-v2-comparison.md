# v1 to v2: what changed, and why

This page describes design differences, equivalents and gaps between v1 and current v2.

**Looking for code?** [The migration guide](migration/v1-to-v2.md) has the
before/after recipes and is the canonical API mapping. Automation owns that
documentation lane; this page explains the reasoning without repeating the
code.

See the [documentation governance](live-documentation-governance.md) for guide and map maintenance.

## Deliberate design decisions

These aren't regressions, and it'd be misleading to describe them as such.
V1 made almost everything public, which meant almost every internal
improvement became a breaking change. V2 retires selected low-level extension points and keeps
protocol composition internal, while retaining public raw sessions, raw connections, and selected
TLV, Base32, ModHex, and cryptographic helpers. The smaller extension surface lets internal implementations
evolve without removing every low-level consumer API.

| V1 capability | V2 status | Why |
|---|---|---|
| `TlvReader`/`TlvWriter`/`TlvObject`/`TlvObjects` typed TLV parsing and building | Replaced by public span-based `TlvReader` (a `ref struct`) and disposable `TlvWriter` in `Core.Utilities`, without typed helpers or `TlvObject`/`TlvObjects` | V1's typed TLV API was a broad surface where every change was a breaking change. The v2 pair reads and writes bytes only: the reader allocates nothing, the writer clears its buffer, and lookups reject repeated tags unless you allow them |
| `Base16`/`Base32`/`Bcd`/`ModHex` standalone codecs | `Core.Utilities.Base32` and `ModHex` encode and decode text. `Base16`, `Bcd` and `ITextEncoding` have no direct SDK replacements. | OATH secrets and Yubico OTP public IDs use the two static codecs. |
| Pluggable crypto primitives (`IAesGcmPrimitives`, `IEcdhPrimitives`, `ICmacPrimitives`) | No longer public extension points | Same reasoning; AES-CMAC is now hardcoded internal to SCP code |

If your code used the removed APIs directly, you'll need an alternative. For TLV data, use `TlvReader` and
`TlvWriter`; [Reading and writing TLV data](usage/tlv-processing.md) shows the replacements, and the main
differences are that values are spans (finish reading before any `await`), the writer must be disposed, and
there are no typed `ReadUInt16`-style helpers. For [Base32](../src/Core/README.md#decode-base32-text) and
[ModHex](../src/Core/README.md#encode-and-decode-modhex-text), use `Encode` and `Decode`, or `TryDecode`
to handle malformed input without catching `FormatException`.

### Device discovery, events, and ownership

- `YubiKeyManager.WatchAsync` and owned `YubiKeyMonitor.WatchAsync` provide device changes as
  `IAsyncEnumerable<DeviceChange>`. Each watcher has an independent bounded
  buffer and atomic `DeviceAdded` replay followed by `SnapshotComplete`, even when empty. Live changes
  include `DeviceAdded`, `DeviceRemoved`, and `DeviceUpdated`, each with a scan revision. Overflow faults that watcher rather than
  silently dropping a delta; clear its projection and re-enumerate the same monitor.
  Await `YubiKeyManager.CreateMonitorAsync` for initialized tracking and dispose that
  lifetime with `await using`. Build membership from replay, or use one-off Find; all Find
  conveniences perform fresh independent discovery, scoped by `interfaces`.
  The ownership rule is: manager watch creates a producer; monitor watch subscribes to an existing one.
- Discovery models a physical key as one `IYubiKey` when evidence supports
  grouping its interfaces. `SerialNumber` and tri-state `SameDeviceAs`
  (`Same`, `Different`, or `Unknown`) support correlation. Ambiguous evidence
  often produces separate records, while PID-completeness grouping retains the complementary-partials bound;
  see [the discovery guarantees](architecture/device-discovery-guarantees.md).
- Within a process, a grouped physical key permits one live connection across
  its known interfaces, and each connection permits one live session.
  Overlapping acquisition throws `ConnectionInUseException`; sequential reuse
  remains supported within the known-member scope. Cross-process access follows OS sharing policy;
  built-in strict-exclusive PC/SC maps a sharing violation to `ConnectionInUseException`.

### Standard applet session creation

Applet sessions use the same two factory shapes:
`IYubiKey.CreateXSessionAsync` for an owned connection and
`XSession.CreateAsync` for a borrowed connection. Both accept
`SessionCreationOptions`, which carries shared connection, secure-channel,
protocol-configuration, firmware-version, and user-presence notification policy. Versions are effective
session policy, not hardware attestation; major-zero feature checks are optimistic. Existing one-shot
conveniences also accept session options before their cancellation token, so
callers can apply the same creation policy without opening a session manually.

### Forward-compatible FIDO2 responses

Selected FIDO2 response models expose their original CBOR envelope through
`RawData`. Typed properties remain the normal path, while the raw bytes let
applications inspect valid fields introduced before the SDK models them.

## Still being decided

**How far to extend credential prompting.** Direct credential parameters on
applet sessions are settled: calls such as `piv.VerifyPinAsync(pin)`
keep authentication flow under application control. One applet-local exception
exists — OATH's `AuthenticateAndRetryAsync` takes a password-provider callback
so it can re-authenticate a locked applet mid-operation. Core now provides
`ICredentialPrompt`, and `WebAuthnClient` adopts it for on-demand PIN entry
with a bounded retry loop that defaults to three attempts.

Cross-applet credential acquisition and retry remain open. Touch notification is
separate and now unified: PIV, FIDO2/WebAuthn, OATH, OpenPGP, YubiOTP, and
YubiHSM Auth use `IUserPresencePrompt` through
`SessionCreationOptions.UserPresencePrompt`. This does not restore v1
`KeyCollector` parity for PIN, PUK, password, or key collection.

## Decided against

**A meta-package.** V1 was effectively one "install everything" dependency.
V2 won't add an equivalent bundle. Installing only the applets you use is the
supported path, because a catch-all package would give back exactly the
footprint savings the split is there to deliver.

**Synchronous applet facades or wrappers.** V2 does not provide synchronous
facades for applet operations. Migrating applet callers must adopt async flows
rather than blocking on SDK operations. This does not remove public synchronous
raw HID report methods, SmartCard transaction begin, or synchronous disposal;
see [raw access tiers](architecture/raw-access-tiers.md#retained-synchronous-compatibility-paths).

## Genuinely missing

No decision behind these — they're real functionality differences you'll hit
if you migrate today.

| Gap | What it means for you |
|---|---|
| No .NET Framework / netstandard support — v2 targets `net10.0` only | A blocker if you're on .NET Framework, authoring netstandard2.0 libraries, or on older .NET (Core 3.1/5/6/8), until your host app moves to .NET 10 |
| U2F/CTAP1 protocol removed entirely — no `U2fSession` equivalent | A blocker for U2F-only relying parties, or non-CTAP2 browsers and servers |
| Logging is silent by default | `YubiKitLogging.LoggerFactory` defaults to `NullLoggerFactory`, where v1 auto-configured console logging at Error level. If you don't call `YubiKitLogging.Configure(...)`, you quietly lose diagnostics v1 gave you for free |
| Exception model changed | There is no direct `TlvException` or `KeyboardConnectionException`. V1's `Fido2Exception`/`Ctap2DataException` hierarchy collapses into the flat `CtapException`. Module-specific types now exist where appropriate, so audit each catch block instead of translating a hierarchy mechanically |
| Legacy pre-firmware-5 mode switching removed from the public Management surface | YubiKey NEO and YubiKey 4 (pre-5.0 firmware) users can't reconfigure enabled USB interfaces through the public API |

Smaller items — MSROOTS support, NDEF read-back, `FromStaticKeys` convenience
factories, and similar niche removals — are catalogued in full in
[the point-in-time gap analysis](migration/v1-to-v2-gaps.md).

## Current equivalents

- PIV PIN-only (`PinProtected`) management-key mode, plus typed CHUID, CCC,
  AdminData, and KeyHistory data objects.
- OATH `IsPasswordProtected` and `AuthenticateAndRetryAsync`, plus a
  dedicated `OathException`.
- The cross-applet `IUserPresencePrompt` touch contract covers PIV, YubiHSM Auth,
  FIDO2/WebAuthn, OATH, OpenPGP, and YubiOTP.
- YubiHSM Auth's `HsmAuthAuthenticationException` for enrollment, deletion, management-key changes, CALCULATE and
  password changes. `GetChallengeAsync` uses general APDU errors; applications own retry decisions for
  both paths. The credential list reports `RetriesRemaining` as a snapshot.
- V2 YubiHSM Auth uses disposable `CredentialPassword` for credential passwords. Its separate
  `derivationPassword` is borrowed UTF-8 `ReadOnlyMemory<byte>`. See the
  [YubiHSM Auth guide](../src/YubiHsm/README.md) for ownership and cleanup.
- YubiOTP keyboard-layout-aware static passwords and Yubico-OTP-algorithm
  challenge-response.
- A dedicated `SecureChannelException` for Security Domain.

One caveat: v1's PIN-*derived* management-key mode (as distinct from
PIN-*protected*) is still deprecated and can't be newly enabled in v2, though
v2 can detect and recover an existing PIN-derived configuration.

## New in v2

- **WebAuthn** (`Yubico.YubiKit.WebAuthn`) — client-side registration and authentication
  orchestration over CTAP2; the RP still supplies options and verifies responses.
- **OpenPGP** (`Yubico.YubiKit.OpenPgp`) — typed applet operations, including PIN failures reported as
  `OpenPgpAuthenticationException` where applicable. V1 exposed only raw selection through
  `YubiKeyApplication.OpenPgp` or its AID. See the [OpenPGP guide](../src/OpenPgp/README.md).

[What's new in v2](v2-highlights.md) covers additional capabilities.

## Verified at full parity

This heading preserves the historical analysis's capability classification. It is not current
all-platform runtime, native ABI, secure-channel conformance, or device qualification. Use each module's
current limitations and the [Native AOT evidence terms](NATIVE-AOT.md#evidence-terms) when planning deployment.

The 2026-07-21 analysis classified these areas as parity or outright
improvements over v1. For discovery, that means the capability is present and
improved, not that every platform can always prove how interfaces group:
ambiguous evidence can split results and PID-completeness can still group complementary partials. The exact
platform guarantees and bounds are documented in
[device discovery guarantees](architecture/device-discovery-guarantees.md).

device discovery and hot-plug; HID, CCID, and NFC transports;
Windows/macOS/Linux platform interop; PIV key management and algorithms
(including new Ed25519 and X25519 support plus touch-notification callbacks);
the FIDO2 CTAP2 surface (GetInfo, PIN protocols, bio enrollment, credential
management, config, largeBlob, extensions); SCP03/SCP11 core protocol and key
management; Management device-info read and device-config write; OATH
credential types and PBKDF2 handling. YubiHSM Auth adds SDK surfaces for password change (5.8.0 gate),
on-device EC key generation, derived credentials, and `SessionKeys` owned-array clearing. Use the
[module guide](../src/YubiHsm/README.md) for applet-version policy, enrollment on both devices and external
HSM handshake responsibilities; these additions describe SDK capability rather than every development
applet's behavior or authenticated HSM interoperability.
