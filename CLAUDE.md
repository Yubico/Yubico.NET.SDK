# CLAUDE.md

Guidance for AI agents working in this repository. Yubico.NET.SDK (YubiKit) is a .NET 10 / C# 14 SDK for YubiKey devices. The 2.0 rewrite (v2) lives only on the `yubikit` branch and `yubikit-*` branches; `develop` and `main` hold the legacy v1 SDK (see Git Workflow).

**IMPORTANT:** When working under a subproject (`src/Piv/`, `src/Ctap2/`, `src/SecurityDomain/`, etc.) you MUST also read that subproject's `CLAUDE.md` if present. Subproject files contain module-specific patterns, test harness wiring, and protocol context that overrides nothing here but extends it.

## Project Overview

`net10.0`, `LangVersion=14.0`, nullable reference types enabled throughout. Use new .NET 10 library + C# 14 features actively.

**Modules** (all under `src/` with `Yubico.YubiKit.` prefix stripped from directory names; assembly/namespace/DLL names retain the prefix):

| Module | Purpose |
|---|---|
| `Core/` | Device management, connections, APDU pipeline, platform interop |
| `Management/` | Device info, capability detection, firmware version |
| `Piv/` | PIV smart-card functionality |
| `Ctap2/` | CTAP2 authenticator operations |
| `WebAuthn/` | Higher-level WebAuthn surface (delegates to CTAP2 — duplicate ZERO behavior) |
| `Oath/` | TOTP/HOTP |
| `YubiOtp/` | Yubico OTP |
| `OpenPgp/` | OpenPGP card |
| `SecurityDomain/` | SCP03 secure channel, key management |
| `YubiHsm/` | YubiHSM 2 integration |
| `PublicApi/` | Test-only cross-module public API conventions; no shipping assembly |
| `Cli.Shared/` | Shared CLI infra for example tools |
| `Cli.Commands/` | Spectre.Console.Cli commands for `yk`, plus per-application helpers shared with the example tools |
| `Cli/YkTool/` | `yk`, the unified example CLI built from `Cli.Commands` |
| `Tests.Shared/` | Multi-transport test harness |

**Platform interop** lives in `src/Core/src/Native/{Windows,MacOS,Linux,Desktop}/` with the P/Invoke declarations; the managed transport implementations that call them are in `src/Core/src/Transports/`. `UnmanagedDynamicLibrary` + `SafeLibraryHandle` manage native loading; `SdkPlatformInfo` detects runtime platform.

## Quick Reference — Critical Rules

These are the always-loaded mandates. Each section ends with a JIT pointer to deeper context that agents should load on demand.

**Documentation & Research:**
- ✅ ALWAYS use Context7 MCP (`context7-query-docs`) for library/API docs, code patterns, framework usage — without waiting to be asked

**Writing:**
- ✅ Load `docs-write-docs` before writing or editing docs, READMEs, XML docs, comments, exception and log messages, `CLAUDE.md` files, skills or test names; load `docs-write-change-notes` for PRs, issues, commit message bodies and Jira. The rules are in `docs/WRITING-STYLE.md`.

**Skills to apply when coding here** (load via Skill tool when intent matches):
- `domain-build` — building/compiling .NET code (NEVER `dotnet build` directly)
- `domain-test` — running tests (NEVER `dotnet test` directly)
- `docs-write-docs` — text stored in the repo (see **Writing** above)
- `docs-write-change-notes` — PRs, issues, commit message bodies and Jira (see **Writing** above)
- `git-commit` — staging and committing
- `workflow-stack` — stacked pull requests with `gh stack`
- `workflow-tdd` — test-driven implementation
- `review-request`, `review-receive` — requesting a code review, and acting on review feedback
- `domain-pinvoke-porting` — porting platform P/Invoke code
- `domain-sibling-sdks` — comparing with or porting from another YubiKit SDK
- `domain-secure-credential-prompt` — handling PIN, PUK, password or other secret input
- `workflow-security-audit` — auditing sensitive-data handling and memory safety
- `tool-jira-create`, `tool-jira-search`, `tool-jira-update`, `tool-jira-delete` — Jira issues

