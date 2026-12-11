# OATH: Add, list and delete accounts

When someone turns on two-step sign-in at a service, the service shows a QR code, and behind it a link that
starts with `otpauth://`. That link carries everything an authenticator needs: the account name, the service's
name, the secret and the code settings. This page builds a console program that takes such a link, stores the
account on a YubiKey without replacing an existing one, and lists the accounts the YubiKey holds. It then shows
how to add an account from a secret you have already decoded, and how to delete one.

## Before you start

You need:

- .NET 10 and the `Yubico.YubiKit.Oath` package, installed as in
  [Calculate codes](calculate-codes.md#before-you-start).
- A YubiKey with firmware 5.0 or later and the OATH application enabled, reached through its smart card
  interface over USB or an NFC reader.
- Room for one more account: 64 on firmware 5.7 and later, 32 before.
- The OATH password, if one is set. The program asks for it when the YubiKey reports that the application is
  locked.
- The `otpauth://` URI. Reading it from a QR code is up to your program or a library; the SDK takes the text.

[Accounts](accounts.md) explains the settings an account holds and how the YubiKey names it. Read it first if
the term *identifier* below is unfamiliar.

## The otpauth URI

The `otpauth://` format comes from Google Authenticator and is what nearly every service issues. Its shape is:

```text
otpauth://TYPE/LABEL?PARAMETERS
```

For example:

```text
otpauth://totp/Example:alice@example.com?secret=JBSWY3DPEHPK3PXP&issuer=Example&digits=6&period=30
```

| Part | Meaning | How `CredentialData.ParseUri` reads it |
| --- | --- | --- |
| `TYPE` | `totp` or `hotp` | Required, in any case. Anything else is rejected. |
| `LABEL` | `Issuer:AccountName`, or just `AccountName`. Spaces and other special characters are percent-encoded, as in `ACME%20Co:john@example.com`. | Decoded and split at the first colon. |
| `secret` | The shared secret in Base32 | Required. Decoded as described in [Text encodings](../../support/text-encodings.md#base32-for-oath-secrets); it must not decode to nothing. |
| `issuer` | The service's name | Optional. Where it differs from the issuer in the label, the parameter wins. |
| `algorithm` | `SHA1`, `SHA256` or `SHA512` | Optional, in any case; defaults to `SHA1`. |
| `digits` | Number of digits in each code | Optional; defaults to 6. 6, 7 and 8 are accepted. |
| `period` | TOTP time step in seconds | Optional; defaults to 30. Must be positive. HOTP ignores it. |
| `counter` | HOTP starting counter | Optional; defaults to 0. Must be 0 or more. TOTP ignores it. |

The parser is more permissive than the format's description in two places: it accepts seven digits, and a HOTP
URI without a `counter` starts at 0. It applies the same naming rules as any other account, so a label that
cannot round-trip, or an identifier longer than 64 bytes, is rejected while parsing, before any YubiKey is
involved. Every numeric parameter must be a whole number that fits an `int`, even one the account's type
ignores.

`ParseUri` returns a `CredentialData` that owns a decoded copy of the secret. Dispose it when you are done; that
clears the copy. The URI itself is a `string`, which nothing can clear, so do not keep it, log it or show it
longer than necessary.

## The complete program

Connect only the YubiKey you intend to change. This `Program.cs` takes the URI as its only argument and refuses
to store an account when one with the same identifier is already there. A command line can expose the URI in
shell history. In your application, take the URI directly from the QR code reader.

```csharp
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Oath;
using Yubico.YubiKit.Oath.Credentials;

if (args is not [var uri])
{
    Console.WriteLine("Supply one otpauth URI.");
    return;
}

using var data = CredentialData.ParseUri(uri);

var device = await YubiKeyManager.FindFirstAsync(
    interfaces: ConnectionType.SmartCard);
await using var session = await device.CreateOathSessionAsync();

if (session.IsLocked)
{
    using var password = new ConsoleCredentialReader().ReadCredential(
        OathCredentialOptions.ForOathPassword());

    if (password is null)
        return;

    byte[] key = session.DeriveKey(password.Memory);
    try
    {
        await session.ValidateAsync(key);
    }
    finally
    {
        CryptographicOperations.ZeroMemory(key);
    }
}

byte[] id = data.GetId();
var accounts = await session.ListCredentialsAsync();

if (accounts.Any(account => account.Id.Span.SequenceEqual(id)))
{
    Console.WriteLine("An account with that identifier already exists.");
    return;
}

await session.PutCredentialAsync(data);

foreach (var account in await session.ListCredentialsAsync())
{
    string label = account.Issuer is null
        ? account.Name
        : $"{account.Issuer}:{account.Name}";

    Console.WriteLine($"{label} ({account.OathType})");
}
```

## What the program leaves to you

**Whether the account requires touch.** The one-argument `ParseUri` overload creates an account without a touch
requirement. Pass `requireTouch: true` to require a touch. With that setting, the YubiKey
waits for a touch before it calculates each code for the account, so someone who borrows the YubiKey briefly,
or malware on the computer, cannot collect codes unnoticed. The setting cannot be changed later without
adding the account again, so ask the person when you add it. For a TOTP account the SDK can tell later that it
requires touch; for a HOTP account it cannot, as [Accounts](accounts.md#what-an-account-holds) explains.

**What to do about a name that is taken.** The program stops. A program for people might offer to replace the
existing account, which is what `PutCredentialAsync` does on its own, or to add the new one under a different
name by creating a `CredentialData` with another `Name` or `Issuer`.

**Which list to show.** `ListCredentialsAsync` returns each account's name, issuer, type, period and hash
algorithm without calculating anything, so it never needs a touch or advances a HOTP counter. If the YubiKey
reports an algorithm that `OathHashAlgorithm` does not name, `Credential.HashAlgorithm` keeps its numeric value.
For the digit count, use [Calculate codes](calculate-codes.md) instead.

**Where the secret goes.** A service usually shows its secret once. After the YubiKey stores it, nobody can read
it back, not even your program. If the person needs a second YubiKey with the same account, add it to both now;
see [Backing up accounts](backup-accounts.md).

## Add an account from a secret you already decoded

Some services offer the secret as text to type in, and some programs receive it from an enrollment system as
bytes. Build the `CredentialData` yourself in that case. `Base32.Decode` in `Yubico.YubiKit.Core.Utilities`
turns typed Base32 text into bytes; [Text encodings](../../support/text-encodings.md#base32-for-oath-secrets)
covers what it accepts. Use the program's imports and supply an open, unlocked `IOathSession session`, the
decoded secret in a `byte[] secret` that you own, and a `cancellationToken`. Check for a duplicate first, as in
the program above:

```csharp
try
{
    using var credentialData = new CredentialData
    {
        Issuer = "Example",
        Name = "alice@example.com",
        OathType = OathType.Totp,
        HashAlgorithm = OathHashAlgorithm.Sha1,
        Secret = secret,
        Digits = 6,
        Period = 30,
        RequireTouch = true
    };
    await session.PutCredentialAsync(credentialData, cancellationToken);
}
finally
{
    CryptographicOperations.ZeroMemory(secret);
}
```

Setting `Secret` copies the bytes into the `CredentialData`, so clearing your array does not affect it, and
disposing the `CredentialData` clears its copy. `PutCredentialAsync` leaves that copy intact, so you can store
the same object on a second YubiKey before you dispose it.

## Delete an account

`DeleteCredentialAsync` removes one account and its secret from the YubiKey. Pass a `Credential` read from the
same YubiKey; match it by issuer and name, never by position in the list. This fragment assumes an open,
unlocked `IOathSession session`, a `cancellationToken` and the program's imports:

```csharp
IReadOnlyList<Credential> accounts = await session.ListCredentialsAsync(cancellationToken);
Credential? account = accounts.SingleOrDefault(
    candidate => candidate.Issuer == "Example" && candidate.Name == "alice@example.com");
if (account is not null)
{
    await session.DeleteCredentialAsync(account, cancellationToken);
}
```

A deleted account cannot be restored. Before you delete an account the person still uses to sign in, make sure
the service has another way in for them, such as a second YubiKey or recovery codes; otherwise they lose access
to that service. If the YubiKey also holds a TOTP account with the same issuer and name but another period,
both match and `SingleOrDefault` throws rather than pick one; compare `Period` as well to choose.

## When it fails

| Situation | What your code sees | What to do |
| --- | --- | --- |
| The URI is malformed or has a bad setting | `ParseUri` throws `ArgumentException`. It throws `FormatException` when the text is not a URI or a numeric parameter is not a number, and `OverflowException` when a number is too large for an `int`. | Tell the person the code or link could not be read, and ask the service for a new one. |
| The account name breaks the naming rules or is longer than 64 bytes | `ParseUri`, `GetId` or `PutCredentialAsync` throws `ArgumentException` before anything is sent. | Shorten the name or issuer, or build the `CredentialData` with names that round-trip, as described in [Accounts](accounts.md#how-an-account-is-named). |
| `Digits`, `Period` or `Counter` is out of range in a `CredentialData` you built | `PutCredentialAsync` throws `ArgumentOutOfRangeException` before anything is sent. | Use 6 to 8 digits, a positive period, and a counter of 0 or more. |
| An account with the same identifier exists | Nothing: `PutCredentialAsync` replaces it. | Check first, as the program does. |
| The OATH application has a password and the session is locked | `ListCredentialsAsync`, `PutCredentialAsync` and `DeleteCredentialAsync` throw `OathException` with `Reason` set to `OathFailureReason.Locked`. | Call `ValidateAsync` before listing, storing or deleting accounts. |
| The YubiKey is full | `PutCredentialAsync` fails, and the YubiKey keeps its existing accounts. | Ask the person to delete an account they no longer use. |
| A credential from another YubiKey, or from before a reset, is passed to `DeleteCredentialAsync` | `ArgumentException`, and nothing is sent. | List the accounts again on this session and use those objects. |
| Another program is using the YubiKey | `CreateOathSessionAsync` throws `ConnectionInUseException`. | Ask the person to close the other program, then try again. |

## Related

- [Accounts](accounts.md): what an account holds, how it is named, and renaming.
- [Yubico.YubiKit.Oath README](../../../../src/Oath/README.md#add-a-totp-credential-from-an-otpauth-uri): the
  full parsing and Base32 rules.
- [OathTool](../../../../src/Oath/examples/OathTool/README.md): `accounts uri`, `accounts add` and
  `accounts delete` do what this page describes.
- [Migrating from v1: OATH](../../../migration/v1-to-v2.md#oath-add-and-calculate-credentials).
