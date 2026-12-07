---
name: CSharpPatterns
description: Modern C# language patterns and property/init conventions for the YubiKit SDK (C# 14, .NET 10, nullable enabled). READ WHEN designing new types, choosing property accessors (init/private set), writing switch expressions, using collection expressions, primary constructors, file-scoped namespaces, records, ValueTask, parameter validation, FixedTimeEquals comparisons, naming bool fields/properties/locals/parameters. Cross-references docs/MEMORY-MANAGEMENT.md (Type Selection lives in CLAUDE.md verbatim).
---

# C# Patterns

This is the JIT reference for C# style and idiom decisions. The Quick Reference in `CLAUDE.md` lists the mandates; this doc has the patterns and examples.

> Note: **Type Selection (readonly struct vs struct vs class)** lives in `CLAUDE.md` verbatim, not here. It's load-on-startup because the 16-byte / sensitive-payload rules are project-critical.

## Property Conventions

### Immutability Preference

- ✅ `{ get; init; }` — immutable, set only at construction
- ✅ `{ get; private set; }` — modified only within the class
- ⚠️ `{ get; set; }` — sparingly, only for configuration/mutable DTOs

### Initialization

- Validate in constructor or via dedicated `Validate()` method
- `ArgumentNullException.ThrowIfNull()` for required parameters
- `ArgumentOutOfRangeException.ThrowIfNegative()` for numeric constraints

### Computed Properties

```csharp
// ✅ Expression-bodied for simple computations
public bool IsValid => _data.Length > 0 && _version >= MinVersion;

// ✅ Traditional getter for complex logic
public ReadOnlySpan<byte> Data
{
    get
    {
        ThrowIfDisposed();
        return _data.AsSpan();
    }
}
```

## Modern C# Language Features

