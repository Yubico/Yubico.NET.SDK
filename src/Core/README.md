# Yubico.YubiKit.Core

Core is the foundation every other module builds on. It discovers YubiKeys, opens and owns connections
over SmartCard (PC/SC) and HID, runs the ISO 7816-4 APDU pipeline with automatic command chaining,
implements Secure Channel Protocol (SCP03 and SCP11), and supplies shared device metadata and
cryptography. Install the applet package for applet operations; it brings in Core as a dependency.

> See the [repository README](../../README.md) for release and support status.

## Requirements

- .NET 10 on Windows, macOS, or Linux; Linux also needs PC/SC and udev rules ([Linux setup](../../docs/linux-setup.md)).
- A YubiKey or Security Key with firmware 5.0 or later.
- Core supports SmartCard (USB CCID or NFC), HID FIDO, and HID OTP. Check the applet README for its transports.

## Installation

```bash
dotnet add package Yubico.YubiKit.Core --prerelease
```

Install Core directly for discovery, raw sessions, or SCP key parameters without an applet package.

## Getting started

```csharp
using System;
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Protocols.SmartCard.Scp;
using Yubico.YubiKit.Core.Sessions;
using Yubico.YubiKit.Core.Transports.SmartCard;

IYubiKey device = await YubiKeyManager.FindFirstAsync();
Console.WriteLine($"Serial {device.SerialNumber}: {device.AvailableConnections}");

foreach (var each in await YubiKeyManager.FindAllAsync())
{
    Console.WriteLine($"  {each.SerialNumber}: {each.AvailableConnections}");
}
```

Run the later fragments independently with these imports, a discovered `device`, and the named inputs.
Where a fragment uses `cancellationToken`, supply a token for the operation.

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
`null`. Like `FindAllAsync`, each performs one fresh scan independently of any monitor. Use `WatchAsync`
for later insertions and select by a predicate, such as a known serial, when the choice matters.

`interfaces` limits enumeration, probes, and returned connection slots. To keep all composite slots,
discover `All` and filter locally. HID-only skips PC/SC and SmartCard-only skips HID; FIDO and OTP share HID
descriptor enumeration, but excluded interfaces are not probed. Discovery needs no PIN or touch, but may open
short-lived connections and select applets to read metadata. Coordinate direct opens with discovery.

