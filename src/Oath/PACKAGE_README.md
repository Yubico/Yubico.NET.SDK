# Yubico.YubiKit.Oath

OATH support for YubiKey devices: store TOTP and HOTP credentials on the device, calculate their codes,
and manage the optional password. The two programmable OTP slots are a different application; use
`Yubico.YubiKit.YubiOtp` for those.

> ## Beta - not for production
>
> Use this beta for evaluation and feedback only. Public interfaces and behavior may change before
> the stable release. YubiKit for .NET has **not yet completed Yubico's formal security audit**.
> Yubico makes no security guarantees until the audit is complete.

## Installation

```bash
dotnet add package Yubico.YubiKit.Oath --prerelease
```

`Yubico.YubiKit.Core` is installed transitively.

## Documentation

- [OATH module documentation](https://github.com/Yubico/Yubico.NET.SDK/blob/yubikit/src/Oath/README.md): requirements, getting started, common operations, constraints, and security notes.
- [YubiKit for .NET on GitHub](https://github.com/Yubico/Yubico.NET.SDK/tree/yubikit): all modules, building from source, and release notes.
