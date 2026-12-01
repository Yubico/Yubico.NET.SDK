---
name: domain-pinvoke-porting
description: Use when porting platform-specific P/Invoke code - legacy to modern C# with safety patterns
---

# Platform P/Invoke Porting

Specialized skill for porting legacy platform-specific P/Invoke code to modern C# SDK with safety and pattern updates.

**Core principle:** Platform interop must preserve safety-critical patterns (GCHandle pinning, delegate storage, CFRunLoop timeouts) while modernizing to file-scoped namespaces and C# 14 patterns.

## Use when

**Use this skill when:**
- Porting HID, NFC, Bluetooth, or device-specific P/Invoke from legacy SDK
- Adding platform interop for Windows/macOS/Linux
- Implementing platform-specific device connections (e.g., MacOSHidIOReportConnection)
- Moving code from the legacy SDK's `Yubico.Core/src/Yubico/PlatformInterop/` to the modern SDK

**Don't use when:**
- Creating non-platform code (use standard refactoring instead)
- Adding business logic above platform layer (use domain-specific skills)
- Writing new protocols or specifications

## Identify Sources

| Source | Location |
|---|---|
| Current SDK P/Invoke declarations | `src/Core/src/Native/{Windows,MacOS,Linux,Desktop}/` |
| Current managed transport callers | `src/Core/src/Transports/{Hid,SmartCard}/` |
| v1 SDK interop | `Yubico.Core/src/Yubico/PlatformInterop/` and `Yubico.Core/src/Yubico/Core/Devices/` on this repository's `develop` branch |
| Other YubiKit SDKs (protocol logic) | See `domain-sibling-sdks` |

The v1 SDK shares no history with v2, so read it from a separate worktree. The `domain-sibling-sdks`
skill gives the commands to create or update that worktree and to record the commit you ported from.

## Check Existing Infrastructure

Before creating new P/Invoke, verify what exists:

```bash
# Check existing platform interop
ls src/Core/src/Native/{MacOS,Windows,Linux,Desktop}/

# Search for existing signatures (both attribute forms)
grep -rn "LibraryImport\|DllImport" --include="*.cs" src/Core/src/Native/
```

**DO NOT duplicate existing P/Invoke signatures.**

## Declare With `LibraryImport` — `DllImport` Is Wrong

Every **new** native entry point uses `[LibraryImport]` on an `internal static partial` method in a
`partial` class. `[DllImport]`/`extern` emits a runtime-generated IL stub: invisible to trimming and
Native AOT, invisible to the marshalling source generator, and it accepts non-blittable signatures
silently that then corrupt memory at runtime.

```csharp
// ❌ WRONG
[DllImport(Libraries.NativeShims, CharSet = CharSet.Ansi, EntryPoint = "Native_Foo", SetLastError = true)]
[DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
internal static extern int Foo(string name, bool flag);

// ✅ RIGHT
[LibraryImport(Libraries.NativeShims, EntryPoint = "Native_Foo",
    StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
[DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
internal static partial int Foo(string name, [MarshalAs(UnmanagedType.U1)] bool flag);
```

Set `[DefaultDllImportSearchPaths]` explicitly: use `System32` for direct imports from Windows
operating-system DLLs and `SafeDirectories` for packaged shims and existing non-Windows imports.

`SYSLIB1054` (the analyzer that suggests this conversion) is informational and is **not** escalated
to an error in `.editorconfig`. A clean build does not prove you used `LibraryImport`.

When porting a legacy file, convert its declarations as part of the port. Do not carry
`[DllImport]` forward verbatim. Full conversion-trap table (`CharSet.Ansi`, `bool`, `SafeHandle`,
string returns): `src/Core/CLAUDE.md` § Platform Interop Pattern.

## Critical Patterns to PRESERVE

These patterns are **safety-critical** and must NOT be changed:

### GCHandle Pinning for Callbacks