This is a preview-language project (C# 14, `LangVersion=14.0`). Use modern patterns.

### Null Checking

```csharp
// ✅ Pattern matching
if (obj is null) { }
if (obj is not null) { }

// ❌ Avoid
if (obj == null) { }
if (obj != null) { }
```

### Switch Expressions

```csharp
// ✅ Modern switch
string status = code switch
{
    0x9000 => "Success",
    0x6300 => "Warning",
    >= 0x6400 and < 0x6500 => "Execution Error",
    0x6982 => "Security Status Not Satisfied",
    _ => "Unknown"
};

// ✅ Property patterns
bool isValid = device switch
{
    { IsConnected: true, FirmwareVersion: >= 5 } => true,
    { IsConnected: false } => false,
    _ => throw new InvalidOperationException()
};

// ✅ Type pattern with declaration
if (connection is SmartCardConnection { IsConnected: true } sc)
    await sc.TransmitAsync(apdu);
```

### Collection Expressions (C# 12)

```csharp
// ✅ Modern
int[] numbers = [1, 2, 3, 4, 5];
List<string> combined = [..list1, ..list2, "extra"];
ReadOnlySpan<byte> bytes = [0x00, 0xA4, 0x04, 0x00];

// ❌ Verbose
int[] numbers = new int[] { 1, 2, 3, 4, 5 };
```

### Target-Typed New (C# 9)

```csharp
// ✅ When type is obvious
CommandApdu apdu = new(cla, ins, p1, p2, data);
Dictionary<string, int> map = new();
```

### Init-Only Properties and Records

```csharp
// ✅ Records for immutable DTOs
public record DeviceInfo(
    string SerialNumber,
    Version FirmwareVersion,
    FormFactor FormFactor)
{
    public bool IsLocked { get; init; }
}

// ✅ Init for immutable properties
public class YubiKeyOptions
{
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(30);
    public required string ApplicationId { get; init; }
}
```

### File-Scoped Namespaces (C# 10)

```csharp
// ✅ REQUIRED
namespace Yubico.YubiKit.Core;

public class MyClass { }
```

Block-scoped namespaces are NEVER used in this codebase.

### Primary Constructors (C# 12)

```csharp
// ✅ For simple DI
public class DeviceService(ILogger<DeviceService> logger, IOptions<DeviceOptions> options)
{
    public void Log(string msg) => logger.LogInformation(msg);
}
```

### Range and Index

```csharp
ReadOnlySpan<byte> header = apdu[..5];
ReadOnlySpan<byte> body = apdu[5..^2];
byte last = apdu[^1];
```

## Boolean Names

Name each `bool` or `bool?` field, property, local and parameter so that it reads as a statement that is true
or false, or as an instruction to the code that receives it. Keep the usual casing: `_isDisposed` for a
private field, `isDisposed` for a local or parameter, `IsDisposed` for a property.

| Form | Starts with | Examples |
|---|---|---|
| State | `is`, `has`, `can`, `was`, `should` | `isSorted`, `hasSerial`, `canRetry`, `wasCancelled`, `shouldTrustPolicy` |
| Option or instruction | `use`, `allow`, `skip`, `keep`, `force`, `prefer`, or another verb that tells the receiver what to do | `useLegacy`, `allowWorkaround`, `throwOnError` |

A bare noun, adjective or participle does not say which way round the value is. Add the word that makes it a
statement:

| Before | After | Where |
|---|---|---|
| `_disposed` | `_isDisposed` | Private field in `ApplicationSession` and other disposable types |
| `_active` | `_isActive` | Private field in `ExchangeGuard` and the HID native owners |
| `_opened` | `_isOpen` | Private field in `WindowsHidReportApi` |
| `cancelled` | `wasCancelled` | Local in `LinuxOtpHidNativeOwner` |
| `transferred` | `wasTransferred` | Local in `EncryptedMetadataDecryptor` |
| `powerCycleRequired` | `isPowerCycleRequired` | Local in `ClientPin` |

How to apply the rule:

| Rule | Example |
|---|---|
| **Spec mirrors.** A property that mirrors a protocol field or flag keeps the spec's words. | Ctap2 `MakeCredentialOptions.ResidentKey` is the CTAP `rk` option and stays as it is. |
| **Inputs and state.** A value the caller passes in to ask for something uses the instruction form; a value read back from the device or an object uses `Is…`. Use the same words in every applet. | Oath `CredentialData.RequireTouch` (input) and `Credential.IsTouchRequired` (read back). |
| **Setters and builders.** A method whose name says what it sets may call its parameter `enable` or `value`. | YubiOtp `KeyboardSlotConfiguration.AppendCr(bool enable = true)`, Ctap2 `MakeCredentialOptions.WithResidentKey(bool value)`. |
| **Verbs.** A verb that works alone is already an instruction. A verb that needs an object gets one. | Management `SetDeviceConfigOptions.Reboot` stays; OathTool `ChangeAsync(bool clear)` becomes `clearPassword`. |
| **Subject and verb.** A name that has its own subject and verb is already a statement. | OpenPgp `PwStatus.UserUsesPinBlock2`. |
| **`out bool`.** The value a `Try…` method returns through `out` follows the rule; the `Try` prefix names only the method. | Ctap2 `ExtensionOutput.TryGetCredBlobStored(out bool stored)` becomes `out bool isStored`. |

Public API may be renamed to follow the rule. Update its `PublicAPI.Unshipped.txt` entries, XML documentation and
Markdown mentions in the same change. These names stay as they are:

- Names that a protocol or specification fixes, and public API that mirrors one, such as WebAuthn `BackedUp` and
  `UserPresent`.
- Overrides and implementations of contracts defined outside the repository, such as `Dispose(bool disposing)`.
  An interface member defined in the repository is renamed together with its implementations.
- Test code. Call sites in tests change only when a rename updates them.

The rule covers fields, properties, locals and parameters. Methods that return `bool`, such as `TryGetValue`
and `Contains`, are out of scope.

## Side Effects: Make Them Visible

Prefer functions whose outputs are fully described by their signature. Where a method must change
state, the reader should be able to tell from the call site or the XML docs, never by reading the body.

| Kind | Convention | Example |
|---|---|---|
| Pure | Plain verb, returns its result, reads only its arguments. Make it `static` so it *cannot* reach instance state. | `static void ComputeCmac(key, chain, data, destination)` |
| Writes into a caller buffer | BCL style: last parameter is named `destination`, returns `void` or `int bytesWritten`. Nothing else changes. | `SHA256.HashData(data, destination)`, `Mac(data, destination)` |
| Mutates instance state | Name the state change when a verb fits (`Advance…`, `Next…`, `Consume…`). When the name is fixed by a protocol or a canonical reference, keep it and state the effect in `<remarks>`. | `/// <remarks>Advances the MAC chaining value.</remarks>` on `ScpState.Mac` |

Rules of thumb:

- If it returns a value, it changed nothing.
- If it changed something, the name or the `<remarks>` says exactly what.
- Pass state *into* helpers as arguments (`_macChain` → `chain`) rather than letting them read fields.
  The protocol operation that owns the state is then the only place a change can happen.

```csharp
// ✅ Helper is static and pure; the protocol op owns the state change and says so.
/// <remarks>Advances the MAC chaining value. Unchanged if the provider fails.</remarks>
public void Mac(ReadOnlySpan<byte> data, Span<byte> destination)
{
    var next = new byte[16];
    ComputeCmac(keys.Smac, _macChain, data, next);
    (_macChain, var previous) = (next, _macChain);
    CryptographicOperations.ZeroMemory(previous);
    next.AsSpan(0, 8).CopyTo(destination);
}

private static void ComputeCmac(ReadOnlySpan<byte> key, ReadOnlySpan<byte> chain,
    ReadOnlySpan<byte> data, Span<byte> destination) { /* ... */ }

// ❌ Helper silently reads and the caller cannot see which state moved.
private void ComputeCmac(ReadOnlySpan<byte> data, Span<byte> destination)
{
    mac.CmacUpdate(_macChain);   // hidden dependency on instance state
    // ...
}
```

## What NOT to Do (Examples)

The mandates live in `CLAUDE.md`. The reasoning behind each:

### ❌ String concatenation in loops

```csharp
// ❌ BAD
string result = "";
foreach (var item in items) result += item;

// ✅ GOOD
var sb = new StringBuilder();
foreach (var item in items) sb.Append(item);
```

### ❌ Suppressing nullable warnings without justification

```csharp
// ❌ BAD
string value = nullableString!;

// ✅ GOOD
string value = nullableString ?? throw new ArgumentNullException(nameof(nullableString));
```

### ❌ Exceptions for control flow

```csharp
// ❌ BAD
try { var device = devices.First(d => d.IsConnected); }
catch (InvalidOperationException) { device = null; }

// ✅ GOOD
var device = devices.FirstOrDefault(d => d.IsConnected);
```

### ❌ Public mutable state

```csharp
// ❌ BAD
public byte[] Data;

// ✅ GOOD
public ReadOnlyMemory<byte> Data { get; }
public byte[] Data { get; init; }
public byte[] Data { get; private set; }
```

### ❌ `var` when type isn't obvious

```csharp
// ❌ BAD - what type?
var result = GetData();

// ✅ GOOD - type obvious
var list = new List<Device>();
var client = new HttpClient();

// ✅ GOOD - explicit when unclear
DeviceInfo result = GetData();
```

## Additional Patterns

### Prefer Immutable Types

```csharp
public record ConnectionOptions(TimeSpan Timeout, int RetryCount);

public readonly struct StatusWord
{
    public StatusWord(byte sw1, byte sw2) => (SW1, SW2) = (sw1, sw2);
    public byte SW1 { get; }
    public byte SW2 { get; }
    public ushort Value => (ushort)((SW1 << 8) | SW2);
}
```

### Use `readonly` Fields

```csharp
public class ApduProcessor
{
    private readonly ILogger _logger;
    private readonly IApduFormatter _formatter;

    public ApduProcessor(ILogger logger, IApduFormatter formatter)
    {
        _logger = logger;
        _formatter = formatter;
    }
}
```

### `ValueTask` for Hot Paths

```csharp
public ValueTask<IConnection> GetConnectionAsync(CancellationToken ct)
    => _cachedConnection is not null
        ? ValueTask.FromResult(_cachedConnection)
        : ConnectSlowPathAsync(ct);
```

### Validate External Input

```csharp
public void SetPin(ReadOnlySpan<byte> pin)
{
    if (pin.Length is < 6 or > 8)
        throw new ArgumentException("PIN must be 6-8 bytes", nameof(pin));

    foreach (byte b in pin)
        if (b is < 0x30 or > 0x39)
            throw new ArgumentException("PIN must contain only digits", nameof(pin));
}
```

### Constant-Time Comparisons

See `docs/CRYPTO-APIS.md` for the `FixedTimeEquals` pattern. Required for any secret-derived byte comparison.
