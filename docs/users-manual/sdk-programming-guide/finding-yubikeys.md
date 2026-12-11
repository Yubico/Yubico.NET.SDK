# Finding and watching YubiKeys

Before your application can do anything with a YubiKey, it needs an object that stands for it. The static
`YubiKeyManager` class gives you that object in two ways: it can look once and return what it finds, or it can
keep watching and tell you whenever a YubiKey is inserted, removed or changes. This page explains what the
returned object tells you without contacting the YubiKey, how to choose between looking once and watching, and
who owns a watch while it runs.

Read it before you write the code that picks "the" YubiKey. People insert, remove and swap keys at any moment,
plug in two at once, and leave another program holding the smart card. Each of those shows up here first.

## What discovery returns

Each result is an `IYubiKey` (namespace `Yubico.YubiKit.Core.Abstractions`) for one physical YubiKey. Over
USB a YubiKey shows the computer up to three separate interfaces: a smart card reader, a FIDO HID device and an
OTP HID device. Discovery groups the interfaces of one key into one `IYubiKey` and lists them in
`AvailableConnections`. A YubiKey held to an NFC reader appears as a smart card only, and is never grouped with
a USB key.

These members answer from what discovery has already read; none of them opens a connection or sends anything to
the YubiKey:

| Member | What it tells you |
| --- | --- |
| `SerialNumber` | The serial number, or `null` until discovery has read it. Some YubiKeys, such as the Security Key series, never report one. Once known, it never changes back to `null` on that object. This is the only identity that stays the same across scans, so use it to remember a key. |
| `Name` | A product name to display, such as "YubiKey 5C NFC", or `null` until discovery has read the device information. Show a placeholder such as "YubiKey" until then. Use it only as a label. |
| `CachedDeviceInfo` | The last device information discovery read: firmware version, form factor, enabled applications and more, or `null` when none was read. |
| `AvailableConnections` and `SupportsConnection` | Which interfaces discovery saw: any combination of `ConnectionType.SmartCard`, `ConnectionType.HidFido` and `ConnectionType.HidOtp`. |
| `SameDeviceAs` | Whether two objects stand for the same key: `DeviceCorrelation.Same`, `Different` or `Unknown`. Treat `Unknown` as "cannot tell", not as either answer. |
| `DeviceId` | A label for correlating objects within one run. It can differ for the same key between scans; never store it. |

`CachedDeviceInfo` is last-known data. It does not change when someone reconfigures the YubiKey through another
tool, it can still be read after the key is unplugged, and reading it never refreshes it. When the current
configuration matters, for example before you enable or disable an application, read it live with
`device.GetDeviceInfoAsync()` from `Yubico.YubiKit.Management`. A live read returns fresh data but does not
update `CachedDeviceInfo`.

Discovery needs no PIN and no touch. To read the serial number and device information, it opens short-lived
connections of its own and selects the Management application. It skips any key your process already has a
connection open to, so a scan never disturbs your session.

Grouping depends on evidence. In the common case each physical key is one object. When discovery cannot prove
which interfaces belong together, for example with two keys of the same model attached while another program
holds their smart cards, it can return one key as two objects, or combine interfaces from two keys of the same
model into one. Identify keys by `SerialNumber`, and if a key you expect has the wrong interfaces, close the other
program and look again.

## Which API to use

| Your situation | Use | What you get |
| --- | --- | --- |
| A command-line tool or script that needs a key now | `FindFirstAsync` | The first match, or `InvalidOperationException` when nothing matches |
| An optional feature that works only if a key is present | `FindFirstOrDefaultAsync` | The first match, or `null` |
| A key with a known serial number | `FindFirstOrDefaultAsync(key => key.SerialNumber == serial)` | That key, or `null` |
| A list of the keys present now, for example to let the person pick | `FindAllAsync` | Every key found, or an empty list |
| A tool that only ever uses the smart card interface | `FindAllAsync(interfaces: ConnectionType.SmartCard)` | Keys seen through the smart card interface only; HID is never opened |
| One component that reacts to keys being inserted and removed | `YubiKeyManager.WatchAsync` | A stream of changes with its own private monitor |
| Several components that each track keys | `YubiKeyManager.CreateMonitorAsync`, then `monitor.WatchAsync` in each | One shared monitor, one stream per component |
| A library that receives a key from its host | A parameter of type `IYubiKey`, or the host's `YubiKeyMonitor` | Nothing of its own to start or stop |

## Looking once

`FindAllAsync`, `FindFirstAsync` and `FindFirstOrDefaultAsync` each run a complete, fresh discovery and then
return. There is nothing to set up or dispose. Each call reads identity and device information again rather than
reusing an earlier result, so calling again after an empty result really does look again. None of them waits for
someone to insert a key, and the order of results is not stable: with two keys attached, "first" can be either
one. When it matters which key you use, choose by serial number or let the person pick.

