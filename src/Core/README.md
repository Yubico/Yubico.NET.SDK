# Yubico.YubiKit.Core

Core is the foundation every other module builds on. It discovers YubiKeys, opens and owns connections
over SmartCard (PC/SC) and HID, runs the ISO 7816-4 APDU pipeline with automatic command chaining,
implements Secure Channel Protocol (SCP03 and SCP11), and supplies shared device metadata, cryptography,
and TLV types. Core has no applet of its own; installing an applet module also installs Core.

> The v2 SDK is a pre-release alpha; see the [repository README](../../README.md) for the current status and
> constraints.

## Requirements

- .NET 10 on Windows, macOS, or Linux; Linux also needs PC/SC and udev rules ([Linux setup](../../docs/linux-setup.md)).
- A YubiKey or Security Key with firmware 5.0 or later.
- Core supports SmartCard (USB CCID or NFC), HID FIDO, and HID OTP. Check the applet README for its transports.

## Installation

```bash
dotnet nuget add source https://yubico.github.io/Yubico.NET.SDK/alpha/index.json -n yubikit-alpha
dotnet add package Yubico.YubiKit.Core --prerelease
```

Install Core directly for discovery, raw sessions, or SCP key parameters without an applet package.

## Getting started

```csharp
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Protocols.SmartCard.Scp;
using Yubico.YubiKit.Core.Sessions;
using Yubico.YubiKit.Core.Transports.SmartCard;
using Yubico.YubiKit.Piv;

IYubiKey device = await YubiKeyManager.FindFirstAsync();
Console.WriteLine($"Serial {device.SerialNumber}: {device.AvailableConnections}");

foreach (var each in await YubiKeyManager.FindAllAsync())
{
    Console.WriteLine($"  {each.SerialNumber}: {each.AvailableConnections}");
}
```

Run the later fragments independently with these imports, a discovered `device`, and the named inputs.
The PIV package is used for the applet examples only.

## Common operations

### Find a YubiKey

```csharp
IYubiKey first = await YubiKeyManager.FindFirstAsync(cancellationToken: cancellationToken);
IYubiKey? smartCard = await YubiKeyManager.FindFirstOrDefaultAsync(
    key => key.SupportsConnection(ConnectionType.SmartCard), cancellationToken: cancellationToken);
var fidoViews = await YubiKeyManager.FindAllAsync(
    interfaces: ConnectionType.HidFido, cancellationToken: cancellationToken);
```

`FindFirstAsync` throws `InvalidOperationException` if nothing matches; `FindFirstOrDefaultAsync` returns
`null`. Like `FindAllAsync`, each performs one fresh discovery operation, without using a shared cache or
affecting existing monitors. It does not wait for insertion; discovery order is not stable.

`interfaces` limits enumeration, probes, and returned connection slots. To keep all composite slots,
discover `All` and filter locally. HID-only skips PC/SC and SmartCard-only skips HID; FIDO and OTP share HID
descriptor enumeration, but excluded interfaces are not probed. Discovery needs no PIN or touch, but may open
short-lived connections and select applets to read metadata. Coordinate direct opens with discovery.

