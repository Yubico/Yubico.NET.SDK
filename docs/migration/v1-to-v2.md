# YubiKey SDK v1 to YubiKit v2 Migration Guide

This guide compares [v1 on `develop` at `731225e0`](https://github.com/Yubico/Yubico.NET.SDK/tree/731225e0f1747f9d54e621409e24017d14503ba5)
with current v2 on `yubikit`. Review low-level and behavior-sensitive migrations against the actual code and device configuration.

## Package and Namespace Split

The v2 SDK uses `Yubico.YubiKit.*` packages and namespaces instead of the v1 `Yubico.YubiKey.*` and `Yubico.Core` shape.

High-level package guidance:

- Core device, transport, connection, APDU, logging, and platform infrastructure move to `Yubico.YubiKit.Core`.
- Management interfaces move to `Yubico.YubiKit.Management`.
- Application features are split by applet: `Yubico.YubiKit.Piv`, `Yubico.YubiKit.Ctap2`, `Yubico.YubiKit.Oath`, `Yubico.YubiKit.YubiOtp`, `Yubico.YubiKit.OpenPgp`, `Yubico.YubiKit.SecurityDomain`, and `Yubico.YubiKit.YubiHsm`.

Treat package and namespace changes as assisted migrations until the specific v1 type or member mapping is present in `v1-to-v2-map.yml`.

## Device Discovery and Connections

V2 separates device discovery, device identity, connection factories, and protocol handling more explicitly
than v1. Start with static `YubiKeyManager` discovery and `IYubiKey` connection/session extensions in
`Yubico.YubiKit.Core`. Find calls own a fresh discovery scope; a retained `YubiKeyMonitor` owns monitoring.
Internal `SharedDeviceInfoRead` coordinates discovery identification reads and their lease transfer;
it is not a consumer-owned repository or an applet session.

Review code that assumes:

- One global device discovery entry point.
- A fixed transport for all operations.
- A device object that directly owns all applet operations.
- Synchronous connection setup for operations that are async in v2.

### HID listener callbacks

V1 low-level HID listeners used `Yubico.Core.Devices.Hid.HidDeviceListener.Arrived` and `Removed` events (`EventHandler<HidDeviceEventArgs>`) carrying the affected `IHidDevice`. V1 YubiKey-level monitoring used `YubiKeyDeviceListener.Arrived`/`Removed` and the `YubiKeyDevice.FindAll()` cache. V2 transport listeners implement `IDeviceChangeListener` with an `Action? Changed` callback: a payload-less rescan hint, not authoritative physical-device state. Applications should consume `YubiKeyManager.WatchAsync(ct)`, or share an owned monitor from `CreateMonitorAsync` and consume `monitor.WatchAsync(ct)`. Both emit `DeviceAdded` replay, `SnapshotComplete` (even when empty), then live `DeviceAdded`, `DeviceRemoved`, and `DeviceUpdated` records with scan revisions.

Use `await foreach` to consume `IAsyncEnumerable<DeviceChange>`. Each manager watch creates a producer;
monitor watch subscribes to an existing producer, so several consumers can share one set of scans. See
[device monitoring](../usage/device-discovery.md#device-monitoring) for lifetime, replay, and overflow handling.

### Physical Device Correlation

V1 discovery already grouped interfaces when it could correlate them, and `IYubiKeyDevice` exposed serial
numbers and Boolean equality. V2 `IYubiKey.SerialNumber` is nullable; discovery can populate it without opening
an applet session for the caller. `SameDeviceAs(IYubiKey)` returns `Unknown`, `Same`, or `Different`.
Keep `Unknown` distinct when correlating device records; do not use it as an equality result. See the
[physical device model](../architecture/physical-device-model.md#migrating-from-v1-discovery-and-connections)
and `map:core-device-serial-and-correlation` in `v1-to-v2-map.yml`.

### HID Interface Type Classification

V1's `IHidDevice.UsagePage` (`HidUsagePage`: `Unknown`, `Fido`, `Keyboard`) classified a device from the HID UsagePage field alone; `Keyboard = 1` was actually the Generic Desktop usage page, not specifically a keyboard, so v1 code paired it with `Usage` to detect the YubiKey OTP interface. V2 classifies from the full UsagePage+Usage pair through `IHidInterface.InterfaceType` (`HidInterfaceType`: `Unknown`, `Fido`, `Otp`). Migrate `UsagePage == HidUsagePage.Fido` to `InterfaceType == HidInterfaceType.Fido`, and `UsagePage == HidUsagePage.Keyboard` (v1's OTP-interface check) to `InterfaceType == HidInterfaceType.Otp`. See `map:hid-usage-page-to-interface-type` in `v1-to-v2-map.yml`. Most applications should prefer `YubiKeyManager`/`IYubiKey` discovery and `ConnectionType` over raw `IHidInterface` classification.

Direct `IHidInterface.ConnectToIOReports` and `ConnectToFeatureReports` calls are synchronous expert
opens. The caller owns the returned connection and report results, and these opens do not acquire an
`IYubiKey` grouped-member registry claim. Built-in typed Windows HID uses overlapped I/O for FIDO and a
worker for blocking OTP feature calls, so those native calls do not block the caller thread. Active OTP
calls must return even after cancellation, and native success can win the race with cancellation. Custom
HID adapters can execute synchronous report calls before returning a task. On macOS, descriptor sizes
describe native metadata, while the direct FIDO receive path normalizes to 64 bytes; expert feature GET
returns eight-byte storage and pads short success.
Use the raw-session and transport contracts rather than inferring a portable async or size guarantee
from an interface name.

### PC/SC sharing

At the v1 baseline, [`DesktopSmartCardDevice.Connect`](https://github.com/Yubico/Yubico.NET.SDK/blob/731225e0f1747f9d54e621409e24017d14503ba5/Yubico.Core/src/Yubico/Core/Devices/SmartCard/DesktopSmartCardDevice.cs#L121-L154)
opens `SHARED` unless `CoreCompatSwitches.OpenSmartCardHandlesExclusively` requests `EXCLUSIVE`.
V2 defaults to strict `SmartCardSharing.Exclusive`: contention throws `ConnectionInUseException`
without a shared retry. Select `Shared` to open shared or `ExclusiveWithSharedFallback` to try exclusive
first and permit a shared retry. Set `SmartCardConnectionFactory.DefaultSharing` before discovery or
monitoring, or pass the policy to an individual factory. See [Core PC/SC sharing](../../src/Core/README.md#pcsc-sharing)
for factory snapshots, discovery effects, and card-state limits.

### Secure Channel (SCP) Session Construction

`ProtocolFactory`, `ISmartCardProtocol`, and `PcscProtocolScp` are internal implementation machinery in v2.
Most applications should pass SCP key parameters to the applet's `Create{Applet}SessionAsync(...)` entry point.
Advanced callers that intentionally work below applet semantics can establish SCP through
`RawSmartCardSession`. This composable method borrows the caller's device, live SCP parameters and
firmware value. The callback's returned task must represent all work using the raw session:

```csharp
using System;
using System.Threading;
using System.Threading.Tasks;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Protocols.SmartCard.Scp;
using Yubico.YubiKit.Core.Sessions;

static async Task WithRawScpAsync(
    IYubiKey device,
    ScpKeyParameters scpParameters,
    FirmwareVersion firmwareVersion,
    Func<RawSmartCardSession, CancellationToken, Task> action,
    CancellationToken cancellationToken)
{
    await using RawSmartCardSession raw = await device.CreateRawSmartCardSessionAsync(
        scpParameters,
        firmwareVersion,
        cancellationToken: cancellationToken);
    await action(raw, cancellationToken);
}
```

Raw SCP configuration is applied before channel establishment and cannot be changed afterward. The raw session
reuses Core's SCP processor and exchange guard. Do not log real keys or sensitive APDU payloads.
The caller keeps parameter owners alive through the awaited method, then disposes them and clears
independent source buffers in its own `finally`. `StaticKeys` copies its source arrays;
`Scp03KeyParameters` retains and disposes that exact key owner. SCP11 parameters retain the supplied
key/certificate objects and copy only the certificate collection; disposing them disposes the retained
private key and certificates, not the public-key wrapper. If construction fails, the caller still owns
the private key and certificates.

Raw setup does not select an applet. A later plain `SelectAsync` does not rebuild the existing SCP graph
or prove the selected applet retained secure-channel state. Use an applet's supported setup sequence;
dispose and reopen after uncertain state rather than treating reselect as generic recovery.
See [Raw Access Tiers](../architecture/raw-access-tiers.md) for ownership and recovery rules.

## Session Lifecycle

V2 PIV uses `Yubico.YubiKit.Piv.Slot` and shared `Core.Cryptography.KeyType` for slot and algorithm selection.
Applets enforce their own prerequisites. Use `IApplicationSession.IsSupported` for optional firmware hints;
see [PIV feature queries and metadata](../../src/Piv/README.md#feature-queries-and-key-metadata).

Each applet session publishes its firmware feature gates in a nested `Features` class, for example
`PivSession.Features.Metadata`, `OathSession.Features.RenameCredential`, or
`ManagementSession.Features.DeviceReset`. Pass a gate to `session.IsSupported(...)` to check whether the
session's firmware version is new enough, for example to hide a menu item. The check covers firmware only;
the operation still enforces its own prerequisites and reports its own errors, so you don't need to check
first. `EnsureSupports` is protected implementation machinery and is not available to callers.

V2 application sessions own their protocol machinery. A direct static `CreateAsync(connection, ...)`
borrows the supplied connection; the `IYubiKey` convenience extension owns its hidden connection.
Keep an explicit connection scope outside a borrowed session scope so session cleanup runs first.
These are both public entry points, not a requirement to use an internal protocol factory.

Fully await and serialize each public workflow before disposing the session and its dependencies.
The exchange guard drains an admitted protocol exchange, not every continuation of a multi-command
operation or WebAuthn ceremony. Do not dispose the active session from a prompt/notification callback,
synchronously or asynchronously; let the enclosing owner dispose it after the workflow returns.
Keep caller input valid and unchanged until the actual operation task is terminal. Canceling an outer
`WaitAsync` wait does not establish native completion, buffer release or safe connection reuse.

Readiness and firmware have different sources: applet initialization selects/discovers state before
publishing readiness, raw FIDO channel initialization can be lazy, and raw HID sessions do not expose
their protocol-discovered firmware through the inherited session property. A configured override or
Security Domain's assumed version is not a measurement of physical firmware. The public authentication
flag records protocol setup; it is not a continuing authorization check or proof of host-management authority.

Migration review is required for code that:

- Constructs sessions directly from v1 device objects.
- Relies on synchronous disposal where v2 uses async cleanup.
- Reuses one connection across multiple applet sessions.
- Depends on implicit transport selection.

Every v2 applet package exposes an `IYubiKey.Create{Applet}SessionAsync(...)` extension method (for example `CreatePivSessionAsync`, `CreateCtap2SessionAsync`, `CreateOathSessionAsync`, `CreateOpenPgpSessionAsync`, `CreateSecurityDomainSessionAsync`, `CreateHsmAuthSessionAsync`, `CreateYubiOtpSessionAsync`) and `Yubico.YubiKit.Management` exposes `CreateManagementSessionAsync`. These are the preferred v2 entry points: they open the correct connection/transport and construct the session in one call. Treat the underlying connection handling, transport selection defaults, and SCP key parameter plumbing as assisted rather than automatic until the specific v1 call site is reviewed.

Pass creation policy to the static factory or `IYubiKey` extension in `SessionCreationOptions`.
`SessionCreationOptions.UserPresencePrompt` carries one `IUserPresencePrompt` implementation across PIV,
FIDO2/WebAuthn, OATH, OpenPGP, YubiOTP, and YubiHSM Auth. This is touch notification only; PIN, PUK, password,
and key parameters remain explicit unless an applet documents a separate credential-prompt or retry helper.

`UserPresenceContext` also carries `Operation` (a stable per-applet identifier from `UserPresenceOperations`,
always set on SDK-created contexts) and `Intent` (optional application-supplied text attached with
`UserPresenceIntent.BeginScope("...")` around the SDK call). Neither has a v1 equivalent; adopting them when
migrating a v1 touch callback is optional. See `map:user-presence-operation-and-intent` in `v1-to-v2-map.yml` and
`docs/usage/user-interaction.md`.

### Exception contracts

When migrating `Yubico.Core.Iso7816.ApduException`, distinguish a rejected command from malformed data.
See `map:core-apdu-and-bad-response-exceptions` in the migration map.

- `ApduException` reports an unsuccessful status word from the device, and `StatusWord` always holds that status word.
- `BadResponseException` (namespace `Yubico.YubiKit.Core`) reports device data that is malformed or fails
  verification. Protocols and applet sessions throw it, with the decoding error as `InnerException` when
  there is one.
- Generic codecs, which do not know where their input came from, throw `FormatException` (`TlvReader`,
  `Base32`). Encoded key material throws `CryptographicException`.
- `InvalidOperationException` reports an operation that succeeded where the protocol required another outcome.

Replace reads of `ApduException.SW` with `ApduException.StatusWord` and remove null checks. Raw responses
still expose `ApduResponse.SW`. Review `catch` clauses and exception filters as well: the compiler cannot
tell you when an operation throws a different exception type.

#### Exception API changes

| V1 | V2 |
|---|---|
| `new ApduException()`, `new ApduException(message)` or `new ApduException(message, innerException)` | `new ApduException(sw, message)` or `new ApduException(sw, message, innerException)`, where `sw` is the unsuccessful status word the device returned. 0x9000 throws `ArgumentOutOfRangeException`. `ApduException.FromResponse` and `FromStatusWord` reject 0x9000 the same way. To report malformed response data, throw `BadResponseException` instead. |
| `ApduException.SW` | `ApduException.StatusWord` is a get-only `short` and never 0x9000. Replace nullable access such as `ex.SW.Value` or `ex.SW ?? fallback` with `ex.StatusWord`. `Cla`, `Ins`, `P1` and `P2` remain settable `byte?`. |

#### Exceptions callers catch

| Module | Operation or input | V2 behavior |
|---|---|---|
| PIV | Rejected PIN, PUK or biometric verification | Read `PivAuthenticationException.RetriesRemaining` before deciding whether to retry. |
| PIV | `GenerateKeyAsync` when the response is not a public key of the requested type | `BadResponseException` |
| PIV | A malformed or unverifiable response to `AuthenticateAsync`, `VerifyUvAsync`, `GetSerialNumberAsync`, `GetPinAttemptsAsync`, `SignOrDecryptAsync`, `DecryptAsync`, `CalculateSecretAsync`, the metadata methods, the PIN-only methods, and the CHUID, CCC, ADMIN DATA and Key History readers | `BadResponseException`. The data objects' `TryDecode` methods still return `false` for malformed data. |
| PIV | Session creation when the PIV version response is shorter than 3 bytes | `BadResponseException` |
| PIV | `GetCertificateAsync` when the stored certificate has corrupt compressed data, a Net iD header that is truncated or does not match the decompressed length, more than 64 KiB after decompression, or is not a valid X.509 certificate | `BadResponseException`, with the decoding error as `InnerException` when one exists. An unknown compression mode still throws `NotSupportedException`. |
| PIV | `AttestKeyAsync` when the response is not a valid X.509 certificate | `BadResponseException` |
| PIV | `ResetAsync` or `EnablePinProtectedModeAsync`, if the YubiKey accepts the empty PIN or PUK sent to block it | `InvalidOperationException`. `ResetAsync` does not send RESET. |
| OpenPGP | Session creation, `GetApplicationRelatedDataAsync`, `ApplicationRelatedData.Parse`, `DiscretionaryDataObjects.Parse` and `ExtendedLengthInfo.Parse` with a malformed AID, capabilities, algorithm attributes, PIN status, generation times, UIF or extended length field | `BadResponseException`, with the parser's exception as `InnerException` |
| OpenPGP | `GetPinStatusAsync`, `GetUifAsync` and `GetSupportedAlgorithmsAsync` with a malformed or empty data object | `BadResponseException` |
| OpenPGP | `GetKdfAsync`, and the PIN, Admin PIN and Reset Code operations that read the KDF configuration, when it is malformed | `BadResponseException`. The session sends no credential. `Kdf.Parse` still throws `FormatException`. |
| OpenPGP | `GetCertificateAsync` when the stored data is not a valid X.509 certificate | `BadResponseException`, with the `CryptographicException` as `InnerException` |
| OpenPGP | `ResetAsync` when the card accepts the PIN sent to block it | `InvalidOperationException`. The session sends no TERMINATE. |
| OpenPGP | `UifExtensions.ParseUif` with empty input | `ArgumentException` |
| Core | `TlvReader` with malformed data, a missing, unexpected or repeated tag, or leftover bytes | `FormatException`. Application sessions still report malformed device responses as `BadResponseException`; see [TLV data](#tlv-data). |
| Core | `Base32.Decode` with malformed text | `FormatException`. An overlapping or too small destination still throws `ArgumentException`. OATH `CredentialData.ParseUri` still throws `ArgumentException` for a malformed secret, with the `FormatException` as `InnerException`. |
| Core | `AsymmetricPublicKey` or `Curve25519PublicKey.CreateFromSubjectPublicKeyInfo` with an X25519 or Ed25519 value that is not 32 bytes, and `AsymmetricPrivateKey` or `ECPrivateKey.CreateFromPkcs8` with an EC private value of the wrong length | `CryptographicException`, with the `ArgumentException` as `InnerException`. `CreateFromValue` and `CreateFromParameters` keep `ArgumentException`. |
| Core | `RSAPublicKey.CreateFromParameters` without a modulus or exponent, and `RSAPrivateKey.CreateFromParameters` without any one component | `ArgumentException` with `ParamName` `parameters`, from the factory |
| Core | `ECPrivateKey.CreateFromParameters` or `CreateFromPkcs8` with a public point, on a curve the host cryptography provider does not support | `PlatformNotSupportedException` |
| Core | `MultiString.GetBytes` with a null element | `ArgumentException` |
| Core | A smart-card response shorter than its 2-byte status word, in any SmartCard session or `RawSmartCardSession` | `BadResponseException`. Constructing an `ApduResponse` from fewer than 2 bytes still throws `ArgumentException`. If this happens while a Security Domain session opened with SCP key parameters sets up the secure channel, the session throws `SecureChannelException` with the `BadResponseException` as `InnerException`. |
| Core | SCP11 setup when the Security Domain public key (tag 5F49) is not a 65-byte uncompressed P-256 point or is not on the curve | `BadResponseException`. For an off-curve point, `InnerException` is a `CryptographicException`. A Security Domain session opened with SCP key parameters throws `SecureChannelException` instead, with the `BadResponseException` as `InnerException`. |
| Core | FIDO HID framing from the YubiKey: a short or mismatched INIT response, a declared length above the maximum, a response to another command, or a packet with the wrong size, channel, initialization bit or sequence number, in `RawCtapHidSession`, CTAP2 over HID and Management over FIDO HID | `BadResponseException`. `CTAPHID_ERROR`, overlapping exchanges and disposal still throw `InvalidOperationException`. |
| Core | An OTP HID report of the wrong size, in `RawOtpHidSession` and in YubiOTP and Management over OTP HID, and an empty OTP device-information response | `BadResponseException` |
| CTAP2 | A malformed response to session creation, `GetInfoAsync`, the GetInfo refresh after `ResetAsync`, `MakeCredentialAsync`, `GetAssertionAsync`, `GetNextAssertionAsync`, credential management, bio enrollment, large-blob storage, and `ClientPin` retry, key-agreement and token responses | `BadResponseException`, with the decoding error as `InnerException`. Public decoders such as `AuthenticatorInfo.Decode` keep their own exception types, and PIN validation keeps `ArgumentException`. |
| CTAP2 | `ClientPin` when the authenticator's key-agreement key is not an EC2 P-256 key with algorithm -25, 32-byte coordinates and a point on the curve, or the encrypted token has the wrong length | `BadResponseException`. Exceptions from a custom `IPinUvAuthProtocol` or the host cryptography provider propagate unchanged. |
| CTAP2 | Large-blob reads with too many or oversized fragments, or unusable large-blob limits in GetInfo | `BadResponseException`. An array that exceeds the local limit when writing still throws `InvalidOperationException`. |
| WebAuthn | Either ceremony when the GetInfo, makeCredential or getAssertion response is malformed, as in the first CTAP2 row, or `MakeCredentialAsync` when the credential public key in the response is malformed | `BadResponseException` |
| WebAuthn | Either ceremony when the client's key agreement reads an authenticator key-agreement key that fails the same checks as `ClientPin` | `BadResponseException`. Host cryptography provider failures propagate unchanged. |
| WebAuthn | `ObjectDisposedException` while an extension prepares its output | The exception propagates. `CborContentException`, `BadResponseException` and other `InvalidOperationException`s still omit only that extension's output. |
| WebAuthn | An `OperationCanceledException` from a token other than the one the ceremony passed in, such as a backend timeout, while the client reads the PIN retry count for a credential prompt | Propagates |
| Security Domain | `GetCardRecognitionDataAsync` when tag 0x73 is absent or empty | `BadResponseException` |
| Security Domain | `GetCertificatesAsync` when a stored entry is not an X.509 certificate | `BadResponseException`, with the `CryptographicException` as `InnerException` |
| Security Domain | `PutKeyAsync` when the acknowledgment has the wrong length, key version, checksum or key check value | `BadResponseException`. The YubiKey may already have stored the key; check with `ListKeyInformationAsync` before retrying. |
| YubiHSM Auth | `GetManagementKeyRetriesAsync` when the response does not hold one or two data bytes | `BadResponseException` |

#### Handle device rejections and malformed data

Catch `ApduException` for a status word the YubiKey returned; `StatusWord` is always set, so code that checked
`SW.HasValue` to tell a rejection from malformed data can drop that check. Catch `BadResponseException` for
device data the SDK cannot use, where v1 code caught `MalformedYubiKeyResponseException`. Around your own
`TlvReader` or `Base32` calls, catch `FormatException`. This fragment assumes an open `PivSession session`, a
`CancellationToken cancellationToken`, and these imports:

```csharp
using System.Security.Cryptography.X509Certificates;
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Piv;

try
{
    using X509Certificate2? certificate = await session.GetCertificateAsync(Slot.Authentication, cancellationToken);
    // Use the certificate.
}
catch (ApduException ex)
{
    // The YubiKey rejected the command; StatusWord is the status word it returned, never 0x9000.
    Console.WriteLine($"The YubiKey rejected the request with SW 0x{ex.StatusWord:X4}.");
}
catch (BadResponseException ex)
{
    // The YubiKey returned data the SDK cannot use. The message contains no response bytes.
    Console.WriteLine($"The certificate data is malformed: {ex.Message}");
}
```

## Common Migration Recipes

These examples show the shape of common v1 code and the closest v2 pattern. They are intentionally small and source-backed. Treat examples that write applet state, credential material, keys, PINs, PUKs, access codes, or slot configuration as human-reviewed migrations even when the session or member mapping is clear.

### Device Discovery

V1 discovery returned v1 device objects synchronously:

```csharp
using Yubico.YubiKey;

var devices = YubiKeyDevice.FindByTransport(Transport.All).ToList();
var device = devices.First();
```

V2 discovery is async and returns physical `IYubiKey` instances with explicit available connections:

```csharp
using Yubico.YubiKit.Core.Devices;

var devices = await YubiKeyManager.FindAllAsync(
    ConnectionType.All,
    cancellationToken: cancellationToken);
var device = devices.First();
```

Migration notes:

- Replace synchronous enumeration assumptions with async flow and cancellation support.
- Every Find uses fresh per-call evidence, without global cache or monitoring. `interfaces` restricts
  enumeration/probes, not just results; discover All and filter locally to preserve composite slots.
- Build continuous membership from `WatchAsync` replay through `SnapshotComplete`, then apply live changes.
- Both versions can group one physical YubiKey's interfaces. In v2, use `AvailableConnections` to inspect
  the slots in the observed view; scope and incomplete evidence can limit that view.
- If v1 code filtered by `Transport.HidFido`, `Transport.UsbSmartCard`, or NFC-specific behavior, review the v2 `ConnectionType` choice rather than applying a mechanical enum rename.
- To select one device, use `YubiKeyManager.FindFirstAsync(predicate, cancellationToken: ct)` (throws
  `InvalidOperationException` when none match) or `FindFirstOrDefaultAsync(...)` (returns `null`).

### Device Info

V1 code often read device metadata directly from the discovered device:

```csharp
using Yubico.YubiKey;

var device = YubiKeyDevice.FindAll().First();
Console.WriteLine(device.SerialNumber);
Console.WriteLine(device.FirmwareVersion);
```

V2 exposes optional last-known metadata through Core's `IYubiKey.CachedDeviceInfo` without I/O.
For live device information, use the Management package:

```csharp
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Management;

var device = await YubiKeyManager.FindFirstAsync(cancellationToken: cancellationToken);
await using var session = await device.CreateManagementSessionAsync(
    cancellationToken: cancellationToken);

var info = await session.GetDeviceInfoAsync(cancellationToken);
Console.WriteLine(info.SerialNumber);
Console.WriteLine(info.VersionName);
```

Migration notes:

- Use nullable `CachedDeviceInfo` when last-known metadata is sufficient; it can remain historical after
  disconnect/configuration changes. Use a Management session when current capability/configuration state
  matters. A live read does not promise to update discovery metadata.
- Some v1 metadata properties moved into richer v2 fields. For example, v1 `FirmwareVersion` often corresponds to `DeviceInfo.FirmwareVersion` for comparisons and `DeviceInfo.VersionName` for display.
- Reuse one session for multiple Management operations instead of creating repeated one-shot sessions.
- Configuration changes are persistent and may reboot the device; keep read-only device-info migrations separate from configuration migrations.
- The snippet uses `YubiKeyManager.FindFirstAsync(...)`, the one-shot single-device discovery helper; see `map:core-find-first-discovery-helpers` in `v1-to-v2-map.yml`.

Account for these decoder differences when porting metadata code:

- V1 [`IYubiKeyDeviceInfo.ChallengeResponseTimeout`](https://github.com/Yubico/Yubico.NET.SDK/blob/731225e0f1747f9d54e621409e24017d14503ba5/Yubico.YubiKey/src/Yubico/YubiKey/IYubiKeyDeviceInfo.cs#L144)
  is a `byte`. V2 `DeviceInfo.ChallengeResponseTimeout` is `byte?`; `null` means the field was not reported.
- V1 [`GetYubiKeyCapabilities`](https://github.com/Yubico/Yubico.NET.SDK/blob/731225e0f1747f9d54e621409e24017d14503ba5/Yubico.YubiKey/src/Yubico/YubiKey/YubiKeyDeviceInfo.cs#L458-L464)
  reads a one-byte or signed two-byte value. V2 reads ordinary USB/NFC and reset-blocked masks as unsigned
  32-bit `DeviceCapabilities`, preserving unnamed bits and allowing leading zeros. Out-of-range values fail
  with `BadResponseException`; Management configuration writes still use two-byte masks.
- V1 [`GetDeviceInfoResponseHelper`](https://github.com/Yubico/Yubico.NET.SDK/blob/731225e0f1747f9d54e621409e24017d14503ba5/Yubico.YubiKey/src/Yubico/YubiKey/GetDeviceInfoResponseHelper.cs#L54-L59)
  adds every tag to a dictionary, so a repeated tag fails. V2 rejects repeated known top-level fields and
  ignores well-formed unknown top-level fields, including repeats. In the nested version qualifier, the last
  occurrence of a child tag wins. TLV encoding checks still apply.

Current Management qualifications matter when porting configuration and metadata consumers:

- Write/reset checks use effective session firmware, including the 5.7.0 gate on `IsNfcRestricted = true`.
  NFC restriction also requires NFC-capable hardware. Use USB power for three seconds for documented recovery;
  an encoded false restriction request is not a verified recovery route.
- `DeviceConfig` uses nullable properties, not a builder. Null omits a field; non-null capability masks
  and flags replace complete fields. Exact USB `None` is rejected, but supported-device mask validation
  is not comprehensive. Keep a supported USB application and a recovery route.
- Current-code authorization applies to each protected write. Remove a configuration lock by supplying
  the current code and sixteen zero replacement bytes in the same command; do not assume Bio MPE reset
  recovers a lost Management code. Combined reset applies to Bio MPE FIDO/PIV/shared PIN, retaining F9.
- Current Core FIPS capability/approval decoding has a bit-mapping issue; derived masks/filters cannot
  establish application approval. Product flag bits can remain in `FormFactor`, so exact base-enum filters
  can miss flagged devices. `IsFips` is a distinct manufacturing indicator, not an active mode.

See the [Management task guide](../../src/Management/README.md) for request options, source-buffer cleanup
and reboot/reconnection responsibilities. The separate `v1-to-v2-gaps.md` is a historical baseline, not a
current API reference.

### Applet Session Creation

V1 applet sessions were commonly constructed directly from the v1 device object:

```csharp
using Yubico.YubiKey.Piv;

using var piv = new PivSession(device);
```

V2 uses async applet-specific extension methods on `IYubiKey`:

```csharp
using Yubico.YubiKit.Piv;

await using var piv = await device.CreatePivSessionAsync(
    cancellationToken: cancellationToken);
```

Migration notes:

- Prefer `Create{Applet}SessionAsync(...)` over manually opening a connection and constructing the session.
- Use `await using` because v2 sessions and owned connections are async-disposable.
- Review transport selection for applets that can use more than one connection type, especially FIDO2 and YubiOTP.

### PIV: Generate a Key Pair

V1 generated a PIV key pair through `PivSession.GenerateKeyPair(...)`:

```csharp
using Yubico.YubiKey.Piv;

using var piv = new PivSession(device);
piv.KeyCollector = keyCollector;

var publicKey = piv.GenerateKeyPair(
    PivSlot.Authentication,
    PivAlgorithm.EccP256,
    PivPinPolicy.Default,
    PivTouchPolicy.Default);
```

V2 uses async PIV operations and explicit caller-owned sensitive buffers:

```csharp
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Piv;

await using var piv = await device.CreatePivSessionAsync(
    cancellationToken: cancellationToken);

// Evaluation only: the installed active key must be this 24-byte factory value.
byte[] managementKey = PivSession.DefaultManagementKey.ToArray();
try
{
    await piv.AuthenticateAsync(managementKey, cancellationToken);

    var publicKey = await piv.GenerateKeyAsync(
        Slot.Authentication,
        KeyType.P256,
        new KeyCreationOptions
        {
            PinPolicy = PinPolicy.Default,
            TouchPolicy = TouchPolicy.Default
        },
        cancellationToken);
}
finally
{
    CryptographicOperations.ZeroMemory(managementKey);
}
```

Migration notes:

- This is a state-mutating operation and requires management-key authentication in v2.
- Replace v1 key-collector assumptions with explicit credential collection and zeroing around the v2 call site.
- Review algorithm, slot, PIN policy, and touch policy values manually; names and defaults are not guaranteed to be one-to-one.

### FIDO2: Read Authenticator Info

V1 exposed authenticator info from the constructed session:

```csharp
using Yubico.YubiKey.Fido2;

using var fido = new Fido2Session(device);
var info = fido.AuthenticatorInfo;
```

V2 reads fresh authenticator info asynchronously:

```csharp
using Yubico.YubiKit.Ctap2;

var info = await device.GetCtap2InfoAsync(cancellationToken: cancellationToken);
```

For several FIDO2 operations, keep the session open:

```csharp
await using var fido = await device.CreateCtap2SessionAsync(
    cancellationToken: cancellationToken);

var info = await fido.GetInfoAsync(cancellationToken);
```

Migration notes:

- V2 does not treat authenticator info as a cached session property; call `GetInfoAsync(...)` when fresh data matters.
- USB FIDO normally uses HID FIDO first. If v1 code depended on smart-card FIDO2 or SCP, set `PreferredConnectionType` and `ScpKeyParameters` in `SessionCreationOptions` explicitly.
- Operations such as make credential, get assertion, reset, and credential management still need flow-specific review for PIN/UV, user presence, and extension behavior.

### OATH: Add and Calculate Credentials

V1 OATH code used synchronous credential APIs and string-based secrets:

```csharp
using Yubico.YubiKey.Oath;

using var oath = new OathSession(device);
oath.KeyCollector = keyCollector;

var credential = new Credential
{
    Issuer = "Yubico",
    AccountName = "alice@example.com",
    Type = CredentialType.Totp,
    Secret = "JBSWY3DPEHPK3PXP",
    Digits = 6
};

oath.AddCredential(credential);
var codes = oath.CalculateAllCredentials();
```

V2 separates credential data, async storage, and async calculation:

```csharp
using Yubico.YubiKit.Oath;

await using var oath = await device.CreateOathSessionAsync(
    cancellationToken: cancellationToken);

using var credentialData = CredentialData.ParseUri(
    "otpauth://totp/Yubico:alice@example.com?secret=JBSWY3DPEHPK3PXP&issuer=Yubico&algorithm=SHA1&digits=6&period=30");

await oath.PutCredentialAsync(credentialData, cancellationToken: cancellationToken);
var codes = await oath.CalculateAllAsync(cancellationToken: cancellationToken);
```

Migration notes:

- `CredentialData.ParseUri(...)` decodes the OATH URI into v2 credential data and clears its temporary decoded bytes. Dispose the returned instance after use. URI/Base32 strings are immutable and cannot be cleared.
- If you construct `CredentialData` manually, supply decoded bytes to `Secret`. Initialization makes a private owned copy; always clear the original input in a `finally`, including construction and PUT failure paths.
- If the OATH applet is password-protected, derive and validate the access key explicitly with byte buffers that can be zeroed.
- Adding, deleting, renaming, or setting keys mutates persistent OATH state and should be reviewed manually.

#### Calculation and validation failures

Explicit calculation timestamps must be nonnegative Unix seconds. TOTP windows must fit in `Int64`, including
the exclusive end; the SDK does not impose a calendar-year limit. HOTP uses the timestamp only as result metadata.
Invalid known timestamps are rejected before individual CALCULATE; aggregate custom-period bounds are checked
when the response identifies the credential's period.

`CalculateAsync` returns `Task<Memory<byte>>` for the raw HMAC. Consumers own the writable bytes and can clear
them directly with `CryptographicOperations.ZeroMemory(hmac.Span)`. The SDK does not clear caller inputs.

A failed device-HMAC verification throws `BadResponseException`. An access-key rejection reported by the
device retains its `OathException` and raw status; that rejection does not by itself prove a mistyped password.

#### Reset refreshes the session

V1 `OathSession.ResetApplication()` sends RESET and SELECT on the same connection. V2 `ResetAsync` likewise
reselects and refreshes the same OATH session after success. Read the new identity and salt from that
session, and discard pre-reset credential objects. If SCP was configured, the session establishes it again
with the original caller-owned parameters; keep them alive and unchanged through disposal. If reinitialization
fails after confirmed reset, the session ends. See [reuse the session after reset](../../src/Oath/README.md#reuse-the-session-after-reset).

### YubiOTP: HMAC-SHA1 Challenge-Response

V1 used OTP operation builders for slot programming and calculation (historical v1 example):

```csharp
using Yubico.YubiKey.Otp;

using var otp = new OtpSession(device);

otp.ConfigureChallengeResponse(Slot.LongPress)
    .UseHmacSha1()
    .UseKey(hmacKey)
    .UseSmallChallenge()
    .Execute();

var response = otp.CalculateChallengeResponse(Slot.LongPress)
    .UseYubiOtp(false)
    .UseChallenge(challenge)
    .GetDataBytes();
```

V2 uses explicit slot configuration objects and async session methods. This application-dependent fragment
requires an `IYubiKey device`, owned `byte[] hmacKey` of exactly 20 bytes, owned `byte[] challenge` of
1–63 bytes, and a `CancellationToken cancellationToken`. Slot 2 must be authorized for replacement; securely
provision the key to your verifier first. No other session/connection may be open on the key. OTP HID is
selected explicitly for this USB challenge recipe rather than assuming SmartCard command parity.

```csharp
using System;
using System.Security.Cryptography;
using System.Threading;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Sessions;
using Yubico.YubiKit.YubiOtp;

Memory<byte> response = default;
try
{
    await using var otp = await device.CreateYubiOtpSessionAsync(
        new SessionCreationOptions { PreferredConnectionType = ConnectionType.HidOtp },
        cancellationToken);
    using var config = new HmacSha1SlotConfiguration(hmacKey);
    config.UseShortChallenge();

    await otp.PutConfigurationAsync(
        Slot.Two,
        config,
        cancellationToken: cancellationToken);

    response = await otp.CalculateHmacSha1Async(
        Slot.Two,
        challenge,
        cancellationToken);
    // Consume the caller-owned response with your verifier; do not log it.
}
finally
{
    CryptographicOperations.ZeroMemory(hmacKey);
    CryptographicOperations.ZeroMemory(challenge);
    // This is the documented caller-owned SDK output, not arbitrary borrowed read-only memory.
    CryptographicOperations.ZeroMemory(response.Span);
}
```

Migration notes:

- Slot mapping is semantic, not textual: v1 `ShortPress` and `LongPress` map to v2 `Slot.One` and `Slot.Two` respectively.
- Programming a slot overwrites persistent device state. Prefer slot 2 for examples and tests unless a human explicitly chooses otherwise.
- Review touch, access-code, short-challenge, update, and NDEF behavior manually before migrating production slot code.
- Short mode hashes 1–63-byte inputs as given after SDK padding; fixed mode needs exactly 64 bytes with
  your verifier's convention. Empty/64-byte short-mode boundaries need target-firmware verification.
  See the [three-layer input/payload/hashed-message explanation](../../src/YubiOtp/README.md#calculate-an-hmac-sha1-response).
- Updates send complete masked values, not patches. `currentAccessCode` authenticates a write; `accessCode`
  sets its new code. Repeat the code in both to retain protection; omission of the new code sends zeros.

### PIV: Enable PIN-Only Management Key Mode

V1 set PIN-only mode through the session, collecting the PIN and management key via `KeyCollector`:

```csharp
using Yubico.YubiKey.Piv;

using var piv = new PivSession(device);
piv.KeyCollector = keyCollector;

piv.SetPinOnlyMode(PivPinOnlyMode.PinProtected, PivAlgorithm.Aes192);
```

V2 takes the current PIN and **already active** management key explicitly. This composable method borrows
both buffers; its caller acquires them from a real credential store, keeps them alive through the awaited
call and clears them afterward in a finally scope. Securely back up the active key before enabling.

```csharp
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Piv;

static async Task EnableProtectedAdministrationAsync(
    IYubiKey device,
    ReadOnlyMemory<byte> pin,
    ReadOnlyMemory<byte> activeManagementKey,
    CancellationToken cancellationToken)
{
    await using var piv = await device.CreatePivSessionAsync(cancellationToken: cancellationToken);
    await piv.AuthenticateAsync(activeManagementKey, cancellationToken);
    await piv.EnablePinProtectedModeAsync(pin, activeManagementKey, cancellationToken);
}
```

Migration notes:

- Only PIN-protected mode can be newly enabled in v2, with `EnablePinProtectedModeAsync`. V1's `PinDerived` mode is a deprecated, weaker mechanism; v2 can still detect and recover an existing PIN-derived configuration (`GetPinOnlyModeAsync`/`RecoverPinOnlyModeAsync`) but cannot enable a new one.
- The caller must authenticate the management key explicitly before calling `EnablePinProtectedModeAsync` or `DisablePinOnlyModeAsync`; v1's `KeyCollector` handled this implicitly.
- Enabling blocks the PUK and is state-mutating; treat this as a human-reviewed migration like other PIV write operations.
- Reopen the session and use `RecoverPinOnlyModeAsync(pin)` before privileged administration. Detection alone
  reads ADMIN DATA. Call `DisablePinOnlyModeAsync()` after authentication to disable; it takes no PIN or key. If
  ADMIN DATA is absent, is not a recognizable ADMIN DATA record, or records no PIN-only mode, nothing is written. Otherwise the SDK restores the type-appropriate public
  default management key, deletes PRINTED, then ADMIN DATA. The PUK remains blocked.
- Each transition spans separate commands without rollback. After failure, inspect objects and credential
  state, reauthenticate with the active key and use your backup to complete recovery. Raw PIN/key/retry changes
  leave related recovery objects unchanged. See the [complete reopen/recover/disable task](../../src/Piv/README.md#enable-reopen-recover-and-disable-pin-protected-administration).
- Opt in to coordinated recovery metadata with `SetManagementKeyWithMetadataAsync`,
  `ChangePinWithMetadataAsync`, and `SetPinAttemptsWithMetadataAsync`. Specify `ManagementKeyStorage`
  explicitly for rotation; this changes storage, not full PIN-only mode or the PUK state. PIN changes
  re-derive a compatible derived-only key, and retry-limit changes refuse any legacy derivation salt
  before restoring factory PIN/PUK values on supported configurations. See the
  [credential-change prerequisites and failure contract](../../src/Piv/README.md#credential-changes-with-pin-only-metadata).

### OATH: Check Password Protection and Retry a Locked Operation

V1 exposed a persistent `IsPasswordProtected` flag and relied on `KeyCollector` for transparent retry:

```csharp
using Yubico.YubiKey.Oath;

using var oath = new OathSession(device);
oath.KeyCollector = keyCollector;

if (oath.IsPasswordProtected)
{
    var codes = oath.CalculateAllCredentials();
}
```

V2 exposes the same persistent signal and an explicit, module-appropriate retry helper instead of a global
`KeyCollector`. This composable method takes ownership of an already acquired UTF-8 password array;
its caller must not use that array afterward. The password remains alive through the retry helper and
is cleared even if session creation, derivation or the operation fails:

```csharp
using System;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Oath;

static async Task ReadCodesAsync(
    IYubiKey device,
    byte[] ownedPassword,
    CancellationToken cancellationToken)
{
    try
    {
        await using var oath = await device.CreateOathSessionAsync(
            cancellationToken: cancellationToken);

        var codes = await oath.AuthenticateAndRetryAsync(
            ct => oath.CalculateAllAsync(cancellationToken: ct),
            _ => Task.FromResult<ReadOnlyMemory<byte>>(ownedPassword),
            cancellationToken);
        Console.WriteLine($"Returned {codes.Count} credential entries.");
    }
    finally
    {
        CryptographicOperations.ZeroMemory(ownedPassword);
    }
}
```

Migration notes:

- `IsPasswordProtected` reflects whether the device has a password configured at all, independent of `IsLocked`'s per-session unlock state.
- `AuthenticateAndRetryAsync` retries the wrapped operation exactly once after a successful `ValidateAsync`; it is not an unbounded retry loop like v1's `KeyCollector`.
- The helper requests the password only after a locked-operation response and clears its derived access
  key, not the password memory returned by the callback. Returned `Code` strings have their own immutable
  lifetime; clearing the password does not erase those results.
- Catch `OathException` for device-reported access-key rejection or a locked applet, and inspect `Reason` and
  `StatusWord`. The `WrongPassword` category does not by itself prove a mistyped password. Handle device-HMAC
  verification failure separately as `BadResponseException`, rather than treating it as another password prompt.

## Application Sections

### PIV

Use `Yubico.YubiKit.Piv` for PIV operations. Review authentication, PIN/PUK handling, key import/generation, certificate management, and APDU-level customization manually because lifecycle and security-sensitive buffer handling can differ between v1 and v2.

V2 provides PIN-only management-key mode (`GetPinOnlyModeAsync`, `EnablePinProtectedModeAsync`, `DisablePinOnlyModeAsync`, `RecoverPinOnlyModeAsync`)
and typed CHUID, CCC, ADMIN DATA, and Key History objects. V2 can recover existing PIN-derived modes but
cannot newly enable them. See `map:piv-pin-only-mode` and `map:piv-typed-data-objects` in `v1-to-v2-map.yml`.

Replace v1's `PivSession.PinVerified` property with `await session.IsPinVerifiedAsync()`. It asks the YubiKey
on every call without sending a PIN. See `map:piv-pin-verified` in `v1-to-v2-map.yml`. V1's
`ImportCertificate(slot, certificate, compress)` maps to `StoreCertificateAsync`, whose default
`CertificateCompression.Never` matches v1's uncompressed default. See `map:piv-certificate-compression`.

Migrate v1 touch notification to
`SessionCreationOptions.UserPresencePrompt`. This does not collect or retry a PIN, PUK, or management key.

To import a private key, pass the PIN and touch policies in `KeyCreationOptions` to `PutKeyAsync`.
Keep the key alive until the task completes. Use `SlotMetadata.GetPublicKey()` to read the public key
as an `IPublicKey` and `RawPublicKey` for its device encoding.

Typed CHUID/CCC readers require the SDK provisioning shape; raw object access supports inspection of other
encodings. ADMIN timestamps currently use trimmed little-endian Unix seconds, differing from Python's fixed
four-byte big-endian field. Coordinate cross-tool migration rather than assuming byte compatibility.
`ResetAsync` refuses configured biometrics before consuming PIN/PUK retries; use the product's device-reset
procedure in that case. Normal PIV reset retains F9 attestation material and consumes PIN/PUK retries before
RESET. After confirmed RESET, the same session reselects PIV, refreshes its state, and reestablishes any
configured SCP using the original caller-owned parameters. Keep those parameters alive through reset. Failure
to restore selection or SCP ends the session; metadata refresh can fail after mutation. Preserve backups and
inspect fresh state before repeating reset.

### FIDO2

Use `Yubico.YubiKit.Ctap2` for FIDO2 authenticator operations over CTAP2. Review transport selection, PIN/UV flows, credential management, and authenticator state assumptions manually. See `map:ctap2-semantic-rename` in `v1-to-v2-map.yml` for the current package/session/factory rename.

For v1's COSE key classes and `CoseAlgorithmIdentifier`, see [Asymmetric key and COSE types](#asymmetric-key-and-cose-types).

Touch notification uses `SessionCreationOptions.UserPresencePrompt`. FIDO HID can report the live
`DeviceWaiting` signal; smart-card FIDO uses policy-based notification. PIN and UV input remain separate.

`AuthenticatorInfo`, `FingerprintSensorInfo`, `EnrollmentSampleResult`, `CredentialMetadata`, and
`RelyingPartyInfo` expose original CBOR in `RawData` for fields the typed model does not cover. See
`map:fido2-forward-compat-raw-data` in `v1-to-v2-map.yml`. `AuthenticatorInfo.VendorPrototypeConfigCommands`
uses `IReadOnlyList<ulong>` for CTAP GetInfo key `0x15`; do not narrow those IDs to `int` or `uint`.

For retry queries and credential enumeration, see `map:fido2-openpgp-webauthn-typed-result-contracts` in the map.
Inspect the named retry fields, retain the nullable PIN power-cycle result, and dispose the credential
enumeration result after consuming its entries.

v1 `MakeCredentialParameters.AddThirdPartyPaymentExtension`, `GetAssertionParameters.RequestThirdPartyPayment`,
and `AuthenticatorData.GetThirdPartyPaymentExtension` map to `ExtensionBuilder.WithThirdPartyPayment()` for both
requests and `ExtensionOutput.TryGetThirdPartyPayment` for the assertion result. See `map:ctap2-third-party-payment` in
`v1-to-v2-map.yml`.

v1 `FingerprintSensorInfo.MaxFriendlyNameBytes` maps to `FingerprintSensorInfo.MaxTemplateFriendlyNameBytes`, which is
`int?` and `null` when the authenticator omits the value. See `map:ctap2-bio-max-friendly-name-bytes` in `v1-to-v2-map.yml`.

### WebAuthn

Use `Yubico.YubiKit.WebAuthn` for the higher-level W3C WebAuthn API. It is a new package built on top of `Yubico.YubiKit.Ctap2` (`ICtap2Session`); v1 had no equivalent package. `WebAuthnClient` accepts an optional `ICredentialPrompt` (`Yubico.YubiKit.Core.Credentials`) that supplies a PIN on demand instead of requiring `pinBytes` up front, and owns a bounded retry loop instead of v1 FIDO2 code's global, unbounded `KeyCollector` pattern; see `map:webauthn-credential-prompt` in `v1-to-v2-map.yml`.

On a key with a fingerprint enrolled, `WebAuthnClient` uses the fingerprint before the PIN. A PIN you pass as `pinBytes` takes precedence when the key permits a PIN for the operation; otherwise the fingerprint may be requested instead. Show the fingerprint instruction when the approval callback is called; a separate presence notification is not guaranteed for that request. The v1 `KeyEntryRequest.VerifyFido2Uv` KeyCollector request becomes `ICredentialPrompt.RequestUserVerificationAsync(UserVerificationContext, CancellationToken)`: return `true` for the fingerprint, `false` for the PIN, or throw `OperationCanceledException` to abandon. Its default returns `true`. A ceremony that needs a PIN and cannot obtain one fails with `WebAuthnClientErrorCode.PinRequired` rather than `NotAllowed`. Rejected or blocked PIN and fingerprint failures remain `NotAllowed` and report `WebAuthnClientException.RetriesRemaining`. See `webauthn-builtin-uv-approval` in `v1-to-v2-map.yml`.

WebAuthn touch notification is the separate `IUserPresencePrompt` supplied in the FIDO session's
`SessionCreationOptions`; over FIDO HID it receives the authenticator's live wait signal.

Pass `WebAuthnClientOptions` to the constructor or `CreateWebAuthnClientAsync`. The required synchronous
`RpIdValidator(WebAuthnOrigin origin, string rpId)` governs RP syntax and the application's full caller/RP
binding policy. The SDK invokes it before device I/O with wire-valid RP text. False or non-cancellation
exceptions produce `Security`; cancellation propagates. Null/empty or unencodable RP text produces
`InvalidRequest`. The SDK does not implement a domain parser, IDNA conversion, or browser binding policy.
See [WebAuthn RP authorization](../../src/WebAuthn/README.md#rp-authorization-belongs-to-the-application)
for examples, origin limits, and independent RP-server checks.

Use `MakeCredentialAsync` and `GetAssertionAsync` for ceremonies. For `WebAuthnClientException`, inspect
`Code` for the `WebAuthnClientErrorCode` value. Lower-level exceptions can also propagate.
PRF and large-blob results can expose
caller-owned writable plaintext; clear it after its last use. Record copies alias the same storage, and
an absent blob is distinct from an empty one.

### OATH

Use `Yubico.YubiKit.Oath` for TOTP/HOTP credential management and code calculation. Review credential naming, secret handling, password flows, and time-source assumptions manually.

`IOathSession.IsPasswordProtected` reports device password state independently of session unlock state.
V2 provides `AuthenticateAndRetryAsync` and typed `OathException`/`OathFailureReason`; see
`map:oath-password-protection-state`, `map:oath-authenticate-and-retry`, and `map:oath-exception` in `v1-to-v2-map.yml`.

Touch-required credential calculations notify `SessionCreationOptions.UserPresencePrompt` from policy evidence.

v1 `Credential.Algorithm` and `Credential.Digits` map to `Credential.HashAlgorithm` and `Credential.Digits`. In v2
they are read-only and `null` when the response does not report them: `ListCredentialsAsync` fills only the hash
algorithm, and `CalculateAllAsync` fills only digits. See `oath-credential-algorithm-digits` in `v1-to-v2-map.yml`.

### YubiOTP

Use `Yubico.YubiKit.YubiOtp` for Yubico OTP configuration and slot operations. Review slot numbering, configuration flags, and write/update behavior manually.

Read device information through Management/Core. V2 has no typed OTP FIPS-mode query or legacy mode/configuration
mutator. FIPS capability and approval metadata is not OTP FIPS-mode state, and modern Management TLV writes are
not a replacement for the legacy mode command.

For NFC configuration, pass non-null URI or text content to `SetNdefConfigurationAsync`. Use `DisableNdefAsync`
for the all-zero disable request; an empty string is a configuration with an empty content field, not disable.

Use `StaticPasswordSlotConfiguration(string, KeyboardLayout)` for layout-aware static passwords and
`YubicoOtpChallengeResponseSlotConfiguration`/`CalculateYubicoOtpAsync` for Yubico OTP challenge-response.
HMAC-SHA1 and Yubico OTP key inputs of invalid length fail before device I/O. See
`map:yubiotp-static-password-keyboard` and `map:yubiotp-yubico-otp-challenge-response` in `v1-to-v2-map.yml`.

Migrate v1 `UseTouchNotifier` to `SessionCreationOptions.UserPresencePrompt`. OTP HID reports a live
`DeviceWaiting` signal. SmartCard has no authoritative wait signal and does not notify; the cached keyboard
trigger is not challenge-response `RequireTouch`. Static-password strings have the usual immutable-string cleanup tradeoff; the raw overload needs
translated scan codes, not UTF-8. OtpTool's static command translates with the selected keyboard layout
(default `ModHex`). The demo does not generate TOTP codes. HOTP accepts initial counters from 0
through 1,048,560 in steps of 16. Scan-map writes require a complete 45-entry map. Call
`ResetScanMapAsync` to request the default.
See the [YubiOTP guide](../../src/YubiOtp/README.md#constraints).

### OpenPGP

V1 exposed raw selection through `YubiKeyApplication.OpenPgp` or the OpenPGP AID, with no typed OpenPGP
session. Use `Yubico.YubiKit.OpenPgp` for typed v2 card operations. Review key slots, User/Admin PIN authorization,
KDF transitions, persistent card state and any optional secure-channel setup manually. The
[OpenPGP guide](../../src/OpenPgp/README.md) covers provisioning, recovery, raw crypto formats and resource scopes.

Only recognized VERIFY, CHANGE and Reset-Code statuses produce `OpenPgpAuthenticationException`. Inspect the
original `StatusWord`, command header and nullable `RetriesRemaining`; other statuses remain general APDU errors.
Both User verification references derive PW1 and query the User counter, not the Reset Code counter.
An ambiguous rejection is not a reason to retry automatically. See `map:openpgp-exception` in `v1-to-v2-map.yml`.

`DecryptAsync` returns caller-owned writable `Memory<byte>`; clear that exact span after its last use.
Generation times use `uint` seconds with zero meaning unspecified. Diagnose unknown response algorithms
with the raw application data instead of feeding them back into typed setters. Fully await one operation per
session before starting another or disposing it. Confirmed reset reopens the same session using its original
options; a failed refresh ends the session rather than returning a partially initialized session.

OpenPGP user-interaction-flag policy notifies `SessionCreationOptions.UserPresencePrompt`; cached or unknown
policy is advisory and may not result in a device wait.

`SignDigestAsync` and `AuthenticateDigestAsync` sign a digest your code has already computed, with RSA or ECDSA
keys. This is a new v2 capability; v1 had no OpenPGP package. See `openpgp-digest-signing` in
`v1-to-v2-map.yml`.

### Security Domain

Use `Yubico.YubiKit.SecurityDomain` for SCP03/SCP11 key and associated-data management. SCP11b establishes a device-authenticated channel, not host authority for key management. Treat all secure channel, cryptographic key, and diversification migrations as manual until a specific high-confidence mapping exists.

V1 `SecurityDomainSession.PutKey` uses an optional `replaceKvn`, where omission or zero requests a new key.
V2 `PutKeyAsync` and `GenerateKeyAsync` require explicit replacement intent. Use `KeyReplacement.New` for
a new key, or specify an existing version with
`KeyReplacement.Of(existingKvn)` (`0x01`–`0xFE`). The target reference still supplies the new version:
for example, target KVN `0x03` with `Of(0x02)` requests replacement of version 2 with version 3.
`New` still replaces a factory SCP03 set on first import. See the [key-management guide](../../src/SecurityDomain/README.md).

For key listings, migrate v1 `GetKeyInformation()` from nested dictionaries to the typed list returned by
`ListKeyInformationAsync()`. Read each `SecurityDomainKeyInfo` entry's key reference and components.
See `map:security-domain-openpgp-key-info-rename` in the map.

v1's `ScpKeyIds` constants become `Yubico.YubiKit.Core.Protocols.SmartCard.Scp.ScpKid`: `Scp03` becomes
`SCP03`, `Scp11A`/`Scp11B`/`Scp11C` become `SCP11a`/`SCP11b`/`SCP11c`, and `ScpCaPublicKey` becomes `CaKloc`
(KID `0x10`). `ScpKid` also names the SCP03 MAC and DEK key IDs (`SCP03Mac`, `SCP03Dek`); v2 has no constants
for v1's `Scp11BOptionalDek` and `Scp11COptionalDek`, so use the byte values `0x14` and `0x16`.

Session creation with SCP parameters and post-reset default SCP03 setup wrap selected configuration failures
(`ApduException`, `BadResponseException`, or `NotSupportedException`) in `SecureChannelException`, preserving
the original failure as `InnerException`. `StatusWord` comes from the first `ApduException` in that chain.
Earlier protocol preparation/application selection failures and cancellation are not wrapped by this catch;
later per-operation failures retain their original types. See `map:securitydomain-exception` in `v1-to-v2-map.yml`.

### YubiHSM

Use `Yubico.YubiKit.YubiHsm` to manage the YubiKey's YubiHSM Auth applet and calculate HSM session keys.
Your HSM library handles connector sessions, HSM authentication objects and protected commands. Enroll
matching keys on both devices and retain the mapping between the YubiKey label and HSM object ID; see the
[module enrollment and handshake guide](../../src/YubiHsm/README.md#common-operations).

For enrollment, deletion, management-key changes, CALCULATE and password changes, read
`HsmAuthAuthenticationException.RetriesRemaining` when the device returns a retry-count status.
`GetChallengeAsync` follows the general `ApduException` path, including with a password; inspect its
status before deciding on another attempt. Each call makes one attempt, with retry policy owned by your
application. Migrate v1 touch notification to
`SessionCreationOptions.UserPresencePrompt`; known touch-required credentials produce a required policy
notification, an unknown touch value or LIST failure is advisory, and a credential absent from a successful
LIST remains silent. See `map:yubihsm-retry-exception`,
`map:yubihsm-touch-notify`, and `map:user-presence-prompt` in `v1-to-v2-map.yml`. `HsmAuthCredential.RetriesRemaining`
is the listed retry count before deletion, corresponding to the v1 authentication-info field;
see `map:yubihsm-credential-retries-remaining-rename`.

Pass a disposable `CredentialPassword` for `credentialPassword`, `currentPassword` and `newPassword`.
Use `FromUtf8` for up to 16 encoded UTF-8 bytes (zero-padded), or `FromRaw` for exactly 16 opaque bytes.
Both factories copy the input; disposing the holder does not clear the source. Keep the holder alive
through the awaited operation and clear the caller-owned input separately:

```csharp
try
{
    using var password = CredentialPassword.FromUtf8(passwordBytes);
    // For exactly 16 opaque bytes, use CredentialPassword.FromRaw(passwordBytes) instead.
    await session.PutCredentialSymmetricAsync(managementKey, label, keyEnc, keyMac, password,
        cancellationToken: cancellationToken);
}
finally
{
    CryptographicOperations.ZeroMemory(passwordBytes);
}
```

The separate PBKDF2 `derivationPassword` still takes borrowed UTF-8 `ReadOnlyMemory<byte>` and the
caller clears its buffer. It derives the HSM's long-lived key pair; the credential password protects
use of the YubiKey credential. See `map:yubihsm-credential-password-bytes` in the map.

Asymmetric credentials use Core's EC key types instead of raw bytes. The session rejects a key argument that
is not P-256 with `ArgumentException` before any device I/O. See `map:yubihsm-asymmetric-ec-key-types` in the map.

| V1 | V2 |
|---|---|
| `byte[] publicKey = session.GetPublicKey(label)` | `ECPublicKey publicKey = await session.GetPublicKeyAsync(label)`. For the 65-byte uncompressed point (`0x04 \|\| X \|\| Y`), read `publicKey.PublicPoint`. A response that is not an uncompressed P-256 point throws `BadResponseException`. |
| `GetEccP256SessionKeys(label, password, hostChallenge, hsmDeviceChallenge, publicKey, cardCrypto)`, with the HSM's public key as `ReadOnlyMemory<byte>` | `CalculateSessionKeysAsymmetricAsync(label, context, publicKey, credentialPassword, cardCryptogram)` takes the HSM's public key as an `ECPublicKey`. Build it from the 65-byte point with `ECPublicKey.CreateFromValue(point, KeyType.P256)`, which throws `CryptographicException` when the point is not on the curve. Pass `hostChallenge` followed by `hsmDeviceChallenge` as the 130-byte `context`. |
| `AddCredential(managementKey, new EccP256CredentialWithSecrets(password, privateKey, label, touchRequired))`, with the private key as a 32-byte `ReadOnlyMemory<byte>` | `PutCredentialAsymmetricAsync(managementKey, label, privateKey, credentialPassword, requireTouch)` takes an `ECPrivateKey`. Wrap a 32-byte scalar with `ECPrivateKey.CreateFromValue(scalar, KeyType.P256)`. The session borrows the key and does not dispose it; dispose it after the operation completes. |

## Manual Low-Level Command Cases

### Crypto providers and shared codecs

Core exposes public `CryptographyProviders` factories for RNG, SHA and AES objects. Its ARKG, ECDH and
CMAC primitive-creator delegates are internal seams, not public replacements for v1's pluggable primitive
interfaces. Factory replacement does not intercept direct runtime crypto calls throughout the SDK.
Review each operation's actual route
and dispose its provider result; provider disposal does not clear independent caller, wrapper or
encoded-buffer copies.

For `Base32` and `ModHex`, import `Yubico.YubiKit.Core.Utilities` and replace `EncodeBytes` and `DecodeText`
with `Encode` and `Decode`. The destination overloads return the number of characters or bytes written
instead of `void`. `Base32.Encode` pads with `=` by default. To omit padding, pass `includePadding: false`
to both `Encode` and `GetEncodedLength` (v1's `GetEncodedSize`). `ModHex.Encode` writes lowercase text.
V2 has no direct SDK replacements for `Base16` or `Bcd`.

Both codecs offer `GetMaxDecodedLength(charCount)` for buffer sizing. Treat it as an upper bound:
Base32 spaces and padding contribute to the count. `Decode` throws `FormatException` for malformed text
where v1 threw `ArgumentException`. `TryDecode` returns `false` with zero bytes written for malformed text
or a short buffer. Either failure clears the whole destination. Use separate buffers: overlap throws
`ArgumentException` before either buffer changes, even with `TryDecode`.

For buffers, use `Memory<byte>` across awaits. A span can be used within a synchronous segment of an
async method when it does not cross a suspension point; the restriction is not a blanket ban on spans
inside async methods. A copied array-bearing struct shares array references: ambiguous mutation and
disposal ownership, rather than an inability to clear shared storage, is the reason to use a disposable
reference owner for private sensitive clones.

### TLV data

V1's `Yubico.Core.Tlv` types map to `TlvReader`, `TlvElement`, `TlvReaderOptions` and `TlvWriter` in
`Yubico.YubiKit.Core.Utilities`. See `map:core-tlv-reader-writer` in the map and
[Reading and writing TLV data](../usage/tlv-processing.md).

| V1 | V2 |
|---|---|
| `new TlvReader(ReadOnlyMemory<byte>)`, values as `ReadOnlyMemory<byte>` | `new TlvReader(ReadOnlySpan<byte>)`, values as `ReadOnlySpan<byte>`; finish reading before any `await` |
| `ReadValue(tag)` | `ReadValue(tag)` |
| `ReadNestedTlv(tag)` | `new TlvReader(reader.ReadValue(tag))` |
| `ReadEncoded(tag)`, `HasData`, `PeekTag()` | `TryRead(out TlvElement element)` with `element.Tag`, `Value` and `EncodedValue` |
| `ReadByte`, `ReadUInt16`, `ReadInt32`, `ReadString` | `ReadValue(tag)`, then `BinaryPrimitives` or `Encoding` |
| `TlvObjects.DecodeDictionary` (last occurrence wins) | `GetValue`/`TryGetValue` with `new TlvReaderOptions { AllowDuplicateTags = true }`; without it a repeated tag you look up throws |
| `TlvWriter.WriteValue`, `WriteNestedTlv`, `WriteEncoded` | `Write`, `PushNested`, `WriteRaw` |
| `WriteByte`, `WriteUInt16`, `WriteInt32`, `WriteString` | `Write(tag, bytes)` with the bytes encoded by the caller |
| `Encode()`, `Clear()` | `WrittenMemory` (valid until the next write or `Dispose`) or `Encode()` (a copy the caller clears); dispose the writer |
| `TlvObject`, `TlvObjects` | No equivalent |
| `TlvException` | `FormatException` from the reader. Application sessions report malformed device responses as `BadResponseException` and keep the `FormatException` as an inner exception. |

### Asymmetric key and COSE types

V1's key classes in `Yubico.YubiKey.Cryptography` map to `Yubico.YubiKit.Core.Cryptography`. See
`map:core-asymmetric-key-types` in the map.

| V1 | V2 |
|---|---|
| `PublicKey` / `PrivateKey` abstract key base classes | `AsymmetricPublicKey` / `AsymmetricPrivateKey`. `IPublicKey`, `IPrivateKey` and the concrete key classes keep their names. Only the SDK's key classes can derive from `AsymmetricPrivateKey`. |
| Reading a PKCS#8 or SubjectPublicKeyInfo algorithm OID, then calling `ECPrivateKey`, `RSAPrivateKey` or `Curve25519PrivateKey.CreateFromPkcs8`, or the matching public-key factory | `AsymmetricPrivateKey.CreateFromPkcs8(pkcs8)` returns an `IPrivateKey`, and `AsymmetricPublicKey.CreateFromSubjectPublicKeyInfo(spki)` returns an `IPublicKey`, for RSA, EC on a curve the SDK models, X25519 and Ed25519. Any other algorithm, curve or RSA modulus length throws `NotSupportedException`. Keep the concrete factory when your code accepts only one key type; given a key of another algorithm, it throws `CryptographicException`. |
| `ECPublicKey`, `RSAPublicKey` and `Curve25519PublicKey.CreateFromPkcs8`, which took a SubjectPublicKeyInfo | No counterpart. Call `CreateFromSubjectPublicKeyInfo` on the same type. |
| `IPrivateKey`, which was not `IDisposable` (only the `PrivateKey` base class was), and `Clear()` on `IPrivateKey` and the key classes | `IPrivateKey` extends `IDisposable`, so dispose a key held through the interface with `using`. `Clear()` is removed: disposing a key clears its private material, and afterwards `ECPrivateKey.Parameters` and `RSAPrivateKey.Parameters` throw `ObjectDisposedException`. Your own `IPrivateKey` implementations must implement `Dispose()`. PIV, OpenPGP, Security Domain and YubiHSM Auth key import borrows the key: the session reads it and does not dispose it, so dispose it after the operation completes. |
| Classes that derive from `ECPublicKey` or `ECPrivateKey` | Both are sealed, like the RSA and Curve25519 key classes. Wrap a key instead of deriving from it. |
| `ECPrivateKey.CreateFromParameters(ecdsa.ExportParameters(true))`, and the same pattern for an `RSA` or `ECDiffieHellman` object | The same call still works, but clearing the exported private parameters is left to you. `ECPrivateKey.CreateFromECDsa(ecdsa)`, `RSAPrivateKey.CreateFromRSA(rsa)` and `ECPrivateKey.CreateFromECDiffieHellman(ecdh)` copy the key and clear the exported private parameters, including when construction fails. You still own the .NET object and dispose it. For a public key, `ECPublicKey.CreateFromECDiffieHellman` takes an `ECDiffieHellman` or an `ECDiffieHellmanPublicKey`. |
| Named arguments `Curve25519PrivateKey.CreateFromPkcs8(pkcs8EncodedKey: ...)` and `CreateFromValue(privateKey: ..., keyType: ...)` | Use `encodedKey:` and `privateValue:`, the names `ECPrivateKey` and `RSAPrivateKey` use. |
| `KeyDefinition`, and the `KeyDefinition` property on each key class | `KeyInfo`, and `IKeyBase.KeyInfo` on every key. |
| `KeyDefinitions.GetByKeyType(keyType)` / `keyType.GetKeyDefinition()` | `CryptographicDefinitions.Keys.Get(keyType)` / `keyType.GetKeyInfo()`. |
| `KeyDefinitions.All`, a dictionary keyed by `KeyType` | `CryptographicDefinitions.Keys.All`, a list in `KeyType` order that also includes secp256k1 and the Brainpool curves. To look up one key type, use `Keys.Get` or `Keys.TryGet`. |
| `KeyDefinitions.GetRsaKeyDefinitions()` / `GetEcKeyDefinitions()` | Filter `Keys.All` by `IsRsa` or `IsEllipticCurve`. |
| `KeyDefinitions.GetByRSALength(bits)` / `GetByRSAModulusLength(modulus)` | `Keys.GetByRsaLength(bits)`. For a modulus array, pass `modulus.Length * 8`. Both versions accept a length within one bit of a supported size. |
| `KeyDefinitions.GetByOid(oid)` / `GetKeyTypeByOid(oid)` with an EC named-curve OID | `Keys.GetByCurve(CryptographicDefinitions.Curves.GetByOid(oid))`; read `KeyType` from the result for the key type. |
| `KeyDefinitions.GetByOid(oid)` / `GetKeyTypeByOid(oid)` with the X25519 or Ed25519 algorithm OID | V2 has no lookup by key algorithm OID. Find the `Keys.All` entry whose `Asn1?.AlgorithmOid` equals the OID. |
| `KeyDefinitions.GetByCoseCurve(curve)` | V2 has no lookup by COSE curve. Map the curve yourself, for example by finding the `Keys.All` entry whose `Cose?.CurveIdentifier` equals the curve. |
| `KeyDefinition` members | `LengthInBits` and `LengthInBytes` become `KeySizeBits` and `KeySizeBytes`, and `IsRSA` becomes `IsRsa`. `AlgorithmOid` and `CurveOid` become `Asn1?.AlgorithmOid` and `Asn1?.NamedCurveOid`: `Asn1` is null for AES and Triple DES. For those keys v1's `AlgorithmOid` held the CBC operation OID, which v2 provides as `Oids.Aes128Cbc`, `Oids.Aes192Cbc`, `Oids.Aes256Cbc` and `Oids.TripleDesCbc`. `NamedCurveOid` is set only for EC keys on a named curve (P-256, P-384, P-521, secp256k1 and the Brainpool curves) and is null for X25519, Ed25519 and RSA. `CoseKeyDefinition` becomes `Cose`, which holds the COSE key type and curve but no algorithm. Read it as `Cose?`: it is null for Triple DES, and its `CurveIdentifier` is null for RSA and AES. `Name` becomes `DisplayName`, and its text changes: for example, `"ECP256"` becomes `"P-256"` and `"RSA2048"` becomes `"RSA-2048"`. To identify a key, compare `KeyType`, not the display name. |

V1's COSE types in `Yubico.YubiKey.Fido2.Cose` map to `Yubico.YubiKit.Ctap2.Cose`, with the key type and curve
enumerations in `Yubico.YubiKit.Core.Cryptography.Cose`. See `map:ctap2-cose-key-and-algorithm-types` in the map.

| V1 | V2 |
|---|---|
| `CoseEcPublicKey` with `XCoordinate`, `YCoordinate` and `ToEcParameters()` | `CoseEc2Key` with `X`, `Y`, `Curve` and `Algorithm`. To use the key with .NET, call `ECPublicKey.CreateFromValue` with `0x04 \|\| X \|\| Y` and the `KeyType` for the curve, such as `KeyType.P256`. V2 has no public lookup from `CoseEcCurve` to `KeyType`, so map the curve yourself. |
| `CoseKey.Create(encoded, out bytesRead)`, `CoseKey.CreateOrUnsupported(encoded)`, `CoseEcPublicKey.CreateFromEncodedKey(encoded)` and `new CoseEcPublicKey(encoded)` | `CoseKey.Decode(encoded)`, then match the result, for example `if (CoseKey.Decode(encoded) is CoseEc2Key ec2Key)`. For a key type the SDK does not model, `Decode` returns a `CoseOtherKey` that keeps the encoded bytes. `Decode` does not report how many bytes it read; to find where a key embedded in a larger buffer ends, skip it with a `System.Formats.Cbor.CborReader` and check `BytesRemaining`. |
| `new CoseEcPublicKey(curve, x, y)`, `new CoseEcPublicKey(curve, algorithm, x, y)` and `new CoseEcPublicKey(ecParameters)` | `new CoseEc2Key(algorithm, curve, x, y)`. Pass the algorithm explicitly, for example `CoseAlgorithm.Es256` for P-256, which v1's three-argument constructor chose from the curve. From `ECParameters`, pass `Q.X` and `Q.Y`. |
| `CoseKey.Type` as `CoseKeyType`, and `CoseEcPublicKey.Curve` as `CoseEcCurve` | `CoseKey.KeyType` as `Yubico.YubiKit.Core.Cryptography.Cose.CoseKeyType`, and `Curve` as `Yubico.YubiKit.Core.Cryptography.Cose.CoseEcCurve`. Every v1 enumeration member keeps its name. A value that neither enumeration names keeps its integer value; to detect one, use `Enum.IsDefined`, because `Unknown` matches only 0. |
| `CoseAlgorithmIdentifier`, for example `CoseKey.Algorithm` and the credential parameters passed to `MakeCredentialParameters.AddAlgorithm` | `CoseAlgorithm` for every COSE algorithm in CTAP2, including `CoseKey.Algorithm`, `PublicKeyCredentialParameters.Algorithm` and `PackedAttestationStatement.Algorithm`. `ES256`, `ES384`, `ES512`, `EdDSA`, `ESP256`, `RS256` and `ECDHwHKDF256` become `CoseAlgorithm.Es256`, `Es384`, `Es512`, `EdDsa`, `Esp256`, `Rs256` and `EcdhEsHkdf256`. For an identifier without a named constant, use `CoseAlgorithm.Other(value)`. `None` has no named constant; where v1 code used `None`, use `default(CoseAlgorithm)`, which has value 0 and `IsKnown` set to `false`. Decoding still requires an algorithm: `CoseKey.Decode` throws `InvalidOperationException` when a COSE key has no `alg` label. GetInfo's `PublicKeyCredentialParameters` differs: it reports an entry without an algorithm as `default(CoseAlgorithm)`. |

### Raw commands

Manual migration is required for code that builds APDUs, parses raw responses, relies on status-word behavior, preserves unknown protocol fields, or sends vendor-specific commands directly. These cases should be migrated against v2 command/session abstractions where possible. If direct command access remains necessary, verify byte-level behavior against both v1 and v2 sources.

V1 [`ResponseApdu`](https://github.com/Yubico/Yubico.NET.SDK/blob/731225e0f1747f9d54e621409e24017d14503ba5/Yubico.Core/src/Yubico/Core/Iso7816/ResponseApdu.cs)
copies response data and exposes no owner-level `Clear()` method. V2 `ApduResponse` owns a copy of the
entire response. Check status and consume the data before calling `Clear()` on sensitive responses, preferably
in `finally`. It zeroes the response copy, including status bytes and existing views, without clearing the
constructor input or any separately owned copies. See [raw APDUs](../../src/Core/README.md#send-raw-apdus).

## Automation Note

Migration documentation is maintained on `yubikit`. Pull requests receive migration-impact preview comments.
Post-merge automation updates the guide and map in place for v1 to current v2 and advances
`docs/migration/.state.yml` after successful analysis. A no-impact run advances only the watermark.

Weekly scheduled reconciliation requires a wrapper workflow on the repository default branch, because GitHub only runs scheduled workflows from the default branch. The wrapper checks out `yubikit`, runs the same reconciliation logic, and opens documentation pull requests back into `yubikit`.

## How This Document Grows

This guide is intended to mature over the v2 development cycle rather than be written in one final pass.

1. Pull requests targeting `yubikit` get preview comments that identify migration impact without editing files.
2. Merges into `yubikit` trigger documentation update pull requests for the newly analyzed commit range.
3. Weekly reconciliation catches missed or stale migration guidance.
4. Monthly synthesis consolidates current guidance and identifies gaps in v1-to-v2 coverage.

The human review responsibility is intentionally narrow: review the generated migration documentation pull requests for truthfulness, confidence level, and usefulness. The automation should preserve uncertainty as manual-review items instead of inventing mappings.

## Release Readiness Tracker

Review migration coverage in these areas:

- Core/device discovery: package, namespace, physical device, and transport model guidance.
- Session lifecycle: direct v1 constructors to v2 async factories and async disposal.
- Applet recipes: before/after examples for common PIV, FIDO2, OATH, YubiOTP, OpenPGP, Security Domain, and YubiHSM tasks.
- Manual migration cases: raw APDU, custom command classes, exception behavior, and security-sensitive credential flows.
- Tooling foundation: structured map entries precise enough to support a future scanner or analyzer.
