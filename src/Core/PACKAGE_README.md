# Yubico.YubiKit.Core

Core is the foundation of the Yubico .NET SDK: device discovery, connections over SmartCard and HID, the
APDU and Secure Channel Protocol layers, and the shared types every application module builds on.
Most applications install an application package instead and get Core with it.

> ## Beta - not for production
>
> Use this beta for evaluation and feedback only. Public interfaces and behavior may change before
> the stable release. YubiKit for .NET has **not yet completed Yubico's formal security audit**.
> Yubico makes no security guarantees until the audit is complete.

## Installation

```bash
dotnet add package Yubico.YubiKit.Core --prerelease
```

## Discovery and monitoring

Use `await YubiKeyManager.FindFirstAsync(cancellationToken: ct)` for one-off selection.
Use `await foreach (var change in YubiKeyManager.WatchAsync(ct))` for continuous changes, or share an
initialized monitor from `await YubiKeyManager.CreateMonitorAsync(ct)` and dispose it with `await using`.
Both streams emit `DeviceAdded` replay, `SnapshotComplete` (even when empty), then live `DeviceChange`
records. Build a membership projection from replay; use Management for live configuration.

manager watch creates a producer; monitor watch subscribes to an existing one.

## Documentation

- [Core module documentation](https://github.com/Yubico/Yubico.NET.SDK/blob/yubikit/src/Core/README.md): device discovery, connections and sessions, access tiers, SCP, and security considerations.
- [YubiKit for .NET on GitHub](https://github.com/Yubico/Yubico.NET.SDK/tree/yubikit): all modules, building from source, and release notes.