```csharp
// REQUIRED: Pin buffers passed to native callbacks
private GCHandle _bufferHandle;
private byte[] _buffer;

public void Initialize()
{
    _buffer = new byte[64];
    _bufferHandle = GCHandle.Alloc(_buffer, GCHandleType.Pinned);
}

public void Dispose()
{
    if (_bufferHandle.IsAllocated)
        _bufferHandle.Free();
}
```

### Native Callbacks

**Default for new imports: use a function pointer.** Match the native calling convention and point
it at a `static` `[UnmanagedCallersOnly]` method. Per-instance state travels through the native
`context` pointer, not through a closure. Preserve existing working delegate marshalling, such as
`CM_Register_Notification`, and keep the delegate rooted for as long as native code can call it.

```csharp
// See Native/MacOS/HidInput/HidInput.Interop.cs + Transports/Hid/MacOS/MacOSFidoHidConnection.cs
[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
private static void OnReport(nint context, nint report, nuint length) { /* ... */ }
```

**Escape hatch when the callback needs instance state and the native `context` is unusable:**
declare the parameter as `IntPtr`, keep a delegate in a field, and pass
`Marshal.GetFunctionPointerForDelegate(_field)`. A static `[UnmanagedCallersOnly]` method can only
recover `this` through the `context` pointer; where an existing API passes `IntPtr.Zero` there, the
closure is the only route. The delegate is GC-tracked and the function pointer dies with it, so the
field is load-bearing — an inline instance is collectable while native code still holds the thunk.

```csharp
// See Transports/Hid/MacOS/MacOSHidDeviceListener.cs and MacOSHidIOReportConnection.cs
private IOHIDDeviceCallback? _arrivedCallbackDelegate;

_arrivedCallbackDelegate = DeviceArrivedCallback;                 // field, not inline lambda
IOHIDManagerRegisterDeviceMatchingCallback(
    manager, Marshal.GetFunctionPointerForDelegate(_arrivedCallbackDelegate), IntPtr.Zero);

// ❌ WRONG - delegate collected before native code calls it:
// ...(manager, Marshal.GetFunctionPointerForDelegate(new IOHIDDeviceCallback(OnArrived)), IntPtr.Zero);
```

Buffer pinning (`GCHandle.Alloc(..., GCHandleType.Pinned)`) is required in **both** cases — that is
about the data, not the callback.

### CFRunLoop/Event Loop Patterns

```csharp
// Preserve timeout values from legacy (empirically tested)
private const double RunLoopTimeout = 6.0; // seconds

// Pattern: Schedule -> Run -> Unschedule
IOHIDDeviceScheduleWithRunLoop(device, runLoop, mode);
try
{
    CFRunLoopRunInMode(mode, RunLoopTimeout, returnAfterSourceHandled: true);
}
finally
{
    IOHIDDeviceUnscheduleFromRunLoop(device, runLoop, mode);
}
```

## Modernization REQUIRED

These updates ARE required:

