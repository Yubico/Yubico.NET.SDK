# CLAUDE.md - Management Tests

This file provides guidance for the Management module test infrastructure.
For overall repo conventions, see the repository root [CLAUDE.md](../../../CLAUDE.md).

## Required Reading

Read [`docs/TESTING.md`](../../../docs/TESTING.md) for test runner requirements.

For Management-specific test patterns, device filtering, and test state utilities, see the **Test Infrastructure** section in [`../CLAUDE.md`](../CLAUDE.md#test-infrastructure---advanced-device-filtering).

## Test Projects

- `Yubico.YubiKit.Management.UnitTests` - Unit tests for Management module (xUnit v3)
- `Yubico.YubiKit.Management.IntegrationTests` - Integration tests requiring YubiKey hardware (xUnit v2)

## Discovery hardware tests

Three classes in `Yubico.YubiKit.Management.IntegrationTests` check Core's public discovery API. They live here
because they compare `IYubiKey.CachedDeviceInfo` with independent live `ManagementSession.GetDeviceInfoAsync`
reads; Core itself takes no Management dependency.

| Class | Fixtures | What it checks |
|---|---|---|
| `ScopedDiscoveryReadOnlyTests` | Every attached allow-listed serial-bearing USB key | Eight cases: `FindAllAsync` with SmartCard, HidFido, HidOtp, Hid, SmartCard+HidOtp, SmartCard+HidFido and All, plus the default scope against explicit All. Each checks in-scope connection sets, serial-based `SameDeviceAs` against a full reference scan, retained `CachedDeviceInfo` snapshots, and cached/live agreement on serial, firmware, form factor and USB/NFC supported/enabled. Each concrete connection is opened, read and disposed before the next. |
| `OwnedMonitorReadOnlyTests` | At least two allow-listed keys; fewer fails the prerequisite assertion rather than skipping | Four cases: `CreateMonitorAsync` returns with both keys in the initial replay up to `SnapshotComplete` (never polled into readiness), stable object identity across subscriptions, subscriber-local cancellation, a factory token that does not own the initialized monitor, disposal completing streams, recreation, `FindFirstAsync`/`FindFirstOrDefaultAsync` with combined interfaces, and the throw/null no-match contracts. Live reads run only after the monitor is disposed. |
| `ScopedDiscoveryReadinessTests` | None | Injects scans and an allow list into the read-only suite's reference-scan loop: a metadata-complete serial-less bystander does not block readiness; any view without metadata exhausts the retries. |

Run them from the repository root with these filters only:

```bash
# Unattended read-only hardware checks
dotnet toolchain.cs -- test --integration --project Management.IntegrationTests --filter "(FullyQualifiedName~OwnedMonitorReadOnlyTests|FullyQualifiedName~ScopedDiscoveryReadOnlyTests)&Category!=RequiresUserPresence"

# Hardware-free readiness regressions
dotnet toolchain.cs -- test --integration --project Management.IntegrationTests --filter "FullyQualifiedName~ScopedDiscoveryReadinessTests"
```

| Rule | Detail |
|---|---|
| Use the explicit filter | Never substitute a broad Management integration run: other cases in this project reset the key or change its configuration. |
| Read-only | The filtered cases never reset, write configuration or credentials, request touch, UV or UP, or need a key unplugged. Keep them that way. |
| Allow list | Configure `YubiKeyTests:AllowedSerialNumbers` first. The tests read every allow-listed key and hard-code no serial or key count. |
| Idle fixtures | No other monitor, application or client may probe the same keys. Contention shows up as missing metadata or `ConnectionInUseException`; resolve it before treating a failure as an SDK bug. |
| Two keys for the monitor cases | `OwnedMonitorReadOnlyTests` fails with one usable key; a one-key run is not two-key coverage. |
| Skips and failures | A scoped case skips when no allow-listed key exposes its scope. Missing expected interfaces or metadata after the retries fail, with diagnostic output. Check executed and skipped totals. |
| Retries and timeouts | Metadata readiness: up to three scans, 250 ms apart. Connecting: retries only `ConnectionInUseException`, up to three attempts. `TransientScanRetry` also retries discovery-worker saturation. Each case requests cancellation after 60 seconds; that is not a hard completion bound. |
| Sequential connections | Never open connections from disjoint scopes at the same time, or overlap a monitor's lifetime with live reads. Excluded-backend calls, disjoint ownership bounds, cancellation and queued-read retirement are pinned by Core's deterministic `FindYubiKeysScopeTests`; the hardware run does not prove them. |
| No machine data in commits | For detailed output, temporarily enable `showLiveOutput` in this project's `xunit.runner.json`. Do not commit serials or hardware logs. |

Physical removal and reinsertion are covered by `DeviceEventHotPlugTests` and `HotPlugIdentityContractTests` in
`Yubico.YubiKit.Core.IntegrationTests` (`RequiresUserPresence`). Run them only with a person present, as a
separate attended pass; skipped or unexecuted cases do not count as a pass, and the read-only filter above does not
replace them:

```bash
dotnet toolchain.cs -- test --integration --project Core.IntegrationTests --filter "FullyQualifiedName~DeviceEventHotPlugTests|FullyQualifiedName~HotPlugIdentityContractTests"
```

To check device naming alone, run only the read-only
`ScopedDiscoveryReadOnlyTests.FindAllAsync_Name_MatchesNameForManagementDeviceInfo` case:

```bash
dotnet toolchain.cs -- test --integration --project Management.IntegrationTests --filter "FullyQualifiedName~ScopedDiscoveryReadOnlyTests.FindAllAsync_Name_MatchesNameForManagementDeviceInfo"
```

It runs discovery once, without the readiness retries the other scoped cases use, reads live Management
information over one supported connection, and checks that each device's `IYubiKey.Name` is set and equals the
name for that live device information. Discovery runs before the allow list is applied, so attach only
authorized keys.

## Advanced Device Filtering

Management uses the shared `[WithYubiKey]` filters. Each attribute yields one placeholder row, bound to
the first matching authorized device at execution. It does not enumerate every matching device.
Multiple attributes bind independently. Use three-component firmware strings; malformed criteria are
currently ignored rather than rejected.

```csharp
[SkippableTheory]
[WithYubiKey(
    MinFirmware = "5.3.0",                     // Only firmware >= 5.3.0
    Capability = DeviceCapabilities.Piv,      // PIV enabled over USB OR NFC
    RequireUsb = true                         // Independent USB availability requirement
)]
public async Task MyTest(YubiKeyTestState state)
{
    var info = await state.Device.GetDeviceInfoAsync();
    Assert.Equal(state.SerialNumber, info.SerialNumber);
}
```

## Test Helper Extension

Use `WithManagementAsync` for automatic session management:

```csharp
[SkippableTheory]
[WithYubiKey(MinFirmware = "5.0.0")]
public async Task MyTest(YubiKeyTestState state) =>
    await state.WithManagementAsync(async (mgmt, cachedDeviceInfo) =>
    {
        // mgmt = ManagementSession (already initialized)
        // cachedDeviceInfo = shared test-state snapshot, not fresh helper-entry metadata
        
        var info = await mgmt.GetDeviceInfoAsync();
        Assert.Equal(cachedDeviceInfo.SerialNumber, info.SerialNumber);
    });
```

## Critical Warnings

The committed allow list authorizes dedicated test devices, including persistent-state changes. Do not
add a second environment-variable gate. Configuration tests must save every changed field, preserve a
recovery route, attempt restoration in `finally` and verify restored values where possible. Restoration
can fail; clear secret buffers in an independent `finally` even if hardware cleanup throws.

Reboot occurs when explicitly requested. End old scopes and rediscover the intended key before opening
a fresh connection; a delay does not reconnect the old session. The no-reboot timeout example in the
module guide checks persistence only, not active CCID behavior. Coordinate physical presence/timing tests
with a human and mark the appropriate traits.

Connection filters do not pin operation transport. For a concrete row, pass
`preferredConnection: state.ConnectionType` and assert `mgmt.ConnectionType`; do not pass a combined
unfiltered connection set as a preference. Current FIPS masks/derived filters have a Core decoding issue,
and flagged form-factor bytes can miss exact base-enum filters. These filters cannot establish FIPS
approval or Bio MPE reset eligibility.

See [`../CLAUDE.md`](../CLAUDE.md#critical-warnings-for-configuration-tests) for safe configuration testing patterns.

## Running Tests

```bash
# Run unit tests only
dotnet toolchain.cs -- test --project Management

# Run unit and integration tests (requires YubiKey)
dotnet toolchain.cs -- test --integration --project Management

# Run specific test class
dotnet toolchain.cs -- test --integration --project Management --filter "FullyQualifiedName~ManagementSessionSimpleTests"
```
