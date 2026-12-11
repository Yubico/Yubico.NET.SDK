# OpenPGP: Sign, decrypt and authenticate

The three OpenPGP keys each do one job: the Signature key signs, the Decryption key deciphers or agrees on a
secret, and the Authentication key signs challenges. The YubiKey performs only the private-key step of each; the
OpenPGP formats around it are built by your OpenPGP library. This page builds a program that signs a message with
the Signature key and verifies the signature on the computer, then shows decryption with ECDH and authentication.

## Before you start

You need:

- The `Yubico.YubiKit.OpenPgp` package, as described in the [OpenPGP overview](overview.md#what-you-need).
- A YubiKey with firmware 5.2 or later and a P-256 key in the Signature slot for the program. [Keys](keys.md)
  generates one.
- The User PIN, and someone at the YubiKey if the key's [touch policy](touch-and-signature-policy.md) requires a
  touch.

## What each operation takes and returns

Each operation uses the key in its own slot. You do not name the slot.

| Method | Key | Verify the User PIN with | You pass | You get back |
| --- | --- | --- | --- | --- |
| `SignAsync` | Signature | `useExtendedMode: false` | The data to sign and a hash algorithm | The signature |
| `SignDigestAsync` | Signature | `useExtendedMode: false` | The digest and the algorithm that produced it | The signature |
| `AuthenticateAsync` | Authentication | `useExtendedMode: true` | The challenge and a hash algorithm | The signature |
| `AuthenticateDigestAsync` | Authentication | `useExtendedMode: true` | The challenge digest and the algorithm that produced it | The signature |
| `DecryptAsync` | Decryption | `useExtendedMode: true` | An RSA ciphertext block, or the sender's public point for ECDH | The plaintext block, or the shared secret |

Pass the original data to `SignAsync` and `AuthenticateAsync`. What the session sends depends on the key:

| Key | What the session does with the data | Signature format |
| --- | --- | --- |
| RSA | Hashes it with the algorithm you name and wraps the hash in a `DigestInfo`; the YubiKey adds PKCS#1 v1.5 padding | Raw, as long as the modulus |
| ECDSA | Hashes it with the algorithm you name | DER-encoded `SEQUENCE { r, s }` |
| Ed25519 | Sends it unhashed; the hash algorithm is ignored | Raw, 64 bytes |

If your OpenPGP library already computed the signature packet's digest, pass it to `SignDigestAsync` to avoid
hashing it twice. For a challenge your protocol has already hashed, use `AuthenticateDigestAsync`. Both take
the raw digest and its `HashAlgorithmName`: SHA-1 (20 bytes), SHA-256 (32), SHA-384 (48) or SHA-512 (64).
Prefer SHA-256 or stronger. Keep the digest buffer intact until the call completes, then clear it.

For RSA, the session wraps the digest in `DigestInfo` for you. For ECDSA, it sends the whole digest without
padding or truncating it to the curve size. The signature formats and touch policies are the same as for the
original data. For Ed25519, always use the original data with `SignAsync` or `AuthenticateAsync`.

## The complete program

This `Program.cs` signs a short UTF-8 message, verifies the signature with the slot's public key and prints it
in Base64. Pass the original message bytes to `SignAsync`. The session computes the digest.

```csharp
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Sessions;
using Yubico.YubiKit.OpenPgp;
using Yubico.YubiKit.OpenPgp.Credentials;

var device = await YubiKeyManager.FindFirstAsync(
    interfaces: ConnectionType.SmartCard);

await using var session = await device.CreateOpenPgpSessionAsync(
    new SessionCreationOptions { UserPresencePrompt = new TouchPrompt() });

if (await session.GetPublicKeyAsync(KeyRef.Sig)
    is not ECPublicKey { KeyType: KeyType.P256 } publicKey)
{
    Console.WriteLine("The Signature slot needs a P-256 key.");
    return;
}

using var verifier = publicKey.ToECDsa();

using (var pin = new ConsoleCredentialReader().ReadCredential(
           OpenPgpCredentialOptions.ForOpenPgpPin()))
{
    if (pin is null)
        return;

    await session.VerifyPinAsync(pin.Memory);
}

byte[] message = System.Text.Encoding.UTF8.GetBytes("message to sign");
var signature = await session.SignAsync(message, HashAlgorithmName.SHA256);

bool isValid = verifier.VerifyData(
    message, signature.Span, HashAlgorithmName.SHA256,
    DSASignatureFormat.Rfc3279DerSequence);

Console.WriteLine(isValid
    ? Convert.ToBase64String(signature.Span)
    : "The signature did not verify.");

Console.WriteLine($"Signatures made: {await session.GetSignatureCounterAsync()}");

sealed class TouchPrompt : IUserPresencePrompt
{
    public ValueTask OnUserPresenceRequestedAsync(
        UserPresenceContext context, CancellationToken ct)
    {
        Console.WriteLine("Touch your YubiKey to sign.");
        return ValueTask.CompletedTask;
    }
}
```

The program verifies with the public key read from the YubiKey, which proves the YubiKey signed with the key it
holds. Anyone who checks your signatures later should use the public key from the OpenPGP key they already trust.

The YubiKey counts every signature the Signature key makes; `GetSignatureCounterAsync` reads the count. A count
higher than the cardholder expects means the key made signatures they did not ask for.

## What the program leaves to you

**When to ask for the PIN again.** If the signature PIN policy is `Always`, each signature uses up the
verification, and the next `SignAsync` or `SignDigestAsync` fails until you verify again. With `Once`, one
verification covers every signature for as long as the application stays selected. [Touch and signature
policy](touch-and-signature-policy.md) explains how to read and set the policy.

**The touch message.** The session calls the touch prompt before an operation whose key's touch policy asks for a
touch. For a cached touch policy, it cannot tell whether a recent touch still counts, so the message may appear
when no touch is needed; [Asking the user for PINs, keys and
touch](../../sdk-programming-guide/user-prompts.md#writing-a-touch-prompt) shows how to handle that.

**The signature's lifetime.** `SignAsync` returns a buffer that belongs to you. A signature is not secret, so you
can keep it as long as you like.

## Decrypt

`DecryptAsync` works at the level below OpenPGP messages. Your OpenPGP library finds the encrypted session key in
the message and hands the YubiKey the part only the private key can open:

- **RSA:** pass the encrypted block, as long as the modulus, padded with PKCS#1 v1.5. The YubiKey removes the
  padding and returns the session key. OAEP is not part of the OpenPGP card.
- **ECDH on a NIST or Brainpool curve:** pass the sender's ephemeral public point, uncompressed (`04`, then the X
  and Y coordinates). The YubiKey returns the shared secret.
- **X25519:** pass the sender's 32-byte ephemeral public key. The YubiKey returns the 32-byte shared secret.

For ECDH, your library then derives the key-encryption key from the secret, as the OpenPGP standard describes, and
unwraps the session key. The secret and everything derived from it are secrets: clear them once they have served.

This fragment computes the ECDH secret for one message and hands it to the caller's key derivation, then clears
it. It assumes an open OpenPGP session owned by its caller, the User PIN in a buffer the caller clears, the
sender's ephemeral public point from the message, and a `deriveAndUnwrap` delegate from your OpenPGP library that
finishes with the secret before it returns.

```csharp
using System.Security.Cryptography;
using Yubico.YubiKit.OpenPgp;

static async Task DecipherAsync(
    IOpenPgpSession session, ReadOnlyMemory<byte> pin, ReadOnlyMemory<byte> ephemeralPoint,
    Action<ReadOnlySpan<byte>> deriveAndUnwrap, CancellationToken cancellationToken)
{
    await session.VerifyPinAsync(pin, useExtendedMode: true, cancellationToken);

    Memory<byte> sharedSecret = await session.DecryptAsync(ephemeralPoint, cancellationToken);
    try
    {
        deriveAndUnwrap(sharedSecret.Span);
    }
    finally
    {
        CryptographicOperations.ZeroMemory(sharedSecret.Span);
    }
}
```

## Authenticate

`AuthenticateAsync` signs a challenge with the Authentication key, as SSH and similar protocols require. It takes
the same inputs and returns the same formats as `SignAsync`, but needs the User PIN verified with
`useExtendedMode: true`. The protocol decides what the challenge is and which hash algorithm to name; for an
Ed25519 key, the challenge is sent unhashed. This fragment assumes an open OpenPGP session owned by its caller and
the User PIN in a buffer the caller clears.

```csharp
using System.Security.Cryptography;
using Yubico.YubiKit.OpenPgp;

static async Task<ReadOnlyMemory<byte>> SignChallengeAsync(
    IOpenPgpSession session, ReadOnlyMemory<byte> pin, ReadOnlyMemory<byte> challenge,
    CancellationToken cancellationToken)
{
    await session.VerifyPinAsync(pin, useExtendedMode: true, cancellationToken);
    return await session.AuthenticateAsync(challenge, HashAlgorithmName.SHA256, cancellationToken);
}
```

## When it fails

| Situation | What your code sees | What to do |
| --- | --- | --- |
| The PIN is wrong | `VerifyPinAsync` throws `OpenPgpAuthenticationException`; `RetriesRemaining` is the number of attempts left, or `null` if unknown. | Ask again with fresh input; see [PINs and Reset Code](pins-and-reset-code.md#wrong-values-and-blocking). |
| The PIN was verified in the wrong mode, or a signature under policy `Always` already used it | The YubiKey refuses; the operation throws `ApduException`. | Verify in the mode the operation needs, immediately before it. |
| The slot holds no key | The YubiKey refuses; the operation throws `ApduException`. | Generate or import a key first. |
| The digest length does not match the named hash | `ArgumentException` before a touch prompt or command. | Pass the complete digest without a header. |
| A digest method receives a key other than RSA or ECDSA, or an unsupported hash | `NotSupportedException` before a touch prompt or command. | Check the slot and hash. For Ed25519, supply the original data to the message method. |
| Nobody touches the YubiKey in time | The operation fails, and your prompt's resolution receives `UserPresenceOutcome.Failed`. | Ask the person to touch the YubiKey and try again. |
| The key was changed by another program during the session | The session uses the algorithm it read when it opened and formats the data wrongly. | Call `GetApplicationRelatedDataAsync` to refresh, or open a new session. |

## Related

- [Keys](keys.md): the keys these operations use.
- [Touch and signature policy](touch-and-signature-policy.md).
- [OpenPGP package README](../../../../src/OpenPgp/README.md#sign-and-verify-on-the-host).
