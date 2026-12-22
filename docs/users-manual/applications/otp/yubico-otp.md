# OTP: Yubico OTP

A Yubico OTP is the 44-character password a YubiKey types when someone touches it, such as
`ccccccjlkgjlevtdernkbbnrrvhcvdbljgchbgbdbvgk`. Each one is different, and only a validation service that knows
the slot's AES key can tell whether it is genuine. This matters to you if your service accepts Yubico OTPs, or
if your program programs YubiKeys for a service that does: the slot, the validation service and the person's
account all have to agree on the same identity and secrets, and the SDK takes care of only the first. This page
explains what a Yubico OTP contains, how a service checks it, and what to decide before you program a slot.

## What an OTP is made of

A Yubico OTP is written in ModHex, an alphabet of sixteen letters that type the same on nearly every keyboard
layout; [Text encodings](../../support/text-encodings.md#modhex-for-yubico-otp) explains it. It has two parts:

- **The public ID**, the same in every OTP from the slot. It is usually 6 bytes, which makes 12 ModHex
  characters, and can be up to 16 bytes. The service uses it to find the slot's secrets and the account the
  YubiKey belongs to.
- **The encrypted part**, 32 ModHex characters that decode to one 16-byte block, encrypted with the slot's
  128-bit AES key.

Inside the encrypted block, the YubiKey packs these fields:

| Field | Size | Purpose |
| --- | --- | --- |
| Private ID | 6 bytes | A second identifier, known only to the YubiKey and the validation service. A decrypted block with the wrong private ID is rejected. |
| Usage counter | 2 bytes | Counts how often the YubiKey has been powered up and used. It survives power-off. |
| Timestamp | 3 bytes | An 8 Hz timer that starts at a random value at power-up. It measures time between OTPs; it is not a clock. |
| Session counter | 1 byte | Counts OTPs since power-up. |
| Random number | 2 bytes | Makes every block different. |
| Checksum | 2 bytes | A CRC over the other fields, so the service can tell a correct decryption from a wrong key. |

Each slot keeps its own counters. The usage counter runs up to `0x7FFF` and then stops increasing; programming
the slot again starts it over.

## How a service checks an OTP

To check a Yubico OTP, the validation service:

1. Decodes the ModHex and looks up the secrets for the public ID.
2. Decrypts the block with the slot's AES key and checks the checksum.
3. Checks that the private ID matches.
4. Checks that the usage and session counters together are higher than in the last OTP it accepted from this
   public ID, which stops a copied OTP from being used twice, and records them.

The service that asked for the OTP must also check that the public ID belongs to the account signing in.
Without that step, any valid OTP from any YubiKey would do.

The counters are why OTPs must be checked in order. An OTP that was generated but never sent, for instance one
typed into a chat window by an accidental touch, stays valid until the service accepts a later one. To make such
an OTP useless, submit a newer OTP to the service.

## Where OTPs are validated

**YubiCloud** is Yubico's validation service, and it already knows the credential that every YubiKey's slot 1
holds when it leaves the factory. Those public IDs start with `cc`. A service can verify OTPs through YubiCloud
with an API key from Yubico, without storing any secrets itself. You can also upload a credential you programmed
yourself, through Yubico's upload page; its public ID must start with `vv`, which is the byte `0xFF`. Some
services accept only factory credentials, which start with `cc`, and Yubico may revoke `vv` credentials.

**Your own validation server** stores the public ID, private ID and AES key for each slot you program, and keeps
track of the counters. Then you choose the public IDs, and they must be unique within your server.

Either way, the secrets have to reach the validation service, and the SDK's job ends at programming the slot. It
does not upload, register or verify anything.

## Before you program a slot

`YubiOtpSlotConfiguration` takes the three values the slot needs, as raw bytes:

- the public ID, up to 16 bytes. If your service supplies it as ModHex text, use `ModHex.Decode` from
  `Yubico.YubiKit.Core.Utilities` to get the bytes;
- the private ID, exactly 6 bytes;
- the AES key, exactly 16 bytes.

Generate the private ID and the AES key with a cryptographic random number generator, and send them to the
validation service before you clear them. They cannot be read from the YubiKey afterwards. If the service never
receives them, the slot types OTPs that nobody can check.

The configuration also controls how the OTP is typed. By default the YubiKey presses Enter after the OTP, which
submits most sign-in forms. `AppendCr(false)` turns that off; `TabFirst`, `AppendTab1` and `AppendTab2` add Tab
key presses before the OTP, between the public ID and the encrypted part, and after it; `PacingChar10` and
`PacingChar20` slow the typing down for computers that drop keystrokes.

Reprogramming slot 1 of a new YubiKey replaces its factory credential, and the factory credential cannot be
restored. Use slot 2 unless you mean to replace it.

## Related

- [Program a Yubico OTP slot](program-yubico-otp.md): the complete program.
- [Slots](slots.md): activation, status and access codes.
- [NFC output (NDEF)](ndef.md): reading a Yubico OTP over NFC.
- [Yubico OTP documentation](https://developers.yubico.com/OTP/): the protocol and YubiCloud.
