# Device discovery and monitoring design

manager watch creates a producer; monitor watch subscribes to an existing one.

## Why these boundaries exist

- Listeners see interfaces, not physical keys. Hints coalesce or drop; `SnapshotDiff` decides membership
  from interface-path sets, connection flags, HID instances, USB bindings and known serials, never hint payloads.
- `DiscoveryBudgets` gives enumeration and sequential enrichment five seconds each. A non-OTP read
  gets at most three seconds of the remaining enrichment window. Native cleanup can outlive the wait.
- `DiscoveryDeviceInfoReader` claims the route before worker dispatch. Busy and saturated reads skip
  without queueing. Native owners retain their claims until checked teardown, including late opens.
- The lifetime is one-way. Disposal stops listeners, cancels and awaits the scan loop without a separate
  deadline, then completes the feed. Disposal may overlap active enumerations but not another disposal.
  When cleanup completes the feed, healthy uncanceled streams can drain and end normally;
  existing subscription errors remain observable.
- Replay plus `SnapshotComplete` distinguishes
  loading from loaded-empty without a snapshot/subscription gap. Build a projection; use `FindAllAsync`
  for independent one-off discovery. Retained metadata is last-known data, not live configuration.
- The feed gate protects invalidation, generation checks, retained-object updates, publication,
  subscriptions and terminal state. Native work and replay stay outside it.

## Public surface justification

Each manager operation has one signature with optional arguments, not token-only convenience overloads.
Generated record equality, copying, printing, and deconstruction are standard record value operations.

Change records carry references to published device objects; their generated value operations do not
freeze metadata at `Revision`. Snapshot replacement preserves earlier scalar values, including the nullable
`DeviceInfo.ChallengeResponseTimeout`. A monitor can reuse successful serial-less answers across
unchanged observations without invalidation. A failed read supplies no new evidence.

- `YubiKeyManager.FindAllAsync(interfaces, cancellationToken)`: fresh scoped discovery with no tracking.
- `YubiKeyManager.FindFirstAsync(predicate, interfaces, cancellationToken)`: selection when absence is exceptional.
- `YubiKeyManager.FindFirstOrDefaultAsync(predicate, interfaces, cancellationToken)`: selection when absence is expected.
- `YubiKeyManager.WatchAsync(cancellationToken)`: one consumer owns a producer without managing a monitor explicitly.
- `YubiKeyManager.CreateMonitorAsync(cancellationToken)`: several consumers share one initialized producer.
- `YubiKeyMonitor.WatchAsync(cancellationToken)`: independent replay and live tail on that producer.
- `YubiKeyMonitor.DisposeAsync()`: explicit, idempotent sequential release of the single tracking lifetime.
- `DeviceChange(Revision)`: common record contract; revision groups changes from one applied scan.
- `DeviceAdded(Revision, Device)`: membership addition or initial replay of the published object.
- `DeviceRemoved(Revision, Device)`: correlates removal to the originally published object.
- `DeviceUpdated(Revision, Device)`: makes changed last-known metadata on a retained object observable.
- `SnapshotComplete(Revision)`: marks replay completion, including empty membership, without a device payload.
- `DeviceChange.Revision`: readable/initializable scan grouping on every notification, including replay completion.
- `DeviceAdded.Device`: readable/initializable reference to the published member for a consumer projection.
- `DeviceRemoved.Device`: readable/initializable reference to the original member so removal correlates.
- `DeviceUpdated.Device`: readable/initializable reference to the retained member whose metadata changed.
- `IDeviceChangeListener.Changed`: payload-less reconciliation hint shared by all transports.
- `IDeviceChangeListener.Status`: diagnostic check that listener startup actually succeeded.
- `IDeviceChangeListener.Start()`: establishes the baseline and begins hints after callback assignment.
- `IDeviceChangeListener.Stop()`: stops hints without disposing the listener; never call inside its callback.
- `IDeviceChangeListener.Dispose()`: releases owned native listener resources.
