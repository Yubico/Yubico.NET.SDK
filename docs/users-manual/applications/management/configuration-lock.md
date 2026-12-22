# Management: Configuration lock

The configuration lock decides who can change a YubiKey's device-wide settings. It matters to you if you issue
YubiKeys and want the configuration you chose, such as which applications are enabled, to stay that way in the
hands of the person who receives the key, or if your program meets YubiKeys that someone else has locked. While a
lock code is set, the YubiKey refuses every configuration write that does not carry the code. This page explains
what the lock protects and what it leaves alone, how to set, use, change and remove the code, and what losing it
means.

## What the lock protects

The lock code guards the writes the Management application accepts: the application sets for USB and NFC, the
timeouts, the device flags, NFC restriction, and the lock code itself. Each of those writes must carry the
current code in `SetDeviceConfigOptions.CurrentLockCode`. The code authorizes only the write it travels with;
the session does not stay unlocked afterwards, and the lock stays in place until a write removes it.

The lock leaves alone:

- **Reading.** Anyone can read the device information. `DeviceInfo.IsLocked` reports whether a code is set,
  so your program can tell before it tries to write.
- **The applications themselves.** The keys, credentials and secrets in PIV, FIDO2, OATH, OpenPGP and the other
  applications are protected by those applications' own PINs, passwords and management keys, and each
  application's own reset still works on a locked YubiKey. Locking the configuration stops someone from turning
  an application off or on; it does not stop them from using or resetting one that is on.

## The lock code

The lock code is 16 bytes. Treat it like a key rather than a password: generate it with a cryptographic random
number generator, and store it where your provisioning system can find it again, normally keyed by the
YubiKey's serial number. Whether every YubiKey gets its own code or a batch shares one is your decision: a
shared code is simpler to manage, and a leaked shared code unlocks every key that has it.

A person who has to type the code needs 32 hexadecimal digits. Core's `CredentialReaderOptions.ForHexKey(16)`
reads that shape from a console, as the program in
[Enable and disable applications](enable-and-disable-applications.md#the-complete-program) shows.

The SDK borrows the lock-code buffers you pass and never clears them. Keep them unchanged until the awaited
call has finished, then clear them with `CryptographicOperations.ZeroMemory` in a `finally` block, including
when the call fails, and never log them.

## Losing the lock code

The YubiKey offers no way to read the lock code back and no way to remove the lock without it. No reset removes
it: the application resets leave it alone, and so does the device-wide reset of the YubiKey Bio Multi-protocol
Edition. A YubiKey whose lock code is lost keeps the configuration it has for the rest of its life. It keeps
working, every enabled application stays usable, and the applications can still be reset; what is gone is the
ability to change which applications are enabled or any other setting. Store the code before you set it, and
keep the old one until a write with the new one has succeeded.

## Setting, using, changing and removing the code

Everything happens through `SetDeviceConfigAsync`, by combining the two lock-code options:

| Task | `CurrentLockCode` | `NewLockCode` |
| --- | --- | --- |
| Lock an unlocked configuration | `null` | 16 bytes, not all zero |
| Change any other setting while locked | The current code | `null` |
| Change the code | The current code | The new code |
| Remove the lock | The current code | 16 zero bytes |

A write can change settings and the lock at once: put the settings in the `DeviceConfig` and the codes in the
options. To change only the lock, pass an empty `new DeviceConfig()`, which leaves every setting as it is.

### Lock a YubiKey

This method locks an unlocked YubiKey with a new random code. It stores the code through a callback before it
sends it, so that a failure between the two steps leaves you with a stored code you might not need rather than a
lock you cannot open. Implement the callback with your secret store; it must persist the code durably and return
only when it has. The method assumes a discovered `device` and the default implicit usings.

```csharp
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Management;

static async Task LockConfigurationAsync(
    IYubiKey device,
    Func<int, ReadOnlyMemory<byte>, CancellationToken, Task> storeLockCodeAsync,
    CancellationToken cancellationToken)
{
    byte[] lockCode = RandomNumberGenerator.GetBytes(16);
    try
    {
        await using ManagementSession session = await device.CreateManagementSessionAsync(
            cancellationToken: cancellationToken);

        DeviceInfo info = await session.GetDeviceInfoAsync(cancellationToken);
        if (info.IsLocked)
        {
            throw new InvalidOperationException("The configuration is already locked.");
        }

        if (info.SerialNumber is not int serial)
        {
            throw new InvalidOperationException("This YubiKey reports no serial number to store the code under.");
        }

        // Store the code first: the YubiKey never gives it back.
        await storeLockCodeAsync(serial, lockCode, cancellationToken);

        await session.SetDeviceConfigAsync(
            new DeviceConfig(),
            new SetDeviceConfigOptions { NewLockCode = lockCode },
            cancellationToken);

        if (!(await session.GetDeviceInfoAsync(cancellationToken)).IsLocked)
        {
            throw new InvalidOperationException("The YubiKey did not report the configuration as locked.");
        }
    }
    finally
    {
        CryptographicOperations.ZeroMemory(lockCode);
    }
}
```

The program on [Enable and disable applications](enable-and-disable-applications.md#the-complete-program) shows
the second row of the table: an ordinary write that carries the current code.

### Change or remove the code

These fragments assume an open Management `session` on a locked YubiKey, a `cancellationToken`, the `using`
directives above, and two 16-byte buffers your code owns and clears afterwards: `currentCode`, loaded from your
secret store, and, for a change, `newCode`, already stored there. To change the code:

```csharp
await session.SetDeviceConfigAsync(
    new DeviceConfig(),
    new SetDeviceConfigOptions { CurrentLockCode = currentCode, NewLockCode = newCode },
    cancellationToken);
```

To remove the lock, send 16 zero bytes as the new code:

```csharp
await session.SetDeviceConfigAsync(
    new DeviceConfig(),
    new SetDeviceConfigOptions { CurrentLockCode = currentCode, NewLockCode = new byte[16] },
    cancellationToken);
```

An empty buffer is not a request to remove the lock: both options must hold exactly 16 bytes when they are not
`null`, and the session throws `ArgumentException` before sending anything otherwise. After either write, read
the device information again and check `IsLocked` before you discard the old code.

## What happens if…

- **…the code is wrong or missing on a locked YubiKey.** The YubiKey rejects the write and the call throws;
  nothing changes. Load the code again from your store rather than retrying the same bytes.
- **…the call fails or is cancelled after the YubiKey received it.** The write may or may not have been applied,
  and cancellation does not roll it back. Read `IsLocked` and, if you were changing the code, try each of the two
  codes you hold on the next write. This is why you keep the old code until the new one is confirmed.
- **…the YubiKey was locked before it reached you.** YubiKeys ordered from Yubico with custom programming can
  arrive with a lock code already set. If `IsLocked` is `true` on a key you just received, ask whoever ordered
  it for the code.

## Related

- [Device information: configuration settings](../../yubikey-reference/device-information.md#configuration-settings):
  `IsLocked` and the other settings the YubiKey reports.
- [Yubico.YubiKit.Management README](../../../../src/Management/README.md#lock-the-configuration): the lock
  contract in brief.
- [ManagementTool](../../../../src/Management/examples/ManagementTool/README.md): an interactive example with a
  menu to set, change and remove the lock code.
- [Handling sensitive data](../../sdk-programming-guide/sensitive-data.md): keeping the lock code out of
  memory and logs.
