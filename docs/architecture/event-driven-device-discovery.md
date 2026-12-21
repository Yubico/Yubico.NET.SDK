# Event-driven device discovery architecture

## Public ownership boundary

manager watch creates a producer; monitor watch subscribes to an existing one.

`YubiKeyManager.Find…Async` delegates to `YubiKeyDiscovery`, which creates a fresh scoped finder per
call. It neither starts tracking nor publishes into a monitor.
`YubiKeyManager.WatchAsync(ct)` creates and disposes a private monitor per enumeration, starting on the
first `MoveNextAsync`. `CreateMonitorAsync(ct)` returns an initialized monitor for the caller to share
and dispose. Every monitor scans all interfaces, even without subscribers. Build membership projections
from replay, or call `FindAllAsync` for a one-off. Live Management reads remain the configuration API.

## Components and scan flow

| Component | Responsibility |
|---|---|
| `HotplugSignals` | Starts optional `IDeviceChangeListener` implementations; owns their teardown and a capacity-one signal channel |
| `RescanScheduler` | Uses `TimeProvider` for initial, interval, and coalesced hotplug triggers |
| `YubiKeyMonitor` | Composes resources; runs the sole sequential discovery/publication loop; owns lifetime |
| `IMonitoredDiscovery` / `FindYubiKeys` | Scans with discovery budgets and rejects partial enumeration on timeout |
| `DeviceChangeFeed` | Holds membership and revision; publishes diffs and manages isolated subscriptions |
| `SnapshotDiff` | Computes identity retention, replacements, and metadata updates |

```text
platform listener Changed callback
  → HotplugSignals: capacity-one Channel<ConnectionType>, DropWrite
  → RescanScheduler: Initial, Interval, or Hotplug(transports)
  → monitor loop: await discovery using the current scan generation
  → DeviceChangeFeed.TryPublish: generation check, SnapshotDiff and publication
  → independent bounded subscriber buffers
  → Subscribe: captured replay → SnapshotComplete → live tail
```

The scheduler yields `Initial` immediately. It then waits for a signal or the five-second fallback
interval. Hotplug hints are coalesced with a 200 ms quiet window and a one-second cap. The cap bounds
coalescing, not scan completion or detection latency. Each consumed hint restarts the quiet window;
when the capacity-one channel is full, extra hints are dropped rather than queued. This is safe because
any hotplug trigger invalidates evidence globally and the next scan reconciles all interfaces. Hints
received during a scan can request a follow-up scan. Elapsed-time checks prevent a continuously refilled
channel from starving the coalescing deadline. Scheduler timing is tested with `FakeTimeProvider`.

The monitor awaits every scan and its publication before requesting the next trigger. Each native hint
invalidates the feed immediately, so a scan that started before the hint cannot publish.
`FindYubiKeys` serializes its own scan callers with a semaphore.

## Discovery budgets and partial results

`DiscoveryBudgets` gives enumeration and sequential enrichment five seconds each. Each non-OTP read
gets at most three seconds of the remaining enrichment window. A slow route can leave later results
without metadata. Synchronous topology queries and waiting for the finder lock can add time.

`EnumerateInterfacesAsync` starts both in-scope transport waits together. If enumeration exceeds its
budget, the behaviour depends on the caller. One-shot `Find…Async` logs a warning, omits that transport for
this call and returns the other transport's results. The monitor's scan
throws `TimeoutException` instead, because a partial scan diffed against the previous snapshot would read
as removals of every key on the stalled transport; the loop logs and retries on the next trigger, and the
previous snapshot stands. Caller cancellation abandons the wait. Late enumeration completion/failure is
observed and logged at Debug level; it does not add interfaces to an already published scan.

Budgets bound callers' waits, not native execution or ownership. Already-dispatched work completes
and cleans up independently. A returned initialized monitor is not proof that every transport or
metadata field was accessible.

The monitor can reuse successful answers, including serial-less metadata, across unchanged observations.
A changed interface, product ID or attachment invalidates reuse. A listener hint invalidates all answers
because an event on one transport can change the membership of its siblings.

## Snapshot diff rules

`SnapshotDiff.Apply` builds a successor dictionary keyed by the physical
interface-path set (`YubiKeyDevice.PhysicalIdentityKeyFor`), not `DeviceId` or the current evidence tier.

- Before comparing sets, the monitor withholds unconfirmed readers. If incomplete observations still
  cover exactly the old USB group without contradicting it, the monitor can keep the old view and
  suspend opens. It can also suspend a disputed view when no accepted group overlaps it.
- An absent identity produces `DeviceRemoved`; a new identity produces `DeviceAdded`.
- At the same paths, the monitor replaces the object if the connection set or HID instance changes
  or known USB product IDs, parents, locations or serials disagree. Missing serials alone do not
  trigger replacement.
- Otherwise, the originally published object is retained, so its later removal correlates by reference.
- For retained `YubiKeyDevice` objects, changed non-null `DeviceInfo` replaces last-known metadata and
  produces `DeviceUpdated`. Equal metadata produces no change; null does not erase a successful value.
- Changes are ordered as all removals, then all additions, then all updates. Order within each group
  is not a public sorting guarantee.

The revision increases once per applied scan, even if its diff is empty. All changes from that scan
share the revision. Metadata lives on retained mutable device objects; a revision does not freeze it.
An invalidated scan does not advance the revision. Readers holding an earlier reference can see a
metadata refresh without first consuming its change event.

