# OTP: Static passwords

A slot can hold a fixed password of up to 38 characters, which the YubiKey types whenever someone touches it. This
matters to you when a system accepts nothing but a password, such as an old application, a disk encryption
prompt before the operating system starts, or a device console, and people should not have to remember or type
a long one. A static password is the weakest thing a slot can hold: whoever touches the YubiKey gets the
password, and once it is typed somewhere it can be copied and replayed forever. Choose a Yubico OTP, HOTP or
challenge-response configuration wherever the system supports one. This page explains how the YubiKey types a
password, then programs one.

## Key codes and keyboard layouts

The YubiKey does not send characters. It acts as a USB keyboard and sends *key codes*, each naming a key
position, and the computer turns them into characters according to its keyboard layout. The key that types `y`
on a US layout types `z` on a German one, and `@` sits on different keys on different layouts. So the slot stores
key codes, not text, and the SDK has to know the layout of the computers the password will be typed on to choose
them.

`StaticPasswordSlotConfiguration` takes the password and a `KeyboardLayout` and stores the key codes that type
that password on a computer set to that layout. On a computer with a different layout, the same key codes type a
different password, and the system rejects it. The SDK offers layouts for US and UK English, German, French,
Italian, Spanish (US) and Swedish, plus `KeyboardLayout.ModHex`.

`KeyboardLayout.ModHex` supports the sixteen [ModHex letters](../../support/text-encodings.md#modhex-for-yubico-otp)
in both cases. The lowercase letters sit in the same place on most Latin-alphabet keyboards. OtpTool and the
example below generate passwords from those sixteen lowercase letters. Each letter carries four random bits,
so a 38-character password carries 152 bits. The `yk` tool generates passwords from the selected keyboard
layout, which can include uppercase letters. Those require Shift, so test a mixed-case password on the
computers that will receive it.

Static passwords work only over USB. Over NFC, the YubiKey hands out its output as text, and key codes are not
text, so a static password slot read over NFC yields nothing usable.

## Before you start

You need:

- .NET 10 and the `Yubico.YubiKit.YubiOtp` package, installed as in the [OTP overview](overview.md#what-you-need).
- A YubiKey with firmware 5.0 or later and the OTP application enabled.
- A slot you may overwrite. The examples use slot 2 without an access code.

## Generate a random static password

This fragment takes an open `YubiOtpSession session` and a cancellation token `ct`. See
[Program a Yubico OTP slot](program-yubico-otp.md#the-complete-program) for setup. It encodes 19 random bytes as
38 ModHex letters without creating a `string`. To set the password, select the system's "new
password" field and touch the YubiKey. The slot types the password without pressing Enter.

```csharp
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Transports.Hid.Keyboard;
using Yubico.YubiKit.Core.Utilities;
using Yubico.YubiKit.YubiOtp;

const Slot slot = Slot.Two;

if (session.GetConfigState().IsConfigured(slot))
{
    Console.Write("Slot 2 is already programmed. Type REPLACE to overwrite it: ");
    if (Console.ReadLine() != "REPLACE")
        return;
}

var keyboard = HidCodeTranslator.GetInstance(KeyboardLayout.ModHex);
char[] password = new char[38];
byte[] random = RandomNumberGenerator.GetBytes(password.Length / 2);
byte[] scanCodes = [];

try
{
    ModHex.Encode(random, password);
    scanCodes = keyboard.GetHidCodes(password);

    using var config = new StaticPasswordSlotConfiguration(scanCodes);
    config.AppendCr(false);

    await session.PutConfigurationAsync(slot, config, cancellationToken: ct);
}
finally
{
    CryptographicOperations.ZeroMemory(random);
    Array.Clear(password);
    CryptographicOperations.ZeroMemory(scanCodes);
}
```

## A password you choose

When the password must be one a person knows, pass it as text with the layout of the computers that will
receive it. Use the same imports and open `YubiOtpSession session` as above, with a `CancellationToken` named
`cancellationToken`. Check that you may replace slot 2 first:

```csharp
using var config = new StaticPasswordSlotConfiguration("Correct-Horse-1", KeyboardLayout.en_US);
await session.PutConfigurationAsync(Slot.Two, config, cancellationToken: cancellationToken);
```

The constructor throws `ArgumentOutOfRangeException` for a character the layout cannot type, and
`ArgumentException` for an empty password or one longer than 38 characters, before anything is sent. A `string`
cannot be cleared, so the password stays in memory until the garbage collector reuses it. When that matters,
translate the characters into a `byte[]` of key codes with `HidCodeTranslator`, as the first example does, and pass that
instead.

## Using the password

**Enter or not.** Slots that type press Enter after their output by default. The first example turns that off because
a password field for a new password usually needs the password twice. For signing in, Enter submits the form;
choose per use.

**Where the password is typed.** The YubiKey types into whatever has focus when someone touches it, including a
chat window or a search box. Tell people to touch the YubiKey only when the password field is selected.

**Changing the password later.** The old password cannot be read from the YubiKey, so change it in this order: at
the system's "change password" form, touch the YubiKey to type the old password into the "current password"
field, program the slot with the new password, then touch the YubiKey again in the "new password" fields.

## When it fails

| Situation | What your code sees | What to do |
| --- | --- | --- |
| A character cannot be typed on the chosen layout | `ArgumentOutOfRangeException` from the constructor. Nothing was sent. | Remove the character, or choose the layout the receiving computers use. |
| The password is empty or longer than 38 characters | `ArgumentException` from the constructor. | Use 1 to 38 characters. |
| The slot has an access code that you did not pass, or passed wrongly | The write fails and the slot keeps its old configuration. Over the smart card interface, `PutConfigurationAsync` throws `InvalidOperationException`. | Pass the code as `currentAccessCode`, and again as `accessCode` to keep it. |
| The typed password differs from the one programmed | Nothing from the SDK: the computer's layout differs from the one you chose. | Program the slot with the receiving computer's layout, or use ModHex letters only. |

## Related

- [Text encodings: ModHex](../../support/text-encodings.md#modhex-for-yubico-otp).
- [Slots](slots.md): activation, status and access codes.
- [Yubico.YubiKit.YubiOtp README: program a static password](../../../../src/YubiOtp/README.md#program-a-static-password).
- [OtpTool](../../../../src/YubiOtp/examples/OtpTool/README.md): `static SLOT` programs a typed or generated
  password.
