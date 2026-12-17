# USB and NFC interfaces

A YubiKey reaches your program through one of a few interfaces, and each YubiKey application is available on
only some of them. This matters to you when you choose which application to use, when your program runs on a
computer where an interface is missing or blocked, and when a session fails to open even though a YubiKey is
plugged in. This page explains which interfaces a YubiKey exposes over USB and NFC, which applications use each
one, how the SDK names them, and what the operating system has to provide before the SDK can use them.

## The three USB interfaces

A YubiKey on USB is a composite device: one physical key that appears to the computer as up to three separate
devices at once.

| Interface | What the computer sees | What it is used for |
| --- | --- | --- |
| Smart card (CCID) | A smart card reader with a card inserted | Every application that exchanges commands in the smart card format: PIV, OATH, OpenPGP, YubiHSM Auth, Security Domain and Management, and on some YubiKeys FIDO2 and OTP as well |
| FIDO HID | A FIDO authenticator | FIDO2, and Management |
| OTP HID | A keyboard, plus a configuration channel | The OTP application: typing one-time passwords and static passwords into whatever has focus, and configuring and querying the two OTP slots; also Management |

CCID (Chip Card Interface Device) is the USB standard for smart card readers. HID (Human Interface Device) is
the USB standard for keyboards, mice and similar devices; the FIDO HID interface is a HID device with its own
usage page (`0xF1D0`), so the operating system does not treat it as a keyboard.

An interface is present only while at least one application that uses it is enabled over USB. If the OTP
application is disabled over USB, the keyboard disappears; if every application that uses the smart card
interface is disabled over USB, so is the smart card reader. The Management application changes which applications are enabled, as described in
[Device information](device-information.md). Changing the set of USB interfaces also changes the USB product ID
the YubiKey reports. Yubico's vendor ID is `0x1050`; the product IDs are:

| USB interfaces present | Product ID | Product string |
| --- | --- | --- |
| OTP | `0x0401` | YubiKey OTP |
| FIDO | `0x0402` | YubiKey FIDO |
| OTP, FIDO | `0x0403` | YubiKey OTP+FIDO |
| CCID | `0x0404` | YubiKey CCID |
| OTP, CCID | `0x0405` | YubiKey OTP+CCID |
| FIDO, CCID | `0x0406` | YubiKey FIDO+CCID |
| OTP, FIDO, CCID | `0x0407` | YubiKey OTP+FIDO+CCID |

You meet these values when you write device rules on Linux or read a USB device list while troubleshooting.

## NFC

A YubiKey with NFC can also be held against an NFC reader. Over NFC there are no separate interfaces: the
reader presents the YubiKey as a contactless smart card, so every application reached over NFC goes through the
smart card interface. That includes FIDO2 and the OTP application, which use HID over USB.

NFC differs from USB in ways your program may notice:

- Commands are exchanged in the short format, in pieces of at most 255 bytes of data each. The SDK splits and
  reassembles them for you; [APDUs](apdu.md) explains how.
- The person holds the YubiKey to the reader for the length of the operation. If they lift it away, the
  operation fails; dispose the session and open a new one once the YubiKey is back on the reader.
- For an operation that needs a touch, the YubiKey treats its presence on the reader as the touch during the
  first 15 seconds of the operation.
- After a period of inactivity, a YubiKey left on a desktop reader can power down. Some readers keep it powered.
  To reconnect, the person removes the YubiKey and places it on the reader again.
- When the person reads the YubiKey with a phone, the YubiKey can also present an NDEF tag: a URL with a
  one-time password appended, such as `https://my.yubico.com/yk/#<OTP>`. That is the OTP application's
  business; it does not involve the SDK.

## Which application uses which interface

Each application session in the SDK uses one interface. When you open a session, the SDK picks the first
interface in the application's default order that the YubiKey exposes. To choose a different one, set
`SessionCreationOptions.PreferredConnectionType`. If the YubiKey does not expose the interface you ask for,
session creation throws `NotSupportedException`; if the application cannot run on it at all, it throws
`ArgumentException`. The SDK does not fall back to another interface when the one it picked fails to open.

