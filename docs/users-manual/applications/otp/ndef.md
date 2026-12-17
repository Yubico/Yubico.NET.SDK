# OTP: NFC output (NDEF)

When someone holds a YubiKey with NFC against a phone, the phone typically opens a web page whose address ends in
a fresh one-time password, such as `https://my.yubico.com/yk/#ccccccjlkgjlevtdernkbbnrrvhcvdbljgchbgbdbvgk`. The
YubiKey presents itself as an NFC tag in the NFC Data Exchange Format (NDEF), and the tag's content is a URI or a
piece of text followed by the OTP from one of its slots. This matters to you when people will use the YubiKey
with phones or NFC readers, and when you program a slot that should be readable over NFC. This page explains what
the tag contains, then shows how to configure it.

## What a tap reads

The tag holds one NDEF record, either a URI or text. You configure the start of it; the YubiKey appends the
output of the slot the tag points to, freshly generated for each read:

- **A URI**, such as the address of a page that checks the OTP. A phone usually opens it in a browser. A new
  YubiKey's tag points to slot 1 with the URI `https://my.yubico.com/yk/#`.
- **Text**, such as `Example:`. A phone usually shows it or hands it to an app.

Only configurations that produce text work over NFC:

| Slot holds | What the tag reads |
| --- | --- |
| Yubico OTP | Your URI or text, then the OTP in ModHex. |
| HOTP | Your URI or text, then the code. |
| Static password | Your URI or text, then the password's key codes, which are not text. Unusable. |
| Challenge-response | Your URI or text, and nothing after it. A tap never answers a challenge. |

Reading the tag does not involve the SDK or the YubiKey's smart card interface. It is the phone's or reader's own
NDEF support that reads it, and your service receives the OTP from there, for example in the URI's fragment.

## How the SDK writes the tag

`SetNdefConfigurationAsync(slot, content, ndefType: ...)` points the tag at `slot` and sets the start of the record
to `content`, as `NdefType.Uri` (the default) or `NdefType.Text`. It changes only the tag. The slot's own
configuration stays as it is, so program the slot first with a Yubico OTP or HOTP configuration.

The record has room for a short start, and the limits are in UTF-8 bytes, not characters:

- **URI.** The YubiKey stores common beginnings such as `https://`, `https://www.` or `mailto:` as a single byte,
  and the SDK picks the longest one that matches, ignoring case. Up to 53 bytes may follow it.
- **Text.** Up to 51 bytes. The SDK marks the text as English (`en`) and UTF-8; there is no option for another
  language code.

The SDK does not check that a URI is well formed; your content is used as given. An empty string is a valid
configuration with nothing in front of the OTP. To stop the tag from reading a slot at all, call
`DisableNdefAsync(slot)` instead.

## Before you start

You need:

- .NET 10 and the `Yubico.YubiKit.YubiOtp` package, installed as in the [OTP overview](overview.md#what-you-need).
- A YubiKey with NFC, firmware 5.0 or later, and the OTP application enabled. You can configure the tag over USB
  or over NFC.
- A slot programmed with Yubico OTP or HOTP. This example uses slot 1 without an access code.
- A phone or NFC reader to check the result. The SDK cannot read the tag back.

## Point the NFC tag at a slot

Supply an open `YubiOtpSession session` and a cancellation token `ct`. See
[Program a Yubico OTP slot](program-yubico-otp.md#the-complete-program) for setup. The example uses the factory
URI. To write a text record instead, pass the text as the second argument and add `ndefType: NdefType.Text`.

```csharp
using Yubico.YubiKit.YubiOtp;

const Slot slot = Slot.One;

if (!session.GetConfigState().IsConfigured(slot))
{
    Console.WriteLine("Program slot 1 with Yubico OTP or HOTP first.");
    return;
}

await session.SetNdefConfigurationAsync(
    slot,
    "https://my.yubico.com/yk/#",
    cancellationToken: ct);
```

## Check the slot and the tag

**Which configuration the slot holds.** The status the YubiKey reports says only that a slot is programmed, not
with what. A slot that holds a static password or challenge-response passes the example's check, and the tag
then reads nothing useful. Keep your own record of what each slot holds.

**Checking the result.** The SDK has no method that reads the tag. Hold the YubiKey to a phone or reader with an
NDEF app and confirm that it shows your URI or text followed by an OTP. Do the same after `DisableNdefAsync`.

**Protecting the slot.** If the slot has an access code, pass it as `currentAccessCode`.

## When it fails

| Situation | What your code sees | What to do |
| --- | --- | --- |
| The URI or text is too long | `SetNdefConfigurationAsync` throws `ArgumentException`, before anything is sent. | Shorten it: 53 UTF-8 bytes after the URI prefix, or 51 bytes of text. |
| `content` is `null` | `ArgumentNullException`. | Pass a string; use `DisableNdefAsync` to turn the tag off for the slot. |
| The YubiKey refuses the write | The write fails. Over the smart card interface, `SetNdefConfigurationAsync` throws `InvalidOperationException`. | Check the slot's access code, and that the YubiKey has NFC. |
| A tap reads nothing useful after the URI or text | Nothing from the SDK. | Program the slot with a Yubico OTP or HOTP configuration. |

## Related

- [USB and NFC interfaces](../../yubikey-reference/transports.md#nfc): how the YubiKey behaves over NFC.
- [Yubico OTP](yubico-otp.md): the OTP the tag usually carries.
- [Yubico.YubiKit.YubiOtp README: configure NFC output](../../../../src/YubiOtp/README.md#configure-nfc-output).
- [OtpTool](../../../../src/YubiOtp/examples/OtpTool/README.md): `ndef SLOT` sets or turns off the tag.
