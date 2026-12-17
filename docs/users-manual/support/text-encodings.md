# Text encodings: Base32 and ModHex

Two YubiKey applications move binary data through text that people type, paste or scan. OATH secrets arrive
as Base32 text, from a QR code or a "can't scan the code?" link. Yubico OTPs and other passwords that the OTP
application types come out as ModHex. This page matters to you when you add an OATH account from a secret
someone typed, or when your service receives a Yubico OTP. It explains why each encoding exists, its alphabet,
and what the SDK provides for it.

## Base32 for OATH secrets

An OATH secret is a random byte string that the service and the authenticator share. A service shows it to
the person as Base32 (RFC 4648): text that survives being read aloud, typed by hand or carried in a URL,
because it uses only letters and digits that are hard to confuse. The alphabet is the
32 characters `A` to `Z` and `2` to `7`, each standing for five bits, so every eight characters carry five
bytes. `=` pads the text to a multiple of eight characters, and many services leave the padding out. Services
also often group the text in blocks of four for readability, as in `JBSW Y3DP EHPK 3PXP`.

Where the secret comes from decides what you call:

- **An `otpauth://` URI**, usually from a QR code, carries the secret in its `secret` parameter.
  `CredentialData.ParseUri` in `Yubico.YubiKit.Oath` decodes it for you, along with the account name, issuer,
  type and digits; [Add, list and delete accounts](../applications/oath/add-accounts.md) shows how.
