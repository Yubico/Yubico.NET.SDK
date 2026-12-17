# Running on Linux

On Windows and macOS, the operating system gives a program access to a YubiKey without any setup. On Linux, two
things usually have to be in place first: a smart card service, for the applications that use the YubiKey's
smart card interface, and permission for your account to open the YubiKey's HID devices, for FIDO2 over USB and
the OTP slots. Without them your program still runs, but the SDK finds no YubiKey, or a YubiKey with some of its
interfaces missing. This page walks through the setup for a reader who has not configured smart cards or udev
before. [Linux setup](../../linux-setup.md) is the full reference, including the rules for service accounts.

## What the SDK needs from Linux

| Interface | Used by | What Linux must provide |
| --- | --- | --- |
| Smart card | PIV, OATH, OpenPGP, YubiHSM Auth, Security Domain, and FIDO2 over NFC | The PC/SC client library, the `pcscd` service, and a CCID reader driver |
| FIDO HID | FIDO2 over USB | `libudev.so`, and read and write access to the YubiKey's `hidraw` device |
| OTP HID | The OTP slots over USB | The same as FIDO HID |

Management and OTP can also use the smart card interface, so a program that only reads device information can
work with PC/SC alone.

When something is missing, the SDK does not throw. Discovery leaves out what it cannot reach and logs a warning
if you have configured logging: a missing PC/SC service or library means no smart card interfaces, and a missing
`libudev.so` means no HID interfaces. An empty or partial result from `YubiKeyManager.FindAllAsync` is
therefore the usual first sign of a setup problem.

## Set up the smart card service

PC/SC is the standard way for programs to talk to smart cards and smart card readers. On Linux it is provided by
pcsc-lite: a client library that programs load, and the `pcscd` service that owns the readers. A USB YubiKey
appears to it as a CCID reader with a card inserted, so it also needs the CCID driver.

1. Install the packages for your distribution:

   | Distribution | Packages |
   | --- | --- |
   | Ubuntu | `pcscd`, `libccid` |
   | Fedora | `pcsc-lite`, `pcsc-lite-ccid` |
   | Arch Linux | `pcsclite`, `ccid` |

   An external NFC reader may need its own driver as well.

2. On a system with systemd, let the service start when a program needs it:

   ```bash
   sudo systemctl enable --now pcscd.socket
   systemctl status pcscd.socket
   ```

   The socket should report `active (listening)`. The `pcscd` service itself can show as inactive while
   nothing uses it; it starts when a program connects. On other service managers, start `pcscd` as your
   distribution describes.

3. Optionally, check that the YubiKey's reader is visible. Install `pcsc-tools`, run `pcsc_scan` while no
   program of yours has a session open, and look for a reader with "Yubico" in its name. Press Ctrl+C to stop
   it.

`pcsc_scan` shows that PC/SC can see the reader. It does not prove that a particular application or feature
works on that YubiKey.

## Make libudev available

The SDK finds HID devices through libudev, and it loads the library by its unversioned name, `libudev.so`. Many
systems install only the versioned runtime file, `libudev.so.1`, and provide the unversioned name in a
development package. On Ubuntu, for example, `libudev.so` comes with `libudev-dev`, not with `libudev1`.

Check which names your system has:

```bash
ldconfig -p | grep libudev
```

If the output lists `libudev.so.1` but not `libudev.so`, install your distribution's package that provides
`libudev.so`. When you build a container or deployment image, check the image itself, since a minimal image
often has only the runtime package.

## Give your account access to the HID devices

The kernel exposes each HID interface as a `/dev/hidraw*` device node, and by default only root can open it. The
SDK opens these nodes to identify the YubiKey's HID interfaces, so when your account cannot open them, discovery
leaves the HID interfaces out.

Your distribution may already grant access. A desktop session often gives the logged-in user access to FIDO
devices, and packages such as `libfido2` install udev rules for the FIDO interface. Those rules usually do not
cover the OTP interface, which is why FIDO2 can work while the OTP slots do not. Check what you have before you
add rules of your own.

