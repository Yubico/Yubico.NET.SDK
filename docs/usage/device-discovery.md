# Device discovery with YubiKeyManager

Choose fresh one-shot discovery through `YubiKeyManager.Find…Async`, or explicitly own a ready
`YubiKeyMonitor` for a shared snapshot-and-change stream. No registration or global tracking state is needed.

## Quick start

```csharp
using System;
using Yubico.YubiKit.Core.Devices;

// Find all connected YubiKeys
var devices = await YubiKeyManager.FindAllAsync();
foreach (var device in devices)
{
    Console.WriteLine($"{device.Name ?? "YubiKey"} ({device.SerialNumber?.ToString() ?? "serial unavailable"}): {device.AvailableConnections}");
}
```

Use `Name` for display and `SerialNumber` to select a known key. If the serial is unavailable,
keep the selected reference for this attachment. A product name, list position or `DeviceId` cannot
identify that key across reconnects.

## API overview

The `YubiKeyManager` class is a **static-only API** - no dependency injection or configuration is required.

### Manager methods

| Method | Description |
|--------|-------------|
| `FindAllAsync(interfaces: All, cancellationToken)` | Fresh independent discovery, limited to selected interfaces |
| `FindFirstAsync(predicate, interfaces: All, cancellationToken)` | Discover once and select the first match, or throw `InvalidOperationException` |
| `FindFirstOrDefaultAsync(predicate, interfaces: All, cancellationToken)` | Discover once and select the first match, or return `null` |
| `WatchAsync(cancellationToken)` | Create a private monitor per enumeration; replay, completion marker, then live changes |
| `CreateMonitorAsync(cancellationToken)` | Create a shared monitor; await initial publication, including empty success |

### Monitor methods

| Method | Description |
|--------|-------------|
| `monitor.WatchAsync(cancellationToken)` | Subscribe to the existing producer: `DeviceAdded` replay, `SnapshotComplete`, then live changes |
| `monitor.DisposeAsync()` | Stop and dispose this owned lifetime; normally use `await using` |

### Choose the lifetime for your application

| Application | Recommended path |
|---|---|
| Short CLI command or script | `FindFirstAsync` / `FindAllAsync`; no caller-owned monitor or start/stop lifetime |
| Optional hardware feature | `FindFirstOrDefaultAsync`; null means no matching key now |
| CCID-only utility | `Find…Async(interfaces: ConnectionType.SmartCard)` to avoid HID probing |
| One device-change consumer | `YubiKeyManager.WatchAsync(ct)`; enumeration owns the monitor |
| Desktop device picker | Build a projection from replay; use `SnapshotComplete` to distinguish loading from empty |
| Multi-view application or service | Share one host-owned monitor; each consumer calls `monitor.WatchAsync(ct)` |
| Embedded component | Receive an `IYubiKey` or host-owned monitor; do not take over process-wide lifetime |
| Independent diagnostic | One-shot Find with its own scope/evidence, even if a monitor exists |
| Configuration editor | Monitor for selection and presence; Management for live configuration |

## Simple discovery

```csharp
// Find all devices
var allDevices = await YubiKeyManager.FindAllAsync();

// Enumerate/probe only SmartCard interfaces (no HID slots are returned).
var smartCardDevices = await YubiKeyManager.FindAllAsync(ConnectionType.SmartCard);

// Find only HID-connected devices (FIDO2, OTP)
var hidDevices = await YubiKeyManager.FindAllAsync(ConnectionType.Hid);

// Find one device. The predicate is optional.
var firstDevice = await YubiKeyManager.FindFirstAsync();
var firstSmartCardDevice = await YubiKeyManager.FindFirstOrDefaultAsync(
    device => device.SupportsConnection(ConnectionType.SmartCard));
```

The first-device methods perform one fresh discovery operation, like `FindAllAsync`.
They do not wait for a YubiKey to be inserted, and discovery ordering is not stable. Use
an owned monitor's `WatchAsync` when the application needs to wait for device changes.

## Independent scoped scans

All Find methods use independent evidence, without a shared cache or monitoring lifecycle:

