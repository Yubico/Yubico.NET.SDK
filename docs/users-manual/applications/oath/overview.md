# OATH overview

Many online services offer two-step sign-in with an authenticator app: after the password, the person types a
six- or eight-digit code that changes every 30 seconds or every time they ask for one. The OATH application
turns a YubiKey into that authenticator. It stores the accounts, which the SDK calls *credentials*, and
calculates each code on the YubiKey itself, so the shared secrets never leave the device. Yubico Authenticator
is built on the same application, and accounts added with the SDK appear there with the same issuer and name.

Use OATH when your program shows codes for services that issued an `otpauth://` URI or a QR code, or when it
enrols YubiKeys for such services. The two programmable slots that type a one-time password when someone
touches the YubiKey are a different application; for those, see the [OTP section](../otp/overview.md).

## TOTP and HOTP

OATH defines two kinds of one-time code. Both combine a secret shared with the service with a *moving factor*
that changes for every code, and both are open standards that most services support.

| | TOTP (RFC 6238) | HOTP (RFC 4226) |
| --- | --- | --- |
| Moving factor | The current time, in steps of the account's *period*, usually 30 seconds | A counter stored with the account on the YubiKey |
| When a code changes | At the end of each period, whether or not anyone used it | Each time a code is calculated |
| How long a code is valid | Until the period ends, give or take the drift the service allows | Until the service accepts a later code |
| What can go wrong | A wrong computer clock: the YubiKey has no clock of its own | Calculating codes nobody uses moves the YubiKey's counter too far ahead of the service's |

Most services issue TOTP accounts, and TOTP is the better choice where you have one: a code that leaks is
useless a minute later. A HOTP code stays valid until a later one is used, so a code someone calculated but
never typed in remains usable.

## What you need

- .NET 10 and the `Yubico.YubiKit.Oath` package; [Calculate codes](calculate-codes.md#before-you-start)
  shows how to install it.
- A YubiKey with firmware 5.0 or later and the OATH application enabled. Renaming an account needs firmware
  5.3.1 or later. A YubiKey with firmware 5.7 or later holds up to 64 accounts; earlier YubiKeys hold 32.
- The smart card interface, over USB or an NFC reader. OATH is not available over the YubiKey's keyboard or
  FIDO interfaces; [USB and NFC interfaces](../../yubikey-reference/transports.md) explains the difference.
- The OATH password, if someone has set one.

## The session

Everything in this section goes through an `OathSession`, which `device.CreateOathSessionAsync()` opens over
the smart card interface. The session owns the connection it opened and closes it when you dispose it, so
create it with `await using`. While it is open, your program holds the YubiKey's smart card interface; finish
the calls you need and dispose it. [Sessions and connections](../../sdk-programming-guide/sessions-and-connections.md)
explains the general rules, including how to share one connection between OATH and another application.

When the OATH application has a password, every new session starts locked. `IsLocked` tells you so, and every
operation except a reset fails until `ValidateAsync` unlocks the session. [Password protection](password.md)
explains the password and the key the SDK derives from it.

For a single task on a YubiKey without a password, two extensions on `IYubiKey` open a session, do the work
and dispose the session in one call: `ListOathCredentialsAsync` and `CalculateAllOathCodesAsync`.

## Reading order

1. [Accounts](accounts.md): what an account holds, how it is named, and what you can read back.
2. [Add, list and delete accounts](add-accounts.md): from an `otpauth://` URI or from a secret you already
   decoded.
3. [Calculate codes](calculate-codes.md): show the current code for every account, with touch and password.
4. [Password protection](password.md): set, change and remove the password, and unlock a session.
5. [Backing up accounts](backup-accounts.md): why secrets cannot be copied off a YubiKey, and what to do
   instead.
6. [Reset the OATH application](reset.md): erase every account and the password.

## Related

- [Yubico.YubiKit.Oath README](../../../../src/Oath/README.md): the package reference, with the full contracts
  for naming, calculation and password handling.
- [OathTool](../../../../src/Oath/examples/OathTool/README.md): a command-line example that lists, adds,
  renames, deletes and calculates accounts and manages the password.
- [Migrating from v1: OATH](../../../migration/v1-to-v2.md#oath-add-and-calculate-credentials).
