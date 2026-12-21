# YubiKit for .NET 2.0

A .NET SDK for YubiKey hardware security devices, for applications that need to talk to a YubiKey
directly: enterprise tooling, provisioning, custom authenticators, and services that verify or manage
keys. One package per YubiKey application, all on a shared core.

This is v2, developed on the `yubikit` branch (and `yubikit-*` branches). v1 lives on `develop` and `main`; see the
[migration guide](docs/migration/v1-to-v2.md) if you are coming from it.

<!-- release-notice:start -->
> ## Beta - not for production
>
> Use this beta for evaluation and feedback only. Public interfaces and behavior may change before
> the stable release.
<!-- release-notice:end -->

## Requirements

- .NET 10 on Windows, macOS, or Linux. Linux also needs PC/SC and udev rules ([Linux setup](docs/linux-setup.md)).
- A YubiKey or Security Key with firmware 5.0 or later. Some applications and features need later firmware,
  and transports vary by application; each package lists its own.

## Installation

Install the beta from nuget.org. Choose a package from the table below. NuGet installs
`Yubico.YubiKit.Core` and the native shims as dependencies.

Before using `--prerelease`, disable any nightly or alpha source. With either source enabled,
NuGet can select an unsigned nightly instead of the signed beta. Use the same beta version for
all `Yubico.YubiKit.*` references.

```bash
dotnet add package Yubico.YubiKit.Piv --prerelease
```

### Nightly development builds

For changes merged into `yubikit` but not yet in a beta, use the unsigned nightly packages for
development and evaluation only. Get the exact version from [latest.json](https://yubico.github.io/Yubico.NET.SDK/nightly/latest.json)
and replace `VERSION` below. Keep nuget.org enabled for dependencies such as `Yubico.NativeShims`,
and use the same exact nightly version for all `Yubico.YubiKit.*` packages.

```bash
dotnet nuget add source https://yubico.github.io/Yubico.NET.SDK/nightly/index.json -n yubikit-nightly
dotnet add package Yubico.YubiKit.Piv --version VERSION
```

If your configuration already has a `yubikit-alpha` source, update it instead of adding a second
source. The `/alpha/index.json` address serves the nightly feed for six months after deployment.
The last alpha build can leave the feed much sooner. Update your source and replace any pinned
alpha versions with the same nightly version from `latest.json`:

```bash
dotnet nuget update source yubikit-alpha --source https://yubico.github.io/Yubico.NET.SDK/nightly/index.json
```

If you use package source mapping, map `Yubico.YubiKit.*` to the nightly source and keep other
dependencies on nuget.org. Use a beta if your environment requires signed packages.

Nightly versions use `MAJOR.MINOR.PATCH-nightly.RUN_ID.ATTEMPT`. The feed keeps up to 14 recent builds,
subject to available storage; use [latest.json](https://yubico.github.io/Yubico.NET.SDK/nightly/latest.json)
if your pinned development version is no longer available.

## Getting started

Every application follows one shape: discover a device, create a session for the application, call it, and
let `await using` dispose it. Discovery alone needs only Core:

```csharp
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;

IYubiKey device = await YubiKeyManager.FindFirstAsync();
Console.WriteLine($"Serial {device.SerialNumber}: {device.AvailableConnections}");
```

An `IYubiKey` is discovery's view of a physical key through its observed interfaces. Grouping depends
on compatible attachment or serial evidence. A matching product ID alone cannot link interfaces,
so one key can appear in several results. `FindFirstAsync` throws when nothing matches the current scan;
`FindFirstOrDefaultAsync` returns null, and neither waits for insertion. From here, an application package adds
`device.Create<Application>SessionAsync()`; each package README opens with that step and a first read-only
call, then covers the common operations. For applet specifics and features, see that documentation.

For continuous presence tracking, use `YubiKeyManager.WatchAsync(ct)`, or share a `YubiKeyMonitor` from
`CreateMonitorAsync` and dispose it with `await using`. Both emit `DeviceAdded` replay, `SnapshotComplete`,
then live `DeviceChange` records. The ownership rule is: manager watch creates a producer; monitor watch subscribes to an existing one.
There is no pause/restart; see [Core monitoring](src/Core/README.md#own-continuous-tracking).

Read `device.CachedDeviceInfo` for last-known metadata without I/O, or use Management for a live read.
Discovery itself can open short-lived connections and select applets; coordinate direct/raw connections
and independent scoped views. Device convenience sessions own their hidden connections, while
`Session.CreateAsync(connection)` borrows yours. Await each complete operation, then dispose sessions
and connections with `await using`; cancellation of a wait is not proof of native completion or release.

## Packages

| Package | YubiKey application |
|---|---|
| [Yubico.YubiKit.Piv](src/Piv/README.md) | PIV smart card: keys, certificates, signing, decryption |
| [Yubico.YubiKit.Ctap2](src/Ctap2/README.md) | FIDO2 authenticator operations over CTAP2 |
| [Yubico.YubiKit.WebAuthn](src/WebAuthn/README.md) | WebAuthn client API over CTAP2 |
| [Yubico.YubiKit.Oath](src/Oath/README.md) | TOTP and HOTP credentials |
| [Yubico.YubiKit.YubiOtp](src/YubiOtp/README.md) | OTP slot configuration and challenge-response |
| [Yubico.YubiKit.OpenPgp](src/OpenPgp/README.md) | OpenPGP card keys, PINs, signatures, raw decipher/agreement, certificates |
| [Yubico.YubiKit.SecurityDomain](src/SecurityDomain/README.md) | Secure channel (SCP03/SCP11) key management |
| [Yubico.YubiKit.YubiHsm](src/YubiHsm/README.md) | YubiHSM Auth applet on a YubiKey |
| [Yubico.YubiKit.Management](src/Management/README.md) | Device information and configuration |

[Yubico.YubiKit.Core](src/Core/README.md) underlies all of them: discovery, connections, sessions, and
secure channel. Interactive sample tools live under `src/<Module>/examples/`.

## Documentation

- [User's manual](docs/users-manual/intro.md): concepts and guided tasks for the SDK and each YubiKey application.
- [Device discovery](docs/usage/device-discovery.md): select a YubiKey, inspect its metadata and track changes.
- [Physical device model](docs/architecture/physical-device-model.md): interface grouping, transport selection, connection and session ownership.
- [User interaction](docs/usage/user-interaction.md): touch notification and credential prompting across applications.
- [Reading and writing TLV data](docs/usage/tlv-processing.md): `TlvReader` and `TlvWriter` for raw APDU data.
- [Migrating from v1](docs/migration/v1-to-v2.md) and [what changed in v2](docs/v2-highlights.md).
- [Native AOT](docs/NATIVE-AOT.md): every library package publishes AOT compatibility metadata.
- [v1 API reference](https://docs.yubico.com/yesdk/). For v2, start with the [module guides](#packages).

## Contributing

Build, test, and packaging instructions are in the [developer guide](docs/DEV-GUIDE.md) and
[TOOLCHAIN.md](TOOLCHAIN.md).

## License

Apache License 2.0. See [LICENSE.txt](LICENSE.txt).
