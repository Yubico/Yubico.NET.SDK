# OATH: Calculate codes

An authenticator app shows the current one-time code for each account the person has stored. On a YubiKey,
those accounts live in the OATH application, and the YubiKey calculates every code itself: the account
secrets never leave the device. This page builds a console program that finds a YubiKey, unlocks the OATH
application if it has a password, and prints the time-based codes, asking for a touch where required. It leaves
counter-based accounts for the person to request so their counters advance only when needed.

## Before you start

You need:

- .NET 10 and the `Yubico.YubiKit.Oath` package, which brings `Yubico.YubiKit.Core` with it:

  ```bash
  dotnet add package Yubico.YubiKit.Oath --prerelease
  ```

  On Linux, also set up [PC/SC and reader support](../../../linux-setup.md#pcsc-for-smartcard-access).
- A YubiKey with firmware 5.0 or later and the OATH application enabled. The SDK reaches OATH only through
  the YubiKey's smart card interface, over USB or an NFC reader.
- At least one account stored on the YubiKey. To add one from an `otpauth://` URI, see
  [Add, list and delete accounts](add-accounts.md).
- The OATH password, if one is set. You do not need it in advance: the program asks for it only when the
  YubiKey reports that the application is locked. [Password protection](password.md) explains it.
- Someone at the YubiKey, if any account requires touch.
- A correct clock on the computer. The next section explains why.

## How the YubiKey calculates a code

Each account, which the SDK calls a *credential*, holds a secret and a type. To get a code, the computer
sends the YubiKey a challenge; the YubiKey combines it with the secret and returns a code of six to eight
digits. What the challenge is depends on the type:

- **TOTP** (time-based) codes change every *period*, usually 30 seconds. The SDK builds the challenge from
  the computer's clock. If that clock is wrong, the YubiKey still returns a code, but the service rejects it;
  the SDK reports no error.
- **HOTP** (counter-based) codes come from a counter stored on the YubiKey. Every calculation uses the
  next counter value, whether or not anyone types the code in.

Separately, an account can require touch. The person who added it chose this; you cannot change it when
calculating. For such an account the YubiKey waits until someone touches it before it answers.

`CalculateAllAsync` asks the YubiKey for every code in one call. Because of the two rules above, the YubiKey
leaves some accounts out and the SDK returns `null` for them:

| Account | What `CalculateAllAsync` returns | What your program does |
| --- | --- | --- |
| TOTP, 30-second period | The code | Show it. |
| TOTP, other period (such as 15 or 60 seconds) | The code for that account's own period | Show it; refresh it on its own schedule. |
| TOTP that requires touch | `null` | Calculate it with `CalculateCodeAsync` and ask the person to touch the YubiKey. |
| HOTP | `null` | Calculate it with `CalculateCodeAsync` only when the person asks for that code. |

To display how many digits to expect, read `Credential.Digits` on each dictionary key. Even when the code is
`null`, the YubiKey can report a count of 6 to 8 for a HOTP or touch-required account. If it omits the count,
`Digits` is `null`. Use `ListCredentialsAsync` if you also need the hash algorithm.

A good moment to calculate a HOTP code is when the person selects the account or presses a **Show code**
button. Each calculation advances the counter on the YubiKey, and a service accepts codes only within a
limited distance ahead of its own counter. If your program calculates codes nobody uses, the YubiKey's counter
moves past that distance and the service rejects the account's codes.

The YubiKey tells the SDK which TOTP accounts require touch, but not which HOTP accounts do. A HOTP account
can still require touch; the SDK cannot know it in advance. The
[Calculate one account on request](#calculate-one-account-on-request) section shows what that means for your
prompt.

## The complete program

This `Program.cs` uses the first YubiKey with a smart card interface. It keeps a session open to unlock OATH
and calculate individual codes that need a touch. For a bulk calculation alone on a YubiKey without an OATH
password, see [Keep TOTP codes current](#keep-totp-codes-current).

```csharp
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Sessions;
using Yubico.YubiKit.Oath;
using Yubico.YubiKit.Oath.Credentials;

var device = await YubiKeyManager.FindFirstAsync(
    interfaces: ConnectionType.SmartCard);

await using var session = await device.CreateOathSessionAsync(
    new SessionCreationOptions { UserPresencePrompt = new TouchPrompt() });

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

var codes = await session.CalculateAllAsync();

foreach (var (account, code) in codes.OrderBy(entry => entry.Key))
{
    string label = account.Issuer is null
        ? account.Name
        : $"{account.Issuer}:{account.Name}";

    if (account.OathType == OathType.Hotp)
    {
        Console.WriteLine($"{label}: calculate on request");
        continue;
    }

    if (code is not null)
    {
        Console.WriteLine($"{label}: {code.Value}");
        continue;
    }

    if (account.IsTouchRequired is true)
    {
        try
        {
            var touched = await session.CalculateCodeAsync(account);
            Console.WriteLine($"{label}: {touched.Value}");
        }
        catch (OathException ex) when (
            ex.Reason == OathFailureReason.Locked && !session.IsLocked)
        {
            Console.WriteLine($"{label}: no touch received");
        }
    }
}

sealed class TouchPrompt : IUserPresencePrompt
{
    public ValueTask OnUserPresenceRequestedAsync(
        UserPresenceContext context, CancellationToken ct)
    {
        Console.WriteLine($"Touch your YubiKey for {context.Scope}.");
        return ValueTask.CompletedTask;
    }
}
```

## What the program leaves to you

**Which YubiKey.** `FindFirstAsync` looks once and throws `InvalidOperationException` if nothing matches. It does not
wait for someone to insert a YubiKey, and with several YubiKeys connected the order is not stable. To let
the person choose a YubiKey or to react when one is inserted, see
[Device discovery](../../../usage/device-discovery.md).

**How to ask for the password.** The OATH password unlocks the whole application, not one account. The SDK
never sends the password itself: `DeriveKey` turns it into a 16-byte access key, and `ValidateAsync` proves
to the YubiKey that you know that key. You own both buffers. The program reads the password into a buffer
that clears itself on disposal and clears the access key in `finally`, so neither stays in memory after a
failed attempt. `ConsoleCredentialReader` masks the typing in a terminal; when input is redirected it reads a
`string` instead, which it cannot clear. In a graphical app, read the password into a `byte[]` you control and
clear it with `CryptographicOperations.ZeroMemory` the same way; avoid holding it in a `string`.

**How to ask for a touch.** The SDK calls your `IUserPresencePrompt` just before a calculation that needs a
touch, with the account's `issuer:name` in `context.Scope`. Show your message and return at once; the
YubiKey, not your callback, waits for the touch. To remove the message afterwards, also implement
`OnUserPresenceResolvedAsync`, which the SDK calls when the calculation ends. `CalculateAllAsync` never waits
for a touch, so it never calls your prompt. For prompts in general, see
[Asking the user for PINs, keys and touch](../../sdk-programming-guide/user-prompts.md#writing-a-touch-prompt).

**Where codes go.** A code is a credential for as long as it is valid. Show it to the person who asked and
do not write codes, passwords or access keys to logs. `Code.Value` is a `string`, so the SDK cannot clear it
for you; keep references to it short-lived. To show how long a code is valid, see
[Keep TOTP codes current](#keep-totp-codes-current).

## Calculate one account on request

Use this for a HOTP account, or to retry a touch account the person did not touch in time. The fragment
assumes the program's imports, an open, unlocked `IOathSession session`, a `Credential credential` taken from
the keys of the `CalculateAllAsync` result, and a `cancellationToken`.

```csharp
try
{
    Code code = await session.CalculateCodeAsync(credential, cancellationToken: cancellationToken);
    Console.WriteLine(code.Value);
}
catch (OathException ex) when (ex.Reason == OathFailureReason.Locked && !session.IsLocked)
{
    Console.WriteLine("The YubiKey saw no touch. Ask for the code again.");
}
```

Take the credential from `CalculateAllAsync`, not from `ListCredentialsAsync`. The SDK calls your prompt only
when the credential's `IsTouchRequired` is `true`, and only the bulk calculation fills it in. A credential
from `ListCredentialsAsync` has `IsTouchRequired` set to `null`: the YubiKey still waits for a touch, but the
SDK does not call your prompt, so nothing tells the person to touch it.

HOTP accounts are the exception to that rule. `IsTouchRequired` is `false` for every HOTP account, even one
that requires touch, so the SDK calls no prompt before the YubiKey starts waiting. If the people using your
program may store HOTP accounts that require touch, tell them they may need to touch the YubiKey whenever
they ask for a HOTP code.

## Keep TOTP codes current

`Code.ValidFrom` and `Code.ValidTo` give the start and the end of a TOTP code's period in Unix seconds; the
code is valid from `ValidFrom` up to, but not including, `ValidTo`. When the current time reaches an
account's `ValidTo`, calculate again. Accounts with different periods expire at different times, so
schedule each refresh from its own `ValidTo` rather than on a fixed 30-second timer. A HOTP code has no
expiry and its `ValidTo` is `long.MaxValue`; do not format it as a date. These values describe the YubiKey's
side only: each service decides how much clock drift it accepts.

Decide how long to keep the session open. The session owns the connection that `CreateOathSessionAsync`
opened, and disposing the session closes it. While it is open, your program holds the YubiKey's smart card
interface and other programs cannot use it. If you close the session between refreshes, the next session
starts locked again, so a password-protected YubiKey means either asking for the password again or keeping
the access key in memory between refreshes. Whichever you choose, finish each call before starting the next
one on the same session, and let `await using` dispose the session when you are done.

For a YubiKey without a password, `device.CalculateAllOathCodesAsync(cancellationToken: cancellationToken)`
opens a session, calls `CalculateAllAsync`, and disposes the session in one call, which suits a refresh that
does not hold the YubiKey in between.

## When it fails

| Situation | What your code sees | What to do |
| --- | --- | --- |
| No YubiKey with a smart card interface is connected | `FindFirstAsync` throws `InvalidOperationException` without waiting for insertion. | Ask the person to insert a YubiKey and try again, or watch for insertion as described in [Device discovery](../../../usage/device-discovery.md). |
| Another program is using the YubiKey | `CreateOathSessionAsync` throws `ConnectionInUseException`. | Ask the person to close the other program, or dispose your own other session, then try again. |
| The YubiKey has no accounts | `CalculateAllAsync` returns an empty dictionary. | Say that there is nothing to show, or offer to add an account. |
| The OATH application has a password and the session is still locked | `IsLocked` is `true` after the session opens. `CalculateAllAsync` and `CalculateCodeAsync` throw `OathException` with `Reason` set to `OathFailureReason.Locked`. | Call `ValidateAsync` before calculating. |
| The YubiKey rejects the password | `ValidateAsync` throws `OathException` with `Reason` set to `OathFailureReason.WrongPassword`. `IsLocked` stays `true`. | Ask for the password again. For the next attempt, dispose the session and open a new one; the new session gets a fresh challenge from the YubiKey. |
| The YubiKey's reply to `ValidateAsync` fails the SDK's check | `ValidateAsync` throws `BadResponseException`: the YubiKey's reply did not prove that it holds the same key. `IsLocked` stays `true`. | Treat it as a failed unlock, not as a wrong password, and show no codes. |
| Nobody touches the YubiKey in time | `CalculateCodeAsync` throws `OathException` with `Reason` set to `OathFailureReason.Locked`. Your prompt's `OnUserPresenceResolvedAsync` receives `UserPresenceOutcome.Failed`. | Show that no code was calculated. The session stays open and unlocked, so calculate the account again when the person asks. |
| You cancel while the YubiKey waits for a touch | Canceling before the SDK sends the calculation throws `OperationCanceledException`. Once the YubiKey has the command, canceling does not interrupt it: the call returns only when someone touches the YubiKey or it stops waiting. | Keep your touch prompt visible and the session open until the call returns. |
| A credential from another YubiKey is passed in | `CalculateCodeAsync` throws `ArgumentException`, and nothing is sent. | Calculate only credentials read from the YubiKey this session is open on. |
| An account is missing from the result | The SDK reads a TOTP account's period from the start of its stored name, such as `60/` in `60/Example:alice`. It leaves out an account whose prefix is zero or too large to be a period, and logs a warning. | The other accounts are still returned; the SDK cannot calculate the one it left out. |
| A code is rejected by the service | Nothing: the SDK cannot detect this. | For TOTP, check the computer's clock. For HOTP, the YubiKey's counter may have moved too far ahead of the service's. |

The YubiKey reports a touch timeout with the same status it uses for a locked OATH application, so both
reach your code as `OathFailureReason.Locked`. To tell them apart, check `session.IsLocked`: when it is
`false`, `Locked` from `CalculateCodeAsync` means no touch arrived. For the same reason, unlock with
`ValidateAsync` before calculating accounts that require touch, rather than wrapping the calculation in
`AuthenticateAndRetryAsync`. That method treats `Locked` as a request for the password, so a touch timeout
would make your application ask for one.

## Related

- [Yubico.YubiKit.Oath README](../../../../src/Oath/README.md): adding, renaming and deleting accounts,
  setting a password, and the full calculation contract.
- [OathTool](../../../../src/Oath/examples/OathTool/README.md): a command-line example;
  `accounts code` calculates codes the way this page describes.
- [Migrating from v1: OATH](../../../migration/v1-to-v2.md#oath-add-and-calculate-credentials).
