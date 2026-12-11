# PIV: PIN, PUK and management key

Using a PIV key, changing what the PIV application holds, and recovering from a forgotten PIN are each gated by
one of three secrets: the PIN, the PUK or the management key. This matters to you as soon as your application
signs, decrypts or provisions anything, and it matters most before you ship. A new YubiKey arrives with publicly
known values for all three. Too many wrong PIN and PUK attempts lock the cardholder out, and the last way back is
a reset that erases every key in the PIV application. This page explains what each credential protects, how the
YubiKey counts failed attempts, and which recovery paths exist, so you can design provisioning and error
handling around them.

## The three credentials at a glance

| | PIN | PUK | Management key |
| --- | --- | --- | --- |
| Who normally knows it | The cardholder | The cardholder or an administrator | The administrator or provisioning system |
| What it unlocks | Use of private keys, subject to each key's PIN policy | Setting a new PIN when the PIN is forgotten or blocked | Changing what is stored in the PIV application |
| Factory value | `123456` | `12345678` | `010203040506070801020304050607080102030405060708` (hex) |
| Form | 6 to 8 bytes | 6 to 8 bytes | 24 bytes for Triple-DES; 16, 24 or 32 bytes for AES |
| Failed attempts | Counted; blocks after 3 by default | Counted; blocks after 3 by default | Not counted; never blocks |

The factory values are defined by the PIV standard and are the same on every YubiKey. Anyone who reads this page
knows them, so treat a YubiKey that still has them as unprovisioned, and change all three before it holds
anything you care about. `PivSession.DefaultManagementKey` holds the factory management key, for authenticating
to a YubiKey that is new or has just been reset. On firmware 5.3 and later, `GetPinMetadataAsync`,
`GetPukMetadataAsync` and `GetManagementKeyMetadataAsync` each report `IsDefault`, so your application can detect
an unprovisioned YubiKey and send it through setup instead of using it.

## The PIN

The PIN proves that the cardholder is present. The YubiKey asks for it before a private key is used for signing,
decryption or key agreement, according to the PIN policy chosen when that key was generated or imported: `Once`
asks once and then trusts the verified state, `Always` asks before every use, and `Never` does not ask. The PIN
is also required to change the retry limits and to read a PIN-protected management key (both described below).

