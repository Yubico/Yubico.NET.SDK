# YubiKey applications

A YubiKey runs several independent applications. Each has its own credentials and its own state, and the SDK
has one package for each. Every section below starts with an overview of the application and its session,
explains the concepts you need before you write code, and then walks through tasks with complete samples.

| Application | Package | What it is for |
| --- | --- | --- |
| [Management](management/overview.md) | `Yubico.YubiKit.Management` | Enabling and disabling applications, timeouts and device flags, locking the configuration, and the device-wide reset of the YubiKey Bio Multi-protocol Edition |
| [PIV](piv/overview.md) | `Yubico.YubiKit.Piv` | Smart card keys and certificates: signing, decryption, key agreement and attestation |
| [FIDO2](fido2/overview.md) | `Yubico.YubiKit.WebAuthn` and `Yubico.YubiKit.Ctap2` | Passkeys and security-key sign-in, as a WebAuthn client or by managing the authenticator directly |
| [OATH](oath/overview.md) | `Yubico.YubiKit.Oath` | TOTP and HOTP codes for authenticator apps |
| [OTP](otp/overview.md) | `Yubico.YubiKit.YubiOtp` | The two programmable slots: Yubico OTP, HOTP, static passwords, challenge-response and NFC output |
| [OpenPGP](openpgp/overview.md) | `Yubico.YubiKit.OpenPgp` | OpenPGP card keys for signing, decryption and authentication |
| [Security Domain](security-domain/overview.md) | `Yubico.YubiKit.SecurityDomain` | The keys and certificates behind secure channels (SCP03 and SCP11) |
| [YubiHSM Auth](yubihsm-auth/overview.md) | `Yubico.YubiKit.YubiHsm` | Credentials that authenticate to a YubiHSM 2 |

Two pairs are easy to confuse. FIDO2 and OATH both sign people in, but FIDO2 proves possession of a key to a
relying party while OATH produces codes that the person types. OATH and OTP both produce one-time passwords, but
OATH accounts are many and computed on request, while the two OTP slots each hold one configuration that the
YubiKey types when touched.

What every application has in common (finding a YubiKey, opening and disposing a session, passing secrets,
asking for a touch, secure channels) is in the [SDK programming guide](../sdk-programming-guide/overview.md).
Which applications a particular YubiKey offers, and which are enabled, is in its
[device information](../yubikey-reference/device-information.md).
