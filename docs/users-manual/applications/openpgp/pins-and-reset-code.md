# OpenPGP: PINs and Reset Code

The OpenPGP application has three credentials of its own: the User PIN, the Admin PIN and the Reset Code. Every
key operation needs the User PIN, every change to the application needs the Admin PIN, and the Reset Code exists
so that a blocked User PIN can be recovered without handing out the Admin PIN. This matters as soon as your
application uses or provisions a key: a new YubiKey has publicly known PINs, wrong attempts block a PIN, and a
blocked Admin PIN can only be cleared by a reset that erases every key. This page explains what each credential
protects, how attempts are counted, and how to recover.

These credentials belong to OpenPGP alone. The PIV PIN, the FIDO2 PIN and the OATH password are separate, and
changing one leaves the others alone.

## The three credentials at a glance

| | User PIN | Admin PIN | Reset Code |
| --- | --- | --- | --- |
| Who normally knows it | The cardholder | An administrator, or the cardholder on a personal YubiKey | Whoever may unblock the User PIN |
| What it unlocks | Signing, decryption, authentication and attestation with the keys | Changing keys, certificates, touch and PIN policies, the KDF, the Reset Code and the retry limits | Setting a new User PIN |
| Factory value | `123456` | `12345678` | None; it must be set before it can be used |
| Shortest value | 6 bytes | 8 bytes | 8 bytes |
| Failed attempts | Counted; blocks after 3 by default | Counted; blocks after 3 by default | Counted |

The longest value the YubiKey accepts for each is in `PwStatus.MaxLenUser`, `MaxLenAdmin` and `MaxLenReset`, from
`GetPinStatusAsync`. On a YubiKey FIPS Series key with firmware 5.7 or later, the User PIN must be at least 8
bytes unless a [KDF](kdf.md) is set up.

Treat a YubiKey that still has the factory PINs as unprovisioned. Change both PINs, and set a Reset Code if your
recovery process uses one, before the YubiKey holds a key anyone cares about.

## The User PIN and its two modes

The YubiKey keeps two separate verified states for the one User PIN, and `VerifyPinAsync` chooses with its
`useExtendedMode` argument:

- **Signature mode** (`useExtendedMode: false`, the default) allows `SignAsync`, `SignDigestAsync` and
  `AttestKeyAsync`.
- **Other mode** (`useExtendedMode: true`) allows `DecryptAsync`, `AuthenticateAsync` and `AuthenticateDigestAsync`.

Verifying in one mode does not allow the operations of the other. A program that signs and decrypts in one session
verifies twice, with the same PIN. Both modes share one attempt counter.

The signature mode has its own rule, the signature PIN policy: with `PinPolicy.Always`, the verification is used
up by each signature, and the PIN must be verified again before the next one. [Touch and signature
policy](touch-and-signature-policy.md) explains how to set it.

The YubiKey, not the session object, keeps track of what has been verified. Verifications last until the
application is deselected (another application is selected on the connection, or the YubiKey is removed), until
an OpenPGP reset, or, on firmware 5.6 and later, until `UnverifyPinAsync`, which clears both User PIN modes and
leaves Admin PIN verification as it is. Verify in the session that needs it.

## The Admin PIN

`VerifyAdminAsync` verifies the Admin PIN, and the session can then change what the application holds: generate
and import keys, store certificates, set touch and signature policies, set the KDF and the Reset Code, change the
retry limits, and recover the User PIN. Verifying the Admin PIN does not allow key operations; those always need
the User PIN.

The Admin PIN has no recovery credential of its own. Once it is blocked, the only way back is a reset of the
OpenPGP application, which deletes every key. Choose an Admin PIN that will not be forgotten, and store it where
your recovery process can reach it.

## Passing PINs to the SDK

Every method takes its credential as bytes: the UTF-8 encoding of what the person typed. The session borrows the
buffer for the duration of the call and never clears it; clear it yourself afterwards. `OpenPgpCredentialOptions`
gives Core's credential readers suitable limits for each credential (`ForOpenPgpPin`, `ForOpenPgpAdminPin` and
`ForOpenPgpResetCode`). Those count characters, while the YubiKey counts bytes, and a character outside ASCII
takes more than one byte; restricting PINs to ASCII keeps the two in step.

