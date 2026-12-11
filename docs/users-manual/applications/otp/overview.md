# OTP overview

Touch a YubiKey that sits in a USB port and it types a one-time password into whatever has focus, as if it were
a keyboard. That is the OTP application. It has two *slots*, each holding one configuration that decides what
the YubiKey produces: a Yubico OTP, a HOTP code, a fixed password, or, for slots that a program queries instead
of a person touching them, the answer to a challenge. This section explains what each configuration is for and
how to program, use and manage the slots with the SDK.

Use the OTP application when a person should get a password by touching the YubiKey, with no software of yours
on the computer, or when your program needs a keyed response from the YubiKey, for example to unlock local data.
For TOTP codes and for more than two accounts, use the [OATH application](../oath/overview.md) instead: it
holds up to 64 accounts and calculates codes for an authenticator program. The OTP slots and the OATH accounts
are separate: resetting the OATH application leaves the slots alone.

## The two slots

A short touch, of about one to two and a half seconds, activates slot 1. A long touch, of about three to five
seconds, activates slot 2. Each slot holds one configuration, and the two share nothing. Over NFC, the YubiKey
can hand a phone or reader one slot's output as an NFC tag. [Slots](slots.md) explains activation, the status
the SDK reports, and access codes in detail.

A new YubiKey comes with slot 1 programmed with a Yubico OTP credential registered with Yubico's validation
service, YubiCloud, and with slot 2 empty. Its NFC tag reads out slot 1. Reprogramming slot 1 replaces that
credential for good: its secrets cannot be read out or restored.

## What a slot can hold

| Configuration | What the YubiKey does | When to use it | SDK type |
| --- | --- | --- | --- |
| [Yubico OTP](yubico-otp.md) | Types a 44-character one-time password, encrypted with a key that only the YubiKey and the validation service know. | Sign-in to services that verify Yubico OTPs, through YubiCloud or their own server. | `YubiOtpSlotConfiguration` |
| [HOTP](hotp.md) | Types a six- or eight-digit counter-based code (RFC 4226). | A service or system that accepts HOTP codes and needs them typed on touch. | `HotpSlotConfiguration` |
| [Static password](static-password.md) | Types the same password every time. | Legacy systems that accept only a password. | `StaticPasswordSlotConfiguration` |
| [Challenge-response](challenge-response.md) | Answers a challenge from a program with an HMAC-SHA1 value or an encrypted Yubico OTP block. Types nothing. | Your program needs proof that the YubiKey is present, or a key derived from it. | `HmacSha1SlotConfiguration`, `YubicoOtpChallengeResponseSlotConfiguration` |

The SDK also has `StaticTicketSlotConfiguration`, which makes the YubiKey type a fixed Yubico-format ticket
instead of a changing one-time password. Few systems need it.

On a YubiKey with NFC, the [NFC tag](ndef.md) can read out a Yubico OTP or HOTP slot as a URI or as text.

## What you need

- .NET 10 and the `Yubico.YubiKit.YubiOtp` package, which brings `Yubico.YubiKit.Core` with it:

  ```bash
  dotnet add package Yubico.YubiKit.YubiOtp --prerelease
  ```

- A YubiKey with firmware 5.0 or later and the OTP application enabled over the interface you use.
- One of two interfaces. Over USB, the YubiKey offers its smart card interface and its OTP keyboard interface;
  over NFC, only the smart card interface. [USB and NFC interfaces](../../yubikey-reference/transports.md)
  explains them. On Linux, the keyboard interface often needs a udev rule before the SDK may open it; see
  [Running on Linux](../../getting-started/running-on-linux.md).
- The slot's access code, if someone protected the slot with one.

## The session

Every task in this section goes through a `YubiOtpSession`, which `device.CreateYubiOtpSessionAsync()` opens. It
uses the smart card interface when the YubiKey offers one, and the OTP keyboard interface otherwise. To choose,
set `SessionCreationOptions.PreferredConnectionType` to `ConnectionType.SmartCard` or `ConnectionType.HidOtp`.
The session does not fall back to the other interface when the one it chose fails to open.

Programming and reading slots works over either interface. For challenge-response over USB, choose the OTP
keyboard interface explicitly: not every YubiKey answers challenges over its smart card interface, and only the
keyboard interface tells the SDK when the YubiKey waits for a touch.
[Calculate a challenge-response](calculate-challenge-response.md) shows how.

The session owns the connection it opened and closes it when you dispose it, so create it with `await using`.
[Sessions and connections](../../sdk-programming-guide/sessions-and-connections.md) explains the general rules.
For a single task, the extensions `GetConfigStateAsync`, `PutConfigurationAsync` and `CalculateHmacSha1Async` on
`IYubiKey` open a session, do the work and dispose it in one call.

## Reading order

1. [Slots](slots.md): activation, slot status and access codes.
2. [Yubico OTP](yubico-otp.md), then [Program a Yubico OTP slot](program-yubico-otp.md).
3. [HOTP](hotp.md): the concept and how to program it.
4. [Static passwords](static-password.md): the concept and how to program one.
5. [Challenge-response](challenge-response.md), then
   [Program a challenge-response slot](program-challenge-response.md) and
   [Calculate a challenge-response](calculate-challenge-response.md).
6. [NFC output (NDEF)](ndef.md): what an NFC tap reads, and how to configure it.
7. [Manage slots](manage-slots.md): read status, update settings, set and remove access codes, swap and
   delete.

## Related

- [Yubico.YubiKit.YubiOtp README](../../../../src/YubiOtp/README.md): the package reference.
- [OtpTool](../../../../src/YubiOtp/examples/OtpTool/README.md): a command-line example that programs, swaps,
  deletes and queries the slots.
- [Text encodings: ModHex](../../support/text-encodings.md#modhex-for-yubico-otp): why OTPs use sixteen letters.
- [Migrating from v1: YubiOTP](../../../migration/v1-to-v2.md#yubiotp-hmac-sha1-challenge-response).
