# Management: Enable and disable applications

A YubiKey leaves the factory with every application it supports turned on. Many deployments turn some of them
off: the OTP application over USB, so that a brushed YubiKey stops typing a one-time password into a chat
window; everything over NFC, for keys that must only be used plugged in; or everything except FIDO2, for a
passkey-only rollout. This page builds a console program that disables the OTP application over USB, restarts
the YubiKey so that the change takes effect, and reads the result back. It then covers the other device-wide
settings that are written the same way: timeouts, touch-eject and NFC restriction.

## Before you start

You need:

- .NET 10 and the `Yubico.YubiKit.Management` package, which brings `Yubico.YubiKit.Core` with it:

  ```bash
  dotnet add package Yubico.YubiKit.Management --prerelease
  ```

  On Linux, also set up [PC/SC and HID access](../../../linux-setup.md).
- A YubiKey with firmware 5.0 or later. The Management session works over the smart card, FIDO HID or OTP HID
  interface, so any of them will do.
- The configuration lock code, if one is set. The program asks for it only when the YubiKey reports
  `IsLocked`; [Configuration lock](configuration-lock.md) explains the code.
- No other session in your program on the same YubiKey, and no other program holding its smart card.
- A way back. A configuration that leaves your own software no interface to reach the YubiKey is hard to undo
  remotely; decide before you write which application and interface you will use to change it again.

## How the YubiKey applies a configuration

