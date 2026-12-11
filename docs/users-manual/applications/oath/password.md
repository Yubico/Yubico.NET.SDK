# OATH: Password protection

Anyone who holds a YubiKey can ask its OATH application for codes, unless the application has a password. With
a password set, the YubiKey refuses to list accounts or calculate codes until a program proves it knows the
password, so a lost or borrowed YubiKey does not give away codes or reveal which services the person uses. This
matters to you when your program offers to set a password, or when it opens a session on a YubiKey that might
have one. This page explains what the password protects, how the SDK turns it into the key the YubiKey checks,
and how to set, change, remove and use it.

## What the password protects

The password covers the whole OATH application, not individual accounts. While it is set, every operation on
the YubiKey's accounts fails until the session is unlocked: listing, adding, renaming, deleting and calculating,
as well as changing or removing the password itself. Those calls throw `OathException` with `Reason` set to
`OathFailureReason.Locked`.

Unlocking applies to one session. When a session opens on a YubiKey with a password, it starts locked;
`ValidateAsync` unlocks it until the session is disposed. The next session starts locked again. The password
stays on the YubiKey until someone changes or removes it, or resets the OATH application.

A reset needs no password. The password keeps codes and account names private; it does not stop someone who
holds the YubiKey from erasing every account. The password covers OATH only, and the other applications on the
YubiKey keep their own PINs and keys.

## Passwords and access keys

The SDK never sends the password to the YubiKey. `DeriveKey` turns it into a 16-byte *access key* with
PBKDF2-HMAC-SHA1, 1,000 iterations, and the OATH application's salt, which the session reads when it opens. The
YubiKey stores that access key. To unlock, `ValidateAsync` and the YubiKey prove to each other that both hold
the same key: each answers a random challenge from the other, so the key itself never crosses the wire either.

Yubico Authenticator and yubikey-manager derive the access key the same way from the UTF-8 bytes of the
password, so a password set with the SDK unlocks the YubiKey in those tools, and the other way round. Encode
typed passwords as UTF-8 for that reason; the SDK's `ConsoleCredentialReader` does.

Two properties of the access key shape what your program can do:

- **It stands in for the password.** Whoever has the access key can unlock the application without knowing
  the password. A program can therefore offer to "remember" a YubiKey by storing its access key, under the
  session's `DeviceId`, in protected storage such as the operating system's credential store, and pass it to
  `ValidateAsync` in later sessions. Protect a stored key as you would the password.
- **It belongs to one YubiKey, until that YubiKey is reset.** The salt differs between YubiKeys and changes
  when the OATH application is reset, so the same password gives a different access key on each. A remembered
  key stops working after a reset or a password change; when `ValidateAsync` rejects it, discard it and ask for
  the password.

You own the password bytes you pass to `DeriveKey` and the access key it returns. Clear both with
`CryptographicOperations.ZeroMemory` once the call that uses them has finished, including when it fails.

## Locked, and password-protected

Two session properties report the password's state, and they answer different questions:

| Property | Meaning | Changes when |
| --- | --- | --- |
| `IsLocked` | This session must be unlocked before it can use the accounts. | It starts `true` on a YubiKey with a password, and becomes `false` once `ValidateAsync` succeeds. |
| `IsPasswordProtected` | The OATH application has a password, whether or not this session has unlocked it. | It starts with the YubiKey's state, and follows `SetKeyAsync`, `UnsetKeyAsync` and `ResetAsync` in this session. |

Use `IsLocked` to decide whether to ask for the password now, and `IsPasswordProtected` to decide which options
to offer, such as **Remove password** or **Set password**. Both describe what the session saw when it opened and
what it has done since; they do not ask the YubiKey again.

## Before you start

You need:

