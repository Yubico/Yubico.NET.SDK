# OATH: Backing up accounts

A YubiKey can be lost, broken or reset, and with it every account it holds. This matters to you when your
program adds accounts, because that is the only moment a backup can be made. The YubiKey stores each secret so
that nothing, including the SDK and Yubico's own tools, can read it back out. There is no export and no way to
copy one YubiKey to another. A backup has to be planned while the secret is still in your hands.

## Ways to keep access

**Add each account to two YubiKeys at once.** When the service shows its QR code, store the same account on a
primary and a backup YubiKey before the person confirms the setup. Both then produce the same TOTP codes, and
the backup can sit in a drawer until it is needed. In code, store the same `CredentialData` on each YubiKey before
you dispose it: `PutCredentialAsync` reads the secret without clearing it. This fragment assumes `devices`, a
list of the YubiKeys to store the account on, found as in
[Finding and watching YubiKeys](../../sdk-programming-guide/finding-yubikeys.md), a `credentialData`, and a
`cancellationToken`:

```csharp
foreach (IYubiKey device in devices)
{
    await using OathSession session = await device.CreateOathSessionAsync(cancellationToken: cancellationToken);
    // Unlock here if session.IsLocked, as in Add accounts.
    await session.PutCredentialAsync(credentialData, cancellationToken);
}
```

**Register a second YubiKey as its own authenticator.** Many services accept more than one authenticator per
person. Set up the account a second time with the backup YubiKey, so each has its own secret. If one YubiKey is
lost, the person removes only that one at the service, and nobody can use the lost YubiKey's secret there again.
Where a service allows it, this is the better choice.

**Keep the secret somewhere safe.** You can store the `otpauth://` URI or the secret itself in protected storage,
such as a password manager or a printed copy in a safe, and add the account to a new YubiKey later. The stored
copy is as powerful as the YubiKey: anyone who finds it can calculate codes. Most of the protection a YubiKey
gives is lost, so offer this only when the person asks for it.

Without any of these, adding a backup YubiKey later means setting up every account again at each service: sign
in, remove the old authenticator, and add a new one to both YubiKeys.

## HOTP accounts on two YubiKeys

A HOTP account does not back up cleanly. Each YubiKey keeps its own counter, and a calculation advances only the
counter on the YubiKey that did it. The service keeps one counter and accepts a code only within a limited
distance ahead of it. While the person uses the primary YubiKey, the service's counter moves on and the backup's
falls behind; codes from a counter the service has already passed are rejected. A backup HOTP account therefore
stops working once the primary has been used for a while, and how soon depends on the service. For HOTP accounts,
register the backup YubiKey as its own authenticator, or ask the service for a TOTP account instead.

## What a reset or a lost password means

Resetting the OATH application deletes every account on that YubiKey, and a forgotten OATH password can only be
cleared by such a reset. A backup YubiKey, or a second registered authenticator, is what lets the person sign in
afterwards. [Password protection](password.md#if-the-password-is-forgotten) and
[Reset the OATH application](reset.md) describe both cases.

## Related

- [Add, list and delete accounts](add-accounts.md): storing accounts from a URI or from decoded bytes.
- [Accounts](accounts.md): what an account holds and how it is named.