If your account needs access that the distribution does not give, an administrator can grant it to a dedicated
group. These steps use a group named `yubikey`; any name works.

1. Create the group, if it does not exist yet:

   ```bash
   sudo groupadd yubikey
   ```

2. Create the file `/etc/udev/rules.d/70-yubikey.rules` with this rule, which gives members of the group read
   and write access to every Yubico HID device (Yubico's USB vendor ID is `1050`):

   ```udev
   KERNEL=="hidraw*", SUBSYSTEM=="hidraw", ATTRS{idVendor}=="1050", MODE="0660", GROUP="yubikey"
   ```

3. Reload the rules and apply them to devices already connected:

   ```bash
   sudo udevadm control --reload-rules
   sudo udevadm trigger
   ```

4. Add your account to the group, then log out and back in so the membership takes effect:

   ```bash
   sudo usermod -aG yubikey "$USER"
   ```

5. Unplug the YubiKey and plug it in again.

Add only the accounts that should use YubiKeys. A rule with `MODE="0666"` would let every account on the
computer open them; avoid it. For a service that runs under its own account, add that account to the group and
restart the service. Access to the smart card interface goes through `pcscd`, so these rules do not affect it.

To check the result, list the YubiKey's HID device nodes with their owners and permissions:

```bash
for f in /dev/hidraw*; do
  if udevadm info -q property "$f" 2>/dev/null | grep -q "ID_VENDOR_ID=1050"; then
    ls -l "$f"
  fi
done
```

Each line should show the group `yubikey` and the permissions `crw-rw----`. Some distributions grant further
access through access control lists, which `ls -l` marks with a `+` after the permissions.

## Check the result

Run the [first program](overview-of-sdk.md#a-first-program) from the SDK overview, or print what discovery
finds:

```csharp
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;

foreach (IYubiKey device in await YubiKeyManager.FindAllAsync())
{
    Console.WriteLine($"{device.Name ?? "YubiKey"} {device.SerialNumber}: {device.AvailableConnections}");
}
```

A YubiKey 5 with all its interfaces enabled lists `SmartCard`, `HidFido` and `HidOtp`. If one is missing, the
table below says where to look.

## When it fails

| Situation | What your code sees | What to do |
| --- | --- | --- |
| `pcscd` is not running, or pcsc-lite is not installed | No `SmartCard` interface; with logging on, a warning that the PC/SC service or library is not available | Install the packages and enable `pcscd.socket`, as above. |
| The CCID driver is missing | No `SmartCard` interface, while `pcscd` is running | Install the CCID package for your distribution. |
| `libudev.so` cannot be loaded | No `HidFido` or `HidOtp` interface; with logging on, a warning that the udev library is not available | Install the package that provides the unversioned `libudev.so`. |
| Your account cannot open the `hidraw` devices | No `HidFido` or `HidOtp` interface, or only `HidFido` | Install the udev rule and group membership above, then log in again and replug the YubiKey. |
| Another program holds the smart card, such as `gpg-agent` | Opening a smart card session throws `ConnectionInUseException` | Close the other program and try again. [Sharing the smart card interface](running-on-macos-and-windows.md#sharing-the-smart-card-interface) describes how to coexist with it instead. |
| The application is disabled over USB | The interface is present, but creating a session for that application fails | Check `UsbEnabled` in the device information from the Management application. |

The SDK logs through `Microsoft.Extensions.Logging`. To see its warnings, configure a logger factory as
described in [Logging](../../LOGGING.md) before your first call to the SDK.

## Related

- [Linux setup](../../linux-setup.md): the reference for PC/SC, libudev and HID permissions, including
  service accounts and troubleshooting commands.
- [Running on macOS and Windows](running-on-macos-and-windows.md): smart card sharing, which applies on Linux
  too.
- [Device discovery](../../usage/device-discovery.md): finding YubiKeys and watching for changes.