**Memory Management:**
- ✅ Sync + ≤512 bytes → `Span<byte>` with `stackalloc`
- ✅ Sync + >512 bytes → `ArrayPool<byte>.Shared.Rent()`
- ✅ Async → `Memory<byte>` or `IMemoryOwner<byte>`; only the two typed HID `ReceiveAsync` contracts and their direct implementation/forwarding paths use `Task<byte[]>` (see [HID receive ownership](docs/MEMORY-MANAGEMENT.md#typed-hid-receive-ownership))
- ❌ NEVER use `.ToArray()` unless data must escape scope
- ❌ NEVER forget to return `ArrayPool` buffers (use try/finally)

> Deep dive: `docs/MEMORY-MANAGEMENT.md` (load when allocating buffers, working with APDU data, choosing Span vs Memory, or seeing `.ToArray()` / LINQ on bytes).

**Security:**
- ✅ ALWAYS zero sensitive data: `CryptographicOperations.ZeroMemory()`
- ✅ Classify byte data by semantic meaning, not by direction. YubiKey-returned device metadata/status (device info TLVs, firmware version, capabilities, form factor, public status) does not require special zeroing beyond normal ownership/disposal. YubiKey-returned authentication material, token material, decrypted plaintext, or secret-derived output does.
- ✅ ALWAYS dispose crypto objects: `using var aes = Aes.Create()`
- ✅ ALWAYS use `CryptographicOperations.FixedTimeEquals` for secret-derived comparisons
- ❌ NEVER log PINs, keys, or sensitive payloads
- ❌ NEVER use timing-vulnerable comparisons (`SequenceEqual`) on secrets
- ❌ NEVER store a privately-cloned `byte[]` of sensitive data in a `struct`. Struct copies share the array reference, so zeroing that storage reaches its aliases; the hazard is shared mutation and ambiguous lifetime/disposal ownership. Use a `sealed class` with `IDisposable` and call `ZeroMemory` in `Dispose()`.
- ✅ `ReadOnlyMemory<byte>` passthrough **is** safe in a `readonly record struct` — all copies reference the same caller-owned memory, so zeroing the source zeroes all views. Caller is responsible for zeroing after transmission. See `ApduCommand` as the canonical passthrough example.

> Deep dive: `.claude/skills/domain-secure-credential-prompt/SKILL.md` (load when handling PIN/PUK/keys) and `.claude/skills/workflow-security-audit/SKILL.md` (load when designing a sensitive-data type or auditing for memory hygiene).

**Modern C#:**
- ✅ ALWAYS use `is null` / `is not null` (never `== null`)
- ✅ ALWAYS use switch expressions (never old switch statements)
- ✅ ALWAYS use file-scoped namespaces
- ✅ ALWAYS use collection expressions `[..]` (C# 12)
- ❌ NEVER suppress nullable warnings with `!` without justification

> Deep dive: `docs/CSHARP-PATTERNS.md` (load when designing new types, choosing property accessors, writing switch expressions, or using primary constructors / records).

**Naming:**
- Name a compound condition when the name explains a domain decision. Share the predicate when two paths must apply the same rule, such as checking for conflicting attachment evidence before retaining or replacing a device. Keep self-explanatory comparisons inline.
- ✅ ALWAYS name boolean values (fields, properties, locals, parameters) so they read as a true/false statement or an instruction: `isSorted`, `hasSerial`, `canRetry`, `wasCancelled`, `useLegacy`, `shouldTrustPolicy`, `allowWorkaround`
- ❌ NEVER use a bare noun, adjective or participle: `sorted` → `isSorted`, `closed` → `isClosed`, `ccid` → `hasCcid`
- Public API may be renamed to follow the rule. Names fixed by a protocol or spec (WebAuthn `BackedUp`, `UserPresent`) and overrides of contracts outside the repo (`Dispose(bool disposing)`) stay as they are.
- Inputs use the instruction form (`requireTouch`), state read back uses `Is…` (`IsTouchRequired`); setters, verbs, `out bool` and the other cases are in the deep dive.

> Deep dive: `docs/CSHARP-PATTERNS.md` § Boolean Names (load when naming a `bool` field, property, local or parameter, or reviewing such names).

**Native Interop — `LibraryImport`, never `DllImport`:**
- ✅ ALWAYS declare new native entry points with `[LibraryImport]` on an `internal static partial` method in a `partial` class
- ✅ ALWAYS set `[DefaultDllImportSearchPaths]`: `System32` for direct imports from Windows operating-system DLLs; `SafeDirectories` for packaged shims and existing non-Windows imports
- ✅ ALWAYS match native types explicitly — `StringMarshalling`/`StringMarshallingCustomType` for strings, `byte` or `[MarshalAs(UnmanagedType.U1)]` for Windows `BOOLEAN`, `int` or `[MarshalAs(UnmanagedType.Bool)]` for Windows `BOOL`, and `uint` for Windows `ULONG`. Use `SetLastError = true` only where the caller actually reads `errno`/`GetLastError`.
- ✅ Prefer `delegate* unmanaged<...>` + `[UnmanagedCallersOnly]` for new native callbacks, matching the native calling convention. Preserve verified existing delegate marshalling and its lifetime ownership.
- ❌ NEVER write `[DllImport]` / `extern` in new interop. It emits a runtime-generated IL stub: not trim- or AOT-friendly, invisible to the marshalling source generator, and it silently accepts non-blittable signatures that then fail at runtime. **`DllImport` = wrong.**
- ⚠️ The `SYSLIB1054` analyzer that flags this is a *suggestion*, not an error — it will not stop you. Don't rely on the build to catch it.
- 🔁 There is no legacy exception left — the repo has **zero** `[DllImport]`/`static extern` sites. `grep -rn "\[DllImport(\|static extern" --include="*.cs" src/ benchmarks/ verification/` must come back empty; a hit is a regression to fix, not debt to defer.

> Deep dive: `src/Core/CLAUDE.md` § Platform Interop Pattern (conversion recipe and the traps: `CharSet.Ansi`, `bool`, `SafeHandle`, string returns), `docs/NATIVE-AOT.md`, and `.claude/skills/domain-pinvoke-porting/SKILL.md`.

**Code Quality:**
- ✅ ALWAYS follow `.editorconfig` (see Pre-Commit Checklist for the formatting workflow)
- ✅ ALWAYS handle `CancellationToken` in async methods
- ✅ ALWAYS use `readonly` on fields that don't change
- ✅ Keep methods simple: cyclomatic complexity ≤ 10 and cognitive complexity ≤ 20, checked by `dotnet toolchain.cs -- complexity` (see Pre-Commit Checklist). Prefer the repo's existing conventions over clever code.
- ❌ NEVER use `#region` (split large classes instead)
- ❌ NEVER use exceptions for control flow
- ✅ Follow the [exception contract](docs/SDK-HOUSE-STYLE.md#exception-contract) when defining, naming, throwing, catching or translating exceptions. Keep exception names and diagnostic properties consistent across applets.

**Legacy Code Reference (Java/C# Implementations):**
- ✅ ALWAYS do forensic byte-level analysis before implementing
- ✅ ALWAYS read actual source code line-by-line, not just documentation
- ✅ ALWAYS trace through with concrete examples (input → output bytes)
- ✅ ALWAYS document the exact wire format/data structure before coding
- ❌ NEVER implement based on conceptual understanding alone
- ❌ NEVER skip verifying exact encoding details (TLV structure, byte order, flags)

> Deep dive: `.claude/skills/domain-sibling-sdks/SKILL.md` (load when comparing behavior or bytes with another YubiKit SDK, or porting from one, including the v1 SDK on `develop`).

**Crypto APIs:**
- ✅ USE: `SHA256.HashData(data, outputSpan)` (Span-based)
- ❌ AVOID: `SHA256.Create().ComputeHash(data)` (allocates array)

> Deep dive: `docs/CRYPTO-APIS.md` (load when computing hashes/HMAC, AES, RNG, or replacing legacy crypto patterns).

**Logging:**
- ✅ Use a static logger: call internal `YubiKitLogging.CreateLogger<T>()` where Core/friend access is available; otherwise use public `YubiKitLogging.LoggerFactory.CreateLogger<T>()` with `Microsoft.Extensions.Logging`. Configure the factory before first use and keep its providers alive through all captured logger use — NEVER inject `ILogger`.
- ❌ NEVER log PIN/key/credential values; log lengths and IDs only

> Deep dive: `docs/LOGGING.md` (load when adding logging, choosing log level, or configuring providers).

**Testing:**
- ✅ ALWAYS use `dotnet toolchain.cs -- test` (handles xUnit v2/v3 runner differences)
- ✅ xUnit v3: pass `TestContext.Current.CancellationToken` to cancellable operations and waits; use a linked token source when testing cancellation (`xUnit1051`).
- ✅ Await tasks in tests; never use `.Result`, `.Wait()`, or `.GetAwaiter().GetResult()` (`xUnit1031`), even after checking completion.
- ✅ Keep compiler and analyzer warnings as errors in test projects too; fix nullable flow with explicit guards or typed assertions, not unjustified `!` or suppression.
- ❌ NEVER use `dotnet test` directly (fails on xUnit v3 with wrong syntax)
- ❌ NEVER write validation-only or skipped-as-placeholder tests (see Test Philosophy below — verbatim policy)

> Deep dive: `docs/TESTING.md` (load when authoring tests, picking traits, or running integration tests).

## Build and Test

**Use the `domain-build` and `domain-test` skills.** They wrap `dotnet toolchain.cs` (Bullseye-based) with the right flags for xUnit v2/v3 detection, smoke filtering, and per-module scoping. NEVER call `dotnet build` or `dotnet test` directly.

Common patterns (the skills and [`TOOLCHAIN.md`](TOOLCHAIN.md) have the full reference):

```bash
dotnet toolchain.cs -- build
dotnet toolchain.cs -- test --project WebAuthn --smoke
dotnet toolchain.cs -- test --project Piv --filter "FullyQualifiedName~Sign"
dotnet toolchain.cs -- pack --include-docs
```

Read the **RESULT block** at the end of every run (and the exit code), not the runner lines above it. It lists each project once, the failing tests with their messages, a `Next:` command that re-runs only those, the warning count, and the run log. Every run is saved under `artifacts/toolchain/` (5 newest); `dotnet toolchain.cs -- last` reprints the newest RESULT block, e.g. after a timeout. `dotnet toolchain.cs` with no target only prints usage.

## Architecture

**House style:** `docs/SDK-HOUSE-STYLE.md` is the v2 architectural style guide. Load it before module consolidation, refactoring, or protocol-flow work. It defines flat protocol flow, minimal helper depth, plain `ApduCommand`/DTO usage, and the rule against operation-specific command classes like `AuthenticateCommand`, `PutKeyCommand`, and `GetDataCommand`.

### Forward compatibility doctrine

Valid device response data that the SDK does not yet model must not block users. Represent extensible protocol identifiers with open value carriers where practical, and preserve complete raw response bytes so callers can inspect new fields. Malformed encodings, missing required fields, and security-critical protocol data remain strict. Prefer response-side raw escape hatches; request encoders must not blindly re-emit unknown response fields and must continue to model and validate what they send.

### Non-obvious patterns

- **Device discovery** — static `YubiKeyManager.Find…Async` uses a fresh scoped finder per call. `WatchAsync` owns a private monitor per enumeration; `CreateMonitorAsync` returns an initialized shared `YubiKeyMonitor`. Both streams emit `DeviceAdded` replay, `SnapshotComplete`, then live `DeviceChange` records. Build a projection or call `FindAllAsync` for a one-off. The ownership rule is: manager watch creates a producer; monitor watch subscribes to an existing one. No reactive dependency; see `docs/usage/device-discovery.md`.
- **Access tiers** — Applet sessions are the golden path; public `RawSmartCardSession`, `RawCtapHidSession`, and `RawOtpHidSession` provide guarded low-level exchanges; public raw connection I/O is explicitly unguarded direct raw-connection access, with framing, sequencing, and recovery left to the caller. `ProtocolFactory` and the `IProtocol` family are internal session machinery. See [Raw Access Tiers](docs/architecture/raw-access-tiers.md).
- **Connection abstraction** — `IConnection` is the public transport base. Typed raw connections remain public; protocol implementations and factories are internal.
- **HID vocabulary** — `IYubiKey` is the physical key; `IHidInterface` is an operating-system-exposed report interface enumerated by `FindHidInterfaces`; `IHidConnection` is an opened report connection. Windows `IWindowsHidReportApi` and `IWindowsHidFeatureReportApi` are internal native-report seams subordinate to their lifetime owners, not additional physical-device abstractions.
- **APDU pipeline** — `ChainedResponseReceiver` wraps `ApduTransmitter` or `ChainedApduTransmitter`, using `ApduFormatterShort`/`ApduFormatterExtended`. Keep complete-command ceilings, short data-chunk sizes, response ownership and recovery/profile limits distinct; see Core's guide.
- **Application sessions** — `ApplicationSession` base; the non-generic `ManagementSession` accepts supported SmartCard, FIDO HID or OTP HID connections through its `IConnection` factory parameter.
- **User interaction** — `ICredentialPrompt` acquires secret bytes where adopted; `IUserPresencePrompt`, supplied through `SessionCreationOptions.UserPresencePrompt`, is the cross-applet touch-notification contract. Sessions retain but do not own the prompt. See [User interaction](docs/usage/user-interaction.md).
- **Device discovery entry point** — use static `YubiKeyManager` without DI registration.

### Type Selection: readonly struct vs struct vs class

Choose the appropriate type based on size, mutability, and usage patterns.

#### Use `readonly struct` (PREFERRED for value types)

**✅ When:**
- Type is ≤16 bytes (two 64-bit words)
- Immutable data (no fields change after construction)
- Passed by value frequently
- Used in hot paths (APDU processing, protocol handling)

**✅ Benefits:**
- Avoids defensive copies needed for non-readonly instance members in readonly contexts
- Read-only struct state; referenced mutable objects can still change
- Can avoid a separate heap object when stored unboxed; storage and boxing determine allocation

`List<T>` and `T[]` store value-type elements without per-element boxing, although the collection and
backing array can allocate. Converting a struct value to `object` or an implemented interface, or
storing it in an object-based non-generic collection, can box it. `readonly` neither guarantees stack
allocation or zero GC pressure nor makes referenced objects deeply immutable.
```csharp
// ✅ BEST - Small, immutable, value semantics
public readonly struct StatusWord
{
    public StatusWord(byte sw1, byte sw2) => (SW1, SW2) = (sw1, sw2);
    
    public byte SW1 { get; }
    public byte SW2 { get; }
    public ushort Value => (ushort)((SW1 << 8) | SW2);
    
    public bool IsSuccess => Value == 0x9000;
}

// ✅ GOOD - Wraps small data
public readonly struct SlotNumber
{
    public SlotNumber(byte value) => Value = value;
    public byte Value { get; }
}

// ✅ GOOD - Protocol metadata
public readonly struct ApduHeader
{
    public ApduHeader(byte cla, byte ins, byte p1, byte p2)
    {
        CLA = cla;
        INS = ins;
        P1 = p1;
        P2 = p2;
    }
    
    public byte CLA { get; }
    public byte INS { get; }
    public byte P1 { get; }
    public byte P2 { get; }
}
```

**❌ Don't use for:**
- Types >16 bytes (expensive copying)
- Mutable data

Collection storage alone is not a reason to reject a small value type. Consider copying costs and
the actual use of boxing separately from the project's size and immutability preferences.

#### Use `struct` (mutable value types)

**⚠️ Use sparingly - only when mutation is truly needed:**
- Temporary computation buffers
- Performance-critical mutable state (rare)
```csharp
// ⚠️ Acceptable - Mutable builder pattern
public struct ApduBuilder
{
    private byte _cla;
    private byte _ins;
    private byte[] _data;
    
    public ApduBuilder WithCommand(byte cla, byte ins)
    {
        _cla = cla;
        _ins = ins;
        return this;
    }
    
    public CommandApdu Build() => new(_cla, _ins, 0, 0, _data);
}
```

**❌ Problems with mutable structs:**
- Defensive copies hurt performance
- Confusing semantics (copy on assign)
- Hard to reason about

**Better alternatives:**
```csharp
// ✅ BETTER - Immutable with builder
public readonly struct CommandApdu
{
    // ... immutable properties
    
    public static Builder CreateBuilder() => new();
    
    public class Builder  // Class builder for mutable state
    {
        private byte _cla;
        private byte _ins;
        
        public Builder WithCommand(byte cla, byte ins)
        {
            _cla = cla;
            _ins = ins;
            return this;
        }
        
        public CommandApdu Build() => new(_cla, _ins, 0, 0);
    }
}
```

#### Use `class` (reference types)

**✅ When:**
- Type is >16 bytes
- Contains reference types (arrays, strings, objects)
- Needs identity semantics (not value semantics)
- Represents entities or services
- Implements interfaces with mutable operations
```csharp
// ✅ GOOD - Illustrative application model, not Core's readonly record struct DeviceInfo
public class DeviceMetadataExample
{
    public string SerialNumber { get; init; }
    public Version FirmwareVersion { get; init; }
    public FormFactor FormFactor { get; init; }
    public IReadOnlyList<Transport> AvailableTransports { get; init; }
    // ... more properties (>16 bytes total)
}

// ✅ GOOD - Contains managed resources
public sealed class SmartCardConnection : IConnection
{
    private readonly SafeHandle _handle;
    private readonly ILogger _logger;
    
    // ... implementation
}

// Device monitoring uses the owned YubiKeyMonitor reference type.
// Create it with YubiKeyManager.CreateMonitorAsync and dispose it with await using.
```

#### Special Case: APDU Types

For APDU-related types in this codebase:
```csharp
// ✅ CommandApdu - Use readonly struct if small OR class if contains byte[]
// Option A: Small header-only commands
public readonly struct CommandApduHeader
{
    public CommandApduHeader(byte cla, byte ins, byte p1, byte p2)
    {
        CLA = cla; INS = ins; P1 = p1; P2 = p2;
    }
    
    public byte CLA { get; }
    public byte INS { get; }
    public byte P1 { get; }
    public byte P2 { get; }
}

// Option B: Full APDU with data - use class (contains byte array)
public sealed class CommandApdu
{
    private readonly ReadOnlyMemory<byte> _data;
    
    public CommandApdu(ReadOnlySpan<byte> data)
    {
        _data = data.ToArray();
    }
    
    public ReadOnlySpan<byte> AsSpan() => _data.Span;
}

// ✅ ResponseApdu - Class (contains byte array)
public sealed class ResponseApdu
{
    private readonly ReadOnlyMemory<byte> _data;
    
    public ResponseApdu(ReadOnlySpan<byte> data)
    {
        _data = data.ToArray();
    }
    
    public ReadOnlySpan<byte> Data => _data.Span[..^2];
    public StatusWord SW => new(_data.Span[^2], _data.Span[^1]);
}
```

#### Size Guidelines

**16-byte threshold explained:**
```csharp
// ✅ 16 bytes - OK for readonly struct
public readonly struct DeviceId
{
    public Guid Value { get; }  // 16 bytes (128 bits)
}

// ✅ 8 bytes - Excellent for readonly struct
public readonly struct Timestamp
{
    public long Ticks { get; }  // 8 bytes
}

// ❌ 24+ bytes - Use class instead
public struct DeviceMetadataExample  // Illustrative large value type, not the SDK DeviceInfo
{
    public Guid Id { get; }              // 16 bytes
    public long Timestamp { get; }        // 8 bytes
    public int FirmwareVersion { get; }   // 4 bytes
    // Total: 28 bytes - too large!
}

// ✅ Convert to class
public sealed class DeviceMetadataExample
{
    public Guid Id { get; init; }
    public long Timestamp { get; init; }
    public int FirmwareVersion { get; init; }
}
```

#### Common Mistakes

**❌ BAD: Large struct with owned byte[] clone**
```csharp
public struct SensitivePayload  // 32+ bytes, owns private clone!
{
    private readonly byte[] _data;  // Copies share storage but have no single disposal/lifetime owner
    public DateTime Timestamp { get; set; }
    public Guid CorrelationId { get; set; }
}
```

**❌ BAD: Mutable struct in collection**
```csharp
var list = new List<MutableStruct>();
list[0].Value = 10;  // Modifies COPY, not original!
```

**✅ GOOD: readonly struct or class**
```csharp
public readonly struct ApduHeader { /* 4 bytes, no sensitive payload */ }
public readonly record struct ApduCommand { /* ReadOnlyMemory<byte> passthrough — caller owns and zeroes */ }
public sealed class SessionKey : IDisposable { /* Owns private byte[] clone — zeroes in Dispose() */ }
```

#### Decision Matrix

| Criterion | readonly struct | struct | class |
|-----------|----------------|--------|-------|
| Size | ≤16 bytes | ≤16 bytes | Any size |
| Mutability | Read-only struct state; references may remain mutable | Mutable | Either |
| Contains references | No | No | Yes |
| Hot path | ✅ Ideal | ⚠️ Careful | ✅ OK |
| Stack allocation | Possible; depends on storage | Possible; depends on storage | Reference-type storage |
| Defensive copies | Avoids readonly-context defensive copies | Context-dependent | N/A |
| GC pressure | Depends on containing storage and boxing | Depends on containing storage and boxing | Object allocation contributes |

**When in doubt:** Use `class` for correctness, profile if performance critical, then consider `readonly struct` if ≤16 bytes and immutable.

## Testing

### Integration Test Strategy

**Run only what's affected.** Don't run the full integration suite unless you're finishing a module or touching shared infrastructure.

| Phase | What to run | Command |
|-------|------------|---------|
| **During development** | Smoke test on affected module only | `dotnet toolchain.cs -- test --integration --project Piv --smoke` |
| **Targeted check** | Specific test you touched | `dotnet toolchain.cs -- test --integration --project Oath --filter "FullyQualifiedName~Calculate"` |
| **Finishing a module** | Full integration for that module | `dotnet toolchain.cs -- test --integration --project Piv` |
| **Before PR** | Full integration for all affected modules | Run per-module, not all modules |

`--smoke` skips: `Slow` tests (RSA 3072/4096 keygen, 30+ sec each) and `RequiresUserPresence` tests (need physical touch). Mark any integration test that generates RSA 3072+ keys or has delays >5s with `[Trait(TestCategories.Category, TestCategories.Slow)]`.

### Test Philosophy: Value Over Coverage

**CRITICAL: Only write tests that provide real value. Don't create tests just to increase coverage metrics.**

#### ❌ DON'T Write These Tests

**Validation-Only Tests** - Tests that only check input validation provide minimal value:
```csharp
// ❌ BAD - Only tests ArgumentNullException.ThrowIfNull()
[Fact]
public void Method_WithNullInput_ThrowsArgumentNullException()
{
    var sut = new MyClass();
    Assert.Throws<ArgumentNullException>(() => sut.Process(null));
}

// ❌ BAD - Only tests basic type checking
[Fact]
public void Method_WithWrongType_ThrowsArgumentException()
{
    var sut = new MyClass();
    Assert.Throws<ArgumentException>(() => sut.Process(wrongType));
}
```

**Why these are bad:**
- They test framework behavior, not your code
- They give false sense of security ("95% coverage!")
- They don't catch real bugs
- They add maintenance burden without value

**Skipped Tests** - Don't create tests you know will never run:
```csharp
// ❌ BAD - Creating a test that will never be implemented
[Fact(Skip = "Requires mocking static methods which can't be done")]
public void Method_ActualBehavior_WorksCorrectly()
{
    // This will never run
}
```

**Why this is bad:**
- False advertising - looks like you have tests but they don't run
- Maintenance burden - someone has to read and understand why it's skipped
- If you can't test it, that's valuable information - document it, don't fake it

#### ✅ DO Write These Tests

**Behavior Tests** - Tests that verify actual functionality:

This example belongs in the Core unit-test assembly, which can access the internal protocol and its
existing fake. The test owns the fake connection; the protocol borrows it and is disposed first.
```csharp
using Xunit;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.UnitTests.Protocols.SmartCard.Apdu.Fakes;

public class ProtocolConfigurationExamples
{
    [Fact]
    public void Configure_FirmwareBelow400_UsesNeoMaxSize()
    {
        using var connection = new FakeSmartCardConnection { SupportsExtendedApduValue = false };
        using var protocol = new PcscProtocol(connection);

        protocol.Configure(new FirmwareVersion(3, 5, 0));

        Assert.Equal(1390, protocol.MaxApduSize); // Complete-command ceiling, not a short data chunk.
    }
}
```

**Integration Tests** - When unit testing is impossible/impractical:
```csharp
// ✅ GOOD - Tests actual SCP handshake with real hardware
[Fact]
public async Task CreateSession_WithSCP03_AuthenticatesAndCommunicates()
{
    var device = await YubiKeyManager.FindFirstAsync(cancellationToken: TestContext.Current.CancellationToken);
    using var scpKeyParams = Scp03KeyParameters.Default;
    await using var session = await device.CreateManagementSessionAsync(
        new SessionCreationOptions { ScpKeyParameters = scpKeyParams },
        cancellationToken: TestContext.Current.CancellationToken);

    var deviceInfo = await session.GetDeviceInfoAsync(TestContext.Current.CancellationToken);
    Assert.Equal(device.SerialNumber, deviceInfo.SerialNumber);
}
```

This example requires an authorized dedicated SmartCard key configured with the supplied SCP03 defaults.
The caller owns the parameters: the session is disposed before their enclosing using scope clears the
owned static key arrays.

#### When You Can't Write Meaningful Tests

If you can't test actual behavior due to:
- Static methods that can't be mocked
- Complex external dependencies
- Architectural limitations

**Then:**
1. **Document the limitation** in a comment in the test file, or in the module `CLAUDE.md`. XML documentation states only the contract a caller relies on; see [API reference](docs/WRITING-STYLE.md#api-reference).
2. **Point to integration tests** that exercise the code path, in the same comment.
3. **Don't create fake tests** just to have coverage

**Example** (illustrative; the real method is `ScpState.Scp03InitAsync`):
```csharp
// Source file: the XML documentation states the contract.
/// <exception cref="BadResponseException">
///     The INITIALIZE UPDATE response is shorter than 29 bytes, or the card cryptogram does not match.
/// </exception>
public static async Task<(ScpState State, byte[] HostCryptogram)> Scp03InitAsync(/* ... */)

// Unit test file: the comment says what the fake covers and which test covers the device.
public class Scp03InitializeUpdateTests
{
    // A fake APDU processor covers rejection of short INITIALIZE UPDATE responses. Communication with a real
    // device is covered by ManagementSessionSimpleTests.CreateManagementSession_WithScp03DefaultKeys_CommunicatesSecurely.
    [Theory]
    [InlineData(0)]
    [InlineData(28)]
    public async Task Scp03InitAsync_WhenResponseIsTooShort_ThrowsBadResponseException(int dataLength)
    {
        // ...
    }
}
```

#### Red Flags in Test Reviews

🚩 **"This test only validates inputs"** - Remove it or test real behavior
🚩 **"Skip = 'requires mocking X'"** - Either use integration tests or document why it's not testable
🚩 **"Test passes but doesn't verify functionality"** - You're testing the wrong thing
🚩 **"Need to mock 5+ dependencies to test this"** - Architectural problem, not a testing problem
🚩 **"This increases coverage from 85% to 90%"** - Coverage metrics are not the goal

#### Test Value Checklist

Before writing a test, ask:
- ✅ Does this test actual behavior or just input validation?
- ✅ Would this catch a real bug if behavior changed?
- ✅ Can I explain what value this test provides?
- ✅ Would I trust this test to catch regressions?

If you answered "no" to any of these, don't write the test.

> Test structure (UnitTests/IntegrationTests/TestProject), naming patterns, and cleanup recipes live in `docs/TESTING.md`. Trait usage and the multi-transport harness are also documented there.

## What NOT to Do

- ❌ String concatenation in loops — use `StringBuilder`
- ❌ Suppress nullable warnings with `!` without justification — use `?? throw`
- ❌ Exceptions for control flow — use `FirstOrDefault`, `TryGet`, etc.
- ❌ Public mutable state (`public byte[] Data;`) — use `{ get; init; }` or `ReadOnlyMemory<byte>`
- ❌ `#region` — split the class instead
- ❌ `var` when the type isn't obvious from the right-hand side
- ❌ `[DllImport]` / `extern` for a new native entry point — use `[LibraryImport]` + `static partial`

> Examples for each: `docs/CSHARP-PATTERNS.md` ("What NOT to Do" section).

## Git Workflow

- **Branch lines.** v2 (this rewrite) lives only on **`yubikit`** (the source-of-truth root) and **`yubikit-*`** branches such as `yubikit-applets`. `develop` (v1 development, and the repository's default branch) and `main` (v1 releases) hold the legacy v1 SDK and share **no git history** with `yubikit`. v2 is expected to move to `main` in the future; until it does, v2 work never targets `develop` or `main`.
- Base branch for v2 PRs: **`yubikit`**, or the `yubikit-*` branch the work was cut from. Check rather than assume: `git merge-base HEAD origin/yubikit` succeeds only on v2 history (the `workflow-stack` skill, step 1, has the full check). Tools that default to the repository's default branch (`gh pr create`, `gh stack`) pick `develop`, so always pass the base explicitly. A v2 PR retargeted to `develop` is closed by GitHub and cannot be reopened. CI (`build.yml`) runs on pushes and PRs to `yubikit*` and `yubikit/**` branches only, so a PR against `develop` would also get no v2 checks.
- Only commit files YOU created or modified in the current session
- Stage explicitly with `git add path/to/file` — NEVER `git add .` or `git add -A`
- Use GitHub stacked PRs (`gh stack`) for multi-layer work. Put unrelated work in a **separate stack**; do not piggyback unrelated changes into an existing stack/PR.
- Keep each stack layer and PR narrow and independently reviewable (one concern per PR, no mixed unrelated diffs).
- Before pushing or submitting a PR, finish the Pre-Commit Checklist on the final changes. A successful build with warnings is not a passing gate; do not disable analyzers or warnings-as-errors to push.

Minimal stack flow (always pass `--base`: the default is `develop`, and a v2 PR moved there is closed for good. See the `workflow-stack` skill, step 1):
```bash
gh stack init --base yubikit <branch>   # v2; v1 work uses --base develop
gh stack add <branch>
gh stack submit
gh stack rebase && gh stack push && gh stack submit
```

Full rules: `docs/COMMIT_GUIDELINES.md`. Skill: `.claude/skills/git-commit/SKILL.md`.

## Pre-Commit Checklist

1. ✅ `git status` — only your files staged
2. ✅ Build warning-free: `dotnet toolchain.cs -- build` (full solution, including unit and integration test compilation; **0 warnings, 0 errors**). Tests inherit `TreatWarningsAsErrors=true` from `Directory.Build.props`; do not override it. Use `dotnet toolchain.cs -- build --clean` (cleans, then rebuilds with `--no-incremental`) when a fresh compilation is needed to rule out stale/incremental diagnostics. The RESULT block must show `Warnings: 0`.
3. ✅ Tests pass: `dotnet toolchain.cs -- test`
4. ✅ Formatted — use `dotnet format` freely to apply style, whitespace, and analyzer fixes. Always scope it with `--include` to only your edited files; never format the whole solution:
    ```
    dotnet format Yubico.YubiKit.sln --include $(git diff --name-only HEAD -- '*.cs')
    ```
    This example includes staged and unstaged tracked C# edits. Add any new, untracked C# files explicitly. `--include` silently skips nonexistent/stale paths, so check the file list if a file seems to be missed.

    Caveat: `dotnet format` only visits documents that belong to a project in the solution. Scoping it to a file-based app script such as `toolchain.cs` or its `scripts/toolchain/*.cs` includes, or to a Markdown/props file, matches zero documents and exits `0` — that is "skipped", not "verified clean". Do not report it as a passing gate.

    Caveat: `--include` takes a **space-separated** list, which is why the command above leaves `$(...)` unquoted and lets the shell word-split it. Passing several paths as one quoted string joined by `;` or `,` matches **zero** documents and exits `0`, indistinguishable from a clean run. Ensure the paths passed to `--include` are the files you edited.
5. ✅ Complexity checked: `dotnet toolchain.cs -- complexity`. It reports the methods you changed that exceed cyclomatic 10 or cognitive 20, marked new, worse, unchanged, or improved compared with `HEAD`. For each method marked **new** or **worse**, simplify it, or keep it and add the `Complexity-Justification:` line the report prints to your commit message with a real reason. Unchanged and improved methods are existing debt; simplifying them is welcome but optional. Coverage is not part of this check. The same check runs on every pull request and appears in its report comment; before opening one, check the whole branch with `dotnet toolchain.cs -- complexity --complexity-args "--base $(git merge-base HEAD origin/yubikit)"`. Details: `TOOLCHAIN.md` § Complexity check.
6. ✅ No compiler or analyzer warnings (including nullable diagnostics, `xUnit1031`, and `xUnit1051`); see `docs/TESTING.md` for cancellation and cleanup exceptions.
7. ✅ Sensitive data zeroed (`ZeroMemory` / `Dispose`)
8. ✅ No unnecessary allocations in hot paths
9. ✅ Modern C# (`is null`, switch expressions, file-scoped namespaces)
10. ✅ EditorConfig followed
