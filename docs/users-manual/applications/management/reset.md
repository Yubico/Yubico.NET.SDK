# Management: Reset a YubiKey

Most YubiKeys have no single factory reset. Each application is reset on its own, and resetting one leaves the
data of the others where it is: resetting PIV, for example, keeps every FIDO2 passkey and every OATH account.
The YubiKey Bio Multi-protocol Edition is the exception. Its FIDO2 and PIV applications share one PIN and can
only be reset together, and the Management application provides that device-wide reset. This page lists which
reset to use for each application, then builds a method that performs the device-wide reset safely.

## Which reset to use

| To reset | Use | What it clears |
| --- | --- | --- |
| PIV | `PivSession.ResetAsync` | Keys, certificates and data objects; sets the PIN, PUK and management key back to their factory values. See [PIV: Reset](../piv/reset.md). |
| FIDO2 | `Ctap2Session.ResetAsync` | Every FIDO2 credential and the FIDO2 PIN. The YubiKey accepts it only shortly after it is inserted or powered up, with a touch. See [FIDO2: Reset](../fido2/reset.md). |
| OATH | `OathSession.ResetAsync` | Every OATH account and the OATH password. See [OATH: Reset](../oath/reset.md). |
| OpenPGP | `OpenPgpSession.ResetAsync` | Keys and certificates; sets the PINs back to their defaults. See [OpenPGP: Reset](../openpgp/reset.md). |
| OTP | `YubiOtpSession.DeleteSlotAsync`, once per slot | The OTP application has no reset; deleting a slot clears its configuration. See [Manage slots](../otp/manage-slots.md). |
| YubiHSM Auth | `HsmAuthSession.ResetAsync` | Every credential; sets the management key back to its default. See [YubiHSM Auth: management key](../yubihsm-auth/management-key.md#resetting-the-application). |
| Security Domain | `SecurityDomainSession.ResetAsync` | Custom secure-channel keys and their certificates. See [Security Domain: Reset](../security-domain/reset.md). |
| FIDO2 and PIV together, on a YubiKey Bio Multi-protocol Edition | `ManagementSession.ResetDeviceAsync` | As described below. |

The application resets do not touch the Management configuration: the enabled applications, the timeouts and
flags, and the configuration lock code stay as they are. The device-wide reset is not a way to clear the lock code
either, so a lost lock code cannot be cleared by any reset; see
[Configuration lock](configuration-lock.md#losing-the-lock-code).

## What the device-wide reset does

`ResetDeviceAsync` returns the FIDO2 and PIV applications of a YubiKey Bio Multi-protocol Edition to their
factory state in one step. It removes every FIDO2 credential, every enrolled fingerprint and the shared PIN, and
deletes every PIV key, certificate and data object except the Yubico attestation key and certificate in slot
F9. It cannot be undone.

It needs no PIN or other credential, so anyone holding the YubiKey can run it, and your application must ask for
explicit confirmation first. This is the only way back on this YubiKey once the shared PIN is blocked, because PIV
has no PUK there; [YubiKey Bio Multi-protocol Edition](../../sdk-programming-guide/yubikey-bio-mpe.md#resetting)
explains why the per-application resets do not apply.

The conditions:

- **Firmware 5.6 or later.** The session checks this before sending anything and throws `NotSupportedException`
  on older firmware. You can check first with `session.IsSupported(ManagementSession.Features.DeviceReset)`.
- **The smart card interface.** The reset runs only over the smart card interface. A Management session over FIDO
  HID or OTP HID throws `NotSupportedException` without sending the reset, and the default interface order of a
  Management session can pick a HID interface, so set `PreferredConnectionType = ConnectionType.SmartCard`.
- **A Bio Multi-protocol Edition.** The SDK checks only the firmware, not the product. Another YubiKey with
  firmware 5.6 or later rejects the reset, and the call throws `ApduException`. Check the product yourself, as
  the method below does.

After the YubiKey confirms the reset, the same session selects the Management application again and refreshes
what it knows about the YubiKey, so you can go on using it. If that refresh fails, the session ends and
`ResetDeviceAsync` throws `InvalidOperationException`; the reset has still happened. A cancellation token is
checked before the reset is sent; once the YubiKey has the command, cancelling neither interrupts nor undoes it.

## Sample: reset a YubiKey Bio Multi-protocol Edition

This method recognizes a YubiKey Bio Multi-protocol Edition, asks the person to confirm by typing `RESET`, and
resets it. It assumes a discovered `device` and the default implicit usings; the confirmation is console code,
so replace it with your own user interface.

```csharp
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Sessions;
using Yubico.YubiKit.Management;

static async Task<bool> ResetBioMultiProtocolAsync(IYubiKey device, CancellationToken cancellationToken)
{
    // The reset runs only over the smart card interface, so ask for it explicitly.
    await using ManagementSession session = await device.CreateManagementSessionAsync(
        new SessionCreationOptions { PreferredConnectionType = ConnectionType.SmartCard },
        cancellationToken);

    // A Bio Multi-protocol Edition has a fingerprint sensor and supports PIV.
    DeviceInfo info = await session.GetDeviceInfoAsync(cancellationToken);
    bool isBio = info.FormFactor is FormFactor.UsbABiometricKeychain or FormFactor.UsbCBiometricKeychain;
    if (!isBio || (info.UsbSupported & DeviceCapabilities.Piv) == 0
        || !session.IsSupported(ManagementSession.Features.DeviceReset))
    {
        Console.WriteLine("This YubiKey has no device-wide reset. Reset its applications one by one.");
        return false;
    }

    Console.WriteLine("Resetting this YubiKey deletes every passkey, fingerprint and PIV key,");
    Console.WriteLine("and removes the PIN. This cannot be undone. Type RESET to continue:");
    if (Console.ReadLine() != "RESET")
    {
        return false;
    }

    await session.ResetDeviceAsync(cancellationToken);
    return true;
}
```

After a successful reset, set the YubiKey up again as you would a new one: set a PIN through FIDO2, enroll
fingerprints, and provision PIV, as described in
[YubiKey Bio Multi-protocol Edition](../../sdk-programming-guide/yubikey-bio-mpe.md).

## When it fails

| Situation | What your code sees | What to do |
| --- | --- | --- |
| The YubiKey exposes no smart card interface, for example because every smart-card application is disabled over USB | `CreateManagementSessionAsync` throws `NotSupportedException`. | Enable PIV over USB first, as in [Enable and disable applications](enable-and-disable-applications.md). |
| Another program holds the smart card | `CreateManagementSessionAsync` throws `ConnectionInUseException`. | Ask the person to close the other program. |
| The firmware is older than 5.6, or the session runs over HID | `ResetDeviceAsync` throws `NotSupportedException`; nothing was sent. | Use the per-application resets. |
| The YubiKey is not a Bio Multi-protocol Edition | `ResetDeviceAsync` throws `ApduException`; nothing was reset. | Use the per-application resets. |
| The reset succeeded but the session could not be refreshed | `ResetDeviceAsync` throws `InvalidOperationException`, and the session has ended. | Do not reset again. Dispose the session, find the YubiKey again and open a new one. |
| The connection fails during the reset | The call throws an exception from the transport; whether the reset happened is unknown. | Find the YubiKey again and check its state, for example by reading the PIV metadata, before deciding what to do. |

## Related

- [YubiKey Bio Multi-protocol Edition](../../sdk-programming-guide/yubikey-bio-mpe.md): the shared PIN, the
  missing PUK, and fingerprint use.
- [Yubico.YubiKit.Management README](../../../../src/Management/README.md#factory-reset): the reset contract in
  brief.
- [ManagementTool](../../../../src/Management/examples/ManagementTool/README.md): an interactive example with a
  confirmed reset menu.
