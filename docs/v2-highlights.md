# What's new in YubiKit .NET v2

Last updated: 2026-09-12

V2 is a ground-up rewrite of the YubiKey .NET SDK. It speaks to YubiKey
applications v1 never supported, its applet operations are awaitable, you install
only the pieces you actually use, and it supports Native AOT deployment with
no .NET runtime required on the machine.

It also breaks a lot of things on purpose. This page covers both halves —
what you get, and what it costs you — so you can decide whether v2 is worth
the migration today.

## New applet support

Two YubiKey applications the SDK simply didn't speak to before.

### WebAuthn

`Yubico.YubiKit.WebAuthn` orchestrates client-side registration and authentication
over CTAP2. It builds `clientDataJSON`, prepares authenticator requests, handles
PIN/UV acquisition, and processes typed extensions, so you do not have to assemble
those client steps from individual CTAP commands.

Your application supplies a supported origin and its RP-validity/authorization
policy. In production, the relying party supplies ceremony options and challenges;
the application sends the returned bytes to that RP for independent verification.
Creating a credential or retrieving an assertion is not, by itself, completed account
registration or sign-in. The [module guide](../src/WebAuthn/README.md) shows that
boundary, the first-use flow, and current extension/protocol limitations.

### OpenPGP

`Yubico.YubiKit.OpenPgp` brings OpenPGP support to the .NET SDK for the first
time. The [OpenPGP guide](../src/OpenPgp/README.md) covers key provisioning, PIN recovery,
raw signing/decipher/agreement formats, certificates, touch policy and current firmware/implementation limits.

## Async applet operations

