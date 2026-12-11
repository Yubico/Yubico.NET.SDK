# OTP: Challenge-response

A challenge-response slot types nothing. Instead, a program sends it a challenge, and the YubiKey answers with a
value calculated from the challenge and a secret key that never leaves the slot. This matters to you when your
program needs proof that a particular YubiKey is present, or a secret that only that YubiKey can reproduce, such
as the key that unlocks a local password database. Unlike the configurations that type, it needs your program on
the computer, and it can work without a network. This page explains the two algorithms, how challenges are
padded, touch, and which interface to use.

## The two algorithms

| | HMAC-SHA1 | Yubico OTP |
| --- | --- | --- |
| Slot configuration | `HmacSha1SlotConfiguration`, with a 20-byte key | `YubicoOtpChallengeResponseSlotConfiguration`, with a 16-byte AES key |
| Challenge | 0 to 64 bytes | Exactly 6 bytes |
| Response | 20 bytes: HMAC-SHA1 (RFC 2104) of the challenge | 16 bytes: a Yubico OTP block, encrypted with the AES key |
| Same challenge, same response? | Yes | No: the block also holds counters and a random number |
| How the verifier checks it | Calculates the same HMAC with its copy of the key and compares | Decrypts the block, checks that its first 6 bytes are the challenge, checks the CRC, and applies its own rules for counters and replay |
| SDK call | `CalculateHmacSha1Async` | `CalculateYubicoOtpAsync` |

HMAC-SHA1 is what most software expects, and it suits both uses. A verifier that holds the key checks responses
to fresh random challenges. A program that works offline can instead keep a challenge and use the response as key
material: the same YubiKey always gives the same response, and nobody can compute it without the YubiKey. The
Yubico OTP variant suits verifiers that already decrypt Yubico OTPs. The SDK configures it with a private ID of
zero bytes, so the first six bytes of the decrypted block are the challenge itself.

Either way, the SDK only calculates. It does not verify a response, decrypt a block or keep track of replays;
that is the verifier's job. This synchronous fragment returns `true` if the HMAC-SHA1 response matches. Supply the
slot's 20-byte `hmacKey`, the `challenge` the verifier sent and the `response` it received as `ReadOnlySpan<byte>`
values. Use a challenge of 1 to 63 bytes in short-challenge mode or exactly 64 bytes in fixed mode. The verifier
owns all three buffers and clears them after use.

```csharp
using System.Security.Cryptography;

Span<byte> expected = stackalloc byte[20];
try
{
    HMACSHA1.HashData(hmacKey, challenge, expected);
    bool isGenuine = CryptographicOperations.FixedTimeEquals(expected, response);
    return isGenuine;
}
finally
{
    CryptographicOperations.ZeroMemory(expected);
}
```

## Challenge length

The YubiKey always receives a 64-byte HMAC-SHA1 challenge, so the SDK pads a shorter one. It fills the rest with a
byte that differs from the challenge's last byte: `0x01` when the challenge ends in `0x00`, otherwise `0x00`. That
is the padding yubikey-manager uses, so slots and verifiers set up with either tool give the same responses.

What the YubiKey then hashes depends on how the slot was programmed:

- **Short-challenge mode**, the SDK's default, treats the last of the 64 bytes as a marker and removes it with the
  run of equal bytes before it. A challenge of 1 to 63 bytes is hashed exactly as given. A 64-byte challenge loses
  at least its last byte, and an empty challenge is hashed as the single byte `0x00`.
- **Fixed mode**, selected with `UseShortChallenge(false)`, hashes all 64 bytes as sent. Pass exactly 64 bytes,
  padded the way your verifier expects.

The session does not know which mode a slot uses, so agree on one challenge length with your verifier and keep to
it. In short-challenge mode, use 1 to 63 bytes. A challenge and its padded 64-byte form send the same bytes to the
YubiKey and get the same response, so two different-looking challenges can collide; a fixed length avoids that.

## Touch

`RequireTouch()` makes the slot wait for a touch, of any length, before it answers. A program then cannot get
responses silently, which is what makes the response proof that a person is present. The setting is fixed when
the slot is programmed, and the YubiKey does not report it, so your program has to know it from the record it
kept when it programmed the slot.

Over the OTP keyboard interface, the YubiKey tells the SDK when it starts waiting, and the SDK calls your
`IUserPresencePrompt` at that moment. Over the smart card interface the YubiKey says nothing, and no prompt is
called; show your own message before you send the challenge. [Calculate a
challenge-response](calculate-challenge-response.md) shows both.

## Which interface

Over USB, send challenges through the OTP keyboard interface, `ConnectionType.HidOtp`. Only there can the SDK
report a touch, and not every YubiKey answers challenges over its smart card interface. The session's default is
the smart card interface when the YubiKey offers one, so select the keyboard interface explicitly.

Over NFC, only the smart card interface exists. Not every YubiKey answers challenges over its smart card
interface, so test the YubiKeys and readers you support. An NFC tap itself never triggers a challenge-response
slot; only a program can.

## Related

- [Program a challenge-response slot](program-challenge-response.md).
- [Calculate a challenge-response](calculate-challenge-response.md).
- [Yubico.YubiKit.YubiOtp README: calculate an HMAC-SHA1 response](../../../../src/YubiOtp/README.md#calculate-an-hmac-sha1-response):
  the padding rules in full.
- [Migrating from v1: HMAC-SHA1 challenge-response](../../../migration/v1-to-v2.md#yubiotp-hmac-sha1-challenge-response).
