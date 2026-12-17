# What is a YubiKey?

A YubiKey is a small hardware security device that a person plugs into a USB port or holds against an NFC
reader. It stores keys and secrets in hardware and uses them on request: it signs, decrypts, calculates
one-time codes and answers authentication challenges, without ever handing the secrets themselves to the
computer. Read this page if you are about to write software for YubiKeys you have not worked with before. The
rest of the manual assumes you know what an application on a YubiKey is, which interfaces it is reached
through, and why the firmware version matters.

## Applications

A YubiKey runs several applications on one device. Each implements its own standard or protocol and stores its
own credentials. For example, resetting the OATH application leaves the PIV keys in place. Most applications
also have separate PINs or passwords. On the
[YubiKey Bio Multi-protocol Edition](../sdk-programming-guide/yubikey-bio-mpe.md), FIDO2 and PIV share one PIN.
Changing it in either application changes it for both.

| Application | What it does |
| --- | --- |
| FIDO2 | Passkeys and security-key sign-in for websites and applications, following the FIDO2 and WebAuthn standards. YubiKeys also answer the older FIDO U2F protocol. |
| PIV | A smart card that follows the US government Personal Identity Verification standard (FIPS 201): private keys and certificates for signing, decryption and key agreement. |
| OATH | Accounts for authenticator apps. The YubiKey stores the secret for each account and calculates its TOTP (time-based) or HOTP (counter-based) code. |
| OTP | Two programmable slots, each holding one of Yubico OTP, a static password, an OATH-HOTP credential or an HMAC-SHA1 challenge-response secret. When touched, the YubiKey can type the slot's output as keystrokes. |
| OpenPGP | An OpenPGP card: keys for signing, encryption and authentication used by OpenPGP software such as GnuPG. |
| YubiHSM Auth | Credentials that authenticate to a YubiHSM 2 hardware security module, so the long-lived secret for that connection stays in the YubiKey. |
| Security Domain | The keys for Secure Channel Protocol (SCP03 and SCP11), which encrypts and authenticates the commands between your computer and the other smart card applications. |
| Management | Information about the YubiKey itself (serial number, firmware version, form factor) and its configuration, including which applications are enabled. |

Not every YubiKey has every application. The YubiKey 5 Series has all of them; the Security Key Series has
only FIDO; the YubiKey Bio Series reads fingerprints, with the FIDO Edition offering FIDO only and the
Multi-protocol Edition adding PIV. A YubiKey can also be configured to turn applications off, separately for
USB and for NFC, and a disabled application cannot be reached. The Management application reports what a
particular YubiKey supports and what is enabled, so your program does not have to guess from the model.

The [YubiKey applications](../applications/overview.md) section of this manual has one part for each
application.

## Interfaces

Your computer does not talk to "the YubiKey" as a single device. Over USB, a YubiKey appears as up to three
separate devices at once, which the SDK calls interfaces:

- **Smart card (CCID).** The YubiKey presents itself as a smart card reader with a card inserted. The
  operating system's smart card service (PC/SC) carries the commands.
- **FIDO HID.** A human interface device that web browsers and other FIDO software recognize.
- **OTP HID.** A device that looks like a keyboard. This is how the YubiKey types a one-time password into
  whatever has focus.

An interface appears only while at least one application that uses it is enabled over USB. Over NFC, a YubiKey
presents only the smart card interface, through the NFC reader.

Each application is reached through particular interfaces. The SDK chooses one for you when it opens a session,
and you can ask for a specific one:

| Application | Interfaces the SDK uses |
| --- | --- |
| FIDO2 | FIDO HID over USB; smart card over NFC, and over USB on firmware 5.8 and later |
| PIV, OATH, OpenPGP, YubiHSM Auth, Security Domain | Smart card, over USB or NFC |
| OTP | OTP HID or smart card |
| Management | Any of the three |

This is why platform setup matters. On Linux, for example, the smart card interface needs a PC/SC service
installed, and the two HID interfaces need device permissions for your account; without them, the SDK sees
only part of the YubiKey. [Running on Linux](running-on-linux.md) and
[Running on macOS and Windows](running-on-macos-and-windows.md) cover what each operating system needs.

## Form factors

YubiKeys come in several shapes. The YubiKey reports its form factor, and the SDK exposes it as
`DeviceInfo.FormFactor`:

| `FormFactor` value | Shape |
| --- | --- |
| `UsbAKeychain` | USB-A, on a key ring |
| `UsbCKeychain` | USB-C, on a key ring |
| `UsbANano` | USB-A, small enough to stay in the port |
| `UsbCNano` | USB-C, small enough to stay in the port |
| `UsbCLightning` | Two connectors, USB-C and Apple Lightning |
| `UsbABiometricKeychain` | USB-A with a fingerprint sensor |
| `UsbCBiometricKeychain` | USB-C with a fingerprint sensor |
| `Unknown` | The YubiKey did not report a form factor the SDK recognizes |

NFC is not a form factor: a keychain YubiKey may or may not have NFC. `DeviceInfo.NfcSupported` reports whether
it does, and for which applications. To show a person which YubiKey they are holding, use the product name in
`IYubiKey.Name`, such as "YubiKey 5C NFC", rather than building one from these values.

## Firmware

Every YubiKey has a firmware version, such as 5.7.2, set when it is made. The firmware on a YubiKey cannot be
updated, so a YubiKey keeps the features of its firmware for its whole life. A newer feature, such as AES
management keys in PIV or SCP11, is available only on YubiKeys made with firmware that has it.

The SDK works with YubiKeys that have firmware 5.0 or later. Each application and feature can need a later
version; each package README lists its own. Sessions report the version in `FirmwareVersion`, and the SDK checks
it before an operation that needs a later one, so your program does not have to. To hide a menu item the
YubiKey cannot support, check the feature yourself with the session's `IsSupported` method, as
[Overview of the SDK](overview-of-sdk.md#3-call-operations) shows.

## Touch, PINs and fingerprints

Many operations need the person holding the YubiKey to do something. Touching the YubiKey's contact proves that
someone is physically present; whether an operation needs it depends on the application and on how its
credential was set up. A YubiKey Bio can check a fingerprint instead of a PIN for some operations.
[Asking the user for PINs, keys and
touch](../sdk-programming-guide/user-prompts.md) explains how your program and the SDK share that work.

## Related

- [Overview of the SDK](overview-of-sdk.md): how the SDK models YubiKeys, applications and sessions.
- [YubiKey reference](../yubikey-reference/overview.md): the physical interfaces, the command format, and the
  device information a YubiKey reports.
- [Management](../applications/management/overview.md): reading device information and enabling or disabling
  applications.
