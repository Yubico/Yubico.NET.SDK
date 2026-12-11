# PIV: Administer a YubiKey with only the PIN

Changing what PIV holds needs the management key, a random 16- to 32-byte value that nobody can type. When the
cardholder administers their own YubiKey, PIN-protected mode lets the PIN stand in for it: the YubiKey keeps a
copy of the management key that it releases only after the PIN is verified, and the session reads that copy and
authenticates with it. This page builds a program that turns the mode on for a provisioned YubiKey and then, in a
new session, authenticates with nothing but the PIN. It also shows how to change the management key, the PIN and
the retry limits without breaking the stored copy, and how to turn the mode off.

Read [PIN-only administration](pin-puk-management-key.md#pin-only-administration) first. It explains the trade-off
you accept: turning the mode on blocks the PUK, so a forgotten PIN can no longer be recovered without a reset.

## Before you start

You need:

- The `Yubico.YubiKit.Piv` package, as described in the [PIV overview](overview.md#what-you-need).
- A YubiKey with firmware 5.3 or later. The mode itself works on 5.0, but the program checks the management-key
  metadata, which needs 5.3.
- The YubiKey's active management key, and an independent backup of it. Install a random key first if the
  YubiKey still has the factory key; the program refuses to protect the factory key, because anyone can
  authenticate with that one without a PIN.
- The PIN.
- Agreement from the people involved that the PUK will be blocked.

## What the YubiKey stores

PIN-protected mode uses two PIV data objects, both of which any program with the management key can write:

- **PRINTED** (`DataObject.PrintedInformation`) holds the copy of the management key. The YubiKey returns its
  contents only after the PIN has been verified.
- **ADMIN DATA** (`DataObject.AdminData`) records which mode is on and that the PUK has been blocked. An older
  PIN-derived setup also keeps its salt here.

`GetPinOnlyModeAsync` reads ADMIN DATA and reports the recorded mode without changing the session's
authentication. The result is a set of flags:

| Value | Meaning |
| --- | --- |
| `None` | No mode is recorded. |
| `PinProtected` | The management key is stored in PRINTED. |
| `PinDerived` | The management key is calculated from the PIN and a salt; see [YubiKeys set up with a PIN-derived key](#yubikeys-set-up-with-a-pin-derived-key). |
| `PinProtectedUnavailable` and `PinDerivedUnavailable`, together | ADMIN DATA is present but not in the expected format, usually because another program overwrote it. Inspect the objects before changing anything. |

`RecoverPinOnlyModeAsync` returns the same type, but with a different meaning: the modes it actually
authenticated with.

## The complete program

Connect only the YubiKey you intend to configure. The program uses the first smart card it finds.
It enables the mode in one session, disposes it, and recovers in a second session, so you can see that
nothing but the PIN carries over. If the mode is already on, it skips straight to recovery, so you can run it
again later. It is a complete `Program.cs` for a project created with `dotnet new console`. It reads the
management key as hexadecimal and the PIN as digits with Core's `ConsoleCredentialReader`, which masks the input
and clears its buffers on disposal.

```csharp
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Piv;

var device = await YubiKeyManager.FindFirstAsync(
    interfaces: ConnectionType.SmartCard);

var reader = new ConsoleCredentialReader();

await using (var setup = await device.CreatePivSessionAsync())
{
    var mode = await setup.GetPinOnlyModeAsync();

    if (mode == PinOnlyMode.None)
    {
        var metadata = await setup.GetManagementKeyMetadataAsync();
        if (metadata.IsDefault || setup.ManagementKeyType is not KeyType type)
        {
            Console.WriteLine("Install and back up a random management key first.");
            return;
        }

        using var key = reader.ReadCredential(
            CredentialReaderOptions.ForHexKey(type.GetKeySizeBytes()) with
            {
                Prompt = "Management key (hex): "
            });
        if (key is null)
            return;

        using var pin = reader.ReadCredential(CredentialReaderOptions.ForPin());
        if (pin is null)
            return;

        await setup.AuthenticateAsync(key.Memory);
        await setup.EnablePinProtectedModeAsync(pin.Memory, key.Memory);

        Console.WriteLine("PIN-protected mode enabled. The PUK is blocked.");
    }
    else if (!mode.HasFlag(PinOnlyMode.PinProtected))
    {
        Console.WriteLine($"Inspect the existing PIN-only mode: {mode}.");
        return;
    }
}

await using var session = await device.CreatePivSessionAsync();
using var cardholderPin = reader.ReadCredential(CredentialReaderOptions.ForPin());
if (cardholderPin is null)
    return;

try
{
    await session.RecoverPinOnlyModeAsync(cardholderPin.Memory);

    Console.WriteLine(session.IsManagementKeyAuthenticated
        ? "Management key authenticated."
        : "Use your backup of the management key.");
}
catch (PivAuthenticationException ex)
{
    Console.WriteLine($"Wrong PIN. {ex.RetriesRemaining} attempts left.");
}
```

`EnablePinProtectedModeAsync` authenticates the key you pass once more, verifies the PIN, writes PRINTED, blocks the PUK
and writes ADMIN DATA, in that order. `RecoverPinOnlyModeAsync` verifies the PIN, reads PRINTED and authenticates
with the key it finds. After it succeeds, the session has both a verified PIN and an authenticated management key.

## What the program leaves to you

**The backup.** Keep the independent backup of the management key. It is how you regain administration if
another program overwrites PRINTED or ADMIN DATA, or if one of the multi-step operations below fails halfway.

**When to recover.** Call `RecoverPinOnlyModeAsync` at the start of every session that changes what PIV holds.
Sessions that only use keys for signing or decryption need the PIN, not the management key, so they do not need
it.

**How to ask for the PIN.** Each wrong PIN costs an attempt, and with the PUK blocked, the last attempt is the
last chance before a reset. Show the remaining count from `PivAuthenticationException.RetriesRemaining` every time, as
[Attempt counters and blocking](pin-puk-management-key.md#attempt-counters-and-blocking) shows.

## Change the management key

Changing the management key with `SetManagementKeyAsync` leaves the old key in PRINTED, and the next recovery
fails. Use `SetManagementKeyWithMetadataAsync` with `ManagementKeyStorage.PinProtected` instead: it installs the
new key and updates the stored copy. It needs an authenticated management key and a verified PIN, both of which
`RecoverPinOnlyModeAsync` provides. This fragment assumes such a session, owned by its caller, on firmware 5.4.2
or later for AES, and a `backUpAsync` delegate that stores the new key where your provisioning system can find
it.

```csharp
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Piv;

static async Task RotateProtectedKeyAsync(
    IPivSession session, Func<ReadOnlyMemory<byte>, Task> backUpAsync, CancellationToken cancellationToken)
{
    byte[] newKey = RandomNumberGenerator.GetBytes(KeyType.Aes192.GetKeySizeBytes());
    try
    {
        await backUpAsync(newKey);
        await session.SetManagementKeyWithMetadataAsync(
            KeyType.Aes192, newKey, ManagementKeyStorage.PinProtected, cancellationToken: cancellationToken);
    }
    finally
    {
        CryptographicOperations.ZeroMemory(newKey);
    }
}
```

Back up the new key before you install it. If the call fails after the key is installed but before PRINTED is
updated, the backup is the only copy of the active key.

## Change the PIN and the retry limits

`ChangePinAsync` changes the PIN and leaves the stored copy valid, because the copy is protected by whichever PIN
is current. Changing the retry limits is different: `SetPinAttemptsAsync` and `SetPinAttemptsWithMetadataAsync`
both set the PIN back to `123456`, after which anyone can read the stored management key, and make the PUK usable
again. Use `SetPinAttemptsWithMetadataAsync`, which also records in ADMIN DATA that the PUK is no longer blocked,
then change the PIN immediately. Neither method blocks the PUK again. To block it, call
`EnablePinProtectedModeAsync(pin, managementKey)` again on the same authenticated session, with
the new PIN and the active management key: it stores the key again, blocks the PUK and records that in ADMIN DATA,
and it keeps the new retry limits. Do not turn the mode off and on instead; turning it off installs the public
factory management key, even if only for a moment.

## Turn the mode off

`DisablePinOnlyModeAsync` requires management-key authentication but takes no PIN or key. It reads ADMIN DATA.
If the record is missing, unrecognizable or shows neither mode, the method returns without writing anything.
Otherwise it restores the public factory key for the active algorithm, then deletes PRINTED and ADMIN DATA.
The PUK stays blocked until you change the retry limits.

Back up a replacement key before turning the mode off so you can install it immediately. This fragment assumes
a caller-owned session authenticated through `RecoverPinOnlyModeAsync`, firmware 5.4.2 or later for AES, and
the same `backUpAsync` delegate.

```csharp
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Piv;

static async Task TurnOffPinProtectedModeAsync(
    IPivSession session, Func<ReadOnlyMemory<byte>, Task> backUpAsync, CancellationToken cancellationToken)
{
    byte[] newKey = RandomNumberGenerator.GetBytes(KeyType.Aes192.GetKeySizeBytes());
    try
    {
        await backUpAsync(newKey);
        await session.DisablePinOnlyModeAsync(cancellationToken);
        await session.SetManagementKeyAsync(KeyType.Aes192, newKey, cancellationToken: cancellationToken);
    }
    finally
    {
        CryptographicOperations.ZeroMemory(newKey);
    }
}
```

## YubiKeys set up with a PIN-derived key

Some YubiKeys were set up by older tools in PIN-derived mode, where the management key is calculated from the
PIN and a salt in ADMIN DATA. The SDK cannot turn that mode on, but it recognizes and uses it:
`GetPinOnlyModeAsync` reports `PinDerived`, and `RecoverPinOnlyModeAsync` authenticates with the derived key.
On such a YubiKey, change the PIN with `ChangePinWithMetadataAsync`, which also installs the matching new derived
key; a plain `ChangePinAsync` leaves the old derived key in place and the next recovery fails. To move to
PIN-protected mode, recover with the PIN and call `SetManagementKeyWithMetadataAsync` with a new random key and
`ManagementKeyStorage.PinProtected`, as in [Change the management key](#change-the-management-key). The SDK
removes the salt as part of that change. Migrate before you change the retry limits:
`SetPinAttemptsWithMetadataAsync` refuses to run while a salt is present.

## When it fails

| Situation | What your code sees | What to do |
| --- | --- | --- |
| The management key you typed is wrong | `AuthenticateAsync` throws `ApduException`. Nothing is written. | Ask again, or use the backup. The management key has no attempt counter. |
| The PIN is wrong when enabling | `EnablePinProtectedModeAsync` throws `PivAuthenticationException`. Nothing is written yet. | Ask for the PIN again; show `RetriesRemaining`. |
| The PIN is wrong when recovering | `RecoverPinOnlyModeAsync` throws `PivAuthenticationException`. | Ask again. The PUK cannot restore a blocked PIN in this mode. |
| You enable or disable the mode without authenticating the management key | `InvalidOperationException`, before anything is sent. | Authenticate first, with the key or through recovery. |
| PRINTED holds a key other than the active one | `RecoverPinOnlyModeAsync` returns `None` and `IsManagementKeyAuthenticated` is `false`. | Authenticate with the backup, then store the right key with `SetManagementKeyWithMetadataAsync`. |
| ADMIN DATA was overwritten by another program | `GetPinOnlyModeAsync` returns `PinProtectedUnavailable` and `PinDerivedUnavailable`. | Read the raw objects with `GetObjectAsync` and decide by hand; authenticate with the backup. |
| A call fails or is canceled partway | For `SetManagementKeyWithMetadataAsync` and `SetPinAttemptsWithMetadataAsync`, the exception message names the failed step and the writes the YubiKey acknowledged. | Read the mode, the credential metadata and the data objects, authenticate with whichever key is actually active, and only then finish the change. |

Enabling, disabling and updating the metadata each send several commands, and the YubiKey cannot roll back a
partial change. After any failure, inspect before you repeat the call: the PUK may already be blocked, ADMIN DATA
may not yet record the mode, or PRINTED may hold a key that no longer matches the active one. Inspect as the last
row says.

## Related

- [PIN, PUK and management key](pin-puk-management-key.md#pin-only-administration): why the mode blocks the PUK,
  and the recovery paths.
- [PIV package README](../../../../src/Piv/README.md#enable-reopen-recover-and-disable-pin-protected-administration):
  the same workflow as a single method.
- [Migrating from v1: enable PIN-only management key mode](../../../migration/v1-to-v2.md#piv-enable-pin-only-management-key-mode).