The `FindFirst…` methods take an optional predicate that runs on each discovered key after discovery finishes,
such as `key => key.SupportsConnection(ConnectionType.SmartCard)`.

The `interfaces` argument says where to look; it is not a filter on the results. `ConnectionType.SmartCard`
makes discovery skip HID entirely, which avoids touching HID devices in a smart-card-only tool. The keys it returns
expose only the interfaces it looked at: a YubiKey found with `ConnectionType.SmartCard` has no FIDO interface in
that object, even though the physical key has one. If any later step may need another interface, look at
everything (the default, `ConnectionType.All`) and filter the results with `SupportsConnection`.

Objects from scans with no interface in common do not protect each other. The SDK allows one connection per
physical key at a time (see [Sessions and connections](sessions-and-connections.md)), and it recognizes "the same
key" by the interfaces an object knows about. A key found once with `ConnectionType.SmartCard` and once with
`ConnectionType.HidFido` gives you two objects that share no interface, so the SDK cannot stop you from opening
both at once. Do not use them in parallel.

The smart card and HID scans each have five seconds to report what is attached. If one is slower, for example
because the PC/SC service is stuck, the call logs a warning and returns the keys found by the other. A short or empty
result is therefore not proof that nothing else is attached.

For a one-time lookup, supply a `CancellationToken cancellationToken` and, when searching by serial number,
the `int serialNumber` you want to find.

### Sample: find a key by its serial number

```csharp
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;

IYubiKey? key = await YubiKeyManager.FindFirstOrDefaultAsync(
    key => key.SerialNumber == serialNumber, cancellationToken: cancellationToken);
```

`key` is `null` when no attached key has that serial number. A key whose serial number could not be read, for
example because another program held its smart card during the scan, does not match either; close the other
program and look again.

### Sample: list the keys

```csharp
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;

foreach (IYubiKey key in await YubiKeyManager.FindAllAsync(cancellationToken: cancellationToken))
{
    Console.WriteLine($"{key.Name ?? "YubiKey"} {key.SerialNumber}");
}
```

## Watching for changes

A watch is a stream of `DeviceChange` records (namespace `Yubico.YubiKit.Core.Devices`). Every stream starts the
same way, so a new subscriber always learns the current state before it hears about changes:

1. One `DeviceAdded` for each key already connected.
2. One `SnapshotComplete`, even when no key is connected.
3. From then on, a `DeviceAdded` when a key appears, a `DeviceRemoved` when one disappears, and a `DeviceUpdated`
   when the device information of a key already reported changes, for example when its name has just been read.

`SnapshotComplete` is what lets a user interface tell "still looking" apart from "no YubiKey connected". Build the
list you show from the stream itself; do not call `FindAllAsync` first and then start watching, because a key
inserted in between would be missed.

Each record carries the device object itself, not a copy. `DeviceRemoved` carries the same object as the earlier
`DeviceAdded`, so compare devices by reference. `DeviceUpdated` also carries that same object, whose `Name` and
`CachedDeviceInfo` now return the newer values. Every record has a `Revision`, which counts the scans the monitor
has applied; changes with the same revision came from the same scan.

If a key in the same USB port is swapped for another one, the monitor reports the old key removed and the new key
added when it sees a different serial number. A watch is computed from scans, not passed through from the
operating system, so the monitor can report a change a moment after it happens.

### Choosing who owns the watch

`YubiKeyManager.WatchAsync` is the simple form. The monitor behind it starts when you begin enumerating, belongs to
that one `await foreach`, and stops when the loop ends, whether by `break`, an exception or cancellation. Use it when
one component in your application cares about insertion and removal.

`YubiKeyManager.CreateMonitorAsync` returns a `YubiKeyMonitor` that you own and share. It starts listening and
returns once its first scan is published, so the first replay is never empty because a scan was still pending.
Every component then calls `monitor.WatchAsync` and gets its own independent stream with its own replay. The
cancellation token you pass to `CreateMonitorAsync` cancels only the start-up; after that the monitor runs, and
scans, until you dispose it, whether or not anyone is watching. Dispose it with `await using` when your
application shuts down. A disposed monitor cannot be restarted; create a new one.

Each monitor runs its own operating-system listeners and its own scans, so create one per application, not one
per window. The monitor scans every interface, and rescans when the operating system reports a change and every
five seconds in case a report was missed.

### Sample: a device list that knows the difference between loading and empty

This fragment takes a cancellation token `ct`. It redraws the list after the initial snapshot and after every
change. A metadata update leaves the same object in the set, so redrawing picks up its new name.