| Legacy Pattern | Modern Pattern | Reason |
|---|---|---|
| `namespace X.Y.Z { }` | `namespace X.Y.Z;` | File-scoped (C# 10+) |
| `#region ... #endregion` | Remove entirely | Modern IDE supports collapsing |
| `== null` / `!= null` | `is null` / `is not null` | Modern pattern |
| `if/else` chains | Switch expressions | Cleaner, more maintainable |
| Manual null checks | `ArgumentNullException.ThrowIfNull()` | Standard helper |
| `throw new ObjectDisposedException()` | `ObjectDisposedException.ThrowIf(_disposed, this)` | Standard helper |
| `[DllImport]` + `static extern` | `[LibraryImport]` + `static partial` | Source-generated marshalling; trim/AOT safe |
| Delegate callback parameter | `delegate* unmanaged[Cdecl]<...>` + `[UnmanagedCallersOnly]` | `LibraryImport` cannot marshal delegates |

## Platform Attributes

Always add platform support attributes:

```csharp
using System.Runtime.Versioning;

[SupportedOSPlatform("macos")]
internal sealed class MacOSHidInterface : IHidInterface
{
    // ...
}

[SupportedOSPlatform("windows")]
internal sealed class WindowsHidInterface : IHidInterface
{
    // ...
}

[SupportedOSPlatform("linux")]
internal sealed class LinuxHidInterface : IHidInterface
{
    // ...
}
```

## Port Workflow

1. **Analyze legacy code** - Read the full legacy implementation
2. **Check existing P/Invoke** - Don't duplicate signatures
3. **Preserve safety patterns** - Keep GCHandle, delegates, timeouts
4. **Apply modernization** - File-scoped namespace, `is null`, switch expressions
5. **Add platform attributes** - `[SupportedOSPlatform(...)]`
6. **Verify build** - `dotnet toolchain.cs -- build` must pass
7. **Commit carefully** - Only YOUR modified files

### Verification

After porting:

```bash
dotnet toolchain.cs -- build
```

The RESULT block must show `RESULT: PASSED` and `Warnings: 0`; see the `domain-build` skill. Platform code
for another operating system compiles on every host, but only runs there, so test it on that platform.

## Example: Porting MacOSHidInterface

### Legacy Code
```csharp
// v1 worktree: Yubico.Core/src/Yubico/Core/Devices/Hid/MacOSHidDevice.cs
namespace Yubico.Core.Devices.Hid
{
    public class MacOSHidDevice : IHidDevice
    {
        #region Properties
        public int VendorId { get; }
        // ...
        #endregion

        public static IEnumerable<IHidDevice> GetList()
        {
            // IOKit enumeration...
        }
    }
}
```

### Modern Ported Code
```csharp
// src/Core/src/Transports/Hid/MacOS/MacOSHidInterface.cs
using System.Runtime.Versioning;

namespace Yubico.YubiKit.Core.Transports.Hid.MacOS;

[SupportedOSPlatform("macos")]
internal sealed class MacOSHidInterface : IHidInterface
{
    public int VendorId { get; }
    // ... (no #region)

    public static IReadOnlyList<IHidInterface> GetList()
    {
        // Same IOKit logic, modern return type
    }
}
```

## Commit Pattern

```bash
# Platform layer commits
git add src/Core/src/Transports/Hid/MacOS/MacOSHidInterface.cs
git commit -m "feat(hid): add MacOSHidInterface ported from legacy SDK"

git add src/Core/src/Transports/Hid/MacOS/MacOSHidIOReportConnection.cs
git commit -m "feat(hid): add MacOSHidIOReportConnection for FIDO HID"
```

## Verification Checklist

Before completing a platform port:

- [ ] Checked existing P/Invoke (no duplication)
- [ ] New declarations use `[LibraryImport]` + `static partial` — **no new `[DllImport]`**
- [ ] `[DefaultDllImportSearchPaths]` set: `System32` for direct imports from Windows operating-system DLLs, `SafeDirectories` for packaged shims and non-Windows imports
- [ ] Marshalling explicit: `StringMarshalling`, `[MarshalAs]` on `bool`, `SafeHandle` kept
- [ ] Callbacks are `delegate* unmanaged[Cdecl]` + `[UnmanagedCallersOnly]`, or `IntPtr` + a stored delegate field
- [ ] GCHandle pinning preserved for buffers
- [ ] Delegate fields stored (not inline) wherever `Marshal.GetFunctionPointerForDelegate` is used
- [ ] CFRunLoop timeouts preserved
- [ ] File-scoped namespace
- [ ] No `#region` blocks
- [ ] `is null` / `is not null` syntax
- [ ] `[SupportedOSPlatform]` attribute added
- [ ] `ObjectDisposedException.ThrowIf` used
- [ ] Build passes with no errors
- [ ] Commit message follows convention

## Related Skills

- `domain-build` - Building and verifying the project
- `workflow-tdd` - Writing tests for new platform implementations
- `review-request` - Getting code review before merging
- `domain-sibling-sdks` - Getting the v1 source and comparing with other YubiKit SDKs
