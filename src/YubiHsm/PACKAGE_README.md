# Yubico.YubiKit.YubiHsm

YubiHSM Auth applet support for YubiKey devices. The applet stores credentials used to authenticate to a
YubiHSM 2 and derives session keys. Your application provisions the matching HSM authentication object
and uses an HSM library to complete the handshake and exchange protected commands with the HSM.

<!-- release-notice:start -->
> ## Beta - not for production
>
> Use this beta for evaluation and feedback only. Public interfaces and behavior may change before
> the stable release.
<!-- release-notice:end -->

## Installation

<!-- install-command:start -->
```bash
dotnet add package Yubico.YubiKit.YubiHsm --prerelease
```
<!-- install-command:end -->

`Yubico.YubiKit.Core` is installed transitively.

## Documentation

- [YubiHSM Auth module documentation](https://github.com/Yubico/Yubico.NET.SDK/blob/yubikit/src/YubiHsm/README.md): requirements, getting started, common operations, constraints, and security notes.
- [YubiKit for .NET on GitHub](https://github.com/Yubico/Yubico.NET.SDK/tree/yubikit): all modules, building from source, and release notes.
