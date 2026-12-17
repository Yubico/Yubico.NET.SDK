# Yubico.YubiKit.Oath

OATH support for YubiKey devices: store TOTP and HOTP credentials on the device, calculate their codes,
and manage the optional password. The two programmable OTP slots are a different application; use
`Yubico.YubiKit.YubiOtp` for those.

<!-- release-notice:start -->
> ## Beta - not for production
>
> Use this beta for evaluation and feedback only. Public interfaces and behavior may change before
> the stable release.
<!-- release-notice:end -->

## Installation

<!-- install-command:start -->
```bash
dotnet add package Yubico.YubiKit.Oath --prerelease
```
<!-- install-command:end -->

`Yubico.YubiKit.Core` is installed transitively.

## Documentation

- [OATH module documentation](https://github.com/Yubico/Yubico.NET.SDK/blob/yubikit/src/Oath/README.md): requirements, getting started, common operations, constraints, and security notes.
- [YubiKit for .NET on GitHub](https://github.com/Yubico/Yubico.NET.SDK/tree/yubikit): all modules, building from source, and release notes.