The YubiKey, not the session object, keeps track of whether the PIN has been verified. Verify the PIN in the
session that performs the private-key operation. For a key with policy `Once`, you can skip the prompt if
[`IsPinVerifiedAsync` returns `true`](access-control.md#how-long-a-verified-pin-lasts).

The SDK passes the PIN to the YubiKey as 6 to 8 bytes and does not restrict their content, so letters and
punctuation work. If you must comply with the federal PIV profile, PINs are 6 to 8 ASCII digits.

## The PUK

The PUK has one job: when the PIN is forgotten or blocked, `UnblockPinAsync(puk, newPin)` sets a new PIN and
restores the PIN's attempt counter. You can use it at any time, not only after the PIN is blocked.
`ChangePukAsync` changes the PUK itself. The PUK does not unlock private keys and does not authorize
administration.

Decide who holds the PUK. If the cardholder holds both PIN and PUK, they can recover from a forgotten PIN on
their own. If an administrator holds the PUK, PIN recovery becomes a help-desk process, and the cardholder
cannot quietly reset their own PIN.

The YubiKey Bio Multi-protocol Edition has no PUK. On that YubiKey, a blocked PIN can be recovered only with the
product's device-wide reset.

## The management key

The management key authorizes changes to what the PIV application holds: generating or importing a key, moving
or deleting a key, storing or deleting a certificate, writing data objects, changing the management key itself,
and changing the retry limits. `AuthenticateAsync` proves the key to the YubiKey through a challenge-response
exchange, so the key itself is never sent. After success, `IsManagementKeyAuthenticated` is `true` until the
session is disposed, a later authentication attempt fails, or PIV is reset. Each new session authenticates
again; until it does, management operations throw `InvalidOperationException` without contacting the YubiKey.

The management key is a symmetric key. Generate it with a cryptographic random number generator and store it
where your provisioning system can retrieve it. Its algorithm depends on the YubiKey:

- The factory key is Triple-DES on firmware before 5.7 and AES-192 on firmware 5.7 and later. The bytes are the
  same in both cases. The session reads the current algorithm when it opens and reports it in
  `ManagementKeyType`.
- `SetManagementKeyAsync` can install a Triple-DES key, or on firmware 5.4.2 and later an AES-128, AES-192 or
  AES-256 key. Prefer AES where the firmware supports it.
- `SetManagementKeyAsync` also accepts `requireTouch: true`, which makes the YubiKey require a touch every time
  the management key is used. The session's touch prompt is not called for management-key authentication, so
  your application must tell the person to touch the YubiKey.

Because the management key has no attempt counter, its only protection against guessing is its strength. That
is why it must be random rather than typed. It also means that losing the management key does not lock
anything: the keys already on the YubiKey keep working with the PIN. What you lose is the ability to change
them. Without the key, the only way to regain administration is a reset, unless PIN-protected mode is enabled
(see [PIN-only administration](#pin-only-administration)).

## Accepting credentials from a person

PIN and PUK values go to the SDK as bytes, so your application chooses how typed text becomes bytes. UTF-8 is
the usual choice. Count the limit in bytes, not characters: `é` takes two bytes, so a six-character PIN can
exceed eight bytes. On firmware 5.7 and later, the YubiKey accepts only bytes `0x00` to `0x7F` in a PUK, so a
PUK that uses any other byte value cannot be set there. Restricting PINs and PUKs to ASCII characters keeps them
valid on every YubiKey and easy to type on any keyboard.

When a person must enter a management key, ask for hexadecimal: 48 hex characters for a 24-byte key. Limiting
it to characters a person can type would throw away most of its strength. The Core credential reader supports
both shapes: `CredentialReaderOptions.ForPin()` and `ForPuk()` accept 6 to 8 digits, and
`CredentialReaderOptions.ForHexKey(24)` decodes a 24-byte key from hex. If your PINs allow letters, supply your
own `CredentialReaderOptions` rather than the digit-only preset.

Whatever you choose, tell the person the rules at the prompt. "Enter PUK" next to an empty box leaves them to
discover by trial and error that their input was the wrong length or format, and each wrong guess costs an
attempt.

The PIV methods borrow every credential buffer you pass and never clear it. Clear it yourself once the awaited
call completes, including when the call fails, and never log it. See
[User interaction](../../../usage/user-interaction.md#acquiring-credentials) for how the credential readers work
and how to keep secret input out of immutable strings.

## Attempt counters and blocking

The YubiKey keeps two numbers for each of the PIN and PUK: the retry limit (the total) and the attempts
remaining. Each wrong value decreases the remaining count. A correct value sets it back to the limit. When it
reaches zero, the credential is blocked, and the YubiKey rejects even the correct value.

Suppose the PIN limit is 4. The cardholder enters a wrong PIN: 3 attempts remain. They enter the correct PIN: the
operation succeeds and 4 attempts remain again. Had they entered three more wrong PINs instead, the PIN would be
blocked, and every operation that needs the PIN would fail until the PIN is unblocked.

`VerifyPinAsync`, `ChangePinAsync`, `ChangePukAsync` and `UnblockPinAsync` report a wrong value by throwing
`PivAuthenticationException`. Its `RetriesRemaining` is the number of attempts left, and 0 means the credential is
blocked. The YubiKey reports at most 15 in that response, so if you set a limit above 15, read the exact count
with `GetPinMetadataAsync` or `GetPukMetadataAsync` (firmware 5.3 and later). `GetPinAttemptsAsync` reads the
PIN's remaining count without using an attempt.

Use the remaining count to decide what to show next, and always ask for fresh input. Never retry automatically
with the same value: each retry burns an attempt. This fragment assumes an open PIV session that its caller owns
and disposes, and a credential reader such as Core's `ConsoleCredentialReader`:

```csharp
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Piv;

static async Task<bool> TryVerifyPinAsync(
    IPivSession session, ISecureCredentialReader reader, CancellationToken cancellationToken)
{
    // Disposing the owner clears the PIN bytes.
    using var pin = reader.ReadCredential(CredentialReaderOptions.ForPin(), cancellationToken);
    if (pin is null)
        return false;

    try
    {
        await session.VerifyPinAsync(pin.Memory, cancellationToken);
        return true;
    }
    catch (PivAuthenticationException ex) when (ex.RetriesRemaining > 0)
    {
        Console.WriteLine($"Wrong PIN. {ex.RetriesRemaining} attempt(s) left before the PIN is blocked.");
        return false;
    }
    catch (PivAuthenticationException)
    {
        Console.WriteLine("The PIN is blocked. Use the PUK to set a new PIN.");
        return false;
    }
}
```

Your application owns the retry policy. When one attempt remains, consider saying so plainly, or offering the
PUK route instead of another PIN attempt.

## Recovering access

Recovery depends on which credentials are still usable:

| State | Recovery |
| --- | --- |
| PIN forgotten or blocked, PUK usable | `UnblockPinAsync(puk, newPin)`. Keys and certificates are kept. |
| PUK blocked, PIN usable | Authenticate with the management key, verify the PIN, then call `SetPinAttemptsAsync`. It restores the factory PIN and PUK; change both straight away. Keys and certificates are kept. |
| PIN and PUK both blocked | `ResetAsync`. Every key, certificate and data object in PIV is lost. |
| Management key lost | `ResetAsync`, unless PIN-protected mode is enabled ([PIN-only administration](#pin-only-administration)). |

A blocked PUK costs nothing while the PIN works: the cardholder keeps using their keys and has lost only the way
to recover a forgotten PIN. Restore that way promptly by changing the retry limits (see
[Changing the retry limits](#changing-the-retry-limits)). If the PIN blocks first, both credentials are blocked,
no key that needs the PIN can be used again, and reset is the only way back.

`ResetAsync` returns the PIV application to its factory state: it deletes the keys in all normal slots and their
certificates, clears the data objects, and sets the PIN, PUK and management key back to the factory values. It
needs no credential, because the YubiKey only accepts a reset once the PIN and PUK are both blocked. The SDK
therefore blocks them first, by spending their remaining attempts, and then sends the reset. Two consequences
follow:

- Anyone holding the YubiKey can reset PIV. Reset protects the keys by destroying them, not by requiring proof
  of ownership. Ask for explicit confirmation before calling it.
- If the operation fails or is canceled partway, the PIN and PUK may already be blocked without the reset having
  happened. Read the counters again before deciding what to do next.

Reset affects only the PIV application; FIDO2, OATH, OpenPGP and the other applications keep their data. The
Yubico attestation key and certificate in slot F9 also survive. On a YubiKey with fingerprints enrolled,
`ResetAsync` throws `InvalidOperationException` before spending any attempts; use the product's device-wide
reset instead.

## Changing the retry limits

`SetPinAttemptsAsync(pinAttempts, pukAttempts)` sets both limits in one call, each between 1 and 255. You cannot
change one without the other. A limit of 1 means a single wrong value blocks the credential. The session must
have authenticated the management key and verified the PIN first.

Every call also sets the PIN back to `123456` and the PUK back to `12345678`, even when the limits do not change.
Until you change them again, the YubiKey is protected only by the public factory values. The change of limits and
the two credential changes that must follow are separate commands, so plan for a failure between them: after any
error, read the credential metadata and finish the changes before the YubiKey leaves your control.

The simplest design is to set the limits once, during initial provisioning, immediately before setting the
cardholder's PIN and PUK. Offer one "set up this YubiKey" step rather than separate "change limits", "change PIN"
and "change PUK" options, so nobody changes the limits on a YubiKey in service and leaves it on the factory PIN
and PUK.

## PIN-only administration

Some deployments cannot hand out a management key: the cardholder administers their own YubiKey, and asking them
to manage a 48-character hex key is unrealistic. PIN-only administration lets the PIN stand in for the management
key. It trades away the separation between "may use the keys" and "may change the keys", so use it only when you
need it.

### PIN-protected mode

In PIN-protected mode, the YubiKey stores the active management key in a data object that it releases only after
the PIN is verified, and records the mode in another data object (ADMIN DATA). The management key is still a
random key; the PIN guards access to it.

To enable the mode, install a random management key, keep an independent backup of it, then authenticate with it
and call `EnablePinProtectedModeAsync(pin, managementKey)`. In later sessions,
`RecoverPinOnlyModeAsync(pin)` verifies the PIN, reads the stored key and authenticates with it, so the session
can administer the YubiKey after the person enters only their PIN. Check `IsManagementKeyAuthenticated`
afterwards. `GetPinOnlyModeAsync` reports the mode recorded in ADMIN DATA and leaves the session's authentication
unchanged.

Enabling the mode blocks the PUK. Anyone who could set a new PIN with the PUK could also read the stored
management key, so the PUK has to go. The consequence is that a forgotten PIN can no longer be recovered: after
the PIN blocks, the only path is reset. Make sure the people affected understand this before you enable the mode.

The stored copy must stay in step with the real management key and PIN. These operations keep it in step:

- To change the management key, verify the PIN and call `SetManagementKeyWithMetadataAsync(type, newKey,
  ManagementKeyStorage.PinProtected)`. `SetManagementKeyAsync` changes only the key on the YubiKey and leaves the
  stored copy stale, so the next recovery authenticates with the wrong key.
- Changing the PIN with `ChangePinAsync` or `ChangePinWithMetadataAsync` leaves the stored key valid.
- `SetPinAttemptsAsync` and `SetPinAttemptsWithMetadataAsync` set the PIN back to `123456`, which anyone can then
  use to read the stored management key, and make the PUK usable again. Change the PIN immediately afterward.
  Prefer `SetPinAttemptsWithMetadataAsync`, which also records in ADMIN DATA that the PUK is no longer blocked.
  To block the PUK again, call `EnablePinProtectedModeAsync` with the new PIN and the active management key.

To leave the mode, authenticate with the management key and call `DisablePinOnlyModeAsync()`.
If ADMIN DATA records a PIN-only mode, the SDK first sets the management key back to the factory value,
then deletes the stored copy and the mode record. The PUK stays blocked until you change the retry limits.
Install a new random management key straight away.

Each of these workflows sends several commands, and the YubiKey has no way to roll back a partial change. If one
fails, read the mode, the credential metadata and the data objects, authenticate with whichever key is actually
active, and only then decide how to finish. This is why you keep the independent backup of the management key
until a fresh session has authenticated with the replacement.

### PIN-derived mode

A YubiKey can also be in PIN-derived mode, in which the management key is calculated from the PIN and a salt
stored in ADMIN DATA. The key is then only as strong as the PIN, and the scheme supports only Triple-DES. The SDK
does not enable PIN-derived mode. It does recognize YubiKeys already configured that way: `GetPinOnlyModeAsync`
reports `PinOnlyMode.PinDerived`, `RecoverPinOnlyModeAsync` authenticates with the derived key, and
`ChangePinWithMetadataAsync` changes the PIN and installs the matching new derived key in one workflow. A plain
`ChangePinAsync` on such a YubiKey leaves the old derived key in place, so the next recovery fails.

To move such a YubiKey to PIN-protected mode, recover with the PIN, then call `SetManagementKeyWithMetadataAsync`
with a new random key and `ManagementKeyStorage.PinProtected`. The SDK removes the derivation salt as part of that
change and leaves the PUK as it is, so a usable PUK can still set a new PIN and, through it, read the stored key.
`SetPinAttemptsWithMetadataAsync` refuses to run while a derivation salt is present, so migrate first if you also
need to change the limits.

## Related

- [Access control](access-control.md): which operations need the PIN, the management key or a touch.
- [Administer a YubiKey with only the PIN](pin-protected-management-key.md): a complete program for PIN-protected
  mode.
- [Reset](reset.md): a complete program that resets PIV after confirmation.
- [PIV package README](../../../../src/Piv/README.md): task-level samples for authenticating, changing
  credentials, PIN-only mode and reset.
- [PivTool example](../../../../src/Piv/examples/PivTool/README.md): an interactive tool that verifies, changes
  and unblocks PINs, changes PUKs and rotates management keys.
- [Migrating from v1: enable PIN-only management key mode](../../../migration/v1-to-v2.md#piv-enable-pin-only-management-key-mode):
  how the v1 call maps to this SDK, with explicit PIN and management-key buffers.
- [User interaction](../../../usage/user-interaction.md): reading credentials from a person and reporting touch.
