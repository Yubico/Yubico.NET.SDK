# YubiKey SDK v1 to YubiKit v2 Migration Guide

This document reflects the v2 SDK state on branch `yubikit` as of commit `e348013685d92a6a665cd0b8bd7e8b05850fddd5`. Later pull requests targeting `yubikit` update this guide incrementally.

This is an initial migration snapshot. It records high-confidence migration areas and marks low-level or behavior-sensitive cases for manual review.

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

Earlier v2 alphas exposed an observable `YubiKeyManager.DeviceChanges`; it was removed without a shim.
The stream is now `IAsyncEnumerable<DeviceChange>`. Filtering with `Where` becomes an `if` or record
pattern inside `await foreach`. Share a monitor to share one set of scans across consumers.

manager watch creates a producer; monitor watch subscribes to an existing one.

### Physical Device Correlation

V1 had no built-in way to answer "are these two device references the same physical key?" across discovery events; callers either opened a session and compared `DeviceInfo.SerialNumber`, or compared per-transport device paths. V2's `IYubiKey` now exposes `SerialNumber` (`int?`, populated by discovery without opening a session, `null` until a read succeeds and possibly forever on devices like the Security Key series that never report one) and `SameDeviceAs(IYubiKey other)`, which returns a tri-state `DeviceCorrelation` (`Unknown`/`Same`/`Different`) rather than a plain `bool`. `Unknown` means "cannot correlate", not "different" or "same" - do not coerce it to either for deduplication or collection equality. See `core-device-serial-and-correlation` in `v1-to-v2-map.yml`; this complements, not replaces, the `recipe-management-device-info` Management-session path for `FirmwareVersion` and the rest of `DeviceInfo`.

### HID Interface Type Classification

V1's `IHidDevice.UsagePage` (`HidUsagePage`: `Unknown`, `Fido`, `Keyboard`) classified a device from the HID UsagePage field alone; `Keyboard = 1` was actually the Generic Desktop usage page, not specifically a keyboard, so v1 code paired it with `Usage` to detect the YubiKey OTP interface. V2 classifies from the full UsagePage+Usage pair through `IHidInterface.InterfaceType` (`HidInterfaceType`: `Unknown`, `Fido`, `Otp`). Migrate `UsagePage == HidUsagePage.Fido` to `InterfaceType == HidInterfaceType.Fido`, and `UsagePage == HidUsagePage.Keyboard` (v1's OTP-interface check) to `InterfaceType == HidInterfaceType.Otp`. See `hid-usage-page-to-interface-type` in `v1-to-v2-map.yml`. Most applications should prefer `YubiKeyManager`/`IYubiKey` discovery and `ConnectionType` over raw `IHidInterface` classification.

Direct `IHidInterface.ConnectToIOReports` and `ConnectToFeatureReports` calls are synchronous expert
opens. The caller owns the returned connection and report results, and these opens do not acquire an
`IYubiKey` grouped-member registry claim. Windows report calls can execute synchronously before a typed
adapter returns its task. On macOS, descriptor sizes describe native metadata, while the direct FIDO
receive path normalizes to 64 bytes; expert feature GET returns eight-byte storage and pads short success.
Use the raw-session and transport contracts rather than inferring a portable async or size guarantee
from an interface name.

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
private key and certificates, not the public-key wrapper. Record `with` copies share these contained
owners; they are not independent key copies.

Raw setup does not select an applet. A later plain `SelectAsync` does not rebuild the existing SCP graph
or prove the selected applet retained secure-channel state. Use an applet's supported setup sequence;
dispose and reopen after uncertain state rather than treating reselect as generic recovery.
See [Raw Access Tiers](../architecture/raw-access-tiers.md) for ownership and recovery rules.

## Session Lifecycle

