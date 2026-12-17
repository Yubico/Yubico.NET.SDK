# OpenPGP: Reset the OpenPGP application

Resetting the OpenPGP application deletes its keys and returns it to its factory state. It is the only way back
when the Admin PIN is blocked, and it is how you prepare a YubiKey for a new owner or start provisioning again
after a mistake. This page builds a program that resets the application after explicit confirmation and shows
the result.

## Before you start

You need:

- The `Yubico.YubiKit.OpenPgp` package, as described in the [OpenPGP overview](overview.md#what-you-need).
- A YubiKey with firmware 5.0 or later.
- No credential. Anyone holding the YubiKey can reset the OpenPGP application.
- Certainty that no key on it is still needed. Keys generated on the YubiKey exist nowhere else, and anything
  encrypted to the Decryption key can no longer be decrypted once it is gone.

## What a reset does

The OpenPGP card accepts its reset commands only once the User PIN and the Admin PIN are both blocked. `ResetAsync`
therefore blocks both first, by trying wrong values until their attempt counters reach zero, then checks that they
are blocked, and then sends the two commands that wipe and reactivate the application.

| Erased or restored | Kept |
| --- | --- |
| The keys in the Signature, Decryption and Authentication slots, with their certificates, fingerprints and creation times | The attestation key and its certificate |
| The User PIN, back to `123456`, and the Admin PIN, back to `12345678` | A fixed touch policy on the attestation slot |
| The Reset Code | Every other application on the YubiKey: PIV, FIDO2, OATH and the rest |
| The touch policies of the three ordinary slots, including fixed ones | |

After a successful reset, the same session reads the application's state again and stays usable, with nothing
verified. If you opened the session over a secure channel, it sets the channel up again with the parameters you
supplied, so keep those alive until you dispose the session.

If you use a [KDF](kdf.md), check it after the reset with `GetKdfAsync` and set it up again before you provision
keys.

## The complete program

This `Program.cs` asks the person to confirm by typing the card's serial number. After resetting OpenPGP, it
reads the application data again to show the new PIN attempt counters and key status.

```csharp
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.OpenPgp;

var device = await YubiKeyManager.FindFirstAsync(
    interfaces: ConnectionType.SmartCard);
await using var session = await device.CreateOpenPgpSessionAsync();

var before = await session.GetApplicationRelatedDataAsync();
int serial = before.Aid.Serial;

Console.WriteLine($"Resetting OpenPGP on card {serial} deletes its keys.");
Console.Write("Type the serial number to confirm: ");
if (Console.ReadLine()?.Trim() != serial.ToString())
    return;

await session.ResetAsync();

var after = await session.GetApplicationRelatedDataAsync();
var pins = after.Discretionary.PwStatus;

Console.WriteLine($"User PIN attempts: {pins.AttemptsUser}");
Console.WriteLine($"Admin PIN attempts: {pins.AttemptsAdmin}");

foreach (var (slot, status) in after.Discretionary.KeyInformation)
    Console.WriteLine($"{slot}: {status}");
```

## What the program leaves to you

**Who may reset.** Nothing on the YubiKey stops a reset, so your application is the only safeguard. Ask for
confirmation that is hard to give by accident and names the YubiKey, and never reset as an automatic response to
an error.

**What happens next.** After a reset, the PINs are the public factory values. Provision the application before the
YubiKey leaves your control: set up the KDF if you use one, change both PINs, set a Reset Code if you use one, then
create keys.

**When to stop and look.** `ResetAsync` sends many commands. If it fails or is canceled before the wipe, the PINs
may already be blocked without the reset having happened, and the application is unusable until a reset
succeeds. Read the counters with `GetPinStatusAsync` and call `ResetAsync` again when you are sure that is still
the intent.

## When it fails

| Situation | What your code sees | What to do |
| --- | --- | --- |
| The PINs could not be confirmed as blocked | `InvalidOperationException`; the reset was not attempted. Some attempts may be used up. | Read the counters, then decide whether to call `ResetAsync` again. |
| The reset is canceled while the PINs are being blocked | `OperationCanceledException`. Some attempts may be used up. | Read the counters, then decide whether to call `ResetAsync` again. |
| The YubiKey refuses one of the reset commands | `ApduException`. The PINs are blocked. | Call `ResetAsync` again in a new session. |
| The reset succeeded but the session could not refresh itself | `InvalidOperationException` saying the reset succeeded but the session ended. | Dispose the session, open a new one, and check the state. |

## Related

- [PINs and Reset Code](pins-and-reset-code.md#recovering-access): the recovery paths that avoid a reset.
- [OpenPGP package README](../../../../src/OpenPgp/README.md#reset-an-application-deliberately).
- [OpenPgpTool example](../../../../src/OpenPgp/examples/OpenPgpTool/README.md): `reset`, with confirmation.
