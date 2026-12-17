# OTP: Manage slots

Besides programming a slot from scratch, you can read what the YubiKey reports about its slots, change how a slot
types its output without touching its secrets, set or remove a slot's access code, exchange the two slots, and
delete a slot. [Slots](slots.md) explains the status and access codes these tasks rely on.

## Before you start

You need:

- .NET 10 and the `Yubico.YubiKit.YubiOtp` package, installed as in the [OTP overview](overview.md#what-you-need).
- A YubiKey with firmware 5.0 or later and the OTP application enabled.
- The access code of any slot you change, if it has one.
- Certainty that you may lose what the slots hold. Swapping and deleting cannot be undone, and the secrets in a
  deleted slot are gone for good.

## What the YubiKey does

- **Status.** The session reads the slot status when it opens and after each successful write.
  `GetConfigState()` returns it without asking the YubiKey again.
- **Swap.** `SwapSlotsAsync` exchanges the configurations of slot 1 and slot 2, so the short touch now does what
  the long touch did and the other way round. The YubiKey refuses unless both slots are programmed and allow
  updates, and it refuses when a slot has an access code: the method takes none.
- **Delete.** `DeleteSlotAsync` erases one slot's configuration, including its secrets, counters and access
  code. The YubiKey refuses to delete an empty slot, and a protected slot without its code.
- **Update.** `UpdateConfigurationAsync` replaces the slot's typing settings and its access code but keeps its
  secrets and counters. The slot must have been programmed with updates allowed, which is the default.

## Check slot status

For a status check, supply a discovered `IYubiKey device`. For changes, open a `YubiOtpSession session` instead.
See [Program a Yubico OTP slot](program-yubico-otp.md#the-complete-program) for setup. The status, swap and delete
examples each take a cancellation token `ct`.

```csharp
using Yubico.YubiKit.YubiOtp;

var state = await device.GetConfigStateAsync(cancellationToken: ct);

foreach (var slot in Enum.GetValues<Slot>())
    Console.WriteLine($"Slot {slot}: {state.IsConfigured(slot)}");
```

## Swap the slots

Tell the person what each slot holds, using your own records, before asking them to confirm the swap.

```csharp
using Yubico.YubiKit.YubiOtp;

Console.Write("Type SWAP to exchange the two slots: ");
if (Console.ReadLine() == "SWAP")
    await session.SwapSlotsAsync(ct);
```

## Delete a protected slot

This example asks for the six-byte access code as 12 hexadecimal digits. To delete an unprotected slot, call
`session.DeleteSlotAsync(Slot.Two, cancellationToken: ct)` after confirmation instead.

```csharp
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.YubiOtp;

Console.Write("Type DELETE to erase slot 2: ");
if (Console.ReadLine() != "DELETE")
    return;

using var accessCode = new ConsoleCredentialReader().ReadCredential(
    CredentialReaderOptions.ForHexKey(6) with
    {
        Prompt = "Slot access code (hex): "
    },
    ct);

if (accessCode is not null)
    await session.DeleteSlotAsync(Slot.Two, accessCode.Memory, ct);
```

For a status check alone, `device.GetConfigStateAsync()` opens a session, reads the status and disposes the
session in one call.

A provisioning system can look up the access code by the YubiKey's serial number. Clear the code after use.
The console reader's buffer clears itself when disposed.

## Update a slot's settings

An update sends a complete set of typing settings, not a change to one of them. The YubiKey cannot report a slot's
current settings, so every setting you do not turn on is turned off. A new `UpdateConfiguration` starts with only
`SerialApiVisible` and `AllowUpdate` on. A slot programmed with the SDK's defaults also has `AppendCr` and
`FastTrigger` on, so turn those on again unless you mean to remove them. Import `Yubico.YubiKit.YubiOtp` for
both update examples and `System.Security.Cryptography` to clear access codes. This fragment assumes an open `session`,
a slot 2 that types its output and has no access code, and a `cancellationToken`; it keeps Enter after the output
and slows the typing down:

```csharp
using var update = new UpdateConfiguration();
update.AppendCr();
update.FastTrigger();
update.PacingChar10();
await session.UpdateConfigurationAsync(Slot.Two, update, cancellationToken: cancellationToken);
```

The settings an update can change:

| Setting | Effect |
| --- | --- |
| `AppendCr` | Press Enter after the output. |
| `TabFirst`, `AppendTab1`, `AppendTab2` | Press Tab before the output, between a Yubico OTP's public ID and the rest, or after the output. |
| `AppendDelay1`, `AppendDelay2` | Wait half a second at the same two points. |
| `PacingChar10`, `PacingChar20` | Add 10 ms or 20 ms between characters, 30 ms with both, for computers that drop keystrokes. |
| `UseNumericKeypad` | Type digits with the numeric keypad's keys. |
| `SerialApiVisible`, `SerialUsbVisible` | Let programs read the serial number, or show it in the USB descriptor. A change to USB visibility takes effect after the YubiKey is plugged in again. |
| `InvertLed` | Invert the LED's behavior. |
| `AllowUpdate` | Allow later updates. Turning it off makes this the last update the slot accepts; only programming it again undoes that. |

`FastTrigger` is part of the SDK's defaults for slots that type; keep it on as the fragment does.

Use updates for slots that type. The update has no setting for a challenge-response slot's touch requirement or
challenge mode, so change those by programming the slot again with `PutConfigurationAsync`.

## Set, change or remove an access code

The access code travels with every write, so you set, change and remove it with the same update. Pass the current
code, or nothing if there is none, as `currentAccessCode`, and the code the slot should have afterwards, or nothing
to remove protection, as `accessCode`. This fragment assumes an open `session`, a slot 2 that types its output, a
`cancellationToken`, and two arrays you own: `currentCode`, the slot's code today or empty, and `newCode`, the code
to set or empty:

```csharp
try
{
    using var update = new UpdateConfiguration();
    update.AppendCr();
    update.FastTrigger();
    await session.UpdateConfigurationAsync(
        Slot.Two, update, accessCode: newCode, currentAccessCode: currentCode,
        cancellationToken: cancellationToken);
}
finally
{
    CryptographicOperations.ZeroMemory(currentCode);
    CryptographicOperations.ZeroMemory(newCode);
}
```

Because the update also replaces the settings, carry the slot's settings along, as the fragment does with
`AppendCr` and `FastTrigger`. To keep the code while you change only settings, pass it as both arguments; leaving
out `accessCode` removes protection. For a challenge-response slot, set the access code when you program the slot
with `PutConfigurationAsync`, which takes the same two arguments.

## When it fails

| Situation | What your code sees | What to do |
| --- | --- | --- |
| An access code is not 6 bytes | `ArgumentException`, before anything is sent. | Pass exactly 6 bytes, or nothing. |
| The slot has an access code that you did not pass, or passed wrongly | The write fails and the slot is unchanged. Over the smart card interface, the method throws `InvalidOperationException`. | Pass the right code as `currentAccessCode`. |
| The YubiKey refuses a swap, delete or update for another reason: an empty slot, a protected slot during a swap, or a slot programmed without `AllowUpdate` | The write fails and the slots are unchanged. Over the smart card interface, the method throws `InvalidOperationException`. | Check the status and your records. Program the slot again if it no longer accepts updates. |
| Another operation on the session is still running | `InvalidOperationException` straight away. | Await each call before starting the next. |
| Another program is using the YubiKey | `CreateYubiOtpSessionAsync` throws `ConnectionInUseException`. | Close the other program, then try again. |

## Related

- [Slots](slots.md): activation, status and access codes.
- [Yubico.YubiKit.YubiOtp README: swap or erase slot configurations](../../../../src/YubiOtp/README.md#swap-or-erase-slot-configurations).
- [OtpTool](../../../../src/YubiOtp/examples/OtpTool/README.md): `info`, `swap`, `delete SLOT` and `settings SLOT`.
- [Migrating from v1: YubiOTP](../../../migration/v1-to-v2.md#yubiotp).
