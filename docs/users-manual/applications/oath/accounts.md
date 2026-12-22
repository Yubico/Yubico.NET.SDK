# OATH: Accounts

An OATH account on a YubiKey holds the secret a service issued, plus the few settings that decide how its codes
are calculated. This matters to you as soon as your program adds, lists or renames accounts. The YubiKey
identifies each account only by a name built from its issuer, account name and period, so two accounts that
end up with the same name replace each other without warning. And once an account is stored, nothing can
read its secret back, so a mistake in its settings can only be fixed by enrolling the account again. This
page explains what an account holds, how it is named, and what the SDK can tell you about it later.

## What an account holds

The SDK uses two types for an account. You fill in a `CredentialData` to add one; `ListCredentialsAsync` and
`CalculateAllAsync` return a `Credential` for each account already stored. The `Credential` carries only what
the YubiKey reports back:

| Setting | When you add it (`CredentialData`) | When you read it back (`Credential`) |
| --- | --- | --- |
| Account name | `Name`, required. Usually the person's user name or email address at the service. | `Name` |
| Issuer | `Issuer`: the service's name, or `null` for none. | `Issuer` |
| Type | `OathType`, required: `OathType.Totp` or `OathType.Hotp`. | `OathType` |
| Period | `Period`, the TOTP time step in seconds. Defaults to 30; ignored for HOTP. | `Period`; 0 for a HOTP account. |
| Digits | `Digits`, 6 to 8. Defaults to 6. | `Digits` from `CalculateAllAsync` when reported; `null` from `ListCredentialsAsync`. |
| Algorithm | `HashAlgorithm`, required: `Sha1`, `Sha256` or `Sha512`. | `HashAlgorithm` from `ListCredentialsAsync`; `null` from `CalculateAllAsync`. |
| Touch | `RequireTouch`: whether the YubiKey waits for a touch before it calculates a code. Defaults to `false`. | `IsTouchRequired`; see below. |
| Counter | `Counter`, the HOTP counter's starting value, 0 to `int.MaxValue`. Defaults to 0; ignored for TOTP. | Not reported. |
| Secret | `Secret`, required: the decoded bytes, not Base32 text. | Never. |

Take every value from what the service issued. Most services use SHA-1, six digits and a 30-second period, and
an `otpauth://` URI that leaves a setting out means that default; [Add, list and delete
accounts](add-accounts.md#the-otpauth-uri) describes the URI. A mismatch in any of these settings produces codes
that look valid but that the service rejects, and the YubiKey cannot tell you which setting is wrong.

If you need both settings, match the two results by `Credential` equality. A missing value means the command
did not report it, so do not substitute the defaults for adding an account. `RenameCredentialAsync` carries
both values from the credential you pass to the one it returns.

`IsTouchRequired` also depends on where the `Credential` came from. `CalculateAllAsync` reports `true` or `false`
for each TOTP account. `ListCredentialsAsync` does not learn it, so every account it returns has `null`. A HOTP
account always reports `false`, even when it requires touch, because the YubiKey does not say. [Calculate
codes](calculate-codes.md#calculate-one-account-on-request) explains what that means for your prompts.

## How an account is named

The YubiKey stores each account under a single text identifier of at most 64 bytes in UTF-8, and it allows
only one account per identifier. The SDK builds the identifier from the issuer, the account name and, for a
TOTP account whose period is not 30 seconds, the period. Yubico Authenticator and other Yubico tools use the
same convention, so they show the same issuer and name.

| Account | Identifier on the YubiKey |
| --- | --- |
| TOTP, issuer `Example`, name `alice@example.com`, period 30 | `Example:alice@example.com` |
| The same with period 60 | `60/Example:alice@example.com` |
| HOTP, issuer `Example`, name `alice@example.com` | `Example:alice@example.com` |
| TOTP, no issuer, name `alice` | `alice` |

Two consequences follow:

- **Adding an account replaces any account with the same identifier.** `PutCredentialAsync` does not check
  first. A HOTP account and a 30-second TOTP account with the same issuer and name share an identifier, so
  either replaces the other; a 60-second TOTP account does not. To keep both, compare the new account's
  `CredentialData.GetId()` with the `Id` of each listed account before you add it, as the program in [Add, list
  and delete accounts](add-accounts.md#the-complete-program) does, and ask the person what to do.
- **The 64-byte limit counts the whole identifier**, including the issuer, the colon and any period prefix, in
  UTF-8 bytes. A name with non-Latin characters reaches the limit sooner than its character count suggests.

The name must survive being turned into an identifier and read back unchanged. Use a non-empty name, and an
issuer that is either `null` or non-empty. Colons and slashes are allowed where they cannot be misread: an
account with issuer `Example` and name `a:b` works, but name `a:b` with no issuer would read back as issuer `a`,
and a 30-second TOTP account named `30/demo` with no issuer would read back with a period of 30 and the name
`demo`. The SDK checks every identifier before it sends anything and throws `ArgumentException` when the name
or issuer breaks these rules or the identifier is too long.

A YubiKey can also hold accounts added by other tools. The SDK reads their identifiers with the same
convention. A TOTP account whose identifier starts with a period of 0, or one too large to be a period, is left
out of the results of `ListCredentialsAsync` and `CalculateAllAsync`, and the SDK logs a warning.

## Which YubiKey an account belongs to

A `Credential` records the YubiKey it was read from in `DeviceId`, a value the OATH application derives from its
own random salt. Two `Credential` objects are equal when both `DeviceId` and the raw identifier in `Id` match, so
you can use them as dictionary keys. The session refuses a `Credential` from another YubiKey: `CalculateCodeAsync`,
`DeleteCredentialAsync` and `RenameCredentialAsync` throw `ArgumentException` without sending anything, so a
stale object cannot act on a different account that happens to share its name. Resetting the OATH application
gives it a new salt and a new `DeviceId`, which makes every `Credential` read before the reset stale.

## Renaming an account

`RenameCredentialAsync` gives an account a new issuer and name on firmware 5.3.1 and later; on older firmware it
throws `NotSupportedException`. It keeps everything else: the secret, type, period, digits, algorithm, touch
setting and counter. The method returns a new `Credential` with the new name and leaves the one you passed
unchanged, so use the returned object from then on. This fragment assumes an open, unlocked `session`, a
`credential` read from it, and a `cancellationToken`:

```csharp
if (session.IsSupported(OathSession.Features.RenameCredential))
{
    Credential renamed = await session.RenameCredentialAsync(
        credential, "Example", "alice@example.org", cancellationToken);
    Console.WriteLine($"Renamed to {renamed.Issuer}:{renamed.Name}");
}
```

The new identifier follows the same rules as a new account, and it keeps the account's period prefix. To change
anything other than the name, delete the account and add it again. That needs the secret, which you cannot read
from the YubiKey; usually it means setting up the account at the service again.

## How many accounts fit

A YubiKey with firmware 5.7 or later holds up to 64 OATH accounts; one with earlier firmware holds 32. Adding an
account to a full YubiKey fails, and the YubiKey keeps its existing accounts. These accounts are separate from
the two slots of the OTP application, which do not count against the limit.

## Related

- [Yubico.YubiKit.Oath README: credential names and renaming](../../../../src/Oath/README.md#credential-names-and-renaming):
  the exact naming rules.
- [Calculate codes](calculate-codes.md): what the period and touch settings mean when codes are calculated.
- [Migrating from v1: OATH](../../../migration/v1-to-v2.md#oath-add-and-calculate-credentials).
