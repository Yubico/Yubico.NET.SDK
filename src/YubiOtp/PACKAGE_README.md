# Yubico.YubiKit.YubiOtp

YubiOTP support for YubiKey devices: program the two slots with Yubico OTP, static password, OATH-HOTP,
or HMAC-SHA1 challenge-response, run challenge-response, and set the NFC NDEF record. Stored TOTP and
HOTP credentials are a different application; use `Yubico.YubiKit.Oath` for those.

> ## Beta - not for production
>
> Use this beta for evaluation and feedback only. Public interfaces and behavior may change before
> the stable release. YubiKit for .NET has **not yet completed Yubico's formal security audit**.
> Yubico makes no security guarantees until the audit is complete.

## Installation

```bash
dotnet add package Yubico.YubiKit.YubiOtp --prerelease
```

`Yubico.YubiKit.Core` is installed transitively.

## Documentation

- [YubiOTP module documentation](https://github.com/Yubico/Yubico.NET.SDK/blob/yubikit/src/YubiOtp/README.md): requirements, getting started, common operations, constraints, and security notes.
- [YubiKit for .NET on GitHub](https://github.com/Yubico/Yubico.NET.SDK/tree/yubikit): all modules, building from source, and release notes.