Before it sends a credential, the session checks its length in bytes against the minimum and the maximum the
YubiKey reports, and throws `ArgumentException` when it does not fit, so no attempt is used. When a [KDF](kdf.md)
is set up, the session hashes each credential first, and the check applies to the hash.

## Wrong values and blocking

Each credential has an attempt counter. A wrong value decreases it; a correct one restores it. At zero, the
credential is blocked and the YubiKey rejects even the correct value. `GetPinStatusAsync` reads all three counters
without using an attempt.

When the YubiKey rejects a credential in `VerifyPinAsync`, `VerifyAdminAsync`, `ChangePinAsync`,
`ChangeAdminAsync` or `ResetPinUsingResetCodeAsync`, the session throws `OpenPgpAuthenticationException`. Its
`RetriesRemaining` is the number of attempts left, `0` when the credential is blocked, or `null` when the
session could not find out. The exception derives from `ApduException`, and its `StatusWord` holds the YubiKey's
status. One of those statuses, `0x6982`, can also mean something other than a wrong value; when the count has not
changed since your last attempt, suspect another cause before you ask the person again.

This fragment verifies the User PIN for decryption and tells the person what is left. It assumes an open OpenPGP
session owned by its caller and the PIN in a buffer the caller clears.

```csharp
using Yubico.YubiKit.OpenPgp;

static async Task<bool> TryVerifyForDecryptionAsync(
    IOpenPgpSession session, ReadOnlyMemory<byte> pin, CancellationToken cancellationToken)
{
    try
    {
        await session.VerifyPinAsync(pin, useExtendedMode: true, cancellationToken);
        return true;
    }
    catch (OpenPgpAuthenticationException ex) when (ex.RetriesRemaining is 0)
    {
        Console.WriteLine("The User PIN is blocked. Unblock it with the Reset Code or the Admin PIN.");
        return false;
    }
    catch (OpenPgpAuthenticationException ex)
    {
        Console.WriteLine(ex.RetriesRemaining is int left
            ? $"Wrong PIN. {left} attempt(s) left."
            : "The YubiKey rejected the PIN. Check the attempt counter before trying again.");
        return false;
    }
}
```

Never retry with the same value; each retry costs an attempt. Always ask the person for fresh input.

## Changing PINs and setting the Reset Code

`ChangePinAsync(currentPin, newPin)` and `ChangeAdminAsync(currentPin, newPin)` change a PIN. The YubiKey checks
the current value as part of the command, so no earlier verification is needed. The command sends the two values
back to back, and the YubiKey separates them by the length of the current PIN, which it knows. A current PIN typed
with extra characters at the end is therefore accepted, and the extra characters become the start of the new PIN.
After a change, verify the new PIN once, so a mistake shows up while the person still remembers what they typed.

`SetResetCodeAsync(resetCode)` sets or replaces the Reset Code and needs the Admin PIN verified first. On a YubiKey
without a KDF, passing an empty value removes the Reset Code.

`SetPinAttemptsAsync(userAttempts, resetAttempts, adminAttempts)` sets the three retry limits, each between 1 and
255, and needs the Admin PIN verified first.

## Recovering access

| State | Recovery |
| --- | --- |
| User PIN forgotten or blocked, Reset Code known | `ResetPinUsingResetCodeAsync(resetCode, newPin)`. |
| User PIN forgotten or blocked, Admin PIN known | `VerifyAdminAsync`, then `ResetPinUsingAdminAuthenticationAsync(newPin)`. |
| Reset Code blocked or forgotten | `VerifyAdminAsync`, then `SetResetCodeAsync` with a new code. |
| Admin PIN blocked | `ResetAsync`. Every key and certificate is lost; see [Reset](reset.md). |

Both User PIN recoveries set the attempt counter back to its limit. A Reset Code lets the cardholder or a help
desk recover the User PIN without being able to change keys or policies, which is the reason to have one; on a
personal YubiKey where the cardholder holds the Admin PIN anyway, it adds little.

## Related

- [KDF](kdf.md): how hashing PINs on the computer changes what the YubiKey stores.
- [OpenPGP package README](../../../../src/OpenPgp/README.md#change-credentials-and-prepare-recovery): changing
  credentials and recovering a User PIN.
- [Asking the user for PINs, keys and touch](../../sdk-programming-guide/user-prompts.md): collecting a PIN from
  a person.
- [OpenPgpTool example](../../../../src/OpenPgp/examples/OpenPgpTool/README.md): the `access` commands.
