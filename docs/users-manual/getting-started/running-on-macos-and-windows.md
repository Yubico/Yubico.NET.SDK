# Running on macOS and Windows

Windows and macOS include everything the SDK needs to reach a YubiKey: a smart card service (PC/SC) and HID
support are part of the operating system, so after you install .NET 10 and the packages, your program can find
YubiKeys without further setup. What remains is how your program shares the YubiKey with other software on the
same computer. Read this page when you deploy alongside other smart card software, or when a session fails to
open because something else has the YubiKey.

## What each operating system provides

| | Windows | macOS |
| --- | --- | --- |
| Smart card interface | The Windows smart card service | The macOS PC/SC framework |
| FIDO HID and OTP HID | The Windows HID driver | IOKit |
| Setup before first use | None | None |

The SDK also needs its native component, `Yubico.NativeShims`, which NuGet installs with Core. When you publish,
deploy the complete publish output so the component is included.

## Sharing the smart card interface

This section applies on Linux too.

By default, the SDK opens the smart card interface exclusively. While your session is open, no other program
can use the YubiKey's smart card applications, and no other program can change which application is selected
underneath your session. The other side of that rule is that when another program already holds the smart card,
opening a session fails with `ConnectionInUseException`; the SDK does not retry with shared access. Programs
that commonly hold a smart card are `gpg-agent`, web browsers and the operating system's own smart card
services.

When that happens, you have two choices:

- **Ask the person to close the other program, then try again.** This keeps your session isolated, and suits
  short tasks such as provisioning a YubiKey.
- **Open the smart card interface in shared mode.** Choose this when your program must run alongside other
  smart card software. Set the policy once, at startup, before your program first looks for YubiKeys:

  ```csharp
  using Yubico.YubiKit.Core.Abstractions;
  using Yubico.YubiKit.Core.Devices;
  using Yubico.YubiKit.Core.Transports.SmartCard;

  // Before the first discovery or monitor, so every connection uses this policy.
  SmartCardConnectionFactory.DefaultSharing = SmartCardSharing.ExclusiveWithSharedFallback;

  IYubiKey? device = await YubiKeyManager.FindFirstOrDefaultAsync();
  ```

  `ExclusiveWithSharedFallback` tries for exclusive access first and accepts shared access when another program
  holds the card. `Shared` opens shared from the start. Changing the policy later does not reconfigure YubiKeys
  or connections the SDK has already set up, which is why you set it before discovery.

In shared mode, another program can talk to the same YubiKey while your session is open. It can select a
different application, which disturbs your session's next command, and it shares the application state your
session relies on, such as a PIN the YubiKey has already verified. Use shared mode only when you accept that.

If discovery ran while another program held the smart card, the SDK may not have been able to read the YubiKey's
information, and its `SerialNumber` can be `null`. After the other program releases the YubiKey, look for the
YubiKey again; the new result reads the information afresh. [PC/SC sharing
policy](../../../src/Core/README.md#pcsc-sharing) in the Core README has the full details.

## HID access on Windows

When Windows refuses to open one of the YubiKey's HID interfaces, opening the connection throws
`UnauthorizedAccessException`. The message names two possible causes: another process holds the interface
exclusively, or the environment requires your process to run as Administrator to open YubiKey HID devices.
Close other software that may be using the YubiKey first. Whether elevation is needed depends on the Windows
configuration, so do not assume that every user must run your program as Administrator.

`SdkPlatformInfo.IsElevated` tells you whether your process is running as Administrator, for example to choose
the message you show. It does not tell you whether a particular HID interface can be opened.

## When it fails

| Situation | What your code sees | What to do |
| --- | --- | --- |
| Another program holds the smart card | Opening a smart card session throws `ConnectionInUseException` | Close the other program and try again, or use shared mode as described above. |
| A YubiKey found during contention has no serial number | `SerialNumber` is `null` | Look for the YubiKey again after the other program releases it. |
| Windows denies access to a HID interface | Opening the connection throws `UnauthorizedAccessException` | Close other software using the YubiKey; if the environment requires it, run the program as Administrator. |

## Related

- [Core package README](../../../src/Core/README.md#pcsc-sharing): the sharing policies and
  their consequences in full.
- [Running on Linux](running-on-linux.md): the setup Linux needs before the SDK can find a YubiKey.
- [Native AOT](../../NATIVE-AOT.md#consumer-deployment): publishing and deploying a native executable.
