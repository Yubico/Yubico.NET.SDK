# PIV: Reset the PIV application

Resetting PIV returns it to the state it left the factory in: every key and certificate you put on the YubiKey is
gone, and the PIN, PUK and management key are the public factory values again. It is the only way back when both
the PIN and the PUK are blocked, or when you cannot recover the management key. It is how you hand a YubiKey to someone
new. This page builds a program that resets PIV after explicit confirmation and shows the result.

## Before you start

You need:

- The `Yubico.YubiKit.Piv` package, as described in the [PIV overview](overview.md#what-you-need).
- A YubiKey with firmware 5.0 or later. The program reports the new state from the credential metadata, which
  needs 5.3.
- No credential. Anyone holding the YubiKey can reset PIV.
- Certainty that nothing on the YubiKey is still needed. A reset cannot be undone, and keys generated on the
  YubiKey exist nowhere else.

## What a reset does

The YubiKey accepts the reset command only while both the PIN and the PUK are blocked. That rule is what keeps a
reset from being an accident: it cannot happen while either credential still works. `ResetAsync` therefore blocks
both first, by trying wrong values until their attempt counters reach zero, and then sends the reset. It needs no
management key.

| Erased or restored | Kept |
| --- | --- |
| The keys in slots 9A, 9C, 9D, 9E and 82 to 95 | The Yubico attestation key and certificate in slot F9 |
| The certificates for those slots | Every other application on the YubiKey: FIDO2, OATH, OpenPGP, OTP and the rest |
| The data objects, including CHUID, CCC, Key History, PRINTED and ADMIN DATA | |
| The PIN, back to `123456`, and the PUK, back to `12345678` | |
| The PIN and PUK retry limits, back to 3 each | |
| The management key, back to the factory value: Triple-DES on firmware before 5.7, AES-192 on 5.7 and later | |

Reset erases the stored management key and its mode record. To turn off PIN-only administration while keeping
your keys and certificates, authenticate with the management key and call
[`DisablePinOnlyModeAsync`](pin-protected-management-key.md#turn-the-mode-off) instead. Unlike a reset, this
leaves the PUK's state alone. To restore PIN-protected administration after a reset, provision a new PIN and
management key, authenticate with that key and call `EnablePinProtectedModeAsync`.

After a successful reset, the same session stays usable. It is no longer authenticated with the management key,
and `ManagementKeyType` reports the factory algorithm. If you opened the session over a secure channel, the session
sets the channel up again with the parameters you supplied, so keep those parameters alive until you dispose the
session.

On a YubiKey Bio Multi-protocol Edition with fingerprints enrolled, PIV cannot be reset on its own: `ResetAsync`
throws `InvalidOperationException` before it blocks anything. Reset that YubiKey with the device-wide reset
described in [YubiKey Bio Multi-protocol Edition](../../sdk-programming-guide/yubikey-bio-mpe.md#resetting).

## The complete program

The program asks the person to confirm by typing the YubiKey's serial number, resets PIV and reports the new
state. It is a complete `Program.cs` for a project created with `dotnet new console`.

```csharp
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Piv;

var device = await YubiKeyManager.FindFirstAsync(
    interfaces: ConnectionType.SmartCard);
await using var session = await device.CreatePivSessionAsync();

int serial = await session.GetSerialNumberAsync();

Console.WriteLine($"Resetting PIV on YubiKey {serial} deletes its PIV keys and certificates.");
Console.Write("Type the serial number to confirm: ");

if (Console.ReadLine()?.Trim() != serial.ToString())
{
    Console.WriteLine("Nothing was changed.");
    return;
}

try
{
    await session.ResetAsync();
}
catch (InvalidOperationException ex)
{
    Console.WriteLine($"Reset refused: {ex.Message}");
    return;
}

Console.WriteLine($"PIV reset. Management key: {session.ManagementKeyType}.");

if (session.IsSupported(PivSession.Features.Metadata))
{
    var pin = await session.GetPinMetadataAsync();
    var managementKey = await session.GetManagementKeyMetadataAsync();

    Console.WriteLine($"Factory PIN: {pin.IsDefault}; attempts: {pin.RetriesRemaining}");
    Console.WriteLine($"Factory management key: {managementKey.IsDefault}");
}
```

## What the program leaves to you

**Who may reset.** Nothing on the YubiKey stops a reset, so your application is the only safeguard. Ask for
confirmation in a way that is hard to give by accident, and name the YubiKey, as the program does with the serial
number. Never reset as an automatic response to an error.

**What happens next.** A reset YubiKey is protected only by public values. Provision it before it leaves your
control: set a new PIN, PUK and random management key, as [PIN, PUK and management
key](pin-puk-management-key.md) describes, then generate keys and store certificates.

**When to stop and look.** `ResetAsync` sends many commands, first to block the PIN and PUK, then to reset. If it
fails or is canceled partway, the PIN and PUK may already be blocked without the reset having happened. That leaves
the YubiKey unusable for PIV until a reset succeeds, so read the counters with `GetPinAttemptsAsync` or the
metadata methods, and call `ResetAsync` again when you are sure that is still the intent.

## When it fails

| Situation | What your code sees | What to do |
| --- | --- | --- |
| Fingerprints are enrolled on a YubiKey Bio Multi-protocol Edition | `InvalidOperationException`, before anything is blocked. | Use the device-wide reset from the Management application. |
| The reset is canceled or fails while the PIN and PUK are being blocked | `OperationCanceledException` or the transport's exception. Some attempts may be used up. | Read the counters, then decide whether to call `ResetAsync` again. |
| The YubiKey refuses the reset command | `ApduException`. The PIN and PUK are blocked. | Call `ResetAsync` again; if it keeps failing, open a new session and try once more. |
| The reset succeeded but the session could not refresh itself afterwards | An exception from the refresh, after the YubiKey was reset; if the session could not select PIV or set up its secure channel again, the session has ended. | Dispose the session, open a new one, and check the state before you do anything else. |

## Related

- [PIN, PUK and management key](pin-puk-management-key.md#recovering-access): the recovery paths that avoid a
  reset.
- [PIV package README](../../../../src/Piv/README.md#reset-piv-deliberately).
- [PivTool example](../../../../src/Piv/examples/PivTool/README.md): an interactive reset with confirmation.