- **A secret the person typed or pasted** on its own needs decoding first. `Base32.Decode` in
  `Yubico.YubiKit.Core.Utilities` turns the text into bytes, which you then give to a `CredentialData`, as in
  [Add an account from a secret you already decoded](../applications/oath/add-accounts.md#add-an-account-from-a-secret-you-already-decoded).

`Base32.Decode` accepts upper and lower case and literal spaces, with complete padding or none. It throws
`FormatException` for any other character, including tabs and line breaks, for a length no Base32 text can
have, and for padding that is incomplete or in the middle. Empty text decodes to no bytes, which OATH then
rejects. Pasted input can carry a line break or other characters copied along with the secret; remove them
before you decode, or tell the person what to fix when decoding fails.

For a form where someone can correct a typing mistake, use `Base32.TryDecode`. This fragment takes the form's
`char[] typed` and clears it after use. `GetMaxDecodedLength` gives you enough space for any valid input of that
length. Spaces and padding take up characters without producing bytes, so use only the bytes the decoder wrote.

```csharp
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Utilities;

byte[] secret = new byte[Base32.GetMaxDecodedLength(typed.Length)];
try
{
    if (!Base32.TryDecode(typed, secret, out int written) || written == 0)
    {
        Console.WriteLine("Enter a nonempty Base32 secret.");
        return;
    }

    // Use secret.AsMemory(0, written) as the credential's Secret.
}
finally
{
    Array.Clear(typed);
    CryptographicOperations.ZeroMemory(secret);
}
```

If your program generates the secret, `Base32.Encode(data)` returns uppercase text with `=` padding. For an
`otpauth://` URI, pass `includePadding: false`. To keep the secret out of a string, allocate a character buffer
of `Base32.GetEncodedLength(data.Length, includePadding)` characters and call
`Base32.Encode(data, destination, includePadding)` with the same padding choice. It returns the number of
characters written. Clear both the characters and the original bytes after use.

## ModHex for Yubico OTP

When the OTP application types a password, the YubiKey acts as a USB keyboard and sends key codes, not
characters. A key code names a position on the keyboard, and the computer turns it into a character according
to its keyboard layout. The key that types `y` on a US layout types `z` on a German one. A password that
contains such characters arrives garbled on a computer set to a different layout, and the service rejects it.

ModHex (modified hexadecimal) avoids the problem by using only sixteen letters that sit in the same place on
virtually all Latin-alphabet keyboards, one for each hexadecimal digit:

| ModHex | `c` | `b` | `d` | `e` | `f` | `g` | `h` | `i` | `j` | `k` | `l` | `n` | `r` | `t` | `u` | `v` |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Hex | `0` | `1` | `2` | `3` | `4` | `5` | `6` | `7` | `8` | `9` | `a` | `b` | `c` | `d` | `e` | `f` |

Each byte becomes two ModHex characters, high half first. `ModHex.Encode` in `Yubico.YubiKit.Core.Utilities`
returns lowercase text, just as the YubiKey types it. `ModHex.Decode` accepts either case: `cbvv` and `CbVV`
both decode to the bytes `01 FF`. An odd number of characters or a character outside the alphabet, including
a space, causes `FormatException`.

A Yubico OTP is ModHex throughout. It starts with the slot's public ID, which identifies the YubiKey and stays
the same in every OTP, followed by 32 characters of encrypted data that change with each OTP. With the usual
6-byte public ID, the OTP is 44 characters:

```text
ccccgjrgiech drnieuhlfbtivdefiudjdfckjfdhufed
public ID    encrypted part (16 bytes)
```

The service that receives the OTP decodes the ModHex, looks up the AES key by the public ID, and decrypts and
checks the rest. A HOTP slot can also be set to type the first one or two bytes of its token identifier, or
all of it, in ModHex.

### What the SDK provides

`ModHex.GetEncodedLength` gives the number of characters to reserve for encoding, and
`ModHex.GetMaxDecodedLength` gives the maximum number of bytes to reserve for decoding. As with Base32,
`Encode` and `Decode` return the number of characters or bytes written when you supply the destination.

For both codecs, `TryDecode` returns `false` and reports zero bytes written if the text is malformed or the
destination is too small. `Decode` throws `FormatException` or `ArgumentException`, respectively. Both methods
clear the whole destination on either failure and leave any unused space untouched on success. Keep the input
and output separate: overlapping buffers cause `ArgumentException` before either buffer changes.

Use the codec to convert between bytes and text. To control what the YubiKey types, choose the keyboard layout
or slot settings instead:

- **`KeyboardLayout.ModHex`**, in `Yubico.YubiKit.Core.Transports.Hid.Keyboard`, selects a translation table
  that covers the sixteen ModHex letters in both cases, plus line feed and tab. `HidCodeTranslator.GetInstance`
  returns the table for a layout, and its `GetHidCodes` and `GetString` methods translate between characters
  and key codes.
- **Static passwords.** `StaticPasswordSlotConfiguration` in `Yubico.YubiKit.YubiOtp` takes the password and a
  `KeyboardLayout`, and stores the key codes that type that password on a computer set to that layout. A
  password made only of ModHex letters, with `KeyboardLayout.ModHex`, types the same text on virtually every
  Latin-alphabet layout. Upper-case letters need the Shift key, which some layouts and input states treat
  differently, so test the password on the layouts you expect. If the password must contain other characters,
  select the layout of the computers it will be typed on.
- **Yubico OTP slots.** `YubiOtpSlotConfiguration` takes the public ID as raw bytes; the YubiKey types them as
  ModHex. Pass the bytes, not ModHex text. `HotpSlotConfiguration.TokenId` chooses which part of a HOTP token
  identifier the YubiKey types as ModHex.

The SDK programs the slots but does not verify the OTPs they produce: your service, or a validation service
such as YubiCloud, does that.

## Related

- [OATH: Add, list and delete accounts](../applications/oath/add-accounts.md): adding accounts from URIs and
  from decoded bytes.
- [OTP](../applications/otp/overview.md): programming Yubico OTP, HOTP and static password slots.
- [Core README: Encode Base32 text](../../../src/Core/README.md#encode-base32-text) and
  [Encode and decode ModHex text](../../../src/Core/README.md#encode-and-decode-modhex-text): examples of both codecs.
- [USB and NFC interfaces](../yubikey-reference/transports.md): the OTP keyboard interface.
