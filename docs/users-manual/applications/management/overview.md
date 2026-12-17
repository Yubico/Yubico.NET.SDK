# Management

Every YubiKey has a Management application next to PIV, FIDO2, OATH and the others. It holds no credentials of
its own. Instead it describes and configures the YubiKey as a whole: it reports the device information (serial
number, firmware, form factor, and which applications are supported and enabled), turns the other applications on
or off over USB and NFC, sets a few device-wide options, protects those settings with a configuration lock code,
and, on the YubiKey Bio Multi-protocol Edition, resets FIDO2 and PIV together.

Use it when your application provisions or administers YubiKeys, or when it needs to know what a YubiKey has
before it offers a feature. An application that only uses PIV keys or calculates OATH codes may never write
anything through Management, but it often reads the device information to pick the right YubiKey and to explain
why an application cannot be reached.

## What you need

- The `Yubico.YubiKit.Management` package, which brings `Yubico.YubiKit.Core` with it. See
  [How to install](../../getting-started/how-to-install.md).
- A YubiKey with firmware 5.0 or later. Some settings need later firmware: NFC restriction needs 5.7, and the
  device-wide reset needs 5.6 and a YubiKey Bio Multi-protocol Edition.
- Any of the YubiKey's three USB interfaces, or NFC. Management is the only application that answers on the smart
  card, FIDO HID and OTP HID interfaces alike, so you can still reach it when the smart card is disabled or held
  by another program.
- No PIN, password or touch. The only secret Management knows is the configuration lock code, and only if
  someone has set one.

## The Management session

`device.CreateManagementSessionAsync()` opens a `ManagementSession`. Without options, it uses the first interface
the YubiKey exposes in the order smart card, FIDO HID, OTP HID; set `PreferredConnectionType` in
`SessionCreationOptions` to choose one. A secure channel runs only over the smart card interface, so passing
secure-channel keys makes the factory pick it. The session owns the connection it opened, and disposing it closes
the connection; use `await using`. Your program can hold one connection to a YubiKey at a time, so dispose the
Management session before you open a session for another application on the same key.

For a single read or write, `device.GetDeviceInfoAsync()` and `device.SetDeviceConfigAsync(...)` open a session,
do the one operation, and close it again.

Management sessions accept `SessionCreationOptions.UserPresencePrompt` but never call it, because no Management
operation waits for a touch. Every change you make is persistent and affects every program that uses the YubiKey
afterwards, not only yours.

## Device information

`GetDeviceInfoAsync` reads the device information live from the YubiKey and returns a `DeviceInfo`. What each
field means, the difference between that live read and the copy discovery keeps on `IYubiKey.CachedDeviceInfo`,
and a sample that prints it are in [Device information](../../yubikey-reference/device-information.md) in the
YubiKey reference. Read it before you change anything: every write in this section starts from what the YubiKey
reports.

## What you can change

You change settings by writing a `DeviceConfig` with `SetDeviceConfigAsync`. Each property is optional, and a
property you leave `null` keeps the YubiKey's current value.

| Setting | Where | Page |
| --- | --- | --- |
| Applications enabled over USB and over NFC | `DeviceConfig.UsbEnabled`, `DeviceConfig.NfcEnabled` | [Enable and disable applications](enable-and-disable-applications.md) |
| OTP challenge-response timeout, touch-eject and auto-eject | `ChallengeResponseTimeout`, `DeviceFlags`, `AutoEjectTimeout` | [Enable and disable applications](enable-and-disable-applications.md#other-settings-written-the-same-way) |
| Temporary NFC restriction | `IsNfcRestricted` | [Enable and disable applications](enable-and-disable-applications.md#nfc-restriction) |
| The configuration lock code | `SetDeviceConfigOptions.NewLockCode` and `CurrentLockCode` | [Configuration lock](configuration-lock.md) |
| Device-wide reset of FIDO2 and PIV | `ManagementSession.ResetDeviceAsync` | [Reset a YubiKey](reset.md) |

## Pages in this section

- [Enable and disable applications](enable-and-disable-applications.md): a program that turns an application off
  over USB, restarts the YubiKey and reads the result back; the other device-wide settings.
- [Configuration lock](configuration-lock.md): what the lock code protects, setting, using, changing and removing
  it, and what a lost code means.
- [Reset a YubiKey](reset.md): which reset to use for each application, and the device-wide reset of the YubiKey
  Bio Multi-protocol Edition.

## Related

- [Yubico.YubiKit.Management README](../../../../src/Management/README.md): requirements, the write contract and
  constraints at package level.
- [ManagementTool](../../../../src/Management/examples/ManagementTool/README.md): an interactive example that reads
  device information and changes every setting on this page.
- [Migrating from v1: device info](../../../migration/v1-to-v2.md#device-info): where v1 device metadata moved.
- [USB and NFC interfaces](../../yubikey-reference/transports.md): which interface each application uses.
