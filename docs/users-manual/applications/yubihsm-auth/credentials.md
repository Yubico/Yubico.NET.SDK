# YubiHSM Auth: Credentials

A credential is what the YubiKey holds for one YubiHSM 2 authentication key: the long-lived key, a password that
unlocks it, and the rules for using it. This page matters to you before you enroll the first credential, because
the choices you make then (symmetric or asymmetric, the password, touch) cannot be changed afterwards except for
the password, and a credential whose password is guessed wrong too often is gone for good. It explains what a
credential holds, how the password and touch protect it, and how to enroll a credential on both devices, list it
and delete it.

## What a credential holds

| Part | What it is |
| --- | --- |
| Label | The credential's name on the YubiKey, 1 to 64 bytes of UTF-8. Your application uses it to pick the credential; the YubiHSM 2 never sees it. |
| Long-lived key | Two AES-128 keys (K-ENC and K-MAC) for a symmetric credential, or an elliptic-curve P-256 private key for an asymmetric one. |
| Credential password | 16 bytes, needed every time the credential calculates session keys. |
| Touch requirement | Whether someone must touch the YubiKey for each calculation. |
| Attempts left | How many more wrong passwords the YubiKey accepts before it deletes the credential. |

The label is not the YubiHSM 2's identifier. On the HSM, the matching key is an authentication key object with a
numeric object ID, and your application has to keep the mapping from label to object ID itself.

### Symmetric and asymmetric credentials

| | Symmetric | Asymmetric |
| --- | --- | --- |
| `HsmAuthAlgorithm` | `Aes128YubicoAuthentication` | `EcP256YubicoAuthentication` |
| Long-lived key | Two AES-128 keys, identical on the YubiKey and the YubiHSM 2 | A P-256 key pair; the YubiHSM 2 holds the public key, and you need the YubiHSM 2's public key |
| Created by | Importing keys you generate, or deriving them from a password | Generating on the YubiKey, or importing a private key |
| Firmware | 5.4.3 or later | 5.6 or later |

A symmetric credential is simpler and works on every YubiKey that has YubiHSM Auth, but the same secret key
exists in two places and passes through the computer that enrolls it. With an asymmetric credential generated on
the YubiKey, the private key never exists outside it, and only public keys travel.

## The credential password

The credential password is 16 bytes. `CredentialPassword` holds it, and you create one in either of two ways:

- `CredentialPassword.FromUtf8(bytes)` for a password a person types: up to 16 bytes of UTF-8, padded with
  zero bytes to 16.
- `CredentialPassword.FromRaw(bytes)` for exactly 16 bytes of arbitrary data.

Both copy the bytes you pass. Disposing the `CredentialPassword` clears its copy; clear your own buffer
separately, and keep the `CredentialPassword` alive until the call that uses it has finished.

The credential password is not the management key and not the derivation password described below. The
management key lets an administrator add and delete credentials; the credential password lets the person who
uses a credential calculate session keys with it.

**Attempts.** Each credential starts with eight attempts. A wrong password costs one, and the calculation throws
`HsmAuthAuthenticationException` with the number left in `RetriesRemaining`. A correct password sets the count back to
eight. When it reaches zero, the YubiKey deletes the credential permanently, and the only way back is to enroll a
new one on both devices. `HsmAuthCredential.RetriesRemaining` in the credential list shows the count without
spending an attempt. Never retry automatically with the same password, and consider warning the person when one
or two attempts remain.

**Changing the password.** On firmware 5.8 and later, `ChangeCredentialPasswordAsync(label, current, new)` lets
the holder change the password with the current one, and `ChangeCredentialPasswordAdminAsync(managementKey, label,
new)` lets an administrator set a new one with the management key, for example after setting an initial password
for a person who has not received the YubiKey yet. On earlier firmware the password cannot be changed; delete the
credential and enroll a new one.

## Touch