`IYubiKey` groups the observed interfaces of a physical key when the evidence permits. Partial observations
can split one key. A matching product ID alone never combines interfaces; see the
[grouping bound](../../docs/architecture/device-discovery-guarantees.md#g2-the-epistemic-bound).
Use `SerialNumber` as durable identity when reported; it can be `null`, including on the Security Key series.
The SDK checks a known serial on the opened USB or NFC connection before handing it to you.
Even disjoint views can conflict. An integrated SmartCard connection blocks other managed USB opens,
as does a Windows or macOS HID connection. See [desktop USB](../../docs/architecture/device-discovery-guarantees.md#desktop-usb).

Transport enumeration waits run concurrently, with a five-second budget each. A timeout logs a warning
and omits the affected transport for that call. Cancellation ends the wait, while native work can continue
and clean up independently; late results and failures are observed in Debug logs. Sequential metadata
reads share a five-second budget. See [independent scoped scans](../../docs/usage/device-discovery.md#independent-scoped-scans).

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
disconnect. When you need current metadata, use the result of `ManagementSession.GetDeviceInfoAsync`
for that workflow. Discovery maintains `CachedDeviceInfo` independently of live Management reads. Use
`device.SerialNumber` for identity; it can retain a known serial even if the latest snapshot omits it.

- `ChallengeResponseTimeout` is a nullable `byte`. A decoded value is a copy, independent of the response buffer.
  Handle `null` as an unreported value, and preserve a reported zero.
- `DeviceCapabilities` is a `uint`-backed flags enum. USB/NFC and reset-blocked masks preserve all 32 bits,
  including unnamed bits, and accept leading zero bytes. Nonzero overflow fails with `BadResponseException`.
  Management configuration writes still use two-byte masks.
- The decoder rejects repeated known top-level fields. Expect the snapshot to contain only recognized
  fields; unknown fields still require valid TLV encoding.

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
Initial, listener-triggered, and five-second fallback scans run sequentially. Use a separate one-shot Find
for a fresh lookup. After a terminal failure, await disposal of the failed monitor to stop listeners and
retire discovery, then create a new monitor.

On first iteration, a subscription captures membership and subscribes atomically. Replay uses no space in the
256-change buffer, but live changes can overflow it during replay. Overflow faults only that subscriber.
**Clear its projection and re-enumerate the same monitor** to rebuild it. Enumerations can overlap each other
and disposal; serialize calls to monitor disposal. Sessions and connections keep their own lifetimes.

On an enumeration timeout, one-shot Find can return partial results. A monitor requires its first scan to
complete and keeps its last snapshot on later timeouts. Listener hints
can lag or be missed. See [device monitoring](../../docs/usage/device-discovery.md#device-monitoring) for
picker and host examples and [troubleshooting](../../docs/usage/device-discovery.md#technical-troubleshooting).
Use Management for current configuration, even when a monitor supplied the selected device.

### Open an application session

For the PIV examples below, install `Yubico.YubiKit.Piv` and add `using Yubico.YubiKit.Piv;`.

```csharp
await using var piv = await device.CreatePivSessionAsync(cancellationToken: cancellationToken);
```

Each applet documents its transport order and supported overrides in `SessionCreationOptions`. The device
extension chooses one transport, opens a connection it owns, and selects the applet. If you want to retry
a failed open or initialization on another transport, select it explicitly. A direct applet factory borrows
your connection, even if initialization fails. Dispose the session before reusing or disposing the connection.

Applet factories prepare FIDO HID channels before applet discovery. SCP requires PC/SC SmartCard; a HID
request with SCP fails before initialization commands. The channel is established after applet selection and
firmware discovery. `IsInitialized` indicates that the full initializer finished; Security Domain reset uses
the same readiness boundary on reinitialization.

Use `IApplicationSession.IsSupported(feature)` for optional known-firmware compatibility hints. Major-zero
versions, including `0.0.0`, pass optimistic feature checks. Use applet APIs to check authentication and
configuration, and handle errors from the operation itself.

Each applet session lists its firmware gates in a nested `Features` class. For example, use
`session.IsSupported(PivSession.Features.MoveKey)` to decide whether to offer the move-key option.

Set `SessionCreationOptions.UserPresencePrompt` to receive touch notifications on supported operations.
The caller owns the prompt service. SDK-created contexts identify the `Application` and set `Operation` to a
constant such as `UserPresenceOperations.Ctap2.GetAssertion`. Wrap the call in
`UserPresenceIntent.BeginScope("approve the transfer")` to pass your reason as `UserPresenceContext.Intent`.
See [user interaction](../../docs/usage/user-interaction.md) for applet-specific prompt behavior.

`ConsoleCredentialReader` checks cancellation even when keys are queued. For redirected input, allow the
active line read to return before expecting cancellation; see
[acquiring credentials](../../docs/usage/user-interaction.md#acquiring-credentials).

### Use a secure channel

Pass caller-owned SCP parameters to the applet factory. This fragment uses the PIV package and takes
three caller-owned 16-byte arrays (`encKey`, `macKey`, and `dekKey`) that it can clear after use:

```csharp
using System.Security.Cryptography;

try
{
    using var scp = new Scp03KeyParameters(
        KeyReference.Default, new StaticKeys(encKey, macKey, dekKey));
    await using var session = await device.CreatePivSessionAsync(
        new SessionCreationOptions { ScpKeyParameters = scp }, cancellationToken);
    int serial = await session.GetSerialNumberAsync(cancellationToken);
    Console.WriteLine($"Serial read over SCP03: {serial}");
}
finally
{
    CryptographicOperations.ZeroMemory(encKey);
    CryptographicOperations.ZeroMemory(macKey);
    CryptographicOperations.ZeroMemory(dekKey);
}
```

`Scp03KeyParameters.Default` carries the well-known factory keys for test devices. Manage the keys on the
device with [Security Domain](../SecurityDomain/README.md).

`StaticKeys` clones the source arrays. `Scp03KeyParameters` retains and disposes that exact object.
`Scp11KeyParameters` copies the certificate collection and retains the supplied keys and certificates. It
disposes the OCE private key and certificates, leaving the SD public key intact. If construction fails,
you still own the private key and certificates. Keep the parameters alive through every operation that may reuse them.

SCP protects channel traffic. Authenticate separately for applet operations that require PIN, user
verification, or management authorization. SCP11b authenticates the card to the host. Use `IsAuthenticated`
to check protocol setup only. Use applet factories to select before SCP setup, and reopen the session to
recover or reauthenticate. A raw `SelectAsync` after SCP sends a plain SELECT and retains the existing channel.

### PC/SC sharing

Built-in PC/SC connections default to strict `SmartCardSharing.Exclusive`. Contention fails the open with
`ConnectionInUseException` without a shared retry. Close the other smart-card client or opt into coexistence.
Set a default before discovery or monitoring. Each factory captures the policy at construction.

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
reacquire the device by serial, and check `SupportsConnection(ConnectionType.SmartCard)`. Use a fresh view
for its observed connection slots and handle a missing serial even after rescanning.

With shared access, another handle or a discovery read can select a different applet and disturb card-wide
security state. Use `IsExclusive` to inspect the acquired PC/SC mode and the applet to check authorization.
Built-in modes request `SCARD_UNPOWER_CARD` on release; verify card state separately if your workflow depends
on a power cycle or cleared PIN. PC/SC sharing applies across PC/SC processes; coordinate HID and custom
connections separately.

### Cryptographic metadata

`CryptographicDefinitions` is the thread-safe catalog for concrete `Keys`, mathematical `Curves`, and
operation `Algorithms`. Look up entries directly, or use `IKeyBase.KeyInfo` on a key you already have.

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

Use named-curve OIDs to identify curves. The id-ecPublicKey identifier also needs the curve as a parameter.
Use the modulus to determine RSA size. X25519 and Ed25519 ASN.1 identifiers
have absent parameters. Operation OIDs belong to `Algorithms`; COSE `kty`/`crv` are separate from `alg`.
Use applet mappings for wire IDs; [OpenPGP](../OpenPgp/README.md) provides `keyInfo.GetOpenPgpInfo()`.

Use `FindForKey` to find structurally compatible algorithms. Choose an algorithm under your security policy
and check support in the provider, device, applet, slot, and protocol profile you use. For ES256, check the
profile's curve requirements separately.
`KeySizeBytes` gives RSA modulus, ordinary EC coordinate, or symmetric/25519 storage width; `KeySizeBits`
is nominal size (including Triple DES parity). Assess security strength separately. Use `Curve.FieldSizeBits`/`OrderSizeBits`
for mathematics (25519 stores 32 bytes but has a 255-bit field) and `PrivateValueLengthBytes`/`PublicValueLengthBytes`
for encoded widths. Ordinary EC points use uncompressed `04 || X || Y`.

To load a key whose type you don't know in advance, use `AsymmetricPrivateKey.CreateFromPkcs8` or
`AsymmetricPublicKey.CreateFromSubjectPublicKeyInfo`. The algorithm identifier selects an EC, RSA or
Curve25519 key object; other algorithms and unmodeled curves are rejected with `NotSupportedException`. To
wrap a key held by a .NET `ECDsa`, `RSA` or `ECDiffieHellman` object, use `ECPrivateKey.CreateFromECDsa`,
`RSAPrivateKey.CreateFromRSA` or `ECPrivateKey.CreateFromECDiffieHellman`. These copy the key and clear the
private values they export; you still own and dispose the .NET object.

Every `IPrivateKey` owns copies of its private material and is disposable. Dispose it to clear them. Import
methods such as PIV `PutKeyAsync` borrow the key, so keep it alive until their task completes.
`Scp11KeyParameters` is the exception: it takes ownership of its off-card entity private key. This fragment
assumes `pkcs8`, a DER-encoded PKCS#8 private key that your code owns:

```csharp
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Cryptography;

try
{
    using IPrivateKey privateKey = AsymmetricPrivateKey.CreateFromPkcs8(pkcs8);
    Console.WriteLine(privateKey.KeyInfo.DisplayName); // for example, P-256
    // Await any import that uses privateKey here, before the using scope disposes it.
}
finally
{
    CryptographicOperations.ZeroMemory(pkcs8);
}
```

`RSAPrivateKey.CreateFromParameters` sizes the key from the modulus byte width, ignoring leading zero
bytes. Use the resulting `KeyInfo` for size metadata even when CRT components are short or zero-padded.
The factory checks component consistency and copies and pads private arrays, preserving any
caller-supplied padding in stored parameters. A host provider may still reject the key on import.

### Decode Base32 text

`Yubico.YubiKit.Core.Utilities.Base32`, used by OATH and the CLI, returns independent bytes from
`Decode(encoded)`. `Decode(encoded, destination)` returns the decoded byte count and leaves any unused tail
unchanged on success. Clear successful secret output with `CryptographicOperations.ZeroMemory` after use.

The decoder accepts empty input, ASCII case, literal spaces, and absent or complete trailing padding. It
rejects other whitespace, invalid symbols, impossible terminal symbol counts, and incomplete or embedded
padding; unused pad bits need not be zero.

Use `Base32.GetMaxDecodedLength(encoded.Length)` to size the buffer. It counts five bits per character
and rounds down to whole bytes. Spaces and padding can make the actual output shorter. Read only the
first `bytesWritten` bytes when `Base32.TryDecode(encoded, destination, out int bytesWritten)` succeeds.

Both destination overloads require disjoint source and destination byte ranges. Overlap throws `ArgumentException`
before decoding and leaves both spans unchanged. An encoded byte length beyond `Int32.MaxValue` likewise
throws `OverflowException` before writing. For malformed text or insufficient space, `Decode` throws
`FormatException` or `ArgumentException`, respectively. `TryDecode` returns `false` with `bytesWritten` set
to zero. Both methods clear the **entire destination** in these two cases, including its unused tail.
Borrowed source text is never modified. Clear successful secret output after use;
the decoder cannot erase immutable encoded strings.

### Encode Base32 text

`Base32.Encode(data)` returns RFC 4648 text in the uppercase alphabet, with unused low bits set to zero and
`=` padding to a multiple of 8 characters. Pass `includePadding: false` to leave the padding out, for
example for an `otpauth://` secret. `Base32.Encode(data, destination)` writes into your buffer, returns the
number of characters written and preserves the unused tail on success. Use the same padding choice with
`GetEncodedLength(byteCount, includePadding)` to size your buffer.

```csharp
string padded = Base32.Encode("foobar"u8);                           // "MZXW6YTBOI======"
string unpadded = Base32.Encode("foobar"u8, includePadding: false);  // "MZXW6YTBOI"
```

The span overload rejects overlapping storage with `ArgumentException` before writing. If the destination's
byte length or the encoded character count exceeds `Int32.MaxValue`, it throws `OverflowException` before
writing. A short destination is cleared in full and causes `ArgumentException`. `GetEncodedLength` throws
`ArgumentOutOfRangeException` for a negative count and `OverflowException` when the length does not fit in
an `int`. The encoder cannot erase the returned string; encode secret material into a buffer you can clear.

### Encode and decode ModHex text

`Yubico.YubiKit.Core.Utilities.ModHex` converts between bytes and ModHex, the hexadecimal form Yubico OTP
uses so that text types the same on common keyboard layouts. The digits 0-F become `cbdefghijklnrtuv`, high
nibble first, so the byte `0x01` encodes as `cb`.

```csharp
string text = ModHex.Encode([0x01, 0xFF]); // "cbvv"
byte[] bytes = ModHex.Decode("CBVV");      // 0x01, 0xFF
```

`Encode` writes lowercase text. `ModHex.GetEncodedLength(byteCount)` returns twice the byte count.
`ModHex.GetMaxDecodedLength(charCount)` returns half the character count rounded down. `Decode` accepts
empty text and ASCII letters of either case from the ModHex alphabet. It throws `FormatException` for
an odd character count or any other character, including spaces. `TryDecode` follows the same buffer rules
as Base32: malformed text or a short buffer clears the entire destination and returns `false` with zero
bytes written. A short buffer also causes `Encode` and `Decode` to clear the entire destination before
throwing `ArgumentException`. Success preserves the unused tail. Overlap throws `ArgumentException` before
either span changes. If the encoded character count or a character span's byte length exceeds `Int32.MaxValue`,
the operation throws `OverflowException` before writing or clearing. Clear sensitive output after use.

### Read and write TLV data

`TlvReader` and `TlvWriter` in `Yubico.YubiKit.Core.Utilities` read and write the BER-TLV data objects that
YubiKey applications use, for raw APDUs or for raw bytes an application session returns. `TlvReader` reads
elements in order (`TryRead`, `ReadValue`, `ThrowIfNotEmpty`) or looks one up by tag (`GetValue`,
`TryGetValue`), and throws `FormatException` for malformed data or a repeated tag you look up. Application
sessions report a malformed device response as `BadResponseException` and keep the reader's `FormatException`
as an inner exception.
`TlvWriter` writes elements, including nested ones with `PushNested`.

- The reader borrows its input and returns slices of it. It is a `ref struct`: finish reading and copy what
  you keep before the next `await`.
- The writer owns its buffer and clears it on `Dispose`. `WrittenMemory` is valid until the next write or
  `Dispose`, so keep the writer undisposed until a command that uses it has been sent. `Encode()` returns a
  copy that you own and clear.

See [Reading and writing TLV data](../../docs/usage/tlv-processing.md) for examples and the full rules. For
DER-encoded data such as certificates, use `System.Formats.Asn1`.

## Advanced: raw access

### Send raw APDUs

Raw sessions retain framing, sequencing, and session ownership guards. The caller supplies payload semantics
and applet checks. This example uses a firmware version read via Management and takes ownership of the
caller-supplied `byte[] requestData` so it can clear it:

```csharp
using System.Security.Cryptography;

try
{
    await using ISmartCardConnection connection = await device.ConnectAsync<ISmartCardConnection>();
    await using RawSmartCardSession raw = await RawSmartCardSession.CreateAsync(connection);

    raw.Configure(firmwareVersion);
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
}
finally
{
    CryptographicOperations.ZeroMemory(requestData);
}
```

`ApduResponse` owns a copy of the input. Read `Data`, `RawData`, and status before calling `Clear()`: it
zeroes that copy, including status and the storage used by existing views. Clear sensitive constructor inputs
and any other caller-owned copies separately.

### Open raw HID sessions

`device.CreateRawCtapHidSessionAsync()` and `device.CreateRawOtpHidSessionAsync()` own their hidden connections.
`Raw*Session.CreateAsync(connection)` borrows an open connection; dispose each session before creating the
next on a healthy connection. Raw CTAP HID initializes its channel on the first exchange.

`RawCtapHidSession` exchanges CTAPHID commands rather than CTAP2 operations. `ConnectionType.HidFido` identifies the transport;
`ApplicationIds.Fido` selects the shared FIDO applet (`FidoU2f` is a same-AID alias). FIDO2 application
identifiers use `DeviceCapabilities.Fido2` and `UserPresenceApplications.Fido2`; CTAP2 operations use
`UserPresenceOperations.Ctap2` constants of the form `Ctap2.Method`.

After cancellation, account for commands the device already received. FIDO HID can send `CTAPHID_CANCEL` during keep-alives and drains a valid terminal
response; OTP HID can send a dummy-report reset after touch-wait cancellation. After a failed partial SmartCard
chain or failed OTP reset, dispose and reopen the connection. See [raw access tiers](../../docs/architecture/raw-access-tiers.md).

### Direct connections

Direct I/O bypasses session and exchange guards. Serialize all direct operations, never interleave them with
a session, and reopen after an interrupted exchange. Direct SmartCard takes a preformatted APDU without
selection or chaining. Built-in PC/SC refuses overlapping native calls rather than queuing them. For all
direct I/O, keep caller-owned input unchanged until the returned task finishes or the synchronous call
returns, then clear sensitive buffers. Built-in macOS/Linux/Windows HID sends copy before native dispatch;
check a custom provider's copy and blocking behavior before relying on either.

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

`BeginTransactionAsync` returns `IDisposable`. End it before disposing the connection. Use async disposal
when the scope implements `IAsyncDisposable`, as the built-in scope does. This fragment assumes a
preformatted `commandBytes` buffer:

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

Use built-in async begin and scope disposal to await native work without blocking the calling thread.
Synchronous begin and synchronous scope disposal can block indefinitely. The default async begin on a custom connection runs synchronous
begin **before returning a task**. A custom override must supply its own responsiveness and drain behavior.
Built-in scope disposal waits for the transaction end attempt and can return normally after a native
end failure. The connection closes admission and saves the error. To learn whether the transaction ended
cleanly, await connection disposal, which reports any saved end failure. Handle its outcome before reopening.

### Platform behavior

Built-in typed HID opens are asynchronous. Direct HID report calls and disposal can block the caller.

| Built-in HID | Typed cancellation and drain | Synchronous direct reports |
| --- | --- | --- |
| macOS | FIDO pending-read cancellation detaches the reader; later reports remain queued. Active OTP calls may succeed after cancellation. | IO reads have a six-second read timeout; a late report is available on retry. Feature GET has no read timeout. Direct SET forwards the supplied length. |
| Windows | Pre-dispatch cancellation submits nothing. FIDO requests targeted cancellation and waits for retirement; native success can win. OTP waits for dispatched calls and may succeed. | Descriptor payload sizes exclude the report ID. SET requires the exact output or feature payload size. |
| Linux | FIDO receive cancellation can detach the reader; dispatched output must return. OTP drains admitted GET/SET. Unknown close retains the claim; EINTR/EIO can report a diagnostic after proven release. | IO reads can wait indefinitely and EOF is terminal. Feature GET is eight bytes; direct SET supports caller lengths within native bounds. |

Typed reports are 64 bytes for FIDO and eight for OTP. Await the actual disposal outcome before attempting
to reopen after a timeout or cancellation; see [Constraints](#constraints) and
[retained synchronous compatibility paths](../../docs/architecture/raw-access-tiers.md#retained-synchronous-compatibility-paths).

## Constraints

- Use `ConnectAsync<TConnection>()` to choose an interface. The parameterless overload throws on composite keys.
- Open one connection across a grouped key's known interfaces and one session per connection. The SDK
  rejects a second live holder in the process with `ConnectionInUseException`; coordinate other processes separately.
- Built-in SmartCard and macOS/Linux/Windows HID owners retain the physical-interface claim if native release
  cannot be proven. A later managed open throws `UnrecoveredConnectionException` instead of reporting ordinary
  contention. For a custom connection, follow its provider's native-release contract.
- Dispose the connection you created with `await using`. For applet and raw-session device extensions,
  dispose the session to release its hidden connection. Plan for disposal to remain pending if native work stalls.
- Await the whole public workflow before starting another or disposing the session. Guards refuse overlapping
  logical exchanges and drain the admitted exchange only. Allow its I/O to finish after cancellation;
  FIDO and OTP also have the protocol handling above.
- Built-in SmartCard cancellation before dispatch prevents the native call. Once dispatched, it keeps the task
  pending and input borrowed until the native call returns. Async disposal drains accepted work and transaction
  end, then disconnects and releases the context without blocking the caller; synchronous disposal waits.
- Discovery skips metadata reads that conflict with a managed connection. A timeout or cancellation can
  end your wait before the underlying connection closes. See [connection ownership](../../docs/architecture/connection-ownership-and-contention.md#grouping-bound).

## Security notes

- Use `KeyReference.Default` to select the factory reference (`01 FF`); `default(KeyReference)` encodes `00 00`.
- Dispose SCP parameters and their contained owners, and clear the source buffers separately, including
  after a failed setup.
- Keep keys and credentials out of diagnostics. Ordinary APDU trace templates record headers and lengths;
  SELECT records caller-supplied identifier bytes. Review exception text, providers,
  and destinations before enabling diagnostics; see [logging](../../docs/LOGGING.md).
- `ApduCommand` borrows your data. Keep it unchanged until the original exchange task is terminal, then clear
  sensitive input. After canceling an outer `WaitAsync`, still await the original exchange. Dispose outside callbacks after the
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
  and [user interaction](../../docs/usage/user-interaction.md).
- [Reading and writing TLV data](../../docs/usage/tlv-processing.md): `TlvReader` and `TlvWriter`.
- [Logging](../../docs/LOGGING.md): configure `YubiKitLogging.LoggerFactory` once at startup.
- [Migration guide](../../docs/migration/v1-to-v2.md) and [developer guide](../../docs/DEV-GUIDE.md).
- Platform verification covers selected devices, transports, and runtime configurations.