PIV preview vocabulary now uses `Yubico.YubiKit.Piv.Slot`, `PivSession.Features`, and shared
`Core.Cryptography.KeyType` rather than `PivSlot`, `PivFeatures`, or `PivAlgorithm`. Import returns `Task`;
the caller already owns `IPrivateKey.KeyType`. Slot and management-key metadata's nullable `KeyType`,
`RawAlgorithmId`, and complete `RawData` preserve unknown device
algorithms. See [PIV preview migration](../../src/Piv/README.md#preview-api-migration)
for retry/error behavior and compatibility-override details.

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

Creation policy is grouped in `SessionCreationOptions`. Applet dependency-injection registration methods and
session-factory delegates from earlier v2 alphas were removed; call the static factory or `IYubiKey` extension.
`SessionCreationOptions.UserPresencePrompt` carries one `IUserPresencePrompt` implementation across PIV,
FIDO2/WebAuthn, OATH, OpenPGP, YubiOTP, and YubiHSM Auth. This is touch notification only; PIN, PUK, password,
and key parameters remain explicit unless an applet documents a separate credential-prompt or retry helper.

`UserPresenceContext` also carries `Operation` (a stable per-applet identifier from `UserPresenceOperations`,
always set on SDK-created contexts) and `Intent` (optional application-supplied text attached with
`UserPresenceIntent.BeginScope("...")` around the SDK call). Neither has a v1 equivalent; adopting them when
migrating a v1 touch callback is optional. See `user-presence-operation-and-intent` in `v1-to-v2-map.yml` and
`docs/usage/user-interaction.md`.

### 2.0.0-alpha.1 -> 2.0.0-alpha.2 applet API normalization

These are source and, where noted, binary breaks between v2 alpha packages. Apply the mechanical replacements
below before diagnosing behavior changes.

| alpha.1 API or behavior | alpha.2 replacement |
|---|---|
| `OathSession.PutCredentialAsync(data, requireTouch, cancellationToken)` | Set `CredentialData.RequireTouch`; for URI input use `CredentialData.ParseUri(uri, requireTouch)`, then call `PutCredentialAsync(data, cancellationToken)`. |
| `OpenPgpSession.ResetPinAsync(resetCode, newPin, useAdmin, cancellationToken)` | Use `ResetPinUsingResetCodeAsync(resetCode, newPin, cancellationToken)` or `ResetPinUsingAdminAuthenticationAsync(newPin, cancellationToken)`. |
| `GenerateRsaKeyAsync(...)` / `GenerateEcKeyAsync(...)` | `GenerateKeyAsync(KeyRef, AlgorithmAttributes, cancellationToken)` with `RsaAttributes` or `EcAttributes`. |
| `YubiOtpSession.GetSerialAsync(...)` | `GetSerialNumberAsync(...)`. |
| `SecurityDomainSession.GetCaIdentifiersAsync(includeKloc, includeKlcc, cancellationToken)` | `GetCaIdentifiersAsync(CaIdentifierType, cancellationToken)`, combining `Kloc` and `Klcc` flags when needed. `None` or unknown bits now throw `ArgumentOutOfRangeException`, replacing `ArgumentException`; this exception-type change is silent at compile time. |
| `PivSession.StoreCertificateAsync(slot, certificate, compress, cancellationToken)` | Pass `CertificateCompression.Automatic` or `CertificateCompression.Always`. |
| `PivSession.VerifyUvAsync(requestTemporaryPin, checkOnly, cancellationToken)` | Pass `UserVerification.Verify`, `VerifyAndRequestTemporaryPin`, or `CheckOnly`. The old `(true, true)` input had no distinct meaning: check-only won. |
| `PivSession.ImportKeyAsync(slot, key, pinPolicy, touchPolicy, cancellationToken)` | Put policies in `KeyCreationOptions` and pass it as the third argument; await completion, without a returned enum. Then call `PutKeyAsync`; see [Key API changes](#key-api-changes). |
| PIV/YubiHSM alpha `TouchNotificationCallback` / `OnTouchRequired` | Set `SessionCreationOptions.UserPresencePrompt` to an `IUserPresencePrompt`. The alpha callbacks were removed outright; there is no compatibility adapter. |
| `ManagementSession.Transport` | Use inherited `ConnectionType`. |
| `SetDeviceConfigAsync(config, reboot, currentLockCode, newLockCode, cancellationToken)` | Pass `new SetDeviceConfigOptions { Reboot = ..., CurrentLockCode = ..., NewLockCode = ... }`. |
| Any of the eight `XSession.CreateAsync(connection, configuration, scpKeyParams[, firmwareVersion], cancellationToken)` factories | `XSession.CreateAsync(connection, SessionCreationOptions?, cancellationToken)`. The eight applets are Management, PIV, FIDO2, OATH, OpenPGP, Security Domain, YubiOTP, and YubiHSM Auth. |
| Security Domain's fourth positional `firmwareVersion` factory argument | Set `SessionCreationOptions.FirmwareVersionOverride`. Security Domain cannot detect firmware, so this remains its only exact version source. |
| FIDO2 Phase-38 compatibility factory overload | Use the single normalized `CreateAsync(connection, options, cancellationToken)` factory. |
| `CreateWebAuthnClientAsync(origin, isPublicSuffix, enterpriseRpIds, scpKeyParams, configuration, preferredConnection, cancellationToken)` | Pass `new WebAuthnClientOptions { RpIdValidator = applicationValidator }` after `origin`; the application now owns RP syntax validity and the complete origin/RP authorization decision, including any overrides. Pass cross-cutting settings through optional `SessionCreationOptions? sessionOptions`. |
| WebAuthn Phase-38 compatibility overload ending in `scpKeyParams, configuration, cancellationToken` | Removed. Call the single normalized `CreateWebAuthnClientAsync(origin, clientOptions, sessionOptions, cancellationToken)` signature. |
| `CalculateAllAsync` / `CalculateAllOathCodesAsync` returning `Dictionary<Credential, Code?>` | Consume `IReadOnlyDictionary<Credential, Code?>`. |
| One-shot `SetDeviceConfigAsync` / `PutConfigurationAsync` returning `ValueTask` | Await the returned `Task`. This is binary-breaking even though normal `await` source often remains unchanged. |
| `GetSecurityDomainKeyInfoAsync(scpKeyParams, cancellationToken)` / `ListHsmAuthCredentialsAsync(scpKeyParams, cancellationToken)` | Pass `new SessionCreationOptions { ScpKeyParameters = scpKeyParams }` as the optional second-level creation policy. |
| A direct applet factory with a mismatched `SessionCreationOptions.PreferredConnectionType` | All eight direct factories now throw `ArgumentException` before device input/output. |
| Public `DeviceConfig.GetBytes(reboot, currentLockCode, newLockCode)` | Removed. Pass `SetDeviceConfigOptions` to `SetDeviceConfigAsync`; wire encoding is session implementation detail. |
| Named PIV credential arguments from earlier previews | Use `currentPuk:`/`newPuk:` for `ChangePukAsync`, and `pin:` for recovery/setup. Inputs remain caller-owned byte buffers. |
| Named OpenPGP `Kdf.Process(..., pinUtf8Bytes: ...)` argument | Rename it to `pin:`. The parameter is `ReadOnlySpan<byte> pin`; it carries UTF-8 bytes but does not use the `Utf8` suffix. |

The following dependency-injection APIs were removed rather than replaced. Call the normalized static factory or
the corresponding `IYubiKey.CreateXSessionAsync` extension directly:

| Removed file/API family | Direct replacement |
|---|---|
| Management `DependencyInjection`, `ManagementSessionFactory`, `AddYubiKeyManager` | `ManagementSession.CreateAsync` or `CreateManagementSessionAsync` |
| FIDO2 `DependencyInjection`, `FidoSessionFactoryDelegate`, `SmartCardFidoSessionFactoryDelegate`, `AddYubiKeyFido2` | `Ctap2Session.CreateAsync` or `CreateCtap2SessionAsync` |
| OATH `DependencyInjection`, `OathSessionFactory`, `AddOath` | `OathSession.CreateAsync` or `CreateOathSessionAsync` |
| OpenPGP `DependencyInjection`, `OpenPgpSessionFactory`, `AddOpenPgp` | `OpenPgpSession.CreateAsync` or `CreateOpenPgpSessionAsync` |
| Security Domain `DependencyInjection`, `SecurityDomainSessionFactory`, `AddYubiKeySecurityDomain` | `SecurityDomainSession.CreateAsync` or `CreateSecurityDomainSessionAsync` |
| YubiOTP `DependencyInjection`, `YubiOtpSessionFactory`, `AddYubiOtp` | `YubiOtpSession.CreateAsync` or `CreateYubiOtpSessionAsync` |
| YubiHSM Auth `DependencyInjection`, `HsmAuthSessionFactory`, `AddHsmAuth` | `HsmAuthSession.CreateAsync` or `CreateHsmAuthSessionAsync` |

### 2.0.0-alpha.2 -> 2.0.0-alpha.3 deferred API resolutions

These are source breaks between v2 alpha packages. Apply the mechanical replacements below before diagnosing
behavior changes.

| alpha.2 API or behavior | alpha.3 replacement |
|---|---|
| The one-shot conveniences `GetDeviceInfoAsync`, `SetDeviceConfigAsync`, `GetFidoInfoAsync`, `ListOathCredentialsAsync`, `CalculateAllOathCodesAsync`, `GetConfigStateAsync`, `PutConfigurationAsync`, and `CalculateHmacSha1Async` ended with a cancellation token and did not expose session creation policy. | Each now takes an optional `SessionCreationOptions?` immediately before its cancellation token. Callers that passed the cancellation token positionally must name it as `cancellationToken:`. |
| `SetDeviceConfigAsync(DeviceConfig config, SetDeviceConfigOptions? options = null, CancellationToken cancellationToken = default)` | `SetDeviceConfigAsync(DeviceConfig config, SetDeviceConfigOptions? options = null, SessionCreationOptions? sessionOptions = null, CancellationToken cancellationToken = default)`. `options` controls the configuration operation (`Reboot`, `CurrentLockCode`, and `NewLockCode`); `sessionOptions` controls creation of the temporary Management session. |
| `ApplicationIds` was a record with public static `byte[]` fields. | `ApplicationIds` is a static class whose members are `ReadOnlyMemory<byte>` properties. Most APIs consuming application identifiers already accept `ReadOnlyMemory<byte>`, so most call sites need no change; use `.ToArray()` only when an array is required. |
| A type derived from `SlotConfiguration` could write the protected `_fixed`, `_uid`, `_key`, and `_fixedSize` fields or call protected static `ProcessHmacKey(ReadOnlySpan<byte> hmacKey, Span<byte> key, Span<byte> uid)`. | The fields are private and derived classes use the protected copy-in methods `SetFixed`, `SetUid`, and `SetKey`. `ProcessHmacKey` is replaced by protected `SetHmacKey(ReadOnlySpan<byte> hmacKey, ushort initialMovingFactor)`. This affects only consumers deriving from `SlotConfiguration` outside the SDK. |
| `CreateWebAuthnClientAsync(origin, isPublicSuffix, WebAuthnClientOptions? options = null, SessionCreationOptions? sessionOptions = null, cancellationToken)` | Supply required `WebAuthnClientOptions.RpIdValidator`, taking `(WebAuthnOrigin origin, string rpId)` and returning bool, pass the non-null options as `clientOptions`, and keep optional `sessionOptions` and `cancellationToken`. The standalone checker parameter and nullable/default options were removed. |

For example, a positional cancellation token passed to a one-shot convenience must become named:

```csharp
// alpha.2
var info = await yubiKey.GetFidoInfoAsync(cancellationToken);

// alpha.3
var info = await yubiKey.GetFidoInfoAsync(cancellationToken: cancellationToken);
```

The alpha.2/alpha.3 names above are historical. In the current CTAP2 surface, use
`GetCtap2InfoAsync(cancellationToken: cancellationToken)`; see `ctap2-semantic-rename`
in `v1-to-v2-map.yml` for the related package, session, factory, and operation-string renames.

Copy an application identifier only when an API specifically requires an array:

```csharp
byte[] pivApplicationId = ApplicationIds.Piv.ToArray();
```

External `SlotConfiguration` subclasses must use the copy-in setters instead of retaining access to the backing
key array:

```csharp
// alpha.2
public sealed class CustomSlotConfiguration : SlotConfiguration
{
    public CustomSlotConfiguration(ReadOnlySpan<byte> key) => key.CopyTo(_key);
}

// alpha.3
public sealed class CustomSlotConfiguration : SlotConfiguration
{
    public CustomSlotConfiguration(ReadOnlySpan<byte> key) => SetKey(key);
}
```

### Current public return-contract migration

The current v2 source makes key listings explicit and prevents callers from mutating parsed OpenPGP collection
storage. These changes are not assigned to a later alpha release label.

| Before | Current replacement |
|---|---|
| `SecurityDomainSession.GetKeyInfoAsync(cancellationToken)` / `ISecurityDomainSession.GetKeyInfoAsync(cancellationToken)` | `ListKeyInformationAsync(cancellationToken)` on the session or interface. The returned element type is `SecurityDomainKeyInfo`, renamed from `KeyInfo`. |
| `device.GetSecurityDomainKeyInfoAsync(options, cancellationToken)` | `device.ListKeyInformationAsync(options, cancellationToken)`. This deliberately has no applet qualifier; qualify `Yubico.YubiKit.SecurityDomain.IYubiKeyExtensions.ListKeyInformationAsync(...)` or use an explicit session if another imported extension becomes equally applicable. |
| `OpenPgpSession.GetKeyInformationAsync(cancellationToken)` / `IOpenPgpSession.GetKeyInformationAsync(cancellationToken)` | `ListKeyInformationAsync(cancellationToken)`. |
| `OpenPgpSession.GetFingerprintsAsync(cancellationToken)` / `IOpenPgpSession.GetFingerprintsAsync(cancellationToken)` | `GetKeyFingerprintsAsync(cancellationToken)`. |
| `OpenPgpSession.SetFingerprintAsync(keyRef, fingerprint, cancellationToken)` / `IOpenPgpSession.SetFingerprintAsync(keyRef, fingerprint, cancellationToken)` | `SetKeyFingerprintAsync(keyRef, fingerprint, cancellationToken)`. |
| `Fingerprints` | `KeyFingerprints`. |
| `DiscretionaryDataObjects.Fingerprints` | `DiscretionaryDataObjects.KeyFingerprints`. |
| `DiscretionaryDataObjects.CaFingerprints` | `DiscretionaryDataObjects.CaKeyFingerprints`. |
| `DiscretionaryDataObjects.KeyInfo` | `DiscretionaryDataObjects.KeyInformation`. |
| `KeyRefExtensions.FingerprintDo(keyRef)` / `keyRef.FingerprintDo()` | `KeyRefExtensions.KeyFingerprintDo(keyRef)` / `keyRef.KeyFingerprintDo()`. Protocol tag identifiers such as `DataObject.Fingerprints`, `DataObject.CaFingerprints`, and the individual `DataObject.Fingerprint*` values retain their specification names. |
| Public parameterless construction, dictionary collection initializers, and inherited mutators on `KeyInformation`, `Fingerprints`, and `GenerationTimes` | `KeyInformation`, `KeyFingerprints`, and `GenerationTimes` are sealed `IReadOnlyDictionary` implementations with no public constructors or mutators. Values come from parsed session results; indexing, `ContainsKey`, `TryGetValue`, keys, values, count, enumeration, and missing-key behavior remain available. |

#### Result-contract migration

Several current v2 return shapes changed before release. Migrate callers as follows:

| Before | Current replacement |
|---|---|
| `IReadOnlyList<RelyingPartyInfo> rps = await credentialManagement.EnumerateRelyingPartiesAsync()` | `RelyingPartyEnumerationResult result = ...`; read `result.RelyingParties` and the first response's optional total from `result.ReportedTotal`. |
| `IReadOnlyList<StoredCredentialInfo> credentials = await credentialManagement.EnumerateCredentialsAsync(rpIdHash)` | `using CredentialEnumerationResult result = await ...`; read `result.Credentials` and `result.ReportedTotal` within that lifetime. No credentials produces an empty collection and a null total. The result disposes its entries, whose complete raw response clones can contain secret fields. Direct `StoredCredentialInfo.Decode` callers must dispose the returned entry. |
| `(pinRetries, powerCycleRequired) = await clientPin.GetPinRetriesAsync()` | Store the returned `PinRetryStatus`, then read `RetriesRemaining` and `IsPowerCycleRequired`. |
| `(uvRetries, powerCycleRequired) = await clientPin.GetUvRetriesAsync()` | Store the returned `UserVerificationRetryStatus`, then read `RetriesRemaining` and `IsPowerCycleRequired`. |
| `GetAlgorithmInformationAsync()` returning `(KeyRef, AlgorithmAttributes)` tuples | `GetSupportedAlgorithmsAsync()` returning `SupportedAlgorithm` entries with `KeyRef` and `Attributes`. Treat it as an ordered list: a key slot can occur more than once. |
| Positional construction of `RegistrationExtensionOutputs` or `AuthenticationExtensionOutputs` | Use parameterless construction with named object-initializer properties. All members remain optional and default to null. |
| `MatchedCredential.RequiresSelection` | Removed. Inspect the `IReadOnlyList<MatchedCredential>.Count`; call `SelectAsync` on the chosen item. |
| PIV `SlotMetadataExtensions.GetRsaPublicKey()` / `GetECDsaPublicKey()` | Removed. Call `SlotMetadata.GetPublicKey()`, which returns an `IPublicKey` for every PIV key type, including Ed25519 and X25519. For a .NET object, cast to `RSAPublicKey` or `ECPublicKey` and call `ToRSA()` or `ToECDsa()`, then dispose the result. A malformed or incomplete key throws `BadResponseException` instead of `InvalidOperationException`, and an EC point without its tag 86 is rejected. `SlotMetadata.PublicKey` is renamed `RawPublicKey` and holds the device's TLV bytes. |
| `ReadOnlyMemory<byte> template = await openPgp.GetPublicKeyAsync(keyRef)` | `IPublicKey publicKey = await openPgp.GetPublicKeyAsync(keyRef)` returns the key decoded with the slot's algorithm attributes. For the card's 7F49 template as raw bytes, for example for an algorithm the SDK does not model, call `GetRawPublicKeyAsync(keyRef)`. |
| `await openPgp.GenerateKeyAsync(keyRef, attributes)` returning `Task` | Returns `Task<IPublicKey>` with the generated public key. Callers that only await it still compile, but must be recompiled: the change breaks binary compatibility. |

#### Key API changes

These changes affect code written against earlier v2 previews. Where v1 code needs the same change, the
[Asymmetric key and COSE types](#asymmetric-key-and-cose-types) section covers it, and the rows here link there.

| Before | Current replacement |
|---|---|
| `IPrivateKey.Clear()` and `Clear()` on `ECPrivateKey`, `RSAPrivateKey` and `Curve25519PrivateKey` | Removed; dispose the key instead. See the `IPrivateKey` row in [Asymmetric key and COSE types](#asymmetric-key-and-cose-types). A type outside the SDK can no longer derive from `AsymmetricPrivateKey`; to pass a key to the SDK, create an `ECPrivateKey`, `RSAPrivateKey` or `Curve25519PrivateKey`. |
| `ECPublicKey.CreateFromValue`/`CreateFromParameters` and `AsymmetricPublicKey.CreateFromSubjectPublicKeyInfo` accepted any EC point with the right framing and coordinate width | Every `ECPublicKey` factory, and `AsymmetricPublicKey.CreateFromSubjectPublicKeyInfo` for an EC key, throws `CryptographicException` when the point is not on its curve. YubiHSM Auth `CalculateSessionKeysAsymmetricAsync` therefore no longer sees an off-curve HSM key: `ECPublicKey.CreateFromValue` rejects it with `CryptographicException` instead of the session throwing `ArgumentException`. Security Domain `GenerateKeyAsync` throws `BadResponseException` for a response point that is too short or not on P-256. |
| `ECPrivateKey`, `RSAPrivateKey` or `Curve25519PrivateKey.CreateFromPkcs8`, or `RSAPublicKey` or `Curve25519PublicKey.CreateFromSubjectPublicKeyInfo`, given a key of another algorithm threw `InvalidOperationException`, `ArgumentException`, `InvalidCastException` or `NotSupportedException` | Each throws `CryptographicException`, as `ECPublicKey.CreateFromSubjectPublicKeyInfo` and the .NET import methods do. The generic `AsymmetricPrivateKey.CreateFromPkcs8` and `AsymmetricPublicKey.CreateFromSubjectPublicKeyInfo` still throw `NotSupportedException` for an algorithm or curve the SDK does not model. |
| PIV `GenerateKeyAsync` threw `ApduException` when the response was not a public key of the requested type | Throws `BadResponseException`. `ApduException` still reports a status word from the device. |
| `PivSession.ImportKeyAsync(slot, privateKey, options, cancellationToken)` / `IPivSession.ImportKeyAsync(...)` | `PutKeyAsync(slot, privateKey, options, cancellationToken)`, with the same parameters and behavior. The name matches OpenPGP and Security Domain `PutKeyAsync`. |
| `Yubico.YubiKit.Core.Cryptography.Cose.CoseAlgorithmIdentifier` | Removed. Use `Yubico.YubiKit.Ctap2.Cose.CoseAlgorithm`. For v1's `Yubico.YubiKey.Fido2.Cose.CoseAlgorithmIdentifier`, see [Asymmetric key and COSE types](#asymmetric-key-and-cose-types). |
| Named arguments `Curve25519PrivateKey.CreateFromPkcs8(pkcs8EncodedKey: ...)` and `Curve25519PrivateKey.CreateFromValue(privateKey: ..., keyType: ...)` | See the named-arguments row in [Asymmetric key and COSE types](#asymmetric-key-and-cose-types). An `ArgumentException` for a wrong-length value names `privateValue`. |

### Current exception-contract migration

These changes affect code written against earlier v2 previews. V1 code that constructs `ApduException` or
reads its `SW` needs the first table too, because v1's `Yubico.Core.Iso7816.ApduException` had the same shape
as the earlier previews. The SDK chooses an exception by the layer that throws it:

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

| Before | Current replacement |
|---|---|
| `new ApduException()`, `new ApduException(message)` or `new ApduException(message, innerException)` | `new ApduException(sw, message)` or `new ApduException(sw, message, innerException)`, where `sw` is the unsuccessful status word the device returned. 0x9000 throws `ArgumentOutOfRangeException`. `ApduException.FromResponse` and `FromStatusWord` keep their signatures and reject 0x9000 the same way. To report malformed response data, throw `BadResponseException` instead. |
| `ApduException.SW` | `ApduException.StatusWord` is a get-only `short` and never 0x9000. Replace nullable access such as `ex.SW.Value` or `ex.SW ?? fallback` with `ex.StatusWord`. `Cla`, `Ins`, `P1` and `P2` remain settable `byte?`. |
| `InvalidPinException` (PIV) | `PivAuthenticationException`. Read `RetriesRemaining` for PIN, PUK or biometric verification failures. |
| `OpenPgpInvalidPinException` | `OpenPgpAuthenticationException(sw, retriesRemaining, message)`. `RetriesRemaining` can be `null` when the count is unavailable. |
| `HsmAuthRetryException` | `HsmAuthAuthenticationException(sw, retriesRemaining, message)`. `RetriesRemaining` is an `int`. |
| `WebAuthnClientError` | `WebAuthnClientException`. Its `Code` property still returns `WebAuthnClientErrorCode`. |

#### Exceptions callers catch

| Module | Operation or input | Before | Current |
|---|---|---|---|
| PIV | A malformed or unverifiable response to `AuthenticateAsync`, `VerifyUvAsync`, `GetSerialNumberAsync`, `GetPinAttemptsAsync`, `SignOrDecryptAsync`, `DecryptAsync`, `CalculateSecretAsync`, the metadata methods, the PIN-only methods, and the CHUID, CCC, ADMIN DATA and Key History readers | `ApduException` with no status word | `BadResponseException`. The data objects' `TryDecode` methods still return `false` for malformed data. |
| PIV | Session creation when the PIV version response is shorter than 3 bytes | `InvalidOperationException` | `BadResponseException` |
| PIV | `GetCertificateAsync` when the stored certificate has corrupt compressed data, a Net iD header that is truncated or does not match the decompressed length, more than 64 KiB after decompression, or is not a valid X.509 certificate | `InvalidDataException` or `CryptographicException` | `BadResponseException`, with the decoding error as `InnerException` when one exists. An unknown compression mode still throws `NotSupportedException`. |
| PIV | `AttestKeyAsync` when the response is not a valid X.509 certificate | `CryptographicException` | `BadResponseException` |
| PIV | `ResetAsync`, or `SetPinOnlyModeAsync` when enabling, if the YubiKey accepts the empty PIN or PUK sent to block it | `ApduException` with status 0x9000 | `InvalidOperationException`. `ResetAsync` does not send RESET. |
| OpenPGP | Session creation, `GetApplicationRelatedDataAsync`, `ApplicationRelatedData.Parse`, `DiscretionaryDataObjects.Parse` and `ExtendedLengthInfo.Parse` with a malformed AID, capabilities, algorithm attributes, PIN status, generation times, UIF or extended length field | `ArgumentException`, `ArgumentOutOfRangeException` or `IndexOutOfRangeException` | `BadResponseException`, with the parser's exception as `InnerException` |
| OpenPGP | `GetPinStatusAsync`, `GetUifAsync` and `GetSupportedAlgorithmsAsync` with a malformed or empty data object | `ArgumentException` or `IndexOutOfRangeException` | `BadResponseException` |
| OpenPGP | `GetKdfAsync`, and the PIN, Admin PIN and Reset Code operations that read the KDF configuration, when it is malformed | `FormatException` | `BadResponseException`. The session sends no credential. `Kdf.Parse` still throws `FormatException`. |
| OpenPGP | `GetCertificateAsync` when the stored data is not a valid X.509 certificate | `CryptographicException` | `BadResponseException`, with the `CryptographicException` as `InnerException` |
| OpenPGP | `ResetAsync` when the card accepts the PIN sent to block it | `ApduException` with status 0x9000 | `InvalidOperationException`. The session sends no TERMINATE. |
| OpenPGP | `UifExtensions.ParseUif` with empty input | `IndexOutOfRangeException` | `ArgumentException` |
| Core | `TlvReader` with malformed data, a missing, unexpected or repeated tag, or leftover bytes | `BadResponseException` | `FormatException`. Application sessions still report malformed device responses as `BadResponseException`; see [TLV data](#tlv-data). |
| Core | `Base32.Decode` with malformed text | `ArgumentException` | `FormatException`. An overlapping or too small destination still throws `ArgumentException`. OATH `CredentialData.ParseUri` still throws `ArgumentException` for a malformed secret, with the `FormatException` as `InnerException`. |
| Core | `AsymmetricPublicKey` or `Curve25519PublicKey.CreateFromSubjectPublicKeyInfo` with an X25519 or Ed25519 value that is not 32 bytes, and `AsymmetricPrivateKey` or `ECPrivateKey.CreateFromPkcs8` with an EC private value of the wrong length | `ArgumentException` | `CryptographicException`, with the `ArgumentException` as `InnerException`. `CreateFromValue` and `CreateFromParameters` keep `ArgumentException`. |
| Core | `RSAPublicKey.CreateFromParameters` without a modulus or exponent, and `RSAPrivateKey.CreateFromParameters` without any one component | `ArgumentNullException` (`ParamName` `parameters.Modulus`), `NotSupportedException`, `CryptographicException`, or an `InvalidOperationException` later from `ExportSubjectPublicKeyInfo` | `ArgumentException` with `ParamName` `parameters`, from the factory |
| Core | `ECPrivateKey.CreateFromParameters` or `CreateFromPkcs8` with a public point, on a curve the host cryptography provider does not support | `CryptographicException` | `PlatformNotSupportedException` |
| Core | `MultiString.GetBytes` with a null element | `NullReferenceException` | `ArgumentException` |
| Core | A smart-card response shorter than its 2-byte status word, in any SmartCard session or `RawSmartCardSession` | `ArgumentException` | `BadResponseException`. Constructing an `ApduResponse` from fewer than 2 bytes still throws `ArgumentException`. If this happens while a Security Domain session opened with SCP key parameters sets up the secure channel, the session throws `SecureChannelException` with the `BadResponseException` as `InnerException`. |
| Core | SCP11 setup when the Security Domain public key (tag 5F49) is not a 65-byte uncompressed P-256 point or is not on the curve | `ArgumentOutOfRangeException`, a provider exception, or no error for a 65-byte value without the 0x04 prefix | `BadResponseException`. For an off-curve point, `InnerException` is a `CryptographicException`. A Security Domain session opened with SCP key parameters throws `SecureChannelException` instead, with the `BadResponseException` as `InnerException`. |
| Core | FIDO HID framing from the YubiKey: a short or mismatched INIT response, a declared length above the maximum, a response to another command, or a packet with the wrong size, channel, initialization bit or sequence number, in `RawCtapHidSession`, CTAP2 over HID and Management over FIDO HID | `InvalidOperationException` | `BadResponseException`. `CTAPHID_ERROR`, overlapping exchanges and disposal still throw `InvalidOperationException`. |
| Core | An OTP HID report of the wrong size, in `RawOtpHidSession` and in YubiOTP and Management over OTP HID, and an empty OTP device-information response | `InvalidOperationException`, `IndexOutOfRangeException` or `ArgumentOutOfRangeException` | `BadResponseException` |
| CTAP2 | A malformed response to session creation, `GetInfoAsync`, the GetInfo refresh after `ResetAsync`, `MakeCredentialAsync`, `GetAssertionAsync`, `GetNextAssertionAsync`, credential management, bio enrollment, large-blob storage, and `ClientPin` retry, key-agreement and token responses | `CborContentException`, `InvalidOperationException`, `OverflowException` or `ArgumentException` | `BadResponseException`, with the decoding error as `InnerException`. Public decoders such as `AuthenticatorInfo.Decode` keep their own exception types, and PIN validation keeps `ArgumentException`. |
| CTAP2 | `ClientPin` when the authenticator's key-agreement key is not an EC2 P-256 key with algorithm -25, 32-byte coordinates and a point on the curve, or the encrypted token has the wrong length | `ArgumentException` or `CryptographicException` | `BadResponseException`. Exceptions from a custom `IPinUvAuthProtocol` or the host cryptography provider propagate unchanged. |
| CTAP2 | Large-blob reads with too many or oversized fragments, or unusable large-blob limits in GetInfo | `InvalidOperationException` | `BadResponseException`. An array that exceeds the local limit when writing still throws `InvalidOperationException`. |
| WebAuthn | Either ceremony when the GetInfo, makeCredential or getAssertion response is malformed, as in the first CTAP2 row, or `MakeCredentialAsync` when the credential public key in the response is malformed | `CborContentException`, `InvalidOperationException`, `OverflowException` or `ArgumentException` | `BadResponseException` |
| WebAuthn | Either ceremony when the client's key agreement reads an authenticator key-agreement key that fails the same checks as `ClientPin` | `ArgumentException` or `CryptographicException` | `BadResponseException`. Host cryptography provider failures propagate unchanged. |
| WebAuthn | `ObjectDisposedException` while an extension prepares its output | That extension's output was omitted | The exception propagates. `CborContentException`, `BadResponseException` and other `InvalidOperationException`s still omit only that extension's output. |
| WebAuthn | An `OperationCanceledException` from a token other than the one the ceremony passed in, such as a backend timeout, while the client reads the PIN retry count for a credential prompt | Ignored; the prompt received no retry count | Propagates |
| Security Domain | `GetCardRecognitionDataAsync` when tag 0x73 is absent or empty | `InvalidOperationException` | `BadResponseException` |
| Security Domain | `GetCertificatesAsync` when a stored entry is not an X.509 certificate | `CryptographicException` | `BadResponseException`, with the `CryptographicException` as `InnerException` |
| Security Domain | `PutKeyAsync` when the acknowledgment has the wrong length, key version, checksum or key check value | `InvalidOperationException` | `BadResponseException`. The YubiKey may already have stored the key; check with `ListKeyInformationAsync` before retrying. |
| YubiHSM Auth | `GetManagementKeyRetriesAsync` when the response does not hold one or two data bytes | `InvalidOperationException` | `BadResponseException` |
| `yk` tool | `yk piv info` when it cannot read the PIN or PUK retries or slot metadata | Showed `N/A` or an empty slot and exited 0 | Unsupported metadata shows `N/A`. Other failures exit 1, or 5 on cancellation. |
| `yk` tool | `yk oath` commands that unlock the applet | Any unlock failure, including a malformed response or a transport error, exited 4 (authentication failed) | Exit 4 only for a wrong password or a locked applet; other failures exit 1 |
| `yk` tool | `yk openpgp` and `yk hsm-auth` commands when the YubiKey rejects a PIN or key | Exit 1 | Exit 4 |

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
- Earlier v2 prerelease users: replace `ScanAsync` with `FindAllAsync(interfaces: ...)`, remove `forceRescan`,
  and replace static monitoring/shutdown with `await using var monitor = await YubiKeyManager.CreateMonitorAsync(ct)`.
  Build membership from `monitor.WatchAsync(ct)` replay through `SnapshotComplete`, then apply live changes;
  use `FindAllAsync` for a one-off.
- V2 models one physical YubiKey with one or more available connections. Avoid assuming that the discovered object is a single transport handle.
- If v1 code filtered by `Transport.HidFido`, `Transport.UsbSmartCard`, or NFC-specific behavior, review the v2 `ConnectionType` choice rather than applying a mechanical enum rename.
- For the common "just get one matching device" case, prefer `YubiKeyManager.FindFirstAsync(predicate, cancellationToken: ct)` (throws `InvalidOperationException` when none match) or `FindFirstOrDefaultAsync(...)` (returns `null`) over `FindAllAsync(...).First()`. Use named cancellation arguments; token-only overloads were removed. See `core-find-first-discovery-helpers` in `v1-to-v2-map.yml` and `docs/usage/device-discovery.md`.

#### Earlier v2 prerelease ownership migration

| Earlier call / intent | Current use |
|---|---|
| `FindAllAsync()` for retained cached devices | Build a projection from monitor replay through `SnapshotComplete`; `FindAllAsync()` for fresh discovery |
| `FindAllAsync(forceRescan: true)` / `ScanAsync(scope, ct)` | `FindAllAsync(interfaces: scope, cancellationToken: ct)` for independent observation |
| Static `StartMonitoring` / process-global watch | `YubiKeyManager.WatchAsync(ct)` for a private producer, or share `CreateMonitorAsync` and `monitor.WatchAsync(ct)` |
| Static stop/shutdown / `IsMonitoring` checks | Own and dispose a monitor; no process-global lifecycle remains |
| `type` used as a full-key result filter | Discover All, then filter locally if later operations need all composite slots |

`interfaces: SmartCard | HidFido` chooses either family to search, not a requirement that each result
expose both. Use a predicate testing both `SupportsConnection` calls to require both. Find methods do not
wait for insertion or use stable ordering. Creating a monitor awaits initial publication (including valid
empty success), but best-effort partial discovery/metadata can remain incomplete. The creation token
does not stop a monitor after return; monitor-watch cancellation affects only that subscription.

Use the replaying stream to initialize a UI without a snapshot/subscription gap. On overflow, discard the
consumer's projection and re-enumerate the same monitor, not an unrelated Find/event pair. Disposal lets
already-published history drain and new watchers complete empty. It sequentially stops listeners,
cancels/awaits the loop, retires discovery, and completes the feed, with no disposal timeout. Discovery
waits are bounded by discovery budgets, not a hard wall-clock limit. Disposal may overlap active
`WatchAsync` enumerations (it ends them normally) but must not be called concurrently with itself, and it
does not dispose caller-owned connections/sessions. Use Management for live configuration.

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
- The snippet uses `YubiKeyManager.FindFirstAsync(...)`, the one-shot single-device discovery helper; see `core-find-first-discovery-helpers` in `v1-to-v2-map.yml`.

Current Management qualifications matter when porting configuration and metadata consumers:

- The supported read minimum is 4.1.0, but current read/factory paths do not enforce it before querying.
  Write/reset checks use effective session firmware; NFC restriction additionally needs NFC-capable 5.7+
  hardware, without field-specific SDK preflight. Use USB power for three seconds for documented recovery;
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

#### Credential secret ownership (v2 alpha breaking change)

`CredentialData.Secret` changed from `byte[]` to `ReadOnlyMemory<byte>`. Existing assignments from byte arrays still
work, but no longer transfer ownership: mutating or clearing that input does not change the credential's private seed.
Do not rely on PUT or credential disposal to clear your input array. PUT now preserves the owned seed on both success
and failure, allowing the same `CredentialData` to be used by `AuthenticateAndRetryAsync`.

For reads, replace array indexing with `credentialData.Secret.Span[index]` and pass `Secret` directly to consumers
accepting `ReadOnlyMemory<byte>`. The getter returns a borrowed view without allocating. Keep the credential alive
until all consumers and async operations complete; do not use it or its views after disposal, or mutate extracted
backing storage. Disposal clears all borrowed views. If an API truly requires an independent array, explicitly copy
and clear it yourself:

```csharp
byte[] copy = credentialData.Secret.ToArray();
try
{
    // Pass copy to the array-only consumer; await completion before clearing it.
}
finally
{
    System.Security.Cryptography.CryptographicOperations.ZeroMemory(copy);
}
```

See the [decoded-byte example](../../src/Oath/README.md#add-a-credential-from-decoded-bytes) for input-buffer cleanup.

#### Credential ordering (v2 alpha breaking change)

`Credential` natural ordering now compares `DeviceId` ordinally, then the raw `Id` bytes. Comparison returns
zero only for equal identities, so sorted collections retain distinct credentials with matching display names.
For UI ordering, sort explicitly by issuer (or name when no issuer is present), then by name, using
`StringComparer.OrdinalIgnoreCase`. Use the credential itself as a final identity tie-breaker.

#### Credential request validation (v2 alpha breaking change)

PUT and rename now reject identities that cannot round-trip through the SDK's naming convention. The complete
ID must fit 64 UTF-8 bytes, including issuer, separators, and any nondefault TOTP period prefix. Empty names,
empty non-null issuers, lossy Unicode, and ambiguous metadata are rejected before transmission. This is not a
blanket colon/slash restriction; see [credential names and renaming](../../src/Oath/README.md#credential-names-and-renaming).

PUT accepts 6..8 digits, a positive TOTP period, and a nonnegative `Int32` HOTP counter. Irrelevant raw fields
remain ignored: HOTP ignores period, and TOTP ignores counter. Missing URI HOTP counters still default to zero,
and the query issuer still takes precedence over the label issuer.

All OATH Base32 decoders now share Core's `Yubico.YubiKit.Core.Utilities.Base32`. Impossible terminal lengths,
invalid characters, and incomplete or misplaced padding are rejected. ASCII case, literal spaces, omitted
padding, and permissive unused pad bits remain supported. OATH requires nonempty secret material even though
the generic decoder accepts empty text. See [Base32 decoding](../../src/Core/README.md#decode-base32-text) for output
ownership, overlap rejection, and failure cleanup.

#### Calculation and validation failures

Explicit calculation timestamps must be nonnegative Unix seconds. TOTP windows must fit in `Int64`, including
the exclusive end; the SDK does not impose a calendar-year limit. HOTP uses the timestamp only as result metadata.
Invalid known timestamps are rejected before individual CALCULATE; aggregate custom-period bounds are checked
when the response identifies the credential's period.

`CalculateAsync` returns `Task<Memory<byte>>` for the raw HMAC. Consumers own the writable bytes and can clear
them directly with `CryptographicOperations.ZeroMemory(hmac.Span)`. The SDK does not clear caller inputs.

A failed device-HMAC verification now throws `BadResponseException`. An access-key rejection reported by the
device retains its `OathException` and raw status; that rejection does not by itself prove a mistyped password.

#### Reset refreshes the session

Successful `ResetAsync` reselects and refreshes the same OATH session. Read the new identity and salt from that
session, and discard pre-reset credential objects. If SCP was configured, the session establishes it again
with the original caller-owned parameters; keep them alive and unchanged through disposal. If reinitialization
fails after confirmed reset, the session ends. See [reset caller migration](../../src/Oath/README.md#migrating-reset-callers).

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
    await piv.SetPinOnlyModeAsync(
        PinOnlyMode.PinProtected,
        pin,
        activeManagementKey,
        cancellationToken);
}
```

Migration notes:

- Only `PinOnlyMode.PinProtected` can be newly enabled in v2. V1's `PinDerived` mode is a deprecated, weaker mechanism; v2 can still detect and recover an existing PIN-derived configuration (`GetPinOnlyModeAsync`/`RecoverPinOnlyModeAsync`) but cannot enable a new one.
- The caller must authenticate the management key explicitly before calling `SetPinOnlyModeAsync`; v1's `KeyCollector` handled this implicitly.
- Enabling blocks the PUK and is state-mutating; treat this as a human-reviewed migration like other PIV write operations.
- Reopen the session and use `RecoverPinOnlyModeAsync(pin)` before privileged administration. Detection alone
  reads ADMIN DATA. Pass `PinOnlyMode.None` to disable after authentication: the SDK restores the type-appropriate
  public default management key, deletes PRINTED, then ADMIN DATA. The PUK remains blocked.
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

PIN-only management-key mode (`IPivSession.GetPinOnlyModeAsync`/`SetPinOnlyModeAsync`/`RecoverPinOnlyModeAsync`) and typed CHUID/CCC/AdminData/KeyHistory data objects (`Yubico.YubiKit.Piv.DataObjects`) were restored after an initial v2 gap; see `piv-pin-only-mode` and `piv-typed-data-objects` in `v1-to-v2-map.yml`. Enabling a new PIN-derived (as opposed to PIN-protected) management key is not supported in v2.

Migrate v1 touch notification and the removed alpha `PivSession.OnTouchRequired` callback to
`SessionCreationOptions.UserPresencePrompt`. This does not collect or retry a PIN, PUK, or management key.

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

Use `Yubico.YubiKit.Ctap2` for FIDO2 authenticator operations over CTAP2. Review transport selection, PIN/UV flows, credential management, and authenticator state assumptions manually. See `ctap2-semantic-rename` in `v1-to-v2-map.yml` for the current package/session/factory rename.

For v1's COSE key classes and `CoseAlgorithmIdentifier`, see [Asymmetric key and COSE types](#asymmetric-key-and-cose-types).

Touch notification uses `SessionCreationOptions.UserPresencePrompt`. FIDO HID can report the live
`DeviceWaiting` signal; smart-card FIDO uses policy-based notification. PIN and UV input remain separate.

Typed response models now preserve the original CBOR envelope for fields this SDK version does not yet model: `AuthenticatorInfo.RawData`, `FingerprintSensorInfo.RawData`, `EnrollmentSampleResult.RawData`, `CredentialMetadata.RawData`, and `RelyingPartyInfo.RawData`. This does not change any typed member; it is a forward-compatibility escape hatch for code that previously had to reach for ad hoc CBOR parsing to read a field the typed model omitted. See `fido2-forward-compat-raw-data` in `v1-to-v2-map.yml`.

When moving from an earlier v2 preview, change consumers of `AuthenticatorInfo.VendorPrototypeConfigCommands`
from `IReadOnlyList<int>` to `IReadOnlyList<ulong>`. CTAP GetInfo key `0x15` contains unsigned 64-bit IDs;
do not narrow them to `int` or `uint`.

### WebAuthn

Use `Yubico.YubiKit.WebAuthn` for the higher-level W3C WebAuthn API. It is a new package built on top of `Yubico.YubiKit.Ctap2` (`ICtap2Session`); v1 had no equivalent package. `WebAuthnClient` accepts an optional `ICredentialPrompt` (`Yubico.YubiKit.Core.Credentials`) that supplies a PIN on demand instead of requiring `pinBytes` up front, and owns a bounded retry loop instead of v1 FIDO2 code's global, unbounded `KeyCollector` pattern; see `webauthn-credential-prompt` in `v1-to-v2-map.yml`.

WebAuthn touch notification is the separate `IUserPresencePrompt` supplied in the FIDO session's
`SessionCreationOptions`; over FIDO HID it receives the authenticator's live wait signal.

Client configuration uses a required `WebAuthnClientOptions` record (`RpIdValidator`, `MaxPromptAttempts`, `CredentialPrompt`) passed to `WebAuthnClient`'s constructor or `IYubiKeyExtensions.CreateWebAuthnClientAsync`. YESDK-1623 / audit 15 removes the earlier `PublicSuffixChecker`, `EnterpriseRpIds`, and `WebAuthnOrigin.IsRpIdValid` APIs outright. Supply one synchronous `RpIdValidator(WebAuthnOrigin origin, string rpId)` delegate owning RP validity (including domain/URI syntax) AND the application's complete caller/RP authorization policy, not just the old public-suffix predicate. Both ceremonies present wire-valid RP text unchanged to it before device I/O; false or non-cancellation exceptions fail with `Security`, and callback cancellation propagates. The SDK rejects only null/empty RP IDs and invalid UTF-16 that cannot be encoded faithfully as UTF-8 with `InvalidRequest`; it does not parse domain/URI syntax, perform IDNA conversion, or impose browser syntax/binding policy. A callback from an earlier development build that checked only authorization must now also own RP validity; the former independent syntax gate was removed. Passing the callback is an application decision, not a blanket browser-conformance claim. Carry forward optional `CredentialPrompt` and `MaxPromptAttempts`. See [WebAuthn RP authorization](../../src/WebAuthn/README.md#rp-authorization-belongs-to-the-application) for exact-RP, allowlist, application-service examples, RP-server checks, and the unchanged HTTPS/HTTP-localhost origin representation limit.

Earlier v2 alphas also exposed a streaming ceremony-status API (`WebAuthnClient.MakeCredentialStreamAsync`/`GetAssertionStreamAsync`, returning `WebAuthnStatus`/`WebAuthnStatusProcessing`/`WebAuthnStatusFinished<T>`/`WebAuthnStatusFailed`); it was removed outright with no shim, leaving the plain async `MakeCredentialAsync`/`GetAssertionAsync` as the only ceremony entry points. See `webauthn-client-construction-and-streams` in `v1-to-v2-map.yml`.

For callers migrating from earlier WebAuthn v2 previews, three extension result fields now expose
writable memory: `PrfEvaluationResults.First` changes from `ReadOnlyMemory<byte>` to `Memory<byte>`,
`PrfEvaluationResults.Second` from `ReadOnlyMemory<byte>?` to `Memory<byte>?`, and
`LargeBlobAuthenticationOutput.Blob` from `ReadOnlyMemory<byte>?` to `Memory<byte>?`.
The caller owns successful plaintext and should clear it when finished. Record copies alias the same
storage; do not clear one while another consumer still needs it. Absence and an empty blob remain distinct.

### OATH

Use `Yubico.YubiKit.Oath` for TOTP/HOTP credential management and code calculation. Review credential naming, secret handling, password flows, and time-source assumptions manually.

`IOathSession.IsPasswordProtected` (device-password state independent of session unlock state), `AuthenticateAndRetryAsync` (module-appropriate authenticate-and-retry), and the dedicated `OathException`/`OathFailureReason` type were restored after an initial v2 gap; see `oath-password-protection-state`, `oath-authenticate-and-retry`, and `oath-exception` in `v1-to-v2-map.yml`.

Touch-required credential calculations notify `SessionCreationOptions.UserPresencePrompt` from policy evidence.

### YubiOTP

Use `Yubico.YubiKit.YubiOtp` for Yubico OTP configuration and slot operations. Review slot numbering, configuration flags, and write/update behavior manually.

Read device information through Management/Core. V2 has no typed OTP FIPS-mode query or legacy mode/configuration
mutator. FIPS capability and approval metadata is not OTP FIPS-mode state, and modern Management TLV writes are
not a replacement for the legacy mode command.

For NFC configuration, pass non-null URI or text content to `SetNdefConfigurationAsync`. Use `DisableNdefAsync`
for the all-zero disable request; an empty string is a configuration with an empty content field, not disable.

A keyboard-layout-aware `StaticPasswordSlotConfiguration(string, KeyboardLayout)` constructor and Yubico-OTP-algorithm challenge-response (`YubicoOtpChallengeResponseSlotConfiguration`/`CalculateYubicoOtpAsync`) were restored after an initial v2 gap; see `yubiotp-static-password-keyboard` and `yubiotp-yubico-otp-challenge-response` in `v1-to-v2-map.yml`. HMAC-SHA1 and Yubico OTP key inputs of invalid length now fail before any device I/O instead of being silently hashed or padded.

Migrate v1 `UseTouchNotifier` to `SessionCreationOptions.UserPresencePrompt`. OTP HID reports a live
`DeviceWaiting` signal. SmartCard has no authoritative wait signal and does not notify; the cached keyboard
trigger is not challenge-response `RequireTouch`. Static-password strings have the usual immutable-string cleanup tradeoff; the raw overload needs
translated scan codes, not UTF-8. OtpTool's static command translates with the selected keyboard layout
(default `ModHex`). The demo does not generate TOTP codes. HOTP accepts initial counters from 0
through 1,048,560 in steps of 16;
nonzero presets require firmware 2.2 or later. Scan-map writes require a complete 45-entry map, or call
`ResetScanMapAsync` to request the default; both require firmware 3.0.0 or later.
See the [YubiOTP guide](../../src/YubiOtp/README.md#constraints).

### OpenPGP

Use `Yubico.YubiKit.OpenPgp` for OpenPGP card operations. Review key slots, User/Admin PIN authorization,
KDF transitions, persistent card state and any optional secure-channel setup manually. The
[OpenPGP guide](../../src/OpenPgp/README.md) covers provisioning, recovery, raw crypto formats and resource scopes.

Only recognized VERIFY, CHANGE and Reset-Code statuses produce `OpenPgpAuthenticationException`. Inspect the
original `StatusWord`, command header and nullable `RetriesRemaining`; other statuses remain general APDU errors.
Both User verification references derive PW1 and query the User counter, not the Reset Code counter.
An ambiguous rejection is not a reason to retry automatically. See `openpgp-exception` in `v1-to-v2-map.yml`.

`DecryptAsync` returns caller-owned writable `Memory<byte>`; clear that exact span after its last use.
Generation times use `uint` seconds with zero meaning unspecified. Diagnose unknown response algorithms
with the raw application data instead of feeding them back into typed setters. Fully await one operation per
session before starting another or disposing it. Confirmed reset reopens the same session using its original
options; a failed refresh ends the session rather than returning a partially initialized session.

OpenPGP user-interaction-flag policy notifies `SessionCreationOptions.UserPresencePrompt`; cached or unknown
policy is advisory and may not result in a device wait.

### Security Domain

Use `Yubico.YubiKit.SecurityDomain` for SCP03/SCP11 key and associated-data management. SCP11b establishes a device-authenticated channel, not host authority for key management. Treat all secure channel, cryptographic key, and diversification migrations as manual until a specific high-confidence mapping exists.

All Security Domain `PutKeyAsync` overloads and `GenerateKeyAsync` require explicit replacement intent.
Replace an omitted or zero `replaceKvn` with `KeyReplacement.New`, or a custom existing version with
`KeyReplacement.Of(existingKvn)` (`0x01`–`0xFE`). The target reference still supplies the new version:
for example, target KVN `0x03` with `Of(0x02)` requests replacement of version 2 with version 3.
`New` still replaces a factory SCP03 set on first import. See the [key-management guide](../../src/SecurityDomain/README.md).

Session creation with SCP parameters and post-reset default SCP03 setup wrap selected configuration failures
(`ApduException`, `BadResponseException`, or `NotSupportedException`) in `SecureChannelException`, preserving
the original failure as `InnerException`. `StatusWord` comes from the first `ApduException` in that chain.
Earlier protocol preparation/application selection failures and cancellation are not wrapped by this catch;
later per-operation failures retain their original types. See `securitydomain-exception` in `v1-to-v2-map.yml`.

### YubiHSM

Use `Yubico.YubiKit.YubiHsm` to manage the YubiKey's YubiHSM Auth applet and calculate HSM session keys.
Your HSM library handles connector sessions, HSM authentication objects and protected commands. Enroll
matching keys on both devices and retain the mapping between the YubiKey label and HSM object ID; see the
[module enrollment and handshake guide](../../src/YubiHsm/README.md#common-operations).

For enrollment, deletion, management-key changes, CALCULATE and password changes, read
`HsmAuthAuthenticationException.RetriesRemaining` when the device returns a retry-count status.
`GetChallengeAsync` follows the general `ApduException` path, including with a password; inspect its
status before deciding on another attempt. Each call makes one attempt, with retry policy owned by your
application. Migrate v1 touch
notification, or the removed alpha `HsmAuthSession.OnTouchRequired` callback, to
`SessionCreationOptions.UserPresencePrompt`; known touch-required credentials produce a required policy
notification, an unknown touch value or LIST failure is advisory, and a credential absent from a successful
LIST remains silent. See `yubihsm-retry-exception`,
`yubihsm-touch-notify`, and `user-presence-prompt` in `v1-to-v2-map.yml`. `HsmAuthCredential.Counter` was
hardware-verified and renamed to `RetriesRemaining` to match v1's "retries remaining before deletion" semantics;
see `yubihsm-credential-retries-remaining-rename`.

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
use of the YubiKey credential. See `yubihsm-credential-password-bytes` in the map.

Asymmetric credentials use Core's EC key types instead of raw bytes. The session rejects a key argument that
is not P-256 with `ArgumentException` before any device I/O. See `yubihsm-asymmetric-ec-key-types` in the map.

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

Core's shared `Utilities.Base32` is available and is used by OATH. The dated gap report's general codec
absence claim is not current Base32 guidance; it does not settle the separate Base16/BCD/ModHex gaps.
`Base32.Decode` throws `FormatException` for malformed text, where v1's `Base32.DecodeText` threw
`ArgumentException`.
For buffers, use `Memory<byte>` across awaits. A span can be used within a synchronous segment of an
async method when it does not cross a suspension point; the restriction is not a blanket ban on spans
inside async methods. A copied array-bearing struct shares array references: ambiguous mutation and
disposal ownership, rather than an inability to clear shared storage, is the reason to use a disposable
reference owner for private sensitive clones.

### TLV data

V1's `Yubico.Core.Tlv` types map to `TlvReader`, `TlvElement`, `TlvReaderOptions` and `TlvWriter` in
`Yubico.YubiKit.Core.Utilities`. See `core-tlv-reader-writer` in the map and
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
`core-asymmetric-key-types` in the map.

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
enumerations in `Yubico.YubiKit.Core.Cryptography.Cose`. See `ctap2-cose-key-and-algorithm-types` in the map.

| V1 | V2 |
|---|---|
| `CoseEcPublicKey` with `XCoordinate`, `YCoordinate` and `ToEcParameters()` | `CoseEc2Key` with `X`, `Y`, `Curve` and `Algorithm`. To use the key with .NET, call `ECPublicKey.CreateFromValue` with `0x04 \|\| X \|\| Y` and the `KeyType` for the curve, such as `KeyType.P256`. V2 has no public lookup from `CoseEcCurve` to `KeyType`, so map the curve yourself. |
| `CoseKey.Create(encoded, out bytesRead)`, `CoseKey.CreateOrUnsupported(encoded)`, `CoseEcPublicKey.CreateFromEncodedKey(encoded)` and `new CoseEcPublicKey(encoded)` | `CoseKey.Decode(encoded)`, then match the result, for example `if (CoseKey.Decode(encoded) is CoseEc2Key ec2Key)`. For a key type the SDK does not model, `Decode` returns a `CoseOtherKey` that keeps the encoded bytes. `Decode` does not report how many bytes it read; to find where a key embedded in a larger buffer ends, skip it with a `System.Formats.Cbor.CborReader` and check `BytesRemaining`. |
| `new CoseEcPublicKey(curve, x, y)`, `new CoseEcPublicKey(curve, algorithm, x, y)` and `new CoseEcPublicKey(ecParameters)` | `new CoseEc2Key(algorithm, curve, x, y)`. Pass the algorithm explicitly, for example `CoseAlgorithm.Es256` for P-256, which v1's three-argument constructor chose from the curve. From `ECParameters`, pass `Q.X` and `Q.Y`. |
| `CoseKey.Type` as `CoseKeyType`, and `CoseEcPublicKey.Curve` as `CoseEcCurve` | `CoseKey.KeyType` as `Yubico.YubiKit.Core.Cryptography.Cose.CoseKeyType`, and `Curve` as `Yubico.YubiKit.Core.Cryptography.Cose.CoseEcCurve`. Every v1 enumeration member keeps its name. A value that neither enumeration names keeps its integer value; to detect one, use `Enum.IsDefined`, because `Unknown` matches only 0. |
| `CoseAlgorithmIdentifier`, for example `CoseKey.Algorithm` and the credential parameters passed to `MakeCredentialParameters.AddAlgorithm` | `CoseAlgorithm` for every COSE algorithm in CTAP2, including `CoseKey.Algorithm`, `PublicKeyCredentialParameters.Algorithm` and `PackedAttestationStatement.Algorithm`. `ES256`, `ES384`, `ES512`, `EdDSA`, `ESP256`, `RS256` and `ECDHwHKDF256` become `CoseAlgorithm.Es256`, `Es384`, `Es512`, `EdDsa`, `Esp256`, `Rs256` and `EcdhEsHkdf256`. For an identifier without a named constant, use `CoseAlgorithm.Other(value)`. `None` has no named constant; where v1 code used `None`, use `default(CoseAlgorithm)`, which has value 0 and `IsKnown` set to `false`. Decoding still requires an algorithm: `CoseKey.Decode` throws `InvalidOperationException` when a COSE key has no `alg` label. GetInfo's `PublicKeyCredentialParameters` differs: it reports an entry without an algorithm as `default(CoseAlgorithm)`. |

### Raw commands

Manual migration is required for code that builds APDUs, parses raw responses, relies on status-word behavior, preserves unknown protocol fields, or sends vendor-specific commands directly. These cases should be migrated against v2 command/session abstractions where possible. If direct command access remains necessary, verify byte-level behavior against both v1 and v2 sources.

## Automation Note

Migration documentation is maintained by automation on the `yubikit` branch. Pull requests targeting `yubikit` receive migration-impact preview comments. Pushes to `yubikit` open documentation update pull requests and advance `docs/migration/.state.yml` only after migration artifacts are updated.

Weekly scheduled reconciliation requires a wrapper workflow on the repository default branch, because GitHub only runs scheduled workflows from the default branch. The wrapper checks out `yubikit`, runs the same reconciliation logic, and opens documentation pull requests back into `yubikit`.

## How This Document Grows

This guide is intended to mature over the v2 development cycle rather than be written in one final pass.

1. Pull requests targeting `yubikit` get preview comments that identify migration impact without editing files.
2. Merges into `yubikit` trigger documentation update pull requests for the newly analyzed commit range.
3. Weekly reconciliation catches missed or stale migration guidance.
4. Monthly synthesis reorganizes accumulated notes into clearer release-ready sections.

The human review responsibility is intentionally narrow: review the generated migration documentation pull requests for truthfulness, confidence level, and usefulness. The automation should preserve uncertainty as manual-review items instead of inventing mappings.

## Release Readiness Tracker

This initial snapshot is not release-complete. Future automated updates should improve these areas:

- Core/device discovery: package, namespace, physical device, and transport model guidance.
- Session lifecycle: direct v1 constructors to v2 async factories and async disposal.
- Applet recipes: before/after examples for common PIV, FIDO2, OATH, YubiOTP, OpenPGP, Security Domain, and YubiHSM tasks.
- Manual migration cases: raw APDU, custom command classes, exception behavior, and security-sensitive credential flows.
- Tooling foundation: structured map entries precise enough to support a future scanner or analyzer.