The YubiKey keeps two sets of enabled applications, one for USB and one for NFC, and reports both in its
[device information](../../yubikey-reference/device-information.md#applications-on-each-transport). You change
them, and the other settings below, by writing a `DeviceConfig` with `SetDeviceConfigAsync`. The rules that
shape every write:

- **Each set is written whole.** `DeviceConfig.UsbEnabled` is the complete list of applications to leave on
  over USB, not a list of changes: every application whose bit is clear is turned off. Build the new set from
  what the YubiKey reports, for example `info.UsbEnabled & ~DeviceCapabilities.Otp` to turn off only OTP. A
  property you leave `null` keeps the YubiKey's current value, so a configuration that sets only `NfcEnabled`
  leaves USB as it is.
- **Only supported applications can be enabled.** `UsbSupported` and `NfcSupported` list what the hardware
  has. The SDK does not compare your set with them; check it yourself before you write.
- **One USB application must stay on.** A YubiKey with nothing enabled over USB would be unreachable when
  plugged in, so the SDK rejects `UsbEnabled = DeviceCapabilities.None` before sending anything. Over NFC,
  `DeviceCapabilities.None` is allowed and turns off every NFC application.
- **Interfaces follow the applications.** Turning off the last application that uses an interface removes that
  interface from the USB device: without OTP, the YubiKey no longer appears as a keyboard. Which application
  uses which interface is in [USB and NFC interfaces](../../yubikey-reference/transports.md).
- **The change applies on restart.** The YubiKey stores the new configuration when it accepts the write, and a
  device-information read reports it at once, but the interfaces it presents can stay as they were until it
  restarts. `SetDeviceConfigOptions.Reboot = true` asks the YubiKey to restart as soon as it has accepted the
  write. The restart disconnects the YubiKey from the computer, which ends every session and connection to it,
  in your program and in any other.
- **A locked configuration needs the lock code on each write.** Pass it in
  `SetDeviceConfigOptions.CurrentLockCode`. It authorizes that one write and leaves the lock in place.

## The complete program

Connect only the YubiKey you intend to change. This `Program.cs` changes the first YubiKey it finds. After the
restart, it looks for the same serial number and reads the configuration again. Use a console project with
implicit `using` directives enabled.

```csharp
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Management;

var device = await YubiKeyManager.FindFirstAsync();
int? serial;

await using (var session = await device.CreateManagementSessionAsync())
{
    var info = await session.GetDeviceInfoAsync();
    serial = info.SerialNumber;

    if (!info.UsbEnabled.HasFlag(DeviceCapabilities.Otp))
    {
        Console.WriteLine("OTP is already disabled over USB.");
        return;
    }

    var remaining = info.UsbEnabled & ~DeviceCapabilities.Otp;
    if ((remaining & info.UsbSupported) == DeviceCapabilities.None)
    {
        Console.WriteLine("Enable another USB application first.");
        return;
    }

    using var lockCode = info.IsLocked
        ? new ConsoleCredentialReader().ReadCredential(
            CredentialReaderOptions.ForHexKey(16) with
            {
                Prompt = "Configuration lock code (hex): "
            })
        : null;

    if (info.IsLocked && lockCode is null)
        return;

    await session.SetDeviceConfigAsync(
        new DeviceConfig { UsbEnabled = remaining },
        new SetDeviceConfigOptions
        {
            CurrentLockCode = lockCode?.Memory,
            Reboot = true
        });
}

if (serial is not int serialNumber)
{
    Console.WriteLine("Reinsert the YubiKey before using it again.");
    return;
}

for (int attempt = 0; attempt < 10; attempt++)
{
    await Task.Delay(TimeSpan.FromSeconds(1));

    var restarted = await YubiKeyManager.FindFirstOrDefaultAsync(
        key => key.SerialNumber == serialNumber);

    if (restarted is null)
        continue;

    var updated = await restarted.GetDeviceInfoAsync();
    Console.WriteLine($"Enabled over USB: {updated.UsbEnabled}");
    return;
}

Console.WriteLine("The YubiKey has not reappeared. Remove and reinsert it.");
```

## What the program leaves to you

**Which YubiKey.** The program changes the first YubiKey discovery returns. A configuration change affects
whoever uses that key next, so in a real tool let the person choose the key, by serial number where it has one,
and confirm before writing. [Finding and watching YubiKeys](../../sdk-programming-guide/finding-yubikeys.md)
shows how.

**Finding it again after the restart.** The program waits for the YubiKey to reappear and matches it by serial
number, because nothing else identifies the same key across a restart. Ten one-second attempts is this
program's choice; no fixed delay guarantees that the operating system has finished presenting the new
interfaces. A YubiKey that reports no serial number cannot be matched, so the program asks the person to
reinsert it instead. `CachedDeviceInfo` on the `IYubiKey` you held before the
restart still shows the old configuration; always read it again.

**The lock code.** The SDK only borrows the lock code you pass. The program reads it into a buffer that clears
itself when it is disposed, after the awaited write has finished, and never puts it in a `string`.

## Other settings written the same way

`DeviceConfig` has four more properties. Each one, like the application sets, is left unchanged while it is
`null`, and a write that sets one needs the lock code while the configuration is locked.

| Property | What it controls |
| --- | --- |
| `ChallengeResponseTimeout` | How long the OTP application waits for a touch during challenge-response, in seconds. Zero selects the YubiKey's default of 15 seconds. The SDK accepts 0 to 60. |
| `DeviceFlags` | `DeviceFlags.TouchEject` and `DeviceFlags.RemoteWakeup`. The value replaces all flags, so build it from `info.DeviceFlags`. |
| `AutoEjectTimeout` | With `TouchEject` set, the seconds of inactivity after which the YubiKey ejects its smart card again. Zero turns automatic ejection off. The SDK accepts 0 to 3600. |
| `IsNfcRestricted` | Temporarily restricts NFC, as described below. |

Assigning a timeout outside its range throws `ArgumentOutOfRangeException`.

### Touch-eject

With `TouchEject` set, the YubiKey presents its smart card only after someone touches it, and touching it again
removes the card; with `AutoEjectTimeout` it also removes the card after a period without use. It takes effect
only when the smart card is the YubiKey's only USB interface, so turn off `Otp`, `U2f` and `Fido2` over USB in
the same write. This fragment assumes an open, unlocked Management `session`, the `info` it just read, a
`cancellationToken`, and the program's `using` directives:

```csharp
const DeviceCapabilities hidApplications =
    DeviceCapabilities.Otp | DeviceCapabilities.U2f | DeviceCapabilities.Fido2;

await session.SetDeviceConfigAsync(
    new DeviceConfig
    {
        UsbEnabled = info.UsbEnabled & ~hidApplications,
        DeviceFlags = info.DeviceFlags | DeviceFlags.TouchEject,
        AutoEjectTimeout = 300
    },
    new SetDeviceConfigOptions { Reboot = true },
    cancellationToken);
```

Every smart-card session after this one, in any program, finds no card until someone touches the YubiKey. Tell
the people who use it.

### NFC restriction

Firmware 5.7 and later can temporarily restrict NFC on a YubiKey with NFC, for example while the key is shipped
to its user. While restricted, the YubiKey answers over NFC only with its NDEF URL; every application is
unreachable over NFC, whatever `NfcEnabled` says. The restriction lifts by itself when the YubiKey is powered
over USB for three seconds; a phone charger is enough, and no touch or software is needed. `IsNfcRestricted` in
the device information reports the state.

This fragment assumes an open, unlocked Management `session`, the `info` it just read, a `cancellationToken`,
and the program's `using` directives:

```csharp
if (info.NfcSupported != DeviceCapabilities.None
    && session.IsSupported(ManagementSession.Features.NfcRestriction))
{
    await session.SetDeviceConfigAsync(
        new DeviceConfig { IsNfcRestricted = true },
        cancellationToken: cancellationToken);
}
```

Use USB power to lift the restriction. `IsNfcRestricted = false` sends a request to clear it, but it is not a
dependable way out, so do not build a recovery procedure on it.

## When it fails

| Situation | What your code sees | What to do |
| --- | --- | --- |
| No YubiKey is connected at startup | `FindFirstAsync` throws `InvalidOperationException`. | Ask the person to insert one. |
| Another session in your program, or another program, holds the YubiKey | `CreateManagementSessionAsync` throws `ConnectionInUseException`. | Dispose your other session, or ask the person to close the other program. To avoid the smart card, set `PreferredConnectionType` to `ConnectionType.HidFido` or `ConnectionType.HidOtp`. |
| `UsbEnabled` is `DeviceCapabilities.None` | `SetDeviceConfigAsync` throws `InvalidOperationException` before sending anything. | Keep at least one supported application on over USB. |
| A timeout is out of range | Assigning the property throws `ArgumentOutOfRangeException`. | Use 0 to 60 for challenge-response and 0 to 3600 for auto-eject. |
| A lock code that is not 16 bytes | `SetDeviceConfigAsync` throws `ArgumentException` before sending anything. | Pass exactly 16 bytes. |
| The configuration is locked and the lock code is missing or wrong | The YubiKey rejects the write and the call throws; nothing changes. | Ask for the lock code again. See [Configuration lock](configuration-lock.md). |
| NFC restriction on firmware before 5.7 | `SetDeviceConfigAsync` throws `NotSupportedException` before sending anything. | Check `ManagementSession.Features.NfcRestriction` with `IsSupported` first. |
| The set includes an application the YubiKey does not support | The SDK sends it; the YubiKey decides. | Mask the set with `UsbSupported` or `NfcSupported` before writing. |
| You cancel during the write | If the YubiKey already has the command, it completes; cancellation does not roll a configuration back. | Read the device information again to see what was stored. |
| The YubiKey does not reappear after the restart | Discovery does not find its serial number. | Ask the person to remove and reinsert it. Then read the configuration again. |

## Related

- [Device information](../../yubikey-reference/device-information.md): what each field means, and reading it
  without changing anything.
- [Yubico.YubiKit.Management README](../../../../src/Management/README.md#enable-or-disable-applications): the
  write contract in brief.
- [ManagementTool](../../../../src/Management/examples/ManagementTool/README.md): an interactive example that
  changes the application sets, timeouts and device flags.
- [Migrating from v1: device info](../../../migration/v1-to-v2.md#device-info).
