# YubiHSM Auth: Management key

The YubiHSM Auth management key decides who can change which credentials a YubiKey holds. It matters to you as
soon as you enroll credentials for real use: every YubiKey arrives with the same publicly known management key, so
until you change it, anyone holding the YubiKey can delete its credentials or add their own. It matters again if
the key is lost or guessed at, because after eight wrong attempts the only way back is a reset that erases every
credential. This page explains what the key protects, how to rotate it, how its attempts are counted, and how to
reset the application.

## What the management key protects

The management key is 16 bytes. Its factory value is 16 zero bytes, and a reset sets it back to that. It
authorizes:

- adding credentials, with `PutCredentialSymmetricAsync`, `PutCredentialDerivedAsync`,
  `PutCredentialAsymmetricAsync` and `GenerateCredentialAsymmetricAsync`;
- deleting credentials, with `DeleteCredentialAsync`;
- setting a credential's password without knowing the old one, with `ChangeCredentialPasswordAdminAsync`
  (firmware 5.8 and later);
- changing the management key itself, with `PutManagementKeyAsync`.

It is not needed to list credentials or to calculate session keys; those need nothing and the credential password
respectively. The session does not remember it: each of these calls takes the key as an argument and sends it to
the YubiKey, which checks it every time.

Generate the management key with a cryptographic random number generator and keep it where your provisioning
system can find it, normally keyed by the YubiKey's serial number. A person who must type it needs 32 hexadecimal
digits; Core's `CredentialReaderOptions.ForHexKey(16)` reads that shape from a console. The SDK borrows the key
buffers you pass and never clears them: clear them with `CryptographicOperations.ZeroMemory` once the awaited call
has finished, including when it fails.

## Attempts and blocking

The management key has eight attempts. A wrong key costs one, and the call throws `HsmAuthAuthenticationException`
with the attempts left in `RetriesRemaining`. A correct key sets the count back to eight. `GetManagementKeyRetriesAsync`
reads the count without spending an attempt.

When the count reaches zero, the management key is blocked: the YubiKey refuses every operation in the list above,
even with the correct key, until the application is reset, and the reset erases every credential. Check the count
before you try a key you are not sure of, and never retry automatically with the same bytes.

## Sample: rotate the management key

Replace the factory key before a YubiKey leaves your control, and rotate it whenever your policy requires. This
method generates a new random key and stores it through a callback before installing it, so that a failure
between the two steps leaves you with a stored key you might not need rather than an installed key you do not
have. Implement the callback with your secret store; it must persist the key with the YubiKey's identity and return
only when it is stored, and it borrows the buffer for the call. The method assumes a discovered `device`, the
current key from your store, which its caller clears, and the default implicit usings.

```csharp
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.YubiHsm;

static async Task RotateManagementKeyAsync(
    IYubiKey device,
    ReadOnlyMemory<byte> currentManagementKey,
    Func<ReadOnlyMemory<byte>, CancellationToken, Task> storeNewKeyAsync,
    CancellationToken cancellationToken)
{
    byte[] newManagementKey = RandomNumberGenerator.GetBytes(16);
    try
    {
        await using HsmAuthSession session = await device.CreateHsmAuthSessionAsync(
            cancellationToken: cancellationToken);

        int retries = await session.GetManagementKeyRetriesAsync(cancellationToken);
        if (retries <= 1)
        {
            throw new InvalidOperationException(
                $"Only {retries} management-key attempt(s) left; check the key before trying it.");
        }

        // Store the new key first, and keep the current one until the change is confirmed.
        await storeNewKeyAsync(newManagementKey, cancellationToken);
        await session.PutManagementKeyAsync(currentManagementKey, newManagementKey, cancellationToken);
    }
    finally
    {
        CryptographicOperations.ZeroMemory(newManagementKey);
    }
}
```

If the call throws `HsmAuthAuthenticationException`, the current key was wrong and nothing changed. If it fails in any
other way, for example because the connection broke, the YubiKey may or may not have installed the new key. Keep both
keys and find out which one is active with a change that changes nothing: `PutManagementKeyAsync` with the same key
as both arguments succeeds only with the active key. Try the new key first. Each wrong guess costs an attempt, so
do not guess beyond the two keys you hold.

## Resetting the application

`ResetAsync` returns YubiHSM Auth to its factory state: it deletes every credential, sets the management key back
to 16 zero bytes, and gives it its eight attempts back. It needs no secret, so anyone holding the YubiKey can run it;
ask for confirmation first. It is the only way to recover from a blocked or lost management key, and it does not
touch the YubiHSM 2: the authentication key objects there stay until you delete them. Other YubiKey applications,
and the Security Domain keys of any secure channel the session runs over, are not affected.

This fragment assumes an open `session` and a `cancellationToken`:

```csharp
await session.ResetAsync(cancellationToken);
```

After the reset, the same session selects the application again and goes on working, so you can enroll new
credentials straight away; install a new management key first. If that refresh fails, the call throws and the
session ends, but the reset has already happened. Open a new session; do not reset again.

## Related

- [Credentials](credentials.md): the operations the management key authorizes.
- [Yubico.YubiKit.YubiHsm README](../../../../src/YubiHsm/README.md#rotate-the-management-key): rotation in brief.
- [HsmAuthTool](../../../../src/YubiHsm/examples/HsmAuthTool/README.md): `access change-management-key` and
  `reset` from the command line.
- [Handling sensitive data](../../sdk-programming-guide/sensitive-data.md): keeping keys out of memory and logs.