- .NET 10 and the `Yubico.YubiKit.Oath` package, installed as in
  [Calculate codes](calculate-codes.md#before-you-start).
- A YubiKey with firmware 5.0 or later and the OATH application enabled, reached through its smart card
  interface over USB or an NFC reader.
- The current password, if one is set. To change or remove a password, the session must be unlocked first.

## The complete program

The program sets a password on a YubiKey that has none, changes it on one that has, and removes it when run
with `--remove`. It asks for the current password only when the YubiKey has one. When setting a new password,
it asks twice for confirmation. Connect only the YubiKey you intend to change.
It is a complete `Program.cs` for a project created with `dotnet new console`.

```csharp
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Oath;
using Yubico.YubiKit.Oath.Credentials;

var device = await YubiKeyManager.FindFirstAsync(
    interfaces: ConnectionType.SmartCard);
await using var session = await device.CreateOathSessionAsync();

var reader = new ConsoleCredentialReader();

if (session.IsLocked)
{
    using var current = reader.ReadCredential(
        OathCredentialOptions.ForOathPassword() with
        {
            Prompt = "Current OATH password: "
        });

    if (current is null)
        return;

    byte[] currentKey = session.DeriveKey(current.Memory);
    try
    {
        await session.ValidateAsync(currentKey);
    }
    finally
    {
        CryptographicOperations.ZeroMemory(currentKey);
    }
}

if (args is ["--remove"])
{
    if (session.IsPasswordProtected)
        await session.UnsetKeyAsync();

    Console.WriteLine("The OATH application has no password.");
    return;
}

var options = OathCredentialOptions.ForOathPassword() with
{
    Prompt = "New OATH password: ",
    ConfirmPrompt = "Repeat the new password: "
};

using var password = reader.ReadCredentialWithConfirmation(options);
if (password is null)
    return;

byte[] newKey = session.DeriveKey(password.Memory);
try
{
    await session.SetKeyAsync(newKey);
}
finally
{
    CryptographicOperations.ZeroMemory(newKey);
}

Console.WriteLine("Password set. The next session starts locked.");
```

## What the program leaves to you

**Password rules.** `OathCredentialOptions.ForOathPassword()` accepts 1 to 128 characters, a limit of the console
reader rather than of the YubiKey. Decide what your program allows and say so at the prompt. Remember that the
person may need to type the password in Yubico Authenticator on a phone, too.

**Confirmation.** `ReadCredentialWithConfirmation` returns `null` when the two entries differ, as well as when
the person presses Escape, and the program treats both as "not changed". To tell them apart, for example to say
"the entries did not match" and ask again, call `ReadCredential` twice instead and compare the two buffers with
`CryptographicOperations.FixedTimeEquals`; a `null` from either call means the person canceled or the input
could not be read. Dispose both buffers when you are done.

**Secret input.** `ConsoleCredentialReader` masks the typing and returns a buffer that clears itself when you
dispose it. When input is redirected, it reads a `string` instead, which it cannot clear. In a graphical
program, read the password into a `char[]`, encode it into a `byte[]` you own, and clear both;
[Handling sensitive data](../../sdk-programming-guide/sensitive-data.md) shows the pattern.

**Other programs.** Setting, changing or removing the password affects every later session on the YubiKey, in
your program and in other programs such as Yubico Authenticator.

## Retry an operation that found the application locked

`AuthenticateAndRetryAsync` suits code that does not want to check `IsLocked` first. It runs your operation;
if that fails with `OathFailureReason.Locked`, it calls your password provider, derives the access key, unlocks
the session and runs the operation once more. The SDK clears the access key it derives. You own the password
buffer, so dispose its owner after the entire call finishes. This fragment assumes an open `IOathSession session`
and a cancellation token `ct`:

```csharp
using System.Buffers;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Oath;
using Yubico.YubiKit.Oath.Credentials;

IMemoryOwner<byte>? password = null;

try
{
    var accounts = await session.AuthenticateAndRetryAsync<IReadOnlyList<Credential>>(
        session.ListCredentialsAsync,
        token =>
        {
            password = new ConsoleCredentialReader().ReadCredential(
                OathCredentialOptions.ForOathPassword(), token);

            if (password is null)
                throw new OperationCanceledException();

            return Task.FromResult<ReadOnlyMemory<byte>>(password.Memory);
        },
        ct);

    Console.WriteLine($"{accounts.Count} accounts.");
}
finally
{
    password?.Dispose();
}
```

Do not wrap a calculation for an account that requires touch in `AuthenticateAndRetryAsync`. The YubiKey
reports a missed touch with the same status it uses for a locked application, so the method would ask for the
password when the person did not touch the YubiKey in time. Unlock with `ValidateAsync` first instead, as
[Calculate codes](calculate-codes.md#when-it-fails) explains.

## If the password is forgotten

Nobody can recover the password from the YubiKey, and the SDK cannot unlock the application without it or a
remembered access key. The only way back is to reset the OATH application, which deletes every account along
with the password. The person then has to set up each account again at its service, using the service's own
recovery options where they no longer have another way in. [Reset the OATH application](reset.md) shows how.
Before you offer a password, tell the person this, and suggest they register a second YubiKey with each service.

## When it fails

| Situation | What your code sees | What to do |
| --- | --- | --- |
| The session is locked | Account operations, `SetKeyAsync` and `UnsetKeyAsync` throw `OathException` with `Reason` set to `OathFailureReason.Locked`. | Call `ValidateAsync` with the current access key first. |
| The YubiKey rejects the password | `ValidateAsync` throws `OathException` with `Reason` set to `OathFailureReason.WrongPassword`. `IsLocked` stays `true`. | Ask again. For the next attempt, dispose the session and open a new one, which gets a fresh challenge from the YubiKey. Discard a remembered access key that fails. |
| The YubiKey's reply does not prove it holds the same key | `ValidateAsync` throws `BadResponseException`. `IsLocked` stays `true`. | Treat it as a failed unlock, not as a wrong password, and do not use the session. |
| `ValidateAsync` is called on a session that is not locked | `InvalidOperationException`: there is nothing to unlock. | Check `IsLocked` first. |
| The access key is not 16 bytes | `ValidateAsync` and `SetKeyAsync` throw `ArgumentException`. | Pass the output of `DeriveKey`, not the password bytes. |
| A touch calculation inside `AuthenticateAndRetryAsync` gets no touch | Your password provider is called for a password nobody needs. On a session that is already unlocked, the attempt to unlock then throws `InvalidOperationException`. | Unlock first and calculate touch accounts directly. |

## Related

- [Yubico.YubiKit.Oath README: protect the application with a password](../../../../src/Oath/README.md#protect-the-application-with-a-password).
- [Asking the user for PINs, keys and touch](../../sdk-programming-guide/user-prompts.md#rules-for-secrets): the
  rules for collecting and clearing secrets.
- [OathTool](../../../../src/Oath/examples/OathTool/README.md): `access change` sets, changes and clears the
  password.
- [Migrating from v1: check password protection and retry a locked operation](../../../migration/v1-to-v2.md#oath-check-password-protection-and-retry-a-locked-operation).
