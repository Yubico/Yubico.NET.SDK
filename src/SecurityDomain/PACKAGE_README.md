# Yubico.YubiKit.SecurityDomain

Security Domain support for YubiKey devices: inspect, generate, import, rotate, and delete the Secure
Channel Protocol (SCP) keys other applet sessions use, manage SCP11 certificates and allow lists, and
request a destructive Security Domain reset. Reset completion does not verify factory contents.

<!-- release-notice:start -->
> ## Beta - not for production
>
> Use this beta for evaluation and feedback only. Public interfaces and behavior may change before
> the stable release.
<!-- release-notice:end -->

## Installation

<!-- install-command:start -->
```bash
dotnet add package Yubico.YubiKit.SecurityDomain --prerelease
```
<!-- install-command:end -->

`Yubico.YubiKit.Core` is installed transitively.

## Documentation

- [Security Domain module documentation](https://github.com/Yubico/Yubico.NET.SDK/blob/yubikit/src/SecurityDomain/README.md): requirements, getting started, common operations, constraints, and security notes.
- [YubiKit for .NET on GitHub](https://github.com/Yubico/Yubico.NET.SDK/tree/yubikit): all modules, building from source, and release notes.
