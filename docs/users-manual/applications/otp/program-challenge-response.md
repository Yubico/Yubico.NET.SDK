# OTP: Program a challenge-response slot

This page shows how to program slot 2 for HMAC-SHA1 challenge-response with a new random key and a touch
requirement for every response. It also shows the Yubico OTP variant. Read
[Challenge-response](challenge-response.md) first for what the two algorithms do and how challenges are padded.

## Before you start

You need:

- .NET 10 and the `Yubico.YubiKit.YubiOtp` package, installed as in the [OTP overview](overview.md#what-you-need).
- A YubiKey with firmware 5.0 or later and the OTP application enabled.
- A slot you may overwrite. Both examples use slot 2 without an access code.
- A verifier that will hold the key, unless your program uses the response only as key material of its own.

## What the YubiKey does

`PutConfigurationAsync` writes the key and the slot's settings in one step and replaces whatever the slot held.
The slot then answers challenges sent with `CalculateHmacSha1Async` and types nothing when touched. Two settings
are fixed at this point and cannot be read back later:

- **Touch.** `RequireTouch()` makes the YubiKey wait for a touch before each response. It is off by default.
- **Challenge mode.** Short-challenge mode is on by default, so challenges of 1 to 63 bytes are hashed as given.
  `UseShortChallenge(false)` selects fixed 64-byte challenges. Choose the mode your verifier expects.

Programming works over either the smart card or OTP keyboard interface.

## Program an HMAC-SHA1 slot

Supply an open `YubiOtpSession session` and a cancellation token `ct`. See
[Program a Yubico OTP slot](program-yubico-otp.md#the-complete-program) for setup. Omit `RequireTouch()` to
allow calculation without a touch.

```csharp
using System.Security.Cryptography;
using Yubico.YubiKit.YubiOtp;

const Slot slot = Slot.Two;

if (session.GetConfigState().IsConfigured(slot))
{
    Console.Write("Slot 2 is already programmed. Type REPLACE to overwrite it: ");
    if (Console.ReadLine() != "REPLACE")
        return;
}

byte[] key = RandomNumberGenerator.GetBytes(20);
try
{
    using var config = new HmacSha1SlotConfiguration(key);
    config.RequireTouch();

    await session.PutConfigurationAsync(slot, config, cancellationToken: ct);

    // Store the key with your verifier before clearing it.
}
finally
{
    CryptographicOperations.ZeroMemory(key);
}
```

## Store the key and protect the slot

**Where the key goes.** For a verifier, send the key where the comment is, over a secure channel, and record
with it whether the slot requires touch and which challenge mode it uses; nothing can read those from the YubiKey
later. If your program uses the response as key material and never verifies it, it does not need the key at all,
and the YubiKey becomes the only place it exists. Then a lost or reset YubiKey means lost data, so plan a second
YubiKey programmed with the same key, generated once and written to both before you clear it.

**Protecting the slot.** Anyone who can write to the slot can replace the key. Pass a six-byte `accessCode` to
`PutConfigurationAsync` to stop that, and store the code; [Slots](slots.md#access-codes) explains the arguments.
The access code does not protect the responses: any program on the computer can still send challenges.

## Program the Yubico OTP variant

`YubicoOtpChallengeResponseSlotConfiguration` takes a 16-byte AES key instead and answers 6-byte challenges with an
encrypted Yubico OTP block. Use the same imports and open `YubiOtpSession session` as above, with a
`CancellationToken` named `cancellationToken`. Confirm that you may replace slot 2 before writing:

```csharp
byte[] aesKey = RandomNumberGenerator.GetBytes(16);
try
{
    using var config = new YubicoOtpChallengeResponseSlotConfiguration(aesKey);
    config.RequireTouch();
    await session.PutConfigurationAsync(Slot.Two, config, cancellationToken: cancellationToken);
    // Store aesKey with your verifier here.
}
finally
{
    CryptographicOperations.ZeroMemory(aesKey);
}
```

## When it fails

| Situation | What your code sees | What to do |
| --- | --- | --- |
| The key has the wrong length | The configuration's constructor throws `ArgumentException`: HMAC-SHA1 takes exactly 20 bytes, Yubico OTP exactly 16. Nothing was sent. | Fix the key. The SDK never shortens or pads a key. |
| The slot has an access code that you did not pass, or passed wrongly | The write fails and the slot keeps its old configuration. Over the smart card interface, `PutConfigurationAsync` throws `InvalidOperationException`. | Pass the code as `currentAccessCode`, and again as `accessCode` to keep it. |
| Another program is using the YubiKey | `CreateYubiOtpSessionAsync` throws `ConnectionInUseException`. | Close the other program, then try again. |
| Storing the key with the verifier fails | Nothing from the SDK: the slot is already programmed. | Retry while you still hold the key, or program the slot again. |

## Related

- [Calculate a challenge-response](calculate-challenge-response.md): send a challenge to the slot.
- [Yubico.YubiKit.YubiOtp README: program a slot for HMAC-SHA1 challenge-response](../../../../src/YubiOtp/README.md#program-a-slot-for-hmac-sha1-challenge-response).
- [OtpTool](../../../../src/YubiOtp/examples/OtpTool/README.md): `chalresp SLOT` programs a slot this way.
