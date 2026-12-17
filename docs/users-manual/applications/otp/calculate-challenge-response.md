# OTP: Calculate a challenge-response

This page builds a console program that sends an HMAC-SHA1 challenge to slot 2 and receives the YubiKey's
20-byte response, telling the person when to touch the YubiKey. It chooses the interface that gives the best
result for how the YubiKey is connected. Read [Challenge-response](challenge-response.md) first for how the
YubiKey pads and hashes challenges.

## Before you start

You need:

- .NET 10 and the `Yubico.YubiKit.YubiOtp` package, installed as in the [OTP overview](overview.md#what-you-need).
- A YubiKey with firmware 5.0 or later and the OTP application enabled, with slot 2 programmed for HMAC-SHA1
  challenge-response, as in [Program a challenge-response slot](program-challenge-response.md).
- To know whether the slot requires touch and which challenge mode it uses. The YubiKey does not report either.
- Over USB, access to the OTP keyboard interface. On Linux that usually means a udev rule; see
  [Running on Linux](../../getting-started/running-on-linux.md).

## What the YubiKey does

`CalculateHmacSha1Async` pads the challenge to 64 bytes and sends it to the slot. If the slot requires touch, the
YubiKey waits for one. Then it returns the HMAC-SHA1 of the challenge under the slot's key.

What your program learns while the YubiKey waits depends on the interface:

| Interface | Touch notification | When nobody touches |
| --- | --- | --- |
| OTP keyboard (`ConnectionType.HidOtp`), over USB | Your `IUserPresencePrompt` is called once the YubiKey reports that it is waiting, with the slot's name in `context.Scope`. | The SDK stops waiting after about 14 seconds and throws `TimeoutException`; your prompt's `OnUserPresenceResolvedAsync` receives `UserPresenceOutcome.TimedOut`. |
| Smart card (`ConnectionType.SmartCard`), over USB or NFC | None. The SDK cannot tell that the YubiKey is waiting. | The call fails. |

So the program uses the keyboard interface whenever the YubiKey offers one, and shows its own touch message
otherwise. Over NFC, a YubiKey held on the reader treats its presence there as the touch during the first 15
seconds of the operation, so the person does not need to do anything more.

## The complete program

For a single response, call `CalculateHmacSha1Async` on the device. The extension opens and disposes the session.
This `Program.cs` explicitly prefers OTP HID so it can report a live touch request when that interface is available.

```csharp
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Sessions;
using Yubico.YubiKit.YubiOtp;

var device = await YubiKeyManager.FindFirstAsync(
    interfaces: ConnectionType.HidOtp | ConnectionType.SmartCard);

var transport = device.ResolvePreferredConnection(
    ConnectionType.HidOtp, ConnectionType.SmartCard);

var options = new SessionCreationOptions
{
    PreferredConnectionType = transport,
    UserPresencePrompt = new TouchPrompt()
};

if (transport == ConnectionType.SmartCard)
    Console.WriteLine("If slot 2 requires touch, touch the YubiKey now.");

byte[] challenge = RandomNumberGenerator.GetBytes(32);
Memory<byte> response = default;

try
{
    response = await device.CalculateHmacSha1Async(Slot.Two, challenge, options);
    Console.WriteLine($"Received a {response.Length}-byte response.");
}
finally
{
    CryptographicOperations.ZeroMemory(challenge);
    CryptographicOperations.ZeroMemory(response.Span);
}

sealed class TouchPrompt : IUserPresencePrompt
{
    public ValueTask OnUserPresenceRequestedAsync(
        UserPresenceContext context, CancellationToken ct)
    {
        Console.WriteLine("Touch your YubiKey to answer the challenge.");
        return ValueTask.CompletedTask;
    }
}
```

## What the program leaves to you

**Where the challenge comes from.** For verification, the verifier creates a fresh random challenge for each
attempt and checks the response against its copy of the key; a challenge that repeats lets an old response be
replayed. For key material, your program keeps one challenge with the data it protects and sends the same one
each time. Either way, keep to the length your slot's challenge mode expects.

**What happens to the response.** The response belongs to you, in memory the SDK will not touch again. If it
proves presence, send it to the verifier and clear it. If it is key material, it is as sensitive as the data it
unlocks: never log it, and clear it as soon as you have used it, as the program does in `finally`.

**The touch message.** The SDK calls your prompt only over the keyboard interface. Return from it straight away;
the YubiKey, not your callback, waits for the touch. To take the message down afterwards, also implement
`OnUserPresenceResolvedAsync`.
[Asking the user for PINs, keys and touch](../../sdk-programming-guide/user-prompts.md#writing-a-touch-prompt)
covers prompts in general.

## Calculate several responses on one session

For several challenges, open one `YubiOtpSession session` as in
[Program a Yubico OTP slot](program-yubico-otp.md#the-complete-program). Pass the options from the program above
to `CreateYubiOtpSessionAsync` to choose the interface and prompt. For each response, supply a fresh 1- to 63-byte
`ReadOnlyMemory<byte> challenge`, your `Action<ReadOnlySpan<byte>> verifyResponse` and a cancellation token `ct`.
You own the session and clear each challenge after use.

```csharp
using System.Security.Cryptography;
using Yubico.YubiKit.YubiOtp;

Memory<byte> response = await session.CalculateHmacSha1Async(
    Slot.Two, challenge, ct);

try
{
    verifyResponse(response.Span);
}
finally
{
    CryptographicOperations.ZeroMemory(response.Span);
}
```

For a Yubico OTP challenge-response slot, call `session.CalculateYubicoOtpAsync(slot, challenge, cancellationToken)`
with a challenge of exactly 6 bytes. It returns the 16-byte encrypted block as `ReadOnlyMemory<byte>`, which you
own; your verifier decrypts and checks it.

## When it fails

| Situation | What your code sees | What to do |
| --- | --- | --- |
| The challenge is longer than 64 bytes, or a Yubico OTP challenge is not 6 bytes | `ArgumentException`, before anything is sent. | Fix the challenge length. |
| Nobody touches the YubiKey, over the keyboard interface | `TimeoutException` after about 14 seconds; the prompt's outcome is `UserPresenceOutcome.TimedOut`. | Ask the person to try again. |
| Nobody touches the YubiKey, over the smart card interface | The call fails, and no prompt was called. | Show your own touch message before the call, and try again. |
| You cancel while the YubiKey waits for a touch | Over the keyboard interface, the SDK tells the YubiKey to stop waiting and throws `OperationCanceledException`. Over the smart card interface, a command already sent runs to completion. | If cancellation over the keyboard interface fails, dispose the session and open a new one. |
| The slot is empty or holds another configuration | The call fails, or the response does not verify. | Check the slot with `GetConfigState()` and your own records; program it if needed. |
| The response does not match the verifier's | Nothing from the SDK. | Check that both sides use the same key and the same challenge length. |
| The keyboard interface cannot be opened | Opening the session fails; on Linux this is usually a missing udev rule. The SDK does not fall back to the smart card interface. | Fix the permission, or choose the smart card interface explicitly. |

## Related

- [Challenge-response](challenge-response.md): algorithms, padding and touch.
- [Yubico.YubiKit.YubiOtp README: user interaction](../../../../src/YubiOtp/README.md#user-interaction).
- [OtpTool](../../../../src/YubiOtp/examples/OtpTool/README.md): `calculate SLOT CHALLENGE` sends a hex challenge.
- [Migrating from v1: HMAC-SHA1 challenge-response](../../../migration/v1-to-v2.md#yubiotp-hmac-sha1-challenge-response).
