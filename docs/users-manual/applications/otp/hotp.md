# OTP: HOTP

A slot can hold a HOTP account (RFC 4226) instead of a Yubico OTP: a touch then makes the YubiKey type a six- or
eight-digit code, such as `154916`, followed by Enter. This matters to you when a system you integrate with
checks HOTP codes and people should get them with a touch, without an authenticator program. For most other uses
the [OATH application](../oath/overview.md) is the better home for HOTP: it holds up to 64 accounts instead of
two, offers TOTP as well, and shows codes in Yubico Authenticator. This page explains how HOTP works in a slot,
then programs one.

## How HOTP works in a slot

A HOTP slot holds a 20-byte secret key and a counter. Each touch increases the counter by one, and the YubiKey
calculates the code from the key and the counter. The system that checks codes keeps its own copy of the key and
its own counter. When a code arrives, it calculates codes for its counter and a few values ahead of it, the
*look-ahead window*, and accepts the code if one matches. It then moves its counter past the matching value.

The two counters drift apart whenever the YubiKey makes a code that never reaches the checking system, such as
one typed by an accidental touch. A few such codes are harmless; the look-ahead window covers them. Once the
YubiKey's counter is further ahead than the window, every code is rejected and the slot has to be programmed and
registered again. How large the window is depends on the system that checks the codes.

A HOTP code stays valid until the checking system accepts a later one. A code that leaks before it is used, for
example because someone touched the YubiKey in the wrong window, can still be used. To make such a code useless,
have the person submit a newer code.

Some settings decide what the slot types:

- **Digits.** Six by default; `Use8Digits()` selects eight. Eight digits make a code a hundred times harder to
  guess, if the checking system accepts them.
- **Starting counter.** The counter starts at 0 unless you pass another value to the constructor: a multiple of
  16, up to 1,048,560. The checking system must start at the same value. If you use a value other than 0, check
  the first codes against the checking system before you rely on it.
- **Token identifier.** `TokenId` adds a fixed identifier of up to 16 bytes in front of the code, typed partly or
  wholly in ModHex, for systems that expect the OATH token identifier format.
- **Typing.** As with any slot that types, Enter follows the code by default; `AppendCr(false)` turns that off.

A HOTP slot can also be read over NFC; see [NFC output (NDEF)](ndef.md).

## Before you start

You need:

- .NET 10 and the `Yubico.YubiKit.YubiOtp` package, installed as in the [OTP overview](overview.md#what-you-need).
- A YubiKey with firmware 5.0 or later and the OTP application enabled.
- A slot you may overwrite. The example uses slot 2 without an access code.
- A way to register the key, the digit count and the starting counter with the checking system. If that system
  issues the key instead, it must be exactly 20 bytes: the slot accepts no other length.

## Program an eight-digit HOTP slot

This fragment takes an open `YubiOtpSession session` and a cancellation token `ct`. See
[Program a Yubico OTP slot](program-yubico-otp.md#the-complete-program) for setup. Supply your own
`RegisterAsync(ReadOnlyMemory<char> key, int digits, int counter, CancellationToken ct)` method to send the
Base32 key and settings to your verifier over a secure channel. The method must finish using the key before
its task completes.

```csharp
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Utilities;
using Yubico.YubiKit.YubiOtp;

const Slot slot = Slot.Two;

if (session.GetConfigState().IsConfigured(slot))
{
    Console.Write("Slot 2 is already programmed. Type REPLACE to overwrite it: ");
    if (Console.ReadLine() != "REPLACE")
        return;
}

byte[] key = new byte[20];
char[] encoded = new char[Base32.GetEncodedLength(key.Length, includePadding: false)];
try
{
    RandomNumberGenerator.Fill(key);
    using var config = new HotpSlotConfiguration(key);
    config.Use8Digits();

    await session.PutConfigurationAsync(slot, config, cancellationToken: ct);

    Base32.Encode(key, encoded, includePadding: false);
    await RegisterAsync(encoded, digits: 8, counter: 0, ct);
}
finally
{
    Array.Clear(encoded);
    CryptographicOperations.ZeroMemory(key);
}
```

## Register the key and choose a slot

**Registering the key.** The 20 bytes in the slot and the 32 Base32 characters sent to the verifier represent
the same key. If the verifier takes raw bytes, send `key` directly and skip the encoding step. If registration
fails after the write, the slot is already programmed.

In `yk` and OtpTool, choose `--key` for hexadecimal input, `--key-base32` for
[Base32](../../support/text-encodings.md#base32-for-oath-secrets) or `--generate` to generate a key. With
`--generate`, add `--show-base32` to display the Base32 value alongside the hexadecimal one. Keep both values
private. JSON output omits generated keys.

**Slot 1 or slot 2.** Slot 1 answers a short touch and is easy to trigger by accident, and every accidental code
moves the counter ahead. Put a HOTP account in slot 2 unless people use it often.

## When it fails

| Situation | What your code sees | What to do |
| --- | --- | --- |
| The key is not 20 bytes, or the starting counter is not a multiple of 16 from 0 to 1,048,560 | The `HotpSlotConfiguration` constructor throws `ArgumentException`. Nothing was sent. | Use a 20-byte key and a valid counter. |
| The slot has an access code that you did not pass, or passed wrongly | The write fails and the slot keeps its old configuration. Over the smart card interface, `PutConfigurationAsync` throws `InvalidOperationException`. | Pass the code as `currentAccessCode`, and again as `accessCode` to keep it. |
| Another program is using the YubiKey | `CreateYubiOtpSessionAsync` throws `ConnectionInUseException`. | Close the other program, then try again. |
| Codes are rejected after working for a while | Nothing from the SDK: the YubiKey's counter has run past the checking system's window. | Program the slot again and register the new key, or use the checking system's resynchronization if it has one. |

## Related

- [OATH overview](../oath/overview.md): HOTP and TOTP accounts for an authenticator program.
- [Slots](slots.md): activation, status and access codes.
- [OtpTool](../../../../src/YubiOtp/examples/OtpTool/README.md): `hotp SLOT` programs a HOTP slot.
