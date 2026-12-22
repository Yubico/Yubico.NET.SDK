# OTP: Slots

The OTP application keeps everything it does in two slots, and every programming call names one of them. This
matters to you before you write anything to a YubiKey: programming a slot erases what was there, the slot's
secrets can never be read back, and the status the YubiKey reports tells you only whether a slot is in use, not
what it holds. A slot can also be locked with an access code, and a forgotten code leaves that slot's
configuration fixed for good. This page explains how slots are activated, what one holds, what the SDK can tell
you about it, and how access codes work.

## Activation

The SDK names the slots `Slot.One` and `Slot.Two`. How a slot is used depends on its configuration:

- **A slot that types**, holding a Yubico OTP, HOTP or static password configuration, is activated by a touch.
  A short touch of about one to two and a half seconds activates slot 1; a long touch of about three to five
  seconds activates slot 2. The YubiKey then types the slot's output through its keyboard interface. Only one
  slot is activated per touch.
- **A challenge-response slot** types nothing. A program sends it a challenge, and the YubiKey answers. The slot
  can require a touch, of any length, before the YubiKey answers.
- **Over NFC**, the YubiKey presents an NFC tag. Reading the tag activates the one slot it points to, and the
  slot's output follows the URI or text that the tag starts with. See [NFC output (NDEF)](ndef.md).

Because slot 1 answers a short touch, it is the one people trigger most easily, sometimes by accident. Put the
configuration people use most in slot 1 and keep slot 2 for the one they use deliberately. On a new YubiKey,
slot 1 holds the factory Yubico OTP credential and slot 2 is empty.

## What a slot holds

A slot holds exactly one configuration, made of three parts:

- **Secrets**: an AES or HMAC key, a private ID, or the password itself. The YubiKey accepts them when the slot
  is programmed and never returns them. To change a secret, program the slot again; to know a secret, keep it
  where you generated it.
- **Settings**: how output is typed, such as whether Enter follows the output, whether a Tab comes before or
  in the middle, and how fast characters are sent; whether a challenge-response needs a touch; and whether the
  settings may be updated later. Settings that affect typing can be changed without the secrets; see
  [Manage slots](manage-slots.md).
- **An access code**, or none. See below.

Programming a slot with `PutConfigurationAsync` replaces all three at once. Nothing is kept from the old
configuration, including its access code, unless you pass it again.

## Slot status

The YubiKey reports a little about each slot, and the session keeps it in a `ConfigState` that `GetConfigState()`
returns:

| Member | What it tells you |
| --- | --- |
| `IsConfigured(slot)` | The slot holds a configuration. |
| `IsTouchTriggered(slot)` | The YubiKey reports that a touch makes the slot type its output, as a Yubico OTP, HOTP or static password slot does. It is not a reading of a challenge-response slot's touch setting. |
| `IsLedInverted()` | The YubiKey's LED is set to behave inversely. |
| `FirmwareVersion` | The firmware version the OTP application reports. |

That is all the YubiKey reveals. It does not report which configuration a slot holds, the slot's settings,
whether a challenge-response slot requires a touch, or whether the slot has an access code. Keep a record of
what your program wrote, in your own storage, if you need to know later.

For a one-time check, call `GetConfigStateAsync` on a discovered `IYubiKey device` with a cancellation token `ct`.
If you already have a session, `session.GetConfigState()` returns its status without opening another connection.
The session reads the status when it opens and updates it after each successful write, so it does not see changes
another program makes in the meantime. See [Program a Yubico OTP slot](program-yubico-otp.md#the-complete-program)
for discovery and session setup.

```csharp
using Yubico.YubiKit.YubiOtp;

var state = await device.GetConfigStateAsync(cancellationToken: ct);

foreach (var slot in Enum.GetValues<Slot>())
{
    Console.WriteLine(
        $"Slot {slot}: programmed {state.IsConfigured(slot)}, " +
        $"types on touch {state.IsTouchTriggered(slot)}");
}
```

## Access codes

An access code is a six-byte value that protects a slot against being changed. Once a slot has one, the
YubiKey refuses to reprogram, update or delete that slot unless the request carries the code. The code does not
protect use: the slot still types its output on touch and still answers challenges. And it does not encrypt
anything sent to the YubiKey. A new YubiKey's slots have no access code.

Every SDK method that writes a slot takes the code in a `currentAccessCode` argument. `PutConfigurationAsync`
and `UpdateConfigurationAsync` also take an `accessCode` argument, which is the code the slot will have after
the write:

| You want to | `currentAccessCode` | `accessCode` |
| --- | --- | --- |
| Write a slot that has no code, and leave it without one | Leave out | Leave out |
| Set a code | Leave out | The new code |
| Keep a code while writing | The current code | The same code |
| Change a code | The current code | The new code |
| Remove a code | The current code | Leave out |

Leaving out `accessCode` removes protection, even when you pass the current code. That is the easiest mistake to
make with access codes: pass the code in both arguments to keep it. Both values must be exactly six bytes or
empty; anything else throws `ArgumentException` before anything is sent. `SwapSlotsAsync` takes no access code.

Treat an access code like an administrator's password. Generate it at random, store it where your provisioning
system can find it, and keep it out of logs. If it is lost, the slot keeps working, but no reset of the OTP
application exists that would let anyone change or delete that slot again.

A slot 1 configuration can also carry `ProtectSlot2`, a different mechanism: it makes the YubiKey refuse to
write slot 2 unless slot 2 is already configured with the same flag. It involves no code.

## Related

- [Manage slots](manage-slots.md): read status, update settings, set and remove access codes, swap and delete.
- [Yubico.YubiKit.YubiOtp README: replace, update, and protect a slot](../../../../src/YubiOtp/README.md#replace-update-and-protect-a-slot).
- [USB and NFC interfaces](../../yubikey-reference/transports.md): the keyboard interface the slots type through.