| Application | Package | Interfaces the SDK can use | Default order |
| --- | --- | --- | --- |
| Management | `Yubico.YubiKit.Management` | Smart card, FIDO HID, OTP HID | Smart card, FIDO HID, OTP HID |
| PIV, OpenPGP, Security Domain, YubiHSM Auth | One package each | Smart card | Smart card only |
| OATH | `Yubico.YubiKit.Oath` | Smart card | Smart card only |
| FIDO2 | `Yubico.YubiKit.Ctap2`, `Yubico.YubiKit.WebAuthn` | FIDO HID; smart card over NFC, and over USB on firmware 5.8 and later | FIDO HID, smart card |
| OTP | `Yubico.YubiKit.YubiOtp` | Smart card, OTP HID | Smart card, OTP HID |

One row needs a note. The OTP application's
session tries the smart card interface first, but not every YubiKey supports every OTP operation there; for
challenge-response over USB, select `ConnectionType.HidOtp` explicitly, as
[Calculate a challenge-response](../applications/otp/calculate-challenge-response.md) does.

## How the SDK names them

The SDK models the physical key and its interfaces separately:

- **`IYubiKey`** is one physical YubiKey. Discovery groups the interfaces it finds into one `IYubiKey` when it
  can tell they belong to the same key, so a key on USB with all three interfaces is one object, not three.
  `AvailableConnections` lists the interfaces it found, and `SupportsConnection` tests for one. This is the
  object you normally work with.
- **`ConnectionType`** names an interface: `SmartCard`, `HidFido` or `HidOtp`. `Hid` matches either HID
  interface when you filter discovery; to open a connection, use one of the three concrete values.
- **`ISmartCardConnection`**, **`IFidoHidConnection`** and **`IOtpHidConnection`** are open connections to one
  interface, from `IYubiKey.ConnectAsync<TConnection>()`. An application session opens one of these for you, so
  you need them only for [raw access](../sdk-programming-guide/raw-access.md) or to share one connection
  between sessions. `ISmartCardConnection.Transport` reports whether the smart card connection runs over USB
  or NFC.
- **`IHidInterface`** is one HID report interface as the operating system exposes it, found with
  `FindHidInterfaces`, and **`IHidConnection`** is an opened one that sends and receives raw HID reports. The
  operating system's interfaces do not always map one-to-one to the YubiKey's USB interfaces, and these types
  know nothing about which physical key they belong to. They exist for programs that work at the HID report
  level; use `IYubiKey` for everything else.

Within your process, the SDK allows one open connection to a physical YubiKey at a time, across all of its
interfaces. A second attempt throws `ConnectionInUseException` until you dispose the first connection or
session. The SDK also opens the smart card interface exclusively by default, so while your session is open,
other programs cannot use the YubiKey's smart card, and if another program holds it, opening fails with
`ConnectionInUseException` as well.

## What the operating system needs

The SDK talks to each interface through the operating system, so each one has its own prerequisites:

- **Smart card.** The SDK uses the operating system's PC/SC service. Windows and macOS include it. On Linux you
  install `pcscd` and a CCID driver; an external NFC reader may need its own driver too.
- **FIDO HID and OTP HID.** The SDK opens the HID devices directly. On Linux your account needs permission to
  open them, which usually means udev rules; the OTP keyboard interface in particular is often not covered by
  the rules a distribution ships.

When a YubiKey is plugged in but the SDK finds no interface of the type you need, a missing service or
permission is the usual cause. [Running on Linux](../getting-started/running-on-linux.md) and
[Running on macOS and Windows](../getting-started/running-on-macos-and-windows.md) give the setup steps.

## Related

- [APDUs](apdu.md): the command format the smart card interface carries.
- [Device information](device-information.md): which applications a YubiKey supports and has enabled on each
  transport.
- [Core README](../../../src/Core/README.md): discovery, connections and their constraints.
- [Device discovery](../../usage/device-discovery.md): finding and watching YubiKeys.