`IYubiKey` groups the observed interfaces of a physical key when the evidence permits. Partial observations
can split one key or combine complementary slots from same-PID keys; see the
[grouping bound](../../docs/architecture/device-discovery-guarantees.md#g2-the-epistemic-bound).
Use `SerialNumber` as durable identity when reported; it can be `null`, including on the Security Key series.
Connection exclusion depends on overlapping known interface IDs. Coordinate disjoint scoped views yourself,
even when their serials match.

Transport enumeration waits run concurrently, with a five-second budget each. A timeout logs a warning
and omits the affected transport for that call. Cancellation ends the wait, while native work can continue
and clean up independently; late results and failures are observed in Debug logs. Identity-read budgets
apply per attempt. See [independent scoped scans](../../docs/usage/device-discovery.md#independent-scoped-scans).

### Display a product name

```csharp
// Assumes a discovered `device`.
Console.WriteLine(device.Name ?? "YubiKey");
```

`Name` is the product name to show for a discovered device, such as "YubiKey 5C NFC". It is null until
discovery has read the device information, so show a placeholder such as "YubiKey", and it can change when a
monitor refreshes the metadata. Use the name only as a display label; use `SerialNumber` to identify a device.
See [product names](../../docs/usage/device-discovery.md#product-names).

### Read cached device metadata

```csharp
if (device.CachedDeviceInfo is { } info)
{
    Console.WriteLine($"Last observed firmware: {info.FirmwareVersion}, form factor: {info.FormFactor}");
}
```

`CachedDeviceInfo` returns a nullable Core `DeviceInfo` snapshot without opening a connection or session.
`null` means unavailable, including for custom `IYubiKey` implementations using the default property.
Discovery populates it; a monitor replaces changed metadata on the retained device and emits `DeviceUpdated`.
Failed reads preserve the last successful snapshot, which may be stale after configuration changes or
disconnect. Use `ManagementSession.GetDeviceInfoAsync` for a live read; it does not promise to update the
cache. The independent `device.SerialNumber` can retain a known serial even if the latest snapshot omits it.

- `ChallengeResponseTimeout` is a nullable `byte`. A reported value is independent of the input TLV storage;
  `null` means unreported, rather than zero or the hardware default.
- `DeviceCapabilities` is a `uint`-backed flags enum. USB/NFC and reset-blocked masks preserve all 32 bits,
  including unnamed bits, and accept leading zero bytes. Nonzero overflow fails with `BadResponseException`.
  Management configuration writes still use two-byte masks.
- The decoder rejects repeated known fields. It ignores well-formed unknown fields, including repeats,
  without retaining them or relaxing TLV encoding checks.

Firmware, enabled capabilities, and transport presence answer different questions. Check the operation's
prerequisites. See [cached device metadata](../../docs/usage/device-discovery.md#cached-device-metadata).

### Watch for devices

```csharp
await foreach (DeviceChange change in YubiKeyManager.WatchAsync(cancellationToken))
{
    Console.WriteLine(change switch
    {
        DeviceAdded added => $"Added: serial {added.Device.SerialNumber}",
        DeviceRemoved removed => $"Removed: serial {removed.Device.SerialNumber}",
        DeviceUpdated updated => $"Updated: serial {updated.Device.SerialNumber}",
        SnapshotComplete => "Initial snapshot complete",
        _ => "Unknown change"
    });
}
```

Each manager enumeration owns a private monitor, created on first iteration and disposed when the enumeration
exits. It replays `DeviceAdded`, emits `SnapshotComplete` even when empty, then delivers ordered changes from
scans. Maintain a membership projection from the stream. `Revision` increments per applied scan; changes
with the same revision came from the same scan. Use `FindAllAsync` for an independent one-off view.

#### Own continuous tracking

For several long-lived consumers, have the host own one `YubiKeyMonitor`, created with
`await YubiKeyManager.CreateMonitorAsync(cancellationToken)` and disposed with `await using`. Consumers call
`monitor.WatchAsync` with their own tokens. Canceling a subscription leaves the monitor running. The creation
token controls initialization only; the factory waits for the first publication, including empty success.
Initial, listener-triggered, and five-second fallback scans run sequentially. There is no global monitor,
manual refresh, or restart; dispose the monitor and create a new one after a terminal failure.

On first iteration, a subscription captures membership and subscribes atomically. Replay uses no space in the
256-change buffer, but live changes can overflow it during replay. Overflow faults only that subscriber.
**Clear its projection and re-enumerate the same monitor** to rebuild it. Enumerations can overlap each other
and disposal; serialize calls to monitor disposal. Sessions and connections keep their own lifetimes.

Unlike one-shot Find, monitoring does not publish an enumeration-timeout partial result. A timeout on the
first scan fails creation; later timeouts leave the previous snapshot until a scan succeeds. Listener hints
can lag or be missed. See [device monitoring](../../docs/usage/device-discovery.md#device-monitoring) for
picker and host examples and [troubleshooting](../../docs/usage/device-discovery.md#technical-troubleshooting).
Use Management for current configuration, even when a monitor supplied the selected device.

### Open an application session

```csharp
await using var piv = await device.CreatePivSessionAsync(cancellationToken: cancellationToken);
```

Each applet documents its transport order and supported overrides in `SessionCreationOptions`. The device
extension chooses one transport, opens a connection it owns, and selects the applet; open or initialization
failure does not try another transport. A direct applet factory borrows your existing connection and detaches
on initialization failure without disposing it. Dispose the session before reusing or disposing the connection.

Applet factories prepare FIDO HID channels before applet discovery. SCP requires PC/SC SmartCard; a HID
request with SCP fails before initialization commands. The channel is established after applet selection and
firmware discovery. `IsInitialized` indicates that the full initializer finished; Security Domain reset uses
the same readiness boundary on reinitialization.

Use `IApplicationSession.IsSupported(feature)` for optional known-firmware compatibility hints. Major-zero
versions, including `0.0.0`, pass optimistic feature checks. Operations enforce their own prerequisites;
the query does not describe runtime authentication, device configuration, or guaranteed command success.

Each applet session lists its firmware gates in a nested `Features` class. For example, use
`session.IsSupported(PivSession.Features.MoveKey)` to decide whether to offer the move-key option.

Set `SessionCreationOptions.UserPresencePrompt` to receive touch notifications on supported operations.
The caller owns the prompt service. SDK-created contexts identify the `Application` and set `Operation` to a
constant such as `UserPresenceOperations.Ctap2.GetAssertion`. Wrap the call in
`UserPresenceIntent.BeginScope("approve the transfer")` to pass your reason as `UserPresenceContext.Intent`.
See [user interaction](../../docs/usage/user-interaction.md) for applet-specific prompt behavior.

`ConsoleCredentialReader` checks cancellation even when keys are queued. It cannot interrupt an active
redirected line read; see [acquiring credentials](../../docs/usage/user-interaction.md#acquiring-credentials).

### Use a secure channel

Pass caller-owned SCP parameters to the applet factory:

```csharp
using var scp = new Scp03KeyParameters(
    KeyReference.Default, new StaticKeys(encKey, macKey, dekKey));

await using var session = await device.CreatePivSessionAsync(
    new SessionCreationOptions { ScpKeyParameters = scp });
// Perform supported PIV operations here. Session disposal precedes parameter disposal.
```

`Scp03KeyParameters.Default` carries the well-known factory keys for test devices. Manage the keys on the
device with [Security Domain](../SecurityDomain/README.md).

The snippet assumes three application-supplied 16-byte key buffers. `StaticKeys` clones them; clear them
separately, including on failure. `Scp03KeyParameters` retains and disposes that exact object.
`Scp11KeyParameters` copies the certificate collection and retains the supplied keys and certificates. It
disposes the OCE private key and certificates, leaving the SD public key intact. Record `with` copies share
these owners. Keep one disposal owner and keep parameters alive through every operation that may reuse them.

SCP protects channel traffic and supplies no applet PIN, UV, or management authorization. SCP11b authenticates
the card to the host. `IsAuthenticated` describes protocol setup; it supplies no evidence of host authorization
or a later device-side authentication phase. Use applet factories for selection before SCP. Raw `SelectAsync`
after SCP sends a plain SELECT and retains the configured channel; do not use it to recover or reauthenticate.

### PC/SC sharing

Built-in PC/SC connections default to strict `SmartCardSharing.Exclusive`. Contention fails the open with
`ConnectionInUseException` without a shared retry. Close the other smart-card client or opt into coexistence.
Set a default **before discovery or monitoring**; factories snapshot it when constructed and changes do not
reconfigure existing factories or connections.

```csharp
SmartCardConnectionFactory.DefaultSharing = SmartCardSharing.ExclusiveWithSharedFallback;
IYubiKey device = await YubiKeyManager.FindFirstAsync();
```

`SmartCardSharing.Shared` skips the exclusive attempt. For one factory, pass the desired mode to
`new SmartCardConnectionFactory(...)`. Prefer `device.ConnectAsync<ISmartCardConnection>()` for SDK-managed
ownership: direct `factory.CreateAsync(reader, cancellationToken)` bypasses the grouped guard. Coordinate
discovery (including background monitoring) and all other connections for the entire direct-open lifetime.

If discovery ran during contention, a PC/SC-only key may have no serial. With several same-model keys and
no topology evidence, PC/SC interfaces can remain separate from serial-bearing HID interfaces. A serial match
without SmartCard support can give `NotSupportedException` opening PIV even when the key supports PIV.
After closing competing clients, repeat Find to retry metadata (or wait for a successful monitor refresh),
reacquire the device by serial, and check `SupportsConnection(ConnectionType.SmartCard)`. A fresh result
does not guarantee a serial; old device objects do not gain remerged connection slots.

With shared access, another handle or a discovery read can select a different applet and disturb card-wide
security state. `IsExclusive` reports the acquired mode, not PIN authorization. All built-in modes
request `SCARD_UNPOWER_CARD` on release; this proves neither a physical power cycle nor cleared PIN state.
The PC/SC policy governs other PC/SC opens, including from other processes, and does not isolate HID or custom
transports. Physical release and cross-process PIV state require device/platform evidence.

### Cryptographic metadata

`CryptographicDefinitions` is the thread-safe catalog for concrete `Keys`, mathematical `Curves`, and
operation `Algorithms`. No registration is needed. A key object exposes the same metadata via `IKeyBase.KeyInfo`.

```csharp
using Yubico.YubiKit.Core.Cryptography;
using static Yubico.YubiKit.Core.Cryptography.CryptographicDefinitions;

KeyInfo keyInfo = Keys.Get(KeyType.P256); // Same entry as Keys.P256.
Console.WriteLine(keyInfo.DisplayName);
CurveInfo curve = Curves.GetByOid("1.2.840.10045.3.1.7");
var constructions = Keys.FindByCurve(curve);
var applicable = Algorithms.FindForKey(keyInfo);
var rsaPssVariants = Algorithms.FindByOid(Oids.RsaPss);
```

Each route's `All` is immutable and deterministically ordered. `Get`/`GetBy` throw on a missing identity;
`TryGet`/`TryGetBy` return false, and `Find` returns an empty collection for no matches. `Keys.GetByCurve`
requires exactly one construction; use `Keys.FindByCurve` when several may share a curve. Use `DisplayName`
for display, and avoid persisting enum `ToString()` output.

**Keep identifier domains separate.** A named-curve OID identifies a curve; id-ecPublicKey also needs that
curve as a parameter. RSA's key OID does not select a modulus size. X25519 and Ed25519 ASN.1 identifiers
have absent parameters. Operation OIDs belong to `Algorithms`; COSE `kty`/`crv` are separate from `alg`.
Use applet mappings for wire IDs; [OpenPGP](../OpenPgp/README.md) provides `keyInfo.GetOpenPgpInfo()`.

**Applicability is structural.** `FindForKey` supplies neither a default or recommendation nor evidence of
provider, device, applet, slot, or profile support. ES256 itself does not restrict the curve to P-256.
The catalog includes historical algorithms such as SHA-1 and Triple DES to describe existing behavior.
`KeySizeBytes` gives RSA modulus, ordinary EC coordinate, or symmetric/25519 storage width; `KeySizeBits`
is nominal size (including Triple DES parity), not security strength. Use `Curve.FieldSizeBits`/`OrderSizeBits`
for mathematics (25519 stores 32 bytes but has a 255-bit field) and `PrivateValueLengthBytes`/`PublicValueLengthBytes`
for encoded widths. Ordinary EC points use uncompressed `04 || X || Y`.

`RSAPrivateKey.CreateFromParameters` sizes the key from the modulus byte width, ignoring leading zero
bytes. Short or zero-padded CRT components neither change `KeyInfo` nor cause a supported size to be
rejected. The factory checks component consistency and copies and pads private arrays, preserving any
caller-supplied padding in stored parameters. A host provider may still reject the key on import.

### TLV

Use `Tlv` and `TlvHelper` in `Yubico.YubiKit.Core.Utilities`; see [TLV processing](../../docs/usage/tlv-processing.md)
for parsing and nested encoding examples. Dispose each `Tlv` and the collection returned by `DecodeList`.
`Tlv.Value` borrows its owner. `EncodeAndDisposeList` disposes its input TLVs; `EncodeList` leaves them to you.
Clear sensitive source, returned, and intermediate encodings separately in `finally`. `DecodeDictionary` and
`TryFindValue` return independent writable values; clear sensitive results. The helpers clear discarded copies only.

### Decode Base32 text

`Yubico.YubiKit.Core.Utilities.Base32`, used by OATH and the CLI, returns independent bytes from
`Decode(encoded)`. `Decode(encoded, destination)` returns the decoded byte count and leaves any unused tail
unchanged on success. Clear successful secret output with `CryptographicOperations.ZeroMemory` after use.

The decoder accepts empty input, ASCII case, literal spaces, and absent or complete trailing padding. It
rejects other whitespace, invalid symbols, impossible terminal symbol counts, and incomplete or embedded
padding; unused pad bits need not be zero.

The span overload rejects overlapping byte ranges with `ArgumentException` and an encoded byte length beyond
`Int32.MaxValue` with `OverflowException`, leaving both spans unchanged in either case. After admission, malformed
text or insufficient space clears the **entire destination**. Borrowed source text is never changed; an
immutable encoded string cannot be cleared by the decoder.

## Advanced: raw access

### Send raw APDUs

Raw sessions retain framing, sequencing, and session ownership guards. The caller supplies payload semantics
and applet checks. This example uses a firmware version read via Management and caller-supplied `requestData`:

```csharp
await using ISmartCardConnection connection = await device.ConnectAsync<ISmartCardConnection>();
await using RawSmartCardSession raw = await RawSmartCardSession.CreateAsync(connection);

raw.Configure(firmwareVersion); // Configure APDU formatting before selecting the applet.
await raw.SelectAsync(ApplicationIds.Piv);
ApduResponse response = await raw.TransmitAndReceiveAsync(
    new ApduCommand(0x00, 0xCB, 0x3F, 0xFF, requestData), throwOnError: false);
try
{
    Console.WriteLine($"SW={response.SW:X4}, {response.Data.Length} bytes");
    // Consume response.Data here before clearing its owner.
}
finally
{
    response.Clear();
}
```

`ApduResponse` is a sealed reference-type owner. Constructors copy input; `Data` and `RawData` are read-only
aliases of that copy. Check status before calling `Clear()`: it zeroes the entire copy (including status) and
affects all its views without changing constructor input. There is no default empty value or synthesized value
equality. Core clears consumed chained fragments and the live assembly buffer, leaving the returned response
intact. Retired assembly arrays, transport staging, and separate decrypted temporaries are outside that cleanup.
Clear caller-owned copies separately.

### Open raw HID sessions

`device.CreateRawCtapHidSessionAsync()` and `device.CreateRawOtpHidSessionAsync()` own their hidden connections.
`Raw*Session.CreateAsync(connection)` borrows an open connection; dispose each session before creating the
next on a healthy connection. Raw CTAP HID initializes its channel on the first exchange. `ProtocolFactory`
and the `IProtocol` family are internal.

`RawCtapHidSession` exchanges CTAPHID commands rather than CTAP2 operations. `ConnectionType.HidFido` identifies the transport;
`ApplicationIds.Fido` selects the shared FIDO applet (`FidoU2f` is a same-AID alias). FIDO2 application
identifiers use `DeviceCapabilities.Fido2` and `UserPresenceApplications.Fido2`; CTAP2 operations use
`UserPresenceOperations.Ctap2` constants of the form `Ctap2.Method`.

Cancellation is not rollback. FIDO HID can send `CTAPHID_CANCEL` during keep-alives and drains a valid terminal
response; OTP HID can send a dummy-report reset after touch-wait cancellation. After a failed partial SmartCard
chain or failed OTP reset, dispose and reopen the connection. See [raw access tiers](../../docs/architecture/raw-access-tiers.md).

### Direct connections

Direct I/O bypasses session and exchange guards. Serialize all direct operations, never interleave them with
a session, and reopen after an interrupted exchange. Direct SmartCard takes a preformatted APDU without
selection or chaining. Built-in PC/SC refuses overlapping native calls rather than queuing them. For all
direct I/O, keep caller-owned input unchanged until the returned task finishes or the synchronous call
returns, then clear sensitive buffers. Built-in macOS/Linux/Windows HID sends copy before native dispatch;
custom connections need not copy and can block before returning a task.

`FindYubiKeys` and `FindHidInterfaces` are sealed. You can implement `IFindYubiKeys` or `IFindHidInterfaces`
for application-owned discovery, without registering a backend with SDK discovery. `FindHidInterfaces`
returns OS-exposed `IHidInterface` report interfaces, which need not map one-to-one to physical USB interfaces.
Direct `ConnectToIOReports()` and `ConnectToFeatureReports()` open caller-owned, synchronous `IHidConnection`s
without a grouped claim. `GetReport()` and `SetReport(byte[])` block and accept no cancellation token.
Built-in `GetReport()` transfers the array to the caller, who clears sensitive bytes after use. Check a
custom provider's sharing and reuse rules before retaining or modifying its returned storage.

Typed FIDO and OTP `ReceiveAsync` transfer independent caller-owned `byte[]` reports; clear sensitive bytes
after use. Logical raw-session responses follow their own [buffer contracts](../../docs/architecture/raw-access-tiers.md#sensitive-buffers).
See [typed HID receive ownership](../../docs/MEMORY-MANAGEMENT.md#typed-hid-receive-ownership).

`BeginTransactionAsync` returns `IDisposable`. The built-in scope also implements `IAsyncDisposable`; custom
scopes need not. End the transaction before disposing the connection:

```csharp
await using ISmartCardConnection connection = await device.ConnectAsync<ISmartCardConnection>();
IDisposable transaction = await connection.BeginTransactionAsync(cancellationToken);
try
{
    ReadOnlyMemory<byte> reply = await connection.TransmitAndReceiveAsync(commandBytes, cancellationToken);
    // Consume the reply here.
}
finally
{
    if (transaction is IAsyncDisposable asyncTransaction)
        await asyncTransaction.DisposeAsync();
    else
        transaction.Dispose();
}
```

Built-in async begin does not block the caller on native work. Synchronous begin and synchronous scope disposal wait;
native completion has no fixed deadline. The default async begin on a custom connection runs synchronous
begin **before returning a task**. A custom override must supply its own responsiveness and drain behavior.
On a built-in transaction-end failure, the connection closes admission and scope end logs the failure;
later connection disposal reports the stored error. Scope-disposal completion alone does not establish
success, disconnect, context release, or safe reopen.

### Platform behavior

Built-in typed HID opens are asynchronous. Direct HID report calls and disposal can block the caller.

| Built-in HID | Typed cancellation and drain | Synchronous direct reports |
| --- | --- | --- |
| macOS | FIDO pending-read cancellation detaches the reader; later reports remain queued. Active OTP calls may succeed after cancellation. | IO reads have a six-second read timeout; a late report is available on retry. Feature GET has no read timeout. Direct SET forwards the supplied length. |
| Windows | Pre-dispatch cancellation submits nothing. FIDO requests targeted cancellation and waits for retirement; native success can win. OTP waits for dispatched calls and may succeed. | Descriptor payload sizes exclude the report ID. SET requires the exact output or feature payload size. |
| Linux | FIDO receive cancellation can detach the reader; dispatched output must return. OTP drains admitted GET/SET. Unknown close retains the claim; EINTR/EIO can report a diagnostic after proven release. | IO reads can wait indefinitely and EOF is terminal. Feature GET is eight bytes; direct SET supports caller lengths within native bounds. |

Typed reports are 64 bytes for FIDO and eight for OTP. A timeout or cancellation does not prove native
release; see [Constraints](#constraints) and
[retained synchronous compatibility paths](../../docs/architecture/raw-access-tiers.md#retained-synchronous-compatibility-paths).

## Constraints

- Use `ConnectAsync<TConnection>()` to choose an interface. The parameterless overload throws on composite keys.
- One live connection across a grouped key's known interfaces, and one live session per connection. The
  process-local connection guard rejects a second live holder with `ConnectionInUseException`; it supplies no
  cross-process guarantee.
- Built-in SmartCard and macOS/Linux/Windows HID owners retain the physical-interface claim if native release
  cannot be proven. A later managed open throws `UnrecoveredConnectionException` instead of reporting ordinary
  contention. Custom connections do not inherit these native-release guarantees.
- Whoever creates a connection disposes it; prefer `await using`. Applet and raw-session device extensions own
  their hidden connections. Built-in SmartCard finalization requests shutdown, but is not deterministic disposal.
  Native work has no guaranteed completion time, so disposal can wait indefinitely.
- Await the whole public workflow before starting another or disposing the session. Guards refuse overlapping
  logical exchanges and drain an admitted exchange, not later exchanges, parsing, or callbacks. Cancellation
  does not interrupt constituent I/O after admission; FIDO and OTP have the protocol handling above.
- Built-in SmartCard cancellation before dispatch prevents the native call. Once dispatched, it keeps the task
  pending and input borrowed until the native call returns. Async disposal drains accepted work and transaction
  end, then disconnects and releases the context without blocking the caller; synchronous disposal waits.

## Security notes

- `KeyReference` compares by KID and KVN and encodes them into a new two-byte buffer. `default(KeyReference)`
  encodes `00 00`; the named factory reference `KeyReference.Default` is `01 FF`.
- Dispose SCP parameters and their contained owners; clear source buffers separately. SCP03 clears derived
  session keys on failure after derivation and before state handoff, which does not clear supplied static keys.
- Keep keys and credentials out of diagnostics. Ordinary APDU trace templates record headers and lengths;
  SELECT records caller-supplied identifier bytes, and exception text has its own provenance. Review providers
  and destinations before enabling diagnostics; see [logging](../../docs/LOGGING.md).
- `ApduCommand` borrows your data. Keep it unchanged until the original exchange task is terminal, then clear
  sensitive input. Canceling an outer `WaitAsync` does not end the borrow. Dispose outside callbacks after the
  whole workflow finishes: disposing from a callback the operation awaits can deadlock its drain.

## Example

See [selection in the CLI examples](../../docs/usage/device-discovery.md#selection-in-the-cli-examples)
for choosing by serial or transport, handling multiple keys, and separating picker metadata from live reads.

## Related

- Applet modules: [Management](../Management/README.md), [PIV](../Piv/README.md), [CTAP2](../Ctap2/README.md),
  [WebAuthn](../WebAuthn/README.md), [OATH](../Oath/README.md), [YubiOTP](../YubiOtp/README.md),
  [OpenPGP](../OpenPgp/README.md), [Security Domain](../SecurityDomain/README.md), [YubiHSM Auth](../YubiHsm/README.md).
- [Physical device model](../../docs/architecture/physical-device-model.md) and
  [device discovery guarantees](../../docs/architecture/device-discovery-guarantees.md).
- [Raw access tiers](../../docs/architecture/raw-access-tiers.md), [device discovery](../../docs/usage/device-discovery.md),
  [user interaction](../../docs/usage/user-interaction.md), and [TLV processing](../../docs/usage/tlv-processing.md).
- [Logging](../../docs/LOGGING.md): configure `YubiKitLogging.LoggerFactory` once at startup.
- [Migration guide](../../docs/migration/v1-to-v2.md) and [developer guide](../../docs/DEV-GUIDE.md).
- Platform verification is bounded; see the [received Windows and macOS evidence and its limits](https://github.com/Yubico/Yubico.NET.SDK/blob/db72706b9ebda1f9ff95fede125e270c755966d0/docs/research/documentation-audit/integrations/windows-upstream-20261113/intake-review/report.md#4-received-execution-evidence-and-its-limits)
  and the [Linux native and AOT acceptance record](../../docs/research/linux-native-acceptance.md).