A `DeviceInfo` value already returned survives snapshot replacement unchanged: decoding copies every field.
Its `ChallengeResponseTimeout` is a nullable byte; `null` means unreported. See
[cached metadata](../usage/device-discovery.md#cached-device-metadata).

## Publication and subscription

Only the monitor loop calls `DeviceChangeFeed.TryPublish`. Under one lock it checks the generation,
computes the diff, replaces the membership dictionary, advances the revision, and enqueues the
complete ordered change list to every registered subscription. Published dictionaries are not mutated.
No consumer code or logging runs under the gate; channel continuations are asynchronous.

On the first `MoveNextAsync`, `Subscribe` captures the dictionary and revision and registers the
subscriber under that same gate. Outside it, the iterator emits one `DeviceAdded` per captured member,
one `SnapshotComplete` at the captured revision (even if empty), then reads its live tail. Capture and
registration cannot miss an intervening publication. Replay itself uses no buffer capacity, but changes
arriving during replay can fill the live buffer. Do not prepend an independent snapshot or Find call.

Each subscriber has a 256-change buffer. Publication uses `TryWrite`, never waits for a consumer, and
faults only the overflowing subscription with `InvalidOperationException` rather than dropping changes.
Recovery clears the consumer projection and re-enumerates the same monitor. Cancellation or disposing
an enumeration unregisters only that subscription. `Fault` records a terminal error and faults current
subscriptions with a wrapped `InvalidOperationException`; new subscriptions see that failure until
`Complete` is reached. `Complete` ends remaining healthy subscriptions normally and makes later
enumerations end empty. It does not erase a channel error already set by terminal failure or overflow:
those existing subscriptions retain their error after any captured replay and buffered history drain.

## Why listeners are hints, not truth

All transports use `IDeviceChangeListener.Changed`, a payload-less callback. Set it before `Start` and
check `Status` afterward. Never stop or dispose a listener inside its callback: native shutdown may
wait for that callback. Platform-specific HID diagnostics remain internal Trace logging, not public
arrival/removal payloads. Unknown removals still request reconciliation.

One physical key can expose several interfaces, notifications can be duplicated/coalesced, and native
events need not identify the physical key. Only discovery plus the snapshot diff determines public
membership changes. Windows HID uses configuration-manager notifications, macOS uses IOKit callbacks,
Linux uses udev, and the desktop smart-card listener uses PC/SC status changes.

`HotplugSignals` tries each listener in turn. A startup exception or status other than `Started` is
logged, followed by attempts to clear that listener's callback, stop it, and dispose it. Cleanup
exceptions are caught and logged so later attempts can continue, provided logging itself returns.
A throwing logger can interrupt startup or cleanup and prevent subsequent listener attempts. If
construction completes without listeners, interval scans still run. An unavailable PC/SC service can
yield an empty reader list only when the published snapshot contains no reader.

<a id="single-lifetime-worker-and-shutdown"></a>
## Monitor lifecycle and disposal

Creation starts listeners, launches the loop, and awaits its first publication. Empty success is ready.
A failed first scan prevents successful creation. If the first-publication wait fails or is canceled,
the factory awaits disposal of the constructed monitor before rethrowing. A cleanup exception can
replace the earlier failure; this path does not guarantee original-error preservation or completion of
every cleanup stage. The creation token is independent of the monitor lifetime after return.

Later scan/publication exceptions are logged and retried on the next trigger. Discovery failures before
publication retain the last membership. Unexpected failures outside that retry path fault the feed before
best-effort diagnostic logging. A new subscription does not restart a failed monitor: dispose and create
a new instance. There is no pause, restart, manual rescan, interval replacement, or monitor generation.

`DisposeAsync` caches one disposal task. Its ordered cleanup path is:

1. Attempt to clear listener callbacks, then stop listeners, then dispose listeners through the
   best-effort cleanup helper, before completing the signal channel.
2. Cancel the lifetime token and await the actual scan loop, including any in-flight scan/publication.
3. Dispose the lifetime token source.
4. Complete the change feed.

Each later stage depends on preceding calls returning. In particular, listener teardown runs before
loop cancellation; a logger exception during listener cleanup can interrupt its loops or signal-channel
completion and prevent cancellation, loop join, and feed completion. Diagnostic
logging after feed completion can also fault disposal even though the earlier stages ran.

The loop-await stage has no disposal timeout or fallback that abandons its wait. In-flight scan waits are bounded by the
discovery budgets; listener cleanup and total disposal are not a hard wall-clock promise. No producer
can publish after feed completion because reaching that stage follows the loop's exit. Caller-owned
connections and sessions retain their own lifetimes. Concurrent `WatchAsync` enumerations are supported,
and `DisposeAsync` may overlap them. When cleanup reaches feed completion, healthy uncanceled streams
can drain and end normally; an existing terminal-failure or overflow error remains observable on its
subscription. Later enumerations end empty. `DisposeAsync` must not be called concurrently with itself.
Applications that want consumers to observe a final state before shutdown do so on their own terms;
disposal does not wait for consumers.

### Publication and native ownership

The monitor keeps an accepted observation beside its published devices. A failed scan preserves the
display and suspends uncertain USB routes. The next scan requires a complete PC/SC census if the
published snapshot contains a reader. Speculative results cannot alter this requirement.

Retirement prevents new work on an old selection. It does not release a native connection. A busy
or saturated read is skipped, never queued. The worker cap and physical claim protect different
resources. See [native discovery scheduling](device-discovery-guarantees.md#native-discovery-scheduling).

`SnapshotDiffTests` pins retention/replacement and metadata changes; `DeviceChangeFeedTests` pins replay,
ordering, revisions, overflow, and termination. Monitor, scheduler, and hotplug tests cover initialization,
sequential scans, timing, fallback, and disposal; enumeration-budget tests cover partial results and late work.