```csharp
// Every YubiKey reachable as a smart card (CCID); HID is never enumerated.
var smartCardYubiKeys = await YubiKeyManager.FindAllAsync(interfaces: ConnectionType.SmartCard, cancellationToken: cancellationToken);

// Every YubiKey reachable over FIDO HID. HID descriptors are enumerated, but only FIDO interfaces are probed.
var fidoYubiKeys = await YubiKeyManager.FindAllAsync(interfaces: ConnectionType.HidFido, cancellationToken: cancellationToken);

// Every YubiKey on every interface, still without publishing into a monitor feed.
var allYubiKeys = await YubiKeyManager.FindAllAsync(cancellationToken: cancellationToken);

// Either family can discover the selected physical key. No OTP slots/protocol probes are admitted.
var selected = await YubiKeyManager.FindFirstAsync(
    predicate: key => key.SerialNumber == serial,
    interfaces: ConnectionType.SmartCard | ConnectionType.HidFido,
    cancellationToken: cancellationToken);
```

Each returned `IYubiKey` is a device view: one physical YubiKey as seen through the requested interfaces.
A SmartCard-only call returns YubiKeys that expose only their smart card connection, even when the same
keys also have FIDO or OTP interfaces.

Each manager Find call discovers from scratch, independently of earlier scans and running monitors.
Use the manager's `interfaces` argument to limit which interfaces discovery probes. Filtering the
results of an all-interface scan only changes which devices you keep.

`interfaces` supports concrete combinations of `SmartCard`, `HidFido`, and `HidOtp`. `Hid` expands to
`HidFido | HidOtp`; `All` includes all three; `Unknown` scans nothing. Undefined bits are ignored, as
with discovery result filtering; a value containing only undefined bits scans nothing.

Flags select places to look, not a requirement that every key expose all selected interfaces. When later
operations need a full composite key, discover All and filter locally using `SupportsConnection`, rather
than narrowing discovery and accidentally discarding sibling connection slots.

- SmartCard-only never enumerates HID, and HID-only never enumerates PC/SC. Excluded backends are not
  constructed.
- OTP and FIDO share OS HID descriptor enumeration. The OS may therefore expose excluded descriptors,
  but they receive no connection slots and contribute no grouping evidence or protocol probes.
- Returned `AvailableConnections` contains only observed in-scope interfaces. A YubiKey from a scoped call
  does not gain sibling slots from an earlier scan or a monitor. Ambiguous partial observations can split one key
  into several results.
- Metadata is best-effort, and each returned object can retain historical `CachedDeviceInfo`. Separate
  scans need not produce equal `DeviceId` values or the same grouping. Use known serials for durable
  identity, not scan objects or their identifiers.

