# Yubico.YubiKit.Ctap2

CTAP2 authenticator support for YubiKey devices: read capabilities, create and assert
credentials, manage the PIN, and drive credential management, biometric enrollment, large blobs, and
authenticator configuration. For the higher-level WebAuthn ceremony API, use `Yubico.YubiKit.WebAuthn`.

Operations depend on the connected authenticator's advertised features, configured state, transport and
authorization; firmware thresholds alone do not qualify support. Biometric APIs currently have known
standard-command wire/schema limitations. Responses are parsed, not RP-server verified; this package
does not complete account registration or sign-in. Experimental previewSign/ARKG helpers are evaluation
conveniences, not ready for production or production cryptographic guidance.

The authenticator retains its FIDO application identity and FIDO2 PIN. CTAPHID is the shared USB
transport; this package supplies CTAP2 operations, not a replacement identity for the transport.

> ## Beta - not for production
>
> Use this beta for evaluation and feedback only. Public interfaces and behavior may change before
> the stable release. YubiKit for .NET has **not yet completed Yubico's formal security audit**.
> Yubico makes no security guarantees until the audit is complete.

## Installation

```bash
dotnet add package Yubico.YubiKit.Ctap2 --prerelease
```

`Yubico.YubiKit.Core` is installed transitively.

## Documentation

- [CTAP2 module documentation](https://github.com/Yubico/Yubico.NET.SDK/blob/yubikit/src/Ctap2/README.md): requirements, getting started, common operations, constraints, and security notes.
- [WebAuthn module documentation](https://github.com/Yubico/Yubico.NET.SDK/blob/yubikit/src/WebAuthn/README.md): the higher-level client built on this package.
- [YubiKit for .NET on GitHub](https://github.com/Yubico/Yubico.NET.SDK/tree/yubikit): all modules, building from source, and release notes.
