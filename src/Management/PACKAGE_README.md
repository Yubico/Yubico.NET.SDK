# Yubico.YubiKit.Management

Management application support for YubiKey devices: read device information and configure which
applications are enabled per transport, timeouts, device flags, NFC restriction, and the configuration
lock code.

> ## Beta - not for production
>
> Use this beta for evaluation and feedback only. Public interfaces and behavior may change before
> the stable release. YubiKit for .NET has **not yet completed Yubico's formal security audit**.
> Yubico makes no security guarantees until the audit is complete.

## Installation

```bash
dotnet add package Yubico.YubiKit.Management --prerelease
```

`Yubico.YubiKit.Core` is installed transitively.

## Documentation

- [Management module documentation](https://github.com/Yubico/Yubico.NET.SDK/blob/yubikit/src/Management/README.md): requirements, getting started, common operations, constraints, and security notes.
- [YubiKit for .NET on GitHub](https://github.com/Yubico/Yubico.NET.SDK/tree/yubikit): all modules, building from source, and release notes.