Applet operations expose awaitable methods rather than v1-style synchronous
facades. That does not mean every lower-level entry point is asynchronous:
direct HID report calls, SmartCard transaction begin, and synchronous disposal
remain public. An `Async` suffix is not a guarantee that native work can be
cancelled or that a custom connection implementation will return before blocking.
See [raw access tiers](architecture/raw-access-tiers.md#retained-synchronous-compatibility-paths)
before using those escape hatches.

Talking to a YubiKey is mostly waiting on a YubiKey, and v2's API shape now
reflects that honestly. The tradeoff is real: if you're writing a small
console tool or a script, you'll be writing async code where v1 let you get
away without it.

## Device events without reactive dependencies

`YubiKeyManager.WatchAsync(ct)` owns a private monitor per enumeration.
`await YubiKeyManager.CreateMonitorAsync(ct)` instead returns an initialized `YubiKeyMonitor` to share
and dispose with `await using`. Both streams expose `DeviceAdded` replay, `SnapshotComplete` (even
when empty), then live `DeviceAdded`, `DeviceRemoved`, and `DeviceUpdated` records with scan revisions,
as `IAsyncEnumerable<DeviceChange>` without a Reactive Extensions dependency. Each subscription
atomically captures membership and registers on its first move.

manager watch creates a producer; monitor watch subscribes to an existing one.

Each watcher has its own bounded buffer, so consumers do not block or
interfere with one another. If a consumer falls too far behind, its stream
faults instead of silently dropping device state; clear its projection and
re-enumerate the same monitor to resynchronize. Build membership from replay, or use `FindAllAsync`
for a one-off. Every `Find…Async` performs independent fresh discovery. A monitor has one lifetime;
dispose and create a new one instead of restarting. Last-known metadata is not live configuration.

## One physical key, safely owned

`IYubiKey` represents a physical key when discovery has enough evidence to
group its interfaces. `SerialNumber` and the tri-state `SameDeviceAs` help you
correlate references. Ambiguity often splits interfaces, but complementary partial observations from
same-PID keys can satisfy the grouping heuristic and produce a cross-key composite. Use the
[discovery bounds](architecture/device-discovery-guarantees.md#g2-the-epistemic-bound) for identity-sensitive work.

Within your process, a grouped physical key admits one live connection, and
that connection one live session. Conflicting acquisition throws
`ConnectionInUseException` before another applet or transport can disrupt work
already in progress, within its known-member scope. Cross-process access follows the OS sharing policy;
built-in strict-exclusive PC/SC maps a sharing violation to `ConnectionInUseException`.

## One session grammar across applets

All eight applet sessions share the same creation pattern:
`IYubiKey.CreateXSessionAsync` for a session that owns its connection, or
`XSession.CreateAsync` for one that borrows yours. `SessionCreationOptions`
carries cross-cutting creation policy — protocol configuration, secure-channel
parameters, connection preference, firmware-version override, and a caller-owned
`IUserPresencePrompt` — so those concerns work the same way across applets.

## Install only what you use

V1 gave you two packages — `Yubico.Core` and `Yubico.YubiKey` — and every
applet came along whether you touched it or not. V2 splits into ten focused
packages:

`Yubico.YubiKit.Core`, `.Management`, `.Piv`, `.Ctap2`, `.WebAuthn`, `.Oath`,
`.YubiOtp`, `.OpenPgp`, `.SecurityDomain`, `.YubiHsm`

Reference the applets your application actually uses and your deployed
footprint drops accordingly. That matters most for enterprise deployments and
CLI or agent tooling, where shipping unused protocol code is pure cost.

**There's no meta-package, and there won't be one.** An "install everything"
bundle would hand back exactly the footprint savings the split exists to
deliver.

## Native AOT

All ten published libraries carry Native AOT compatibility metadata and are
analyzer-checked and link-verified. Publish with `PublishAot=true` to produce
a platform-specific native executable that runs with no .NET runtime
installed.

Core discovery has physical-device evidence on macOS Apple Silicon, Windows
x64, and Linux x64. Deeper Management, PIV, and device-monitoring runtime
evidence is currently macOS-only; the remaining applets are link-verified but
not yet runtime-exercised under Native AOT.

Ship the complete publish output. With NativeShims 1.18.1, Native AOT links the RID-specific static
shim archive and removes the separate shared shim; non-AOT deployment retains the shared library.
System libraries and permissions remain deployment prerequisites. The
[Native AOT guide](NATIVE-AOT.md) separates historical execution, current compatibility metadata,
native producer/ABI qualification, and remaining protocol/device gaps.

## Why v2 breaks so much, on purpose

Worth being straight about this, because the migration cost is real.

V1 made almost everything public: typed TLV readers and writers,
general-purpose codecs, and pluggable low-level crypto primitive interfaces.
Once something is public it's a promise, and v1 had made so many promises
that nearly any internal improvement turned into a breaking change. The SDK
got slow to move.

V2 keeps most of those low-level primitives internal. This is API
discipline, not an oversight. A smaller public surface is what lets v2 keep
improving without putting you through v1's steady drip of breaking changes.
Where applications need a primitive, v2 offers a smaller version: a
span-based `TlvReader` and `TlvWriter` for TLV data, and Base32 decoding.
If your code leaned on the other utilities directly, you'll need your own
replacement — [the v1 to v2 comparison](v1-to-v2-comparison.md) has the full
list and the reasoning behind each one.

## Still to come

**Post-quantum algorithms (ML-DSA, ML-KEM)** aren't in the .NET SDK yet.
We're coordinating parity timing across the SDKs before putting a date on it.

**Credential collection is only partly unified.** Applet sessions deliberately
take most credentials as direct parameters, so your application owns those
flows. Core provides `ICredentialPrompt`, and `WebAuthnClient` uses it with a
bounded retry loop that defaults to three attempts, but other applets have not
adopted it generally. Touch notification is no longer part of this gap:
`IUserPresencePrompt` is shared by PIV, FIDO2/WebAuthn, OATH, OpenPGP, YubiOTP,
and YubiHSM Auth through `SessionCreationOptions.UserPresencePrompt`.

[The v1 to v2 comparison](v1-to-v2-comparison.md) has the full inventory of
what's changed, restored, still open, or deliberately not coming.

## Where things stand today

V2 is available now as `2.0.0-alpha.*` from a public, anonymous, unsigned
NuGet feed. It hasn't completed Yubico's formal security audit yet, and it's
marked not for production use until it does.

Try it, build against it, and tell us what breaks — that feedback is exactly
what the alpha is for. Just don't ship it to production yet.
