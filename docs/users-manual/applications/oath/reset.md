# OATH: Reset the OATH application

Resetting returns the OATH application to its factory state: it deletes every account and its secret, and
removes the password. People need it when they have forgotten the OATH password, before they give a YubiKey to
someone else, or to start over. This page builds a console program that shows what a reset will delete, asks
for confirmation, resets, and goes on using the same session.

## Before you start

You need:

- .NET 10 and the `Yubico.YubiKit.Oath` package, installed as in
  [Calculate codes](calculate-codes.md#before-you-start).
- A YubiKey with firmware 5.0 or later and the OATH application enabled, reached through its smart card
  interface over USB or an NFC reader.
- Nothing else. A reset needs no password, so anyone who holds the YubiKey can reset it.

## What a reset does

The reset affects only the OATH application. It deletes:

- every OATH account, with its secret, settings and HOTP counter;
- the OATH password;
- the application's salt, which the YubiKey replaces with a new random one.

The new salt gives the application a new `DeviceId`. That has two consequences for your program. Every
`Credential` you read before the reset is stale, and the session refuses it with `ArgumentException`. And any
access key you remembered for this YubiKey no longer matches, even if the person sets the same password again.

The other applications keep their data: FIDO2 passkeys, PIV keys and certificates, OpenPGP keys, and the two
OTP slots, including any HOTP account stored there. Nothing can undo a reset. The accounts can come back only by
setting them up again at each service, or from a backup made when they were added; see
[Backing up accounts](backup-accounts.md).

## The complete program

Connect only the YubiKey you intend to reset. This `Program.cs` counts the accounts when it can and asks the
person to type `RESET`. After the reset it checks the account count and password status on the same session.

```csharp
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Oath;

var device = await YubiKeyManager.FindFirstAsync(
    interfaces: ConnectionType.SmartCard);
await using var session = await device.CreateOathSessionAsync();

if (session.IsLocked)
{
    Console.WriteLine("Resetting OATH deletes the password and every account.");
}
else
{
    var accounts = await session.ListCredentialsAsync();
    Console.WriteLine($"Resetting OATH deletes {accounts.Count} accounts.");
}

Console.Write("Type RESET to continue: ");
if (Console.ReadLine() != "RESET")
    return;

await session.ResetAsync();

var remaining = await session.ListCredentialsAsync();
Console.WriteLine($"Accounts: {remaining.Count}. Password set: {session.IsPasswordProtected}.");
```

## What happens to the session

`ResetAsync` keeps the session and its connection. Once the YubiKey confirms the reset, the session selects the
OATH application again and reads its new state: `IsLocked` and `IsPasswordProtected` are `false`, and `DeviceId`
and `Salt` hold the new values. You can add accounts or set a new password on the same session straight away.
Read `DeviceId` and `Salt` again after the reset rather than reusing values you kept.

If the session runs over a secure channel, it sets up the channel again with the key parameters you passed when
you created it. The OATH reset does not change the YubiKey's secure-channel keys, so the same parameters still
work; keep them alive and unchanged until the session is disposed.
[Secure channels](../../sdk-programming-guide/secure-channel.md) covers those parameters.

Once the YubiKey has confirmed the reset, canceling the token no longer interrupts the session's
reinitialization. Await the whole call before you use or dispose the session.

## What the program leaves to you

**How to confirm.** Typing a word is a deliberate act that a stray key press cannot do. A graphical program can
ask the person to type the YubiKey's serial number or the word **Reset**, and should say plainly that every
account will be gone.

**What the person must do next.** After the reset, each service still expects codes from the deleted accounts.
Tell the person to sign in to each service with a backup YubiKey or the service's recovery options and set up
the account again.

## When it fails

| Situation | What your code sees | What to do |
| --- | --- | --- |
| The reset fails before the YubiKey confirms it | `ResetAsync` throws something other than the exception in the next row. A transport error does not prove that nothing changed. | Dispose the session, open a new one, and list the accounts to see whether the reset happened. |
| The YubiKey confirms the reset but the session cannot start again | `ResetAsync` throws `InvalidOperationException` whose message says the reset succeeded; `InnerException` holds the cause. The session has ended. | Dispose the session and open a new one: the YubiKey is already reset. If you created the connection yourself, dispose it and open a new one first. |
| Another operation on the session is still running | `ResetAsync` throws `InvalidOperationException` before sending anything. | Await every call on the session before you reset. |
| A `Credential` read before the reset is used afterwards | `ArgumentException`, and nothing is sent. | List the accounts again. |
| Another program is using the YubiKey | `CreateOathSessionAsync` throws `ConnectionInUseException`. | Ask the person to close the other program, then try again. |

## Related

- [Yubico.YubiKit.Oath README: constraints](../../../../src/Oath/README.md#constraints): the reset contract in
  full.
- [OathTool](../../../../src/Oath/examples/OathTool/README.md): `reset` asks for confirmation and resets.
- [Password protection](password.md#if-the-password-is-forgotten): why a forgotten password leads here.
