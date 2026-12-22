# PIV: Decryption and key agreement

A PIV key can do more than sign. An RSA key decrypts data that someone encrypted to its public key, and an
elliptic-curve key agrees on a shared secret with another party's key (ECDH). Both are how encrypted mail and files
reach a cardholder: the sender uses the public key from the cardholder's certificate, and only the YubiKey can
recover the content key. This page builds a program that performs ECDH with the key in the Key Management slot and
checks the result, then shows RSA decryption.

## Before you start

You need:

- The `Yubico.YubiKit.Piv` package, as described in the [PIV overview](overview.md#what-you-need).
- A YubiKey with firmware 5.3 or later for the program, which reads the slot's key type and public key. ECDH
  itself works on 5.0; X25519 keys need 5.7.
- A P-256 or P-384 key in the Key Management slot (9D). [Keys](keys.md) shows how to generate or import one.
- The PIN, and someone at the YubiKey if the key's touch policy requires a touch.

## How the two operations differ

**RSA decryption.** The sender picks a random content key, encrypts the message with it, and encrypts the
content key with the cardholder's RSA public key. The YubiKey decrypts that small block, and the computer
decrypts the message with the content key. The ciphertext is always exactly as long as the RSA modulus, 256 bytes
for RSA 2048. `DecryptAsync` asks the YubiKey for the raw RSA result and then removes the padding the sender used,
PKCS#1 v1.5 or OAEP, on the computer.

**ECDH key agreement.** Nothing is encrypted to the YubiKey. The sender generates a one-time key pair, combines
its private key with the cardholder's public key, and sends its own public key along. The YubiKey combines its
private key with that public key and arrives at the same shared secret. `CalculateSecretAsync` returns that secret
as raw bytes: the x-coordinate of the shared point for P-256 and P-384, or the 32-byte result for X25519.

Two consequences follow for ECDH, and both are your application's job:

- **Derive keys from the secret.** The raw secret is not a key. Run it through the key derivation function your
  protocol specifies, such as HKDF or the one in CMS or OpenPGP, and use the derived key.
- **Authenticate the other party.** ECDH alone cannot tell you who you agreed with. Someone in the middle can
  substitute their own public key. Take the peer's public key from a certificate you have validated, or from a
  message they signed.

## The complete program

The program plays both parties. The computer generates a one-time key pair on the same curve as the slot's key,
the YubiKey computes the shared secret from the computer's public key, and the computer computes it from the slot's
public key. The two must match. Each side then derives a 256-bit key with HKDF. It is a complete `Program.cs` for a
project created with `dotnet new console`.

```csharp
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Piv;

var device = await YubiKeyManager.FindFirstAsync(
    interfaces: ConnectionType.SmartCard);
await using var session = await device.CreatePivSessionAsync();

var metadata = await session.GetSlotMetadataAsync(Slot.KeyManagement)
    ?? throw new InvalidOperationException("Slot 9D is empty.");

if (metadata.GetPublicKey() is not ECPublicKey
    { KeyType: KeyType.P256 or KeyType.P384 } slotKey)
{
    Console.WriteLine("Slot 9D needs a P-256 or P-384 key.");
    return;
}

using var ephemeral = ECDiffieHellman.Create(slotKey.Parameters.Curve);
using var slotPublicKey = slotKey.ToECDiffieHellmanPublicKey();
var peerKey = ECPublicKey.CreateFromECDiffieHellman(ephemeral);

using (var pin = new ConsoleCredentialReader().ReadCredential(
           CredentialReaderOptions.ForPin()))
{
    if (pin is null)
        return;

    await session.VerifyPinAsync(pin.Memory);
}

Memory<byte> deviceSecret = await session.CalculateSecretAsync(
    Slot.KeyManagement, peerKey);

byte[] hostSecret = [];
Span<byte> deviceKey = stackalloc byte[32];
Span<byte> hostKey = stackalloc byte[32];

try
{
    hostSecret = ephemeral.DeriveRawSecretAgreement(slotPublicKey);

    ReadOnlySpan<byte> info = "example content key"u8;
    HKDF.DeriveKey(HashAlgorithmName.SHA256, deviceSecret.Span, deviceKey, default, info);
    HKDF.DeriveKey(HashAlgorithmName.SHA256, hostSecret, hostKey, default, info);

    Console.WriteLine(CryptographicOperations.FixedTimeEquals(deviceKey, hostKey)
        ? "Both parties derived the same content key."
        : "The derived keys differ.");
}
finally
{
    CryptographicOperations.ZeroMemory(deviceSecret.Span);
    CryptographicOperations.ZeroMemory(hostSecret);
    CryptographicOperations.ZeroMemory(deviceKey);
    CryptographicOperations.ZeroMemory(hostKey);
}
```

`CalculateSecretAsync` takes the peer's public key as an `IPublicKey` from `Yubico.YubiKit.Core.Cryptography`:
an `ECPublicKey` for P-256 and P-384, or a `Curve25519PublicKey` of type `X25519`. Build one from a .NET object
with `ECPublicKey.CreateFromECDiffieHellman` or `CreateFromParameters`, from a certificate's encoded key with
`ECPublicKey.CreateFromSubjectPublicKeyInfo`, or from a raw point with `CreateFromValue`. The peer's key must be on
the same curve as the slot's key.

## What the program leaves to you

**The secrets.** `CalculateSecretAsync` returns a buffer that belongs to you, and it holds a secret. Clear it with
`CryptographicOperations.ZeroMemory` as soon as you have derived what you need, as the program does in `finally`;
the same applies to every key you derive from it. The span overload of `HKDF.DeriveKey` reads the shared secret
directly and writes the derived key into a buffer you provide. Clear both buffers after use.
[Handling sensitive data](../../sdk-programming-guide/sensitive-data.md) explains why clearing matters.

**The key derivation.** The program uses HKDF with an `info` label only as an example. Use the derivation your
protocol defines, so that the other party derives the same key.

## Decrypt with an RSA key

`DecryptAsync` takes the ciphertext and the padding the sender used, and returns the plaintext with the padding
removed. Pass `RSAEncryptionPadding.Pkcs1` or the OAEP variant with the sender's hash, for example
`RSAEncryptionPadding.OaepSHA256`. It reads the slot's metadata first, so it needs firmware 5.3 or later.

Supply an open `IPivSession session` with the PIN verified and an RSA key in slot 9D, a `ReadOnlyMemory<byte>`
named `ciphertext` as long as the modulus, a cancellation token `ct` and your application's
`Action<ReadOnlySpan<byte>> useContentKey`. The fragment clears the plaintext as soon as the callback finishes.

```csharp
using System.Security.Cryptography;
using Yubico.YubiKit.Piv;

Memory<byte> contentKey = await session.DecryptAsync(
    Slot.KeyManagement, ciphertext, RSAEncryptionPadding.OaepSHA256, ct);

try
{
    useContentKey(contentKey.Span);
}
finally
{
    CryptographicOperations.ZeroMemory(contentKey.Span);
}
```

If decryption throws `CryptographicException`, check the key and the sender's padding settings.

On firmware before 5.3, call `SignOrDecryptAsync(slot, keyType, ciphertext)` with the key type you recorded. It
returns the raw block with the padding still in place, and removing it is up to you.

## When it fails

| Situation | What your code sees | What to do |
| --- | --- | --- |
| The PIN was not verified | The YubiKey refuses; the call throws `InvalidOperationException` saying PIN verification may be required. | Verify the PIN first, and again before every use of an `Always` key. |
| The slot holds no RSA key | `DecryptAsync` throws `ArgumentException`, before anything is sent. | Check the slot with `GetSlotMetadataAsync`. |
| The ciphertext is not as long as the modulus | `DecryptAsync` throws `ArgumentException`, before anything is sent. | Pass exactly one encrypted block. |
| The padding does not match | `DecryptAsync` throws `CryptographicException` after the YubiKey has decrypted. | Ask the sender which padding they used. Do not tell the sender which check failed. |
| The peer's key is not P-256, P-384 or X25519 | `CalculateSecretAsync` throws `ArgumentException`, before anything is sent. | Use a key on the slot's curve. |
| The peer's key is on a different curve from the slot's key | The YubiKey refuses; `CalculateSecretAsync` throws `ApduException`. | Use a key on the slot's curve. |
| Nobody touches the YubiKey in time | The operation fails. | Ask the person to touch the YubiKey and try again. |

## Related

- [Signing](signing.md): the other half of what a PIV key does.
- [Certificates](certificates.md): where senders find the public key.
- [PIV package README](../../../../src/Piv/README.md#decrypt-and-clear-the-plaintext).
- [PivTool example](../../../../src/Piv/examples/PivTool/README.md): `decrypt`.