When you enroll a credential with `requireTouch: true`, the YubiKey waits for a touch every time the credential
calculates session keys. This proves that a person is present, so malware that has learned the password still
cannot open HSM sessions unnoticed. The requirement is fixed when the credential is created. Over NFC, holding the
YubiKey on the reader counts as the touch.

If nobody touches the YubiKey in time, the calculation fails with an `ApduException` that is not an
`HsmAuthAuthenticationException`, and no password attempt is spent.
[Session keys](session-keys.md#asking-for-the-touch) shows how to tell the person to touch the key.

## Enrolling a credential on both devices

A credential is useful only when the YubiHSM 2 has the matching key in an authentication key object, with the
domains and capabilities your application needs. Enrollment therefore has two halves, one through your HSM library
and one through this SDK, and a failure between them leaves the devices out of step. Plan for that: record which
half succeeded, and either finish the other half or undo the first before you use or retry the credential.

There are three ways to enroll a symmetric credential:

- **Generate the keys yourself.** Create 32 random bytes, install them in the YubiHSM 2 as the authentication key
  object's two keys, and store the same bytes on the YubiKey with `PutCredentialSymmetricAsync`. The sample below
  does this.
- **Derive them from a password.** `PutCredentialDerivedAsync` derives both keys from a derivation password with
  PBKDF2-HMAC-SHA256, the salt `Yubico` and 10,000 iterations, which is how the YubiHSM 2 tools derive an
  authentication key from a password. This lets you move an existing password-based authentication key onto a
  YubiKey: use the HSM password as the derivation password. The derivation password produces the long-lived key;
  the separate credential password protects its use.
- **Import keys you already have**, again with `PutCredentialSymmetricAsync`.

For an asymmetric credential, call `GenerateCredentialAsymmetricAsync` to create the key pair on the YubiKey, read
its public key with `GetPublicKeyAsync`, which returns a P-256 `ECPublicKey` whose `PublicPoint` is the 65-byte
uncompressed point, and install that public key in the YubiHSM 2's asymmetric authentication key object.
`PutCredentialAsymmetricAsync` imports an `ECPrivateKey` instead; keep it in a `using` scope until the call
completes, then let the scope dispose it. To calculate session keys later, your application also needs the
YubiHSM 2's own public key, obtained and checked through your HSM library; `GetPublicKeyAsync` returns the
YubiKey's key, not the HSM's.

Every enrollment needs the management key. The SDK sends the credential without first checking whether its label
is in use; list the credentials first and pick a free label, or delete the old credential deliberately.

## Sample: enroll a symmetric credential

This method generates a random key pair, has your HSM library install it on the YubiHSM 2, then stores it on the
YubiKey as a credential that requires touch. Implement the callback with your HSM library: it receives the
authentication key object ID, the label and the two keys, must install the keys and record the mapping, and must
return only when both are done. The callback borrows the key buffers for the duration of the call. The method
assumes a discovered `device`, the management key and credential password from your secure input or storage, and
the default implicit usings; the caller clears those two afterwards.

```csharp
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.YubiHsm;

static async Task EnrollSymmetricCredentialAsync(
    IYubiKey device,
    ReadOnlyMemory<byte> managementKey,
    CredentialPassword credentialPassword,
    string label,
    ushort hsmAuthenticationKeyId,
    Func<ushort, string, ReadOnlyMemory<byte>, ReadOnlyMemory<byte>, CancellationToken, Task> installOnHsmAsync,
    CancellationToken cancellationToken)
{
    byte[] keyMaterial = RandomNumberGenerator.GetBytes(32);
    try
    {
        ReadOnlyMemory<byte> keyEnc = keyMaterial.AsMemory(0, 16);
        ReadOnlyMemory<byte> keyMac = keyMaterial.AsMemory(16, 16);

        await using HsmAuthSession session = await device.CreateHsmAuthSessionAsync(
            cancellationToken: cancellationToken);
        if ((await session.ListCredentialsAsync(cancellationToken)).Any(c => c.Label == label))
        {
            throw new InvalidOperationException($"The YubiKey already has a credential named '{label}'.");
        }

        // The HSM half first: if it fails, nothing is stored on the YubiKey.
        await installOnHsmAsync(hsmAuthenticationKeyId, label, keyEnc, keyMac, cancellationToken);

        await session.PutCredentialSymmetricAsync(
            managementKey, label, keyEnc, keyMac, credentialPassword,
            requireTouch: true, cancellationToken: cancellationToken);
    }
    finally
    {
        CryptographicOperations.ZeroMemory(keyMaterial);
    }
}
```

If `PutCredentialSymmetricAsync` fails after the HSM half succeeded, the YubiHSM 2 holds a key that no YubiKey
has. Retry the YubiKey half, or delete the authentication key object from the HSM. The method clears the generated
keys in `finally`, so a retry after the method returns needs new keys on both devices. Keep a copy of the keys in
protected storage first if your recovery plan needs one.

## Listing and deleting credentials

Call `ListHsmAuthCredentialsAsync` on a discovered `IYubiKey device`, or `ListCredentialsAsync` on an open session.
Each returns one `HsmAuthCredential` per credential, with its `Label`, `Algorithm`,
`RetriesRemaining` and `IsTouchRequired`. It needs no secret and no touch. `IsTouchRequired` is `null` when the
YubiKey reports a touch setting the SDK does not recognize, and `Algorithm` keeps values the SDK has no name for,
so check the algorithm before you choose how to calculate. This fragment takes `device` and a cancellation token `ct`:

```csharp
using Yubico.YubiKit.YubiHsm;

var credentials = await device.ListHsmAuthCredentialsAsync(cancellationToken: ct);

foreach (var credential in credentials)
{
    string touch = credential.IsTouchRequired switch
    {
        true => "required",
        false => "not required",
        null => "unknown"
    };

    Console.WriteLine($"{credential.Label}: {credential.Algorithm}, " +
        $"{credential.RetriesRemaining} attempts left, touch {touch}");
}
```

`DeleteCredentialAsync(managementKey, label)` deletes a credential at once and for good. It does not touch the
YubiHSM 2; delete or disable the matching authentication key object there too if nobody else uses it. This
fragment uses the same import, an open `IHsmAuthSession session`, a `ReadOnlyMemory<byte> managementKey`, a
`string label` and a `cancellationToken`. Clear the management key buffer after the call.

```csharp
await session.DeleteCredentialAsync(managementKey, label, cancellationToken);
```

## What happens if…

- **…the management key is wrong.** Enrollment, deletion and the administrator password change throw
  `HsmAuthAuthenticationException`; `RetriesRemaining` is the number of management-key attempts left. See
  [Management key](management-key.md).
- **…the credential password is wrong.** Calculation and `ChangeCredentialPasswordAsync` throw
  `HsmAuthAuthenticationException`; `RetriesRemaining` is the number of attempts left for that credential, and
  0 means the YubiKey has deleted it.
- **…the label is empty or longer than 64 bytes of UTF-8.** The call throws `ArgumentException` before sending
  anything.
- **…a password is longer than 16 bytes, or a raw password is not exactly 16.** `FromUtf8` or `FromRaw` throws
  `ArgumentException`.
- **…the firmware is too old** for asymmetric credentials or for changing a password. The call throws
  `NotSupportedException` before sending anything.
- **…the YubiKey has no room for another credential.** The YubiKey refuses it and the call fails. Delete a
  credential you no longer need.

## Related

- [Session keys](session-keys.md): using a credential to authenticate to a YubiHSM 2.
- [Yubico.YubiKit.YubiHsm README](../../../../src/YubiHsm/README.md#enroll-a-symmetric-credential-on-both-devices):
  enrollment in brief.
- [HsmAuthTool](../../../../src/YubiHsm/examples/HsmAuthTool/README.md): adding, generating, listing and deleting
  credentials from the command line.
- [Handling sensitive data](../../sdk-programming-guide/sensitive-data.md): reading passwords and keys into
  buffers you can clear.