```csharp
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;

var connected = new HashSet<IYubiKey>(ReferenceEqualityComparer.Instance);
bool isLoaded = false;

Console.WriteLine("Looking for YubiKeys...");

await foreach (DeviceChange change in YubiKeyManager.WatchAsync(ct))
{
    if (change is DeviceAdded added)
        connected.Add(added.Device);
    else if (change is DeviceRemoved removed)
        connected.Remove(removed.Device);
    else if (change is SnapshotComplete)
        isLoaded = true;

    if (isLoaded)
    {
        Console.WriteLine(connected.Count == 0
            ? "No YubiKey connected."
            : string.Join(", ", connected.Select(key => key.Name ?? "YubiKey")));
    }
}
```

### Sample: one monitor shared by two components

This complete `Program.cs` creates one monitor and gives it to two independent consumers, each with its own stream.
One logs every change. The other displays each YubiKey as it arrives, including those in the initial snapshot.
Press Ctrl+C to stop; disposing the monitor at the end of the program stops its listeners and scans.

```csharp
using Yubico.YubiKit.Core.Devices;

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stop.Cancel();
};

try
{
    await using var monitor = await YubiKeyManager.CreateMonitorAsync(stop.Token);

    await Task.WhenAll(
        LogChangesAsync(monitor, stop.Token),
        ShowArrivalsAsync(monitor, stop.Token));
}
catch (OperationCanceledException) when (stop.IsCancellationRequested)
{
    Console.WriteLine("Stopped.");
}

static async Task LogChangesAsync(YubiKeyMonitor monitor, CancellationToken ct)
{
    await foreach (var change in monitor.WatchAsync(ct))
        Console.WriteLine($"[{change.Revision}] {change.GetType().Name}");
}

static async Task ShowArrivalsAsync(YubiKeyMonitor monitor, CancellationToken ct)
{
    await foreach (var change in monitor.WatchAsync(ct))
    {
        if (change is DeviceAdded added)
            Console.WriteLine($"Connected: {added.Device.Name ?? "YubiKey"}");
    }
}
```

Canceling one stream's token ends only that stream; the monitor keeps running for the others. Records may arrive
on any thread; [Async, cancellation and threads](async-cancellation-and-threads.md#updating-a-user-interface)
shows how to hand them to a user-interface thread.

## What happens if…

- **…no YubiKey is connected.** `FindFirstAsync` throws `InvalidOperationException`, `FindFirstOrDefaultAsync`
  returns `null`, and `FindAllAsync` returns an empty list, all without waiting. A watch delivers
  `SnapshotComplete` straight away and then waits for a `DeviceAdded`.
- **…another program holds the smart card during discovery.** The key is usually still found, but its
  `SerialNumber`, `Name` and `CachedDeviceInfo` can be `null` because discovery could not read them. Look again once
  the other program has let go. A monitor fills them in on a later scan and reports `DeviceUpdated`.
- **…the smart card service is missing or not running.** Discovery continues with the HID interfaces, and keys
  are reported without a smart card interface. On Linux, see [Linux setup](../../linux-setup.md). If a platform call
  fails outright, the call throws `PlatformInteropException` (namespace `Yubico.YubiKit.Core`).
- **…a key is removed between finding it and using it.** Your object stays valid as an object, and its cached
  properties still answer, but opening a session on it fails. Find the key again, or wait for it on a watch.
- **…a key is removed while you watch.** You receive `DeviceRemoved` with the object you were given in
  `DeviceAdded`. Dispose any session you had open on it.
- **…your watch loop falls behind.** Each stream holds up to 256 changes that have not been read. When it is full,
  that stream ends with `InvalidOperationException`; other streams and the monitor carry on. Clear the list you
  built and call `monitor.WatchAsync` again, which starts with a fresh replay.
- **…a scan fails after the monitor has started.** The monitor logs the failure, keeps the last published state
  and tries again on the next trigger; your stream sees nothing. If the monitor itself fails for good, every stream
  ends with `InvalidOperationException`; dispose it and create a new one. If the first scan fails,
  `CreateMonitorAsync` throws that failure and leaves nothing to dispose.
- **…you cancel.** Find methods and streams throw `OperationCanceledException`. Cancellation stops the SDK waiting;
  any operating-system call already under way finishes and cleans up in the background.
- **…you dispose a monitor while streams are running.** Each healthy stream delivers what was already published and
  then ends normally. Sessions you opened on keys from that monitor stay open; the monitor never disposes them.

## Related

- [Device discovery](../../usage/device-discovery.md): the full contracts for scoped scans, cached metadata and
  monitor disposal, and a host-owned monitor in a generic-host application.
- [Core README](../../../src/Core/README.md): discovery, connections and raw sessions at package level.
- [Sessions and connections](sessions-and-connections.md): what to do with an `IYubiKey` once you have one.
