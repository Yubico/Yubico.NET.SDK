# Device information

A YubiKey reports facts about itself: its serial number, firmware version, physical shape, which applications
it supports on USB and NFC, which of those are enabled, and a few configuration settings. This matters to you
when your program has to choose between several YubiKeys, decide whether a feature is available before
offering it, explain to a person why an application cannot be reached, or record which key was issued to
whom. This page explains what each piece of information means, where the SDK gets it, and the difference
between the copy discovery keeps and a live read.

## Two ways to read it

The YubiKey's Management application answers a device-information request over any of its interfaces: smart
card, FIDO HID or OTP HID. The SDK reads it in two places, and they answer different questions.

**During discovery.** When `YubiKeyManager` finds a YubiKey, it reads the device information and keeps the
result on the `IYubiKey`. `CachedDeviceInfo` returns that copy, and `SerialNumber` and `Name` are derived from
it. Reading these properties opens no connection and needs no package beyond `Yubico.YubiKit.Core`, so they
suit a device picker or a log line. The copy is the last successful read: it is `null` when discovery could not
read the device information, for example because another program held the smart card, and it does not change
when the configuration changes unless a monitor rescans the YubiKey. A YubiKey that has been removed keeps
showing what was last read.

**From a Management session.** `ManagementSession.GetDeviceInfoAsync`, or the one-call extension
`device.GetDeviceInfoAsync()` in `Yubico.YubiKit.Management`, reads the information from the YubiKey now. Use a
live read before you rely on a setting, such as which applications are enabled, and after you change one. A
live read does not update `CachedDeviceInfo`.

Both return the same type, `DeviceInfo`, in `Yubico.YubiKit.Core.Devices`. A field the YubiKey does not report
takes a default: `false`, zero, `None` or `null`. So a `false` or `None` can mean "not reported" as well as
"no".

## Identity and version

**Serial number.** `SerialNumber` is the only durable identity a YubiKey offers: use it to recognize the same
key across runs, in allow lists and in audit records. It is `null` on YubiKeys that have no serial, such as the
Security Key series, and on `IYubiKey` it is also `null` until discovery has read it. The other identifiers the
SDK exposes, such as `IYubiKey.DeviceId`, describe one discovery run and can change between runs.

**Name.** `IYubiKey.Name` is the product name to show a person, such as "YubiKey 5C NFC". It is calculated
from the device information, so it is `null` until that is available; show a placeholder such as "YubiKey"
until then. Use it only as a label.

**Firmware.** `FirmwareVersion` is the version of the YubiKey's firmware, and it decides which features the
YubiKey has. YubiKey firmware cannot be updated: a key keeps the version it was made with, so a feature that
arrived in a later version is never available on an older key. Compare versions with `IsAtLeast`, for example
`info.FirmwareVersion.IsAtLeast(5, 7, 0)`, and show `VersionName` to a person. Each application session also
checks its own firmware requirements before it sends a command, and each package README lists them.

`PartNumber` is the Yubico part number when the YubiKey reports one. `FpsVersion` and `StmVersion` report
the versions of separate components on YubiKeys that have them, such as the YubiKey Bio series; most programs
do not need them.

## Form factor and product series

`FormFactor` describes the key's physical shape:

| `FormFactor` | What it is |
| --- | --- |
| `UsbAKeychain` | A USB-A key that hangs on a key ring, such as the YubiKey 5 NFC. |
| `UsbCKeychain` | The same with a USB-C connector, such as the YubiKey 5C NFC. |
| `UsbANano` | A USB-A key small enough to stay in the port. |
| `UsbCNano` | A USB-C key small enough to stay in the port. |
| `UsbCLightning` | A key with both a USB-C and an Apple Lightning connector (the YubiKey 5Ci). |
| `UsbABiometricKeychain` | A USB-A key with a fingerprint sensor (YubiKey Bio series). |
| `UsbCBiometricKeychain` | A USB-C key with a fingerprint sensor (YubiKey Bio series). |
| `Unknown` | The key did not report a form factor the SDK recognizes. |

The YubiKey reports the form factor as one byte. `FormFactor` holds its low four bits. Two higher bits mark the
product series and appear as their own properties: `IsSky` is `true` for a Security Key series key, which
offers only FIDO2 and FIDO U2F, and `IsFips` is `true` for a key from a FIPS
series. `RawFormFactor` holds the whole byte, including bits the SDK does not name.

`IsFips` says how the key was made, not whether it is operating in a FIPS-approved state. That is reported per
application: `FipsCapabilities` lists the applications that can run in an approved state, and `FipsApproved`
those that currently do. Whether a particular operation meets your FIPS requirements also depends on the
application's own configuration, such as its PIN and key settings; check that in the application, not here.

## Applications on each transport

The device information carries four sets of applications, each a `DeviceCapabilities` value with one bit per
application:

