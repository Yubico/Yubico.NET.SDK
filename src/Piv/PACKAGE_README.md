# Yubico.YubiKit.Piv

PIV (Personal Identity Verification) support for YubiKey devices: PIN, PUK, and management-key
authentication, key and certificate management, signing, decryption, key agreement, and attestation.

> ## Beta - not for production
>
> Use this beta for evaluation and feedback only. Public interfaces and behavior may change before
> the stable release. YubiKit for .NET has **not yet completed Yubico's formal security audit**.
> Yubico makes no security guarantees until the audit is complete.

## Installation

```bash
dotnet add package Yubico.YubiKit.Piv --prerelease
```

`Yubico.YubiKit.Core` is installed transitively.

## Documentation

- [PIV module documentation](https://github.com/Yubico/Yubico.NET.SDK/blob/yubikit/src/Piv/README.md): requirements, getting started, common operations, constraints, and security notes.
- [YubiKit for .NET on GitHub](https://github.com/Yubico/Yubico.NET.SDK/tree/yubikit): all modules, building from source, and release notes.
