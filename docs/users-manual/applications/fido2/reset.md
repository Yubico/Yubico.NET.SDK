# Reset the FIDO2 authenticator

A reset returns a YubiKey's FIDO2 authenticator to its factory state. It is the only way back from a blocked FIDO2 PIN,
and the usual way to clear a YubiKey before it is given to someone else. It is also irreversible: every passkey and
every other FIDO credential on the YubiKey stops working. This page explains what a reset erases, the timing and touch
the YubiKey demands, and builds a console program that walks a person through it. It works at the CTAP2 layer, with
`Ctap2Session.ResetAsync`; the WebAuthn client cannot reset.

## Before you start

You need:

- .NET 10 and the `Yubico.YubiKit.Ctap2` package, which brings `Yubico.YubiKit.Core` with it:

  ```bash
  dotnet add package Yubico.YubiKit.Ctap2 --prerelease
  ```

  On Linux, also set up [udev rules for HID access](../../../linux-setup.md#udev-rules-for-hid-device-access).
- A YubiKey with firmware 5.0 or later, and the person holding it, who must be able to remove and reinsert it and
  touch it.
- The person's informed agreement. A reset needs no PIN, so anyone holding the YubiKey can perform one; your
  application is what stands between a slip of the mouse and the loss of every credential.

The YubiKey Bio Multi-protocol Edition can refuse a FIDO2-only reset. When it does, `DeviceInfo.ResetBlocked`
includes `DeviceCapabilities.Fido2`, and the YubiKey must be reset with the device-wide reset described in
[YubiKey Bio Multi-protocol Edition](../../sdk-programming-guide/yubikey-bio-mpe.md#resetting).

## What a reset erases

After a reset the authenticator behaves like a new one:

- Every discoverable credential is deleted.
- Every non-discoverable credential stops working, including credentials registered through FIDO U2F, because the
  YubiKey forgets the key they depend on. Relying parties still list them, so tell the person to remove the YubiKey
  from their accounts, and register it again where they still want it.
- The FIDO2 PIN is removed, and its retry counter is restored.
- The minimum PIN length returns to its factory value, the forced-PIN-change flag is cleared, `alwaysUv` returns to
  its default and enterprise attestation is disabled.
- Everything in the large-blob storage is erased.
- On a YubiKey Bio, the enrolled fingerprints are removed.

A reset leaves alone what the YubiKey was manufactured with, such as the list of relying parties allowed to read the
minimum PIN length that Yubico preconfigured, and every other application: PIV, OATH, OpenPGP, the OTP slots and the
others keep their data.

## What the YubiKey demands

To stop software from resetting a YubiKey behind the person's back, the YubiKey accepts a reset only if two
conditions hold:

1. **It arrives soon after the YubiKey is powered up.** On firmware 5.5.4 and later, the reset command must reach the
   YubiKey within 10 seconds of it being inserted, or of being placed on an NFC reader; on firmware before 5.5.2,
   within 5 seconds. Finding the YubiKey and opening a session count against that time, so open the session and send
   the reset as soon as it is back. A reset that arrives too late fails with `CtapStatus.NotAllowed`.
2. **The person confirms it on the YubiKey.** Over USB, the YubiKey then waits up to 30 seconds for a touch; without
   one, the reset fails and nothing is erased. Over NFC, the YubiKey must stay on the reader until the reset is done.
   A YubiKey that reports `LongTouchForReset` as `true` in its capabilities wants a longer touch, so tell the person
   to keep their finger on it.

Some YubiKeys accept a reset only over certain interfaces. `AuthenticatorInfo.TransportsForReset` lists them, for
example `usb` or `nfc`; an empty list means the YubiKey does not restrict it.

The SDK does not power-cycle the YubiKey or time the window for you. Your program asks the person to remove and
reinsert the YubiKey, notices when it is back, and sends the reset straight away.

## The complete program

The program is a complete `Program.cs` for a project created with `dotnet new console`, which turns on implicit
`using` directives. It finds a YubiKey, asks for confirmation, waits for the YubiKey to be removed and reinserted, and
resets it over USB. It recognizes the reinserted YubiKey by its serial number, so it refuses a YubiKey whose serial
number it cannot read. Press Ctrl+C to cancel it while it waits.

```csharp
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Ctap2;

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stop.Cancel();
};
var ct = stop.Token;

try
{
    var device = await YubiKeyManager.FindFirstAsync(
        key => key.SupportsConnection(ConnectionType.HidFido),
        cancellationToken: ct);

    if (device.SerialNumber is not int serial)
    {
        Console.WriteLine("Cannot identify this YubiKey after reinsertion.");
        return;
    }

    if (device.CachedDeviceInfo is { } info &&
        info.ResetBlocked.HasFlag(DeviceCapabilities.Fido2))
    {
        Console.WriteLine("Use the device-wide reset instead.");
        return;
    }

    Console.WriteLine($"Resetting YubiKey {serial} deletes every FIDO credential and its PIN.");
    Console.Write("Type RESET to continue: ");
    if (Console.ReadLine() != "RESET")
        return;

    var reinserted = await WaitForReinsertionAsync(serial, ct);

    await using var session = await reinserted.CreateCtap2SessionAsync(
        cancellationToken: ct);

    var capabilities = await session.GetInfoAsync(ct);
    if (capabilities.TransportsForReset.Count > 0 &&
        !capabilities.TransportsForReset.Contains("usb"))
    {
        Console.WriteLine("This YubiKey does not allow a reset over USB.");
        return;
    }

    Console.WriteLine(capabilities.LongTouchForReset is true
        ? "Touch and hold the YubiKey until the reset completes."
        : "Touch the YubiKey to confirm the reset.");

    await session.ResetAsync(ct);
    Console.WriteLine("FIDO2 reset complete.");
}
catch (OperationCanceledException) when (ct.IsCancellationRequested)
{
    Console.WriteLine("Canceled. Check the YubiKey's state before trying again.");
}

static async Task<IYubiKey> WaitForReinsertionAsync(int serial, CancellationToken ct)
{
    bool wasPresent = false;
    bool wasRemoved = false;

    await foreach (var change in YubiKeyManager.WatchAsync(ct))
    {
        if (change is SnapshotComplete)
        {
            wasRemoved = !wasPresent;
            Console.WriteLine(wasRemoved
                ? "Insert the YubiKey."
                : "Remove the YubiKey, then insert it again.");
            continue;
        }

        if (change is DeviceRemoved removed && removed.Device.SerialNumber == serial)
        {
            wasRemoved = true;
            continue;
        }

        var candidate = change switch
        {
            DeviceAdded added => added.Device,
            DeviceUpdated updated => updated.Device,
            _ => null
        };

        if (candidate?.SerialNumber != serial)
            continue;

        if (wasRemoved && candidate.SupportsConnection(ConnectionType.HidFido))
            return candidate;

        wasPresent = true;
    }

    throw new InvalidOperationException("The device watch ended.");
}
```

## What the program leaves to you

**Confirmation.** The program names the YubiKey by serial number and asks the person to type a word, not to press a
key that could be pressed by accident. In a graphical application, use a dialog that names what will be lost and
requires a deliberate action. Ask before the reinsertion, not after, because the window after reinsertion is short.

**Telling the person what to do.** The program prints the touch instruction just before it sends the reset. To be
told while the YubiKey is actually waiting, create the session with a `UserPresencePrompt` in
`SessionCreationOptions`; over the FIDO HID interface the session can report the wait for the reset's touch, with the
operation `UserPresenceOperations.Ctap2.Reset`. See
[Asking the user for PINs, keys and touch](../../sdk-programming-guide/user-prompts.md#writing-a-touch-prompt).

**Reinsertion.** The program watches for the YubiKey to disappear and come back, as described in
[Finding and watching YubiKeys](../../sdk-programming-guide/finding-yubikeys.md#watching-for-changes). A watch is
built from scans, so it can report a change a moment after it happens; if the YubiKey is pulled out and pushed back in
very quickly, the watch may miss the removal. Ask the person to wait a second or two before reinserting, and let them
cancel if nothing happens. To reset over NFC, ask them to lift the YubiKey off the reader and place it back, and open
the session over the smart card interface.

**After the reset.** The same session stays usable: it reads the YubiKey's capabilities again, and any PIN/UV auth
token you held is no longer valid. Set a new PIN before the YubiKey is used again; see
[PIN and user verification](pin-and-user-verification.md).

## When it fails

| Situation | What your code sees | What to do |
| --- | --- | --- |
| The reset arrives too long after power-up | `CtapException` with `CtapStatus.NotAllowed` | Ask the person to remove and reinsert the YubiKey again, and send the reset sooner. |
| Nobody touches the YubiKey in time | `CtapException`, typically with `CtapStatus.UserActionTimeout` | Nothing was erased. Start again from the reinsertion. |
| The YubiKey refuses the reset | `CtapException` with another status, such as `CtapStatus.OperationDenied` | Check `TransportsForReset` and `ResetBlocked`, and whether the touch was long enough. |
| The reset is blocked on a YubiKey Bio Multi-protocol Edition | `DeviceInfo.ResetBlocked` includes `DeviceCapabilities.Fido2` | Use the device-wide reset. |
| Another program holds the YubiKey | `CreateCtap2SessionAsync` throws `ConnectionInUseException` | Ask the person to close it, then start again from the reinsertion. |
| Refreshing the session after a successful reset fails | `ResetAsync` throws, and the session is disposed | The reset itself happened. Open a new session to continue. |
| The operation is canceled while the YubiKey waits for the touch | Over FIDO HID, the SDK asks the YubiKey to stop waiting; a reset that completes first still happened | Read the YubiKey's state before deciding anything. |

A failed or canceled reset does not prove that nothing was erased. Open a new session and read
`AuthenticatorInfo`, for example whether `clientPin` is still `true`, before you tell the person what happened.

## Related

- [YubiKey Bio Multi-protocol Edition](../../sdk-programming-guide/yubikey-bio-mpe.md#resetting): the device-wide
  reset.
- [FidoTool](../../../../src/Ctap2/examples/FidoTool/README.md#reset): `reset`, with confirmation and reinsertion.
- [Yubico.YubiKit.Ctap2 README](../../../../src/Ctap2/README.md#constraints): reset at package level.