| Property | Meaning |
| --- | --- |
| `UsbSupported` | Applications the hardware provides over USB. This never changes. |
| `UsbEnabled` | Applications currently enabled over USB, a subset of `UsbSupported`. |
| `NfcSupported` | Applications the hardware provides over NFC; `None` on a YubiKey without NFC. |
| `NfcEnabled` | Applications currently enabled over NFC. |

An application can be reached over a transport only when it is both supported and enabled there. Disabling an
application over USB also removes any USB interface no other enabled application uses, as described in
[USB and NFC interfaces](transports.md). The values are:

| `DeviceCapabilities` | Application | Package |
| --- | --- | --- |
| `Otp` | The OTP application: two programmable slots for Yubico OTP, HOTP, static passwords and challenge-response | `Yubico.YubiKit.YubiOtp` |
| `U2f` | FIDO U2F, the older second-factor protocol that YubiKeys answer over FIDO HID | None |
| `Fido2` | FIDO2 (CTAP2): passkeys and security-key sign-in | `Yubico.YubiKit.Ctap2`, `Yubico.YubiKit.WebAuthn` |
| `Oath` | OATH: TOTP and HOTP codes for authenticator apps | `Yubico.YubiKit.Oath` |
| `Piv` | PIV: smart card keys and certificates | `Yubico.YubiKit.Piv` |
| `OpenPgp` | OpenPGP card keys | `Yubico.YubiKit.OpenPgp` |
| `HsmAuth` | YubiHSM Auth: credentials for authenticating to a YubiHSM 2 | `Yubico.YubiKit.YubiHsm` |

Test a bit with `&`: `(info.UsbEnabled & DeviceCapabilities.Piv) != 0`. `DeviceCapabilities.All` is every bit
the SDK names, not the set a particular key has. The Management application has no bit: it is always
available, on every interface.

To change which applications are enabled, write a `DeviceConfig` through a Management session.
[Enable and disable applications](../applications/management/enable-and-disable-applications.md) shows how,
including why each write replaces the whole set for a transport and must keep at least one USB application
enabled.

## Configuration settings

The device information also reports settings that the Management application changes:

- **Configuration lock.** `IsLocked` is `true` when a configuration lock code is set. While it is set, every
  configuration change must supply the 16-byte code; reading the device information never needs it. A lost
  lock code cannot be recovered. See [Configuration lock](../applications/management/configuration-lock.md).
- **NFC restriction.** `IsNfcRestricted` is `true` when NFC is temporarily restricted, a state for keys being
  shipped that firmware 5.7 and later support. While restricted, the key answers on NFC only with its NDEF
  URL. Powering the key over USB for three seconds lifts the restriction; a charger is enough.
- **Device flags.** `DeviceFlags` holds `TouchEject`, which makes the smart card appear only after a touch, and
  `RemoteWakeup`. `AutoEjectTimeout` is the number of seconds of inactivity after which the smart card is
  ejected again while `TouchEject` is set.
- **OTP challenge-response timeout.** `ChallengeResponseTimeout` is how long the OTP application waits for a
  touch during challenge-response, in seconds. It is `null` when the YubiKey does not report a value.
- **PIN complexity.** `HasPinComplexity` is `true` when the YubiKey enforces PIN complexity rules for the PINs
  that applications set.

## Reading it in code

This fragment prints the cached identity, then reads the device information live and prints the
applications on each transport. It assumes a discovered `IYubiKey device`, a cancellation token `ct`, and the
`Yubico.YubiKit.Management` package; the live read opens a Management session on whichever interface the
YubiKey exposes first, in the order smart card, FIDO HID, OTP HID, and closes it again.

```csharp
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Management;

Console.WriteLine($"{device.Name ?? "YubiKey"}, serial {device.SerialNumber}");

DeviceInfo info = await device.GetDeviceInfoAsync(cancellationToken: ct);

Console.WriteLine($"Firmware: {info.VersionName}");
Console.WriteLine($"Form factor: {info.FormFactor}");
Console.WriteLine($"USB supported: {info.UsbSupported}");
Console.WriteLine($"USB enabled:   {info.UsbEnabled}");
Console.WriteLine($"NFC supported: {info.NfcSupported}");
Console.WriteLine($"NFC enabled:   {info.NfcEnabled}");
Console.WriteLine($"Configuration locked: {info.IsLocked}");
```

The supported sets tell you what the YubiKey can run. The enabled sets tell you what is available now. To check
one application, test its flag in the set for the transport you plan to use.

The live read follows the usual rules for sessions: it fails with `ConnectionInUseException` while your
program has another connection to the same YubiKey open, or when it uses the smart card interface and another
program holds it.

## Related

- [Management](../applications/management/overview.md): changing what the YubiKey reports, such as enabled
  applications, timeouts and the configuration lock.
- [Management README](../../../src/Management/README.md): reading device information, enabling and disabling
  applications, timeouts, NFC restriction and the configuration lock.
- [Core README: read cached device metadata](../../../src/Core/README.md#read-cached-device-metadata).
- [Device discovery](../../usage/device-discovery.md): how discovery reads and refreshes this information.
- [USB and NFC interfaces](transports.md): which interface each application uses.