**Ownership bound:** YubiKeys from repeat scans that share any known member interface ID exclude
overlapping connections in-process. On [desktop USB](../architecture/device-discovery-guarantees.md#desktop-usb),
an integrated SmartCard connection also excludes disjoint USB views until native release. Windows and macOS HID
connections do the same. Linux HID views need distinct validated parents to proceed independently.
A busy monitor may retain the last display while refusing access. See
[connection ownership](../architecture/connection-ownership-and-contention.md#grouping-bound).

Cancellation is checked before discovery starts. Enumeration waits run concurrently with a
five-second budget per transport; for one-shot `Find…Async` a timeout logs a warning and omits that transport
for this call, using the other transport's results. Cancellation abandons the enumeration wait, not already-dispatched native work.
Sequential reads share a five-second window after enumeration. A slow route can leave later
results without metadata. These are discovery budgets, not a hard end-to-end wall-clock bound. Already-open reads keep
their registry claim and worker admission until background teardown. Cancellation is not proof of native drain.

## Product names

`device.Name` is the product name to show for a discovered YubiKey, such as "YubiKey 5C NFC". It is null
until discovery has read the device information, so show a placeholder such as "YubiKey" until then:

```csharp
// Assumes a discovered `device`.
Console.WriteLine(device.Name ?? "YubiKey");
```

Discovery reads device information through the Management application. A failed read leaves `Name`
null if no read has succeeded, or preserves the previous name on a retained object. The SDK computes
the name from `CachedDeviceInfo`. Refresh the label on `DeviceUpdated`, which the monitor emits when
the retained object's metadata changes.

`DeviceInfo.Name` is the name a key reports about itself, or null when it reports none. Not every key reports a
name; `IYubiKey.Name` gives a name to display for any key.

Use the name only as a display label. To identify a device, use `SerialNumber`; to check what it supports, use
`CachedDeviceInfo` or a live Management read.

## Cached device metadata

`IYubiKey.CachedDeviceInfo` returns the last successfully observed Core `DeviceInfo` snapshot without
opening a connection or session, performing I/O, or checking whether the device is still present:

```csharp
var device = await YubiKeyManager.FindFirstAsync();
if (device.CachedDeviceInfo is { } info)
{
    Console.WriteLine($"Last observed firmware: {info.FirmwareVersion}");
    Console.WriteLine($"Last observed USB capabilities: {info.UsbEnabled}");
}
else
{
    Console.WriteLine("Device metadata is unavailable.");
}
```

No Management package is needed to read this property. `null` means metadata is unavailable, not that
the device lacks a capability or has disconnected. Custom `IYubiKey` implementations can omit this member;
the default implementation returns `null`.

This is **last-known data, not guaranteed-current state**. Monitoring can
replace the snapshot on a retained object and emit `DeviceUpdated`; a failed metadata read does
not erase the last successful value. Replacing the snapshot leaves a value already returned to your code
unchanged: a `DeviceInfo` read from the device holds its own copy of every field.
`DeviceInfo.ChallengeResponseTimeout` is a nullable byte: `null` means the device did not report it, not
that it reported zero or its default. Metadata can be stale after configuration changes, and a retained
object can still expose historical data after disconnection. Reading the property does not refresh it, and
there is no freshness or presence guarantee.

When current configuration matters, use the existing Management live-read API,
`ManagementSession.GetDeviceInfoAsync` (or the `device.GetDeviceInfoAsync()` convenience extension from
`Yubico.YubiKit.Management`). A live read does **not** promise to update discovery metadata.

Keep using `device.SerialNumber` for durable physical identity. Its independent identity contract is
unchanged: once known, it remains known on that object even if the latest cached metadata omits the serial.
Do not substitute `device.CachedDeviceInfo?.SerialNumber` for it.

Interpret fields according to their provenance. Firmware can be detected, inferred by an applet, or
overridden for session policy; a major-zero version passes optimistic feature checks. Supported and
enabled capabilities describe different device reports, while `AvailableConnections` describes only
observed interfaces. None alone establishes that an operation is authorized or will succeed. Missing
fields can use defaults, unknown tags are ignored, and the typed metadata is not a complete raw-response
archive. For current applet prerequisites, use the applet's guide and handle the operation's result.

A monitor can reuse a successful read, even one without a serial, while the observed interfaces and
attachment evidence remain unchanged. A changed USB product ID prevents reuse. An unchanged path
alone does not prove that the same key is still present.

When you open a connection to a key with a known serial, the SDK checks that serial on the opened
connection, including for NFC. If the key no longer confirms the serial, rediscover the intended key
instead of selecting another device at the same reader or path.

## Selection in the CLI examples

The seven applet tools and unified `yk` commands use one
[shared selector](../../src/Cli.Shared/src/Device/DeviceSelector.cs). Each endpoint supplies ordered
concrete transports and an explicit policy for multiple devices without an interactive terminal:

| Endpoint | Eligible transports, in preference order | Multiple devices, noninteractive |
|---|---|---|
| OathTool, OpenPgpTool, HsmAuthTool | SmartCard | First eligible device |
| FidoTool | HID FIDO, SmartCard | Prefer a device exposing HID FIDO, otherwise first eligible |
| OtpTool | SmartCard, HID OTP | Prefer a device exposing SmartCard, otherwise first eligible |
| PivTool menus | SmartCard | No selection; an explicit choice is required |
| ManagementTool | SmartCard | No selection; an explicit choice is required |
| Unified `yk` | Command's `AppletTransports`, restricted by `--transport` when supplied | Prefer a device exposing the first effective transport, otherwise first eligible |

The standalone ManagementTool deliberately retains SmartCard-only eligibility, including its reset menu.
That is a tool policy, not an SDK limitation: unified `yk management` supports SmartCard, HID FIDO, and
HID OTP. FIDO transport presence alone does not establish applet/firmware support; session creation enforces it.

Selection always discovers **All** interfaces once per attempt, then applies one transport eligibility
filter without reconstructing or trimming devices. Unified `yk --transport` also reaches command session
options; it does not narrow backend discovery. `--serial` requires exactly one eligible result whose
`device.SerialNumber` matches. Display metadata alone cannot select a target. If discovery could not
obtain the serial, release other connections and discover again.

A single eligible device is selected automatically. An interactive multi-device picker sorts labels and maps
choices by index, so identical labels remain separate choices; Cancel returns no selection. When no eligible
device is found, only an interactive caller is offered a retry. Discovery order is not stable, so scripts
requiring a particular physical device should use `--serial` where supported. PivTool's argument-driven CLI
always disables prompts, even on a terminal, and requires `--serial` when more than one device remains eligible.

Selection metadata (`DeviceSelection.Info`) reuses `CachedDeviceInfo`. Missing metadata gets at most one
best-effort live fallback per device reference per selection invocation, including retries. Reads are sequential
because two listed YubiKeys may be the same physical key seen through different interfaces. Neither successful nor failed fallback results
are retained by selector singletons across invocations, and cancellation propagates rather than becoming a
missing device. These bounds describe selection enrichment, not discovery's own metadata probes.

Each selection captures the product name once, when the selector creates it: `DeviceSelection.DeviceName` is
the device's `Name` or, when that is null, the name the device reports in the selection's metadata
(`DeviceInfo.Name`). When discovery had no metadata and the selector read it live, a device that reports no
name is shown as "YubiKey". Pickers, banners and Device Name rows show the name, with "YubiKey" in its place
when it is null. The captured name stays the same if discovery sets or refreshes the device's metadata later; a new selection picks up the change.
A `DeviceSelection` you construct yourself, in the shared library or PivTool, starts with a null `DeviceName`;
set it to show a name.

Unified `YkCommandBase` carries this metadata into the context and banner without opening Management again.
PIV info uses it only for firmware/identity display. Management info and config explicitly request live
information; Management reset also requires a successful live prerequisite read before its existing firmware
and confirmation checks. A failed live read never falls back to the selection snapshot. These live reads and
subsequent command sessions honor the requested transport.

## Device monitoring

manager watch creates a producer; monitor watch subscribes to an existing one.

Both streams replay `DeviceAdded` records, emit one `SnapshotComplete` even for an empty replay, then
deliver live `DeviceAdded`, `DeviceRemoved`, and `DeviceUpdated` records. Each carries `long Revision`:
the revision increments per applied scan, including scans with no changes. Changes sharing a revision
come from the same scan; a revision is not a frozen metadata snapshot or an end-of-scan notification.
The SDK has no reactive or hosting dependency.

### One consumer: an enumeration-owned monitor

```csharp
using Yubico.YubiKit.Core.Devices;

using var stop = new CancellationTokenSource();
var ct = stop.Token; // Cancel from the application's shutdown path.
await foreach (var change in YubiKeyManager.WatchAsync(ct))
{
    Console.WriteLine(change switch
    {
        DeviceAdded added => $"Connected: {added.Device.DeviceId}",
        DeviceRemoved removed => $"Removed: {removed.Device.DeviceId}",
        DeviceUpdated updated => $"Metadata changed: {updated.Device.DeviceId}",
        SnapshotComplete complete => $"Initial snapshot ready at revision {complete.Revision}",
        _ => "Unknown change"
    });
}
```

Each change carries the device object itself, not a copy of its metadata. If you show `Name`, read it when you
handle the change: it can still be null on a `DeviceAdded`, and a `DeviceUpdated` is the point to refresh the label.

Creation is lazy, on the first `MoveNextAsync`. Each enumeration starts independent listeners and scans.
Completion, cancellation, an exception, or `break` disposes its private monitor. Cancellation throws
`OperationCanceledException`. Use the shared factory below when several consumers need one producer.

### Device picker: loading is not empty

Build a projection from replay, rather than prepending a separate snapshot or Find call (which introduces
a subscription gap). This example uses reference identity because removals carry the published object:

```csharp
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;

using var stop = new CancellationTokenSource();
var ct = stop.Token;
var devices = new HashSet<IYubiKey>(ReferenceEqualityComparer.Instance);
var loaded = false;
Console.WriteLine("Loading…");
await foreach (var change in YubiKeyManager.WatchAsync(ct))
{
    if (change is DeviceAdded added)
        devices.Add(added.Device);
    else if (change is DeviceRemoved removed)
        devices.Remove(removed.Device);
    else if (change is SnapshotComplete)
        loaded = true;
    // DeviceUpdated retains the object; render its updated CachedDeviceInfo below.
    Console.WriteLine(!loaded ? "Loading…" : devices.Count == 0 ? "No YubiKeys connected" : $"{devices.Count} YubiKey(s)");
}
```

For a one-off answer, call `FindAllAsync`. For continuous membership, keep this projection and filter it
locally. Monitoring scans all interfaces; there is no public interval or force-refresh option.

### Several consumers: a host-owned singleton

Applications using `Microsoft.Extensions.Hosting` can register one initialized monitor. The SDK itself
does not depend on hosting. The three-line adapter below awaits monitor disposal at graceful host
shutdown; `await using` also awaits disposal if host startup or execution fails. Register consumers
after this adapter. Watch loops may still be enumerating when `StopAsync` disposes the monitor.
When cleanup reaches feed completion, healthy uncanceled streams can drain and end normally;
existing terminal-failure or overflow errors remain observable. Consumers still handle their own
errors and queued application work. The ordered-cleanup conditions below also apply to this adapter.

```csharp
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Yubico.YubiKit.Core.Devices;

await using var monitor = await YubiKeyManager.CreateMonitorAsync();
var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddSingleton(monitor); // Externally created instance: container does not own disposal.
builder.Services.AddHostedService<MonitorLifetime>();
// Register services that receive YubiKeyMonitor and call monitor.WatchAsync(theirStoppingToken).
using var host = builder.Build();
await host.RunAsync();

sealed class MonitorLifetime(YubiKeyMonitor monitor) : IHostedService
{
    public Task StartAsync(CancellationToken ct) => Task.CompletedTask;
    public Task StopAsync(CancellationToken ct) => monitor.DisposeAsync().AsTask();
}
```

The factory starts listeners and awaits the loop's first publication. Empty success is ready. A failed
first scan prevents successful creation; failure or cancellation of the first-publication wait awaits
constructed-monitor disposal before rethrowing. Cleanup failure can replace the earlier error and
prevent later cleanup stages. Its token cancels initialization only. After return,
the monitor runs even without subscribers until disposed. There is no pause/restart: create a new instance.

On first enumeration, capture and subscription registration are atomic. Replay does not occupy the
256-change subscriber buffer, but changes arriving during replay do. Overflow ends only that subscriber
with `InvalidOperationException`: clear its projection and re-enumerate the same monitor. Cancellation
or disposing a subscription does not stop a shared monitor. Consumer code never runs inline on publication.

Disposal caches one task and follows an ordered path: attempt listener callback-clear/stop/dispose,
cancel and await the scan loop, then complete the feed. Later stages depend on earlier
calls returning. Listener cleanup exceptions are caught and logged, but a throwing logger can interrupt
those attempts or signal-channel completion before loop cancellation and feed completion.
Logging after feed completion can also fault disposal even though earlier stages ran. The loop-await
stage has no separate drain timeout. Discovery budgets bound individual waits, not total disposal;
already-open native work keeps its lease until actual teardown. If cleanup reaches feed completion,
healthy uncanceled streams can drain committed history and end normally, existing subscription errors
remain observable, and later enumerations end empty. Caller-owned sessions and connections retain
their own lifetimes. Disposal may overlap active enumerations; do not call it concurrently with itself.

### Technical troubleshooting

- Logger category: `Yubico.YubiKit.Core.Devices.YubiKeyMonitor`; see [logging setup](../LOGGING.md).
- Listener startup failure is logged, followed by callback-clear/stop/dispose attempts. Later listener
  attempts depend on logging returning; a throwing logger can interrupt startup or cleanup. If construction
  completes without listeners, the five-second interval fallback remains; listeners are hints, not device truth.
- A monitor rejects scans that time out during enumeration. If this happens during creation,
  `CreateMonitorAsync` fails with `TimeoutException`; after initialization the scan is logged and the previous
  snapshot stands until a later scan succeeds. Successful initialization does not prove that every interface
  or metadata field was accessible.
- First-scan exceptions fail creation. Later scan exceptions retain the previous publication, log, and retry
  on the next trigger. Unexpected terminal loop failure faults subscriptions; dispose and create a new monitor.
- A hotplug hint invalidates discovery evidence immediately, even when several hints trigger one scan.
  A pending or failed refresh can leave a key visible while USB opens throw `ConnectionInUseException`
  until discovery confirms the attachment. Without a hint, a swap on the same path can go unnoticed.
- Calling `Start()` on a disposed Windows HID listener throws `ObjectDisposedException`; create a new
  listener instead.
- On macOS, a null HID manager fails the scan. A null copied HID device set counts as an empty HID
  result and can remove previously published interfaces; it does not prove that no device is attached.
- Disposal waits for the in-flight scan within its discovery budgets; cancellation is not proof of native
  release. See [monitor lifecycle](../architecture/event-driven-device-discovery.md#monitor-lifecycle-and-disposal).

The PC/SC listener's native timeout is a maximum wait: an UNAWARE-state query can succeed immediately.
After success, the listener waits out any remainder of the one-second interval before checking the
reader list again. This can delay hints, and transient changes between checks can be missed. Stop wakes
the managed wait but does not prove native drain; partial-start and timeout cleanup are separate. Repeated
empty discovery is likewise not a native health check: service availability and enumeration context cleanup
need their own diagnostics. Preserve the actual backend
code and outcome rather than inferring a physical disconnect or successful native release from an empty list.

### UI thread marshaling

Changes may be consumed on background threads. Capture the UI `SynchronizationContext` before awaiting
and marshal before touching controls. Here `Apply` represents the application's UI projection handler:

```csharp
static async Task WatchOnUiAsync(Action<DeviceChange> apply, CancellationToken ct)
{
    var ui = SynchronizationContext.Current
        ?? throw new InvalidOperationException("Start watching from the UI thread.");
    await foreach (var change in YubiKeyManager.WatchAsync(ct))
        ui.Post(_ => apply(change), null);
}
```

The application's posted-work queue needs its own lifetime/backpressure policy; the SDK buffer cannot
bound work already posted to the UI thread.

## Error handling

```csharp
try
{
    var devices = await YubiKeyManager.FindAllAsync(cancellationToken: cancellationToken);
}
catch (OperationCanceledException)
{
    // Scan was cancelled
}
catch (PlatformInteropException ex)
{
    // For example, SCardGetStatusChange failed during reader enumeration.
    Console.WriteLine($"Platform error: {ex.Message}");
}
```

## Testing code that uses discovery

`FindAllAsync` and the other one-shot methods need no setup or teardown in a test. In a test that tracks
changes, own the monitor in an `await using` scope, and dispose each watcher, connection, and session the
test creates before that scope ends.

To test empty results, removals, and the end of a stream without unplugging keys, have your code consume an
`IAsyncEnumerable<DeviceChange>`, and in tests pass it a fixed sequence such as `DeviceAdded`,
`SnapshotComplete`, then `DeviceRemoved`. The change records and `IYubiKey` are public, so a test can
construct the records around its own `IYubiKey` test double.

SDK contributors: see the [developer guide](../DEV-GUIDE.md#building-and-testing) for running the SDK's own
discovery hardware tests.

## Race conditions

Device discovery is inherently subject to race conditions. If a device connects or disconnects during a scan:

- The returned list may not include a device that just connected
- The returned list may include a device that just disconnected

For ongoing tracking, own a monitor and consume its `WatchAsync`. Neither discovery nor tracking promises
an instantaneous global hardware snapshot.

## Thread safety

- `Find*` operations are fully thread-safe and use fresh evidence per call.
- Concurrent `WatchAsync` enumerations are safe; manager enumerations own independent producers,
  monitor enumerations share one producer with independent buffers.
- `DisposeAsync` may overlap active `WatchAsync` enumerations. If cleanup reaches feed completion,
  healthy uncanceled streams can drain and end normally; existing terminal/overflow errors remain
  observable, and later enumerations end empty. Do not call disposal concurrently with itself or reuse
  the disposed monitor.
- Changes may be consumed on any thread; marshal application state changes as needed.
