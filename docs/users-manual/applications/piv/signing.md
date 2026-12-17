# PIV: Sign data and verify the signature

Signing is the most common use of a PIV key: the YubiKey proves that the cardholder approved a document, a commit
or a login challenge, and anyone with the public key can check it. The YubiKey performs only the private-key
step; preparing the input and checking the result happen on the computer, and the exact format differs between
ECDSA, RSA and Ed25519. This page builds a program that signs a message with the key in the Digital Signature slot
and verifies the signature, then explains the formats so you can sign with other key types.

## Before you start

You need:

- The `Yubico.YubiKit.Piv` package, as described in the [PIV overview](overview.md#what-you-need).
- A YubiKey with firmware 5.3 or later. The program reads the key type and public key from the slot metadata.
  [Sign on older firmware](#sign-on-older-firmware) explains what changes before 5.3.
- A P-256 or P-384 key in the Digital Signature slot (9C). [Keys](keys.md) shows how to generate one.
- The PIN, and someone at the YubiKey if the key's touch policy requires a touch.

## What the YubiKey signs

`SignOrDecryptAsync` sends data to the YubiKey and returns what the YubiKey computes with the private key. It is
a raw operation: what you pass in and what comes back depend on the algorithm.

| Key | What you pass | What you get back |
| --- | --- | --- |
| ECDSA (`P256`, `P384`) | The digest of the message, for example its SHA-256 hash | A DER-encoded `SEQUENCE { r INTEGER, s INTEGER }`, the format X.509 and CMS use |
| RSA | The complete encoded block, exactly as long as the modulus: PKCS#1 v1.5 or PSS padding around the digest, prepared on the computer | The raw signature, as long as the modulus |
| `Ed25519` | The message itself, not a digest | The 64-byte signature |

For ECDSA, hash the message with a function that matches the curve: SHA-256 for P-256 and SHA-384 for P-384.
A longer digest is cut to the curve's size, as ECDSA requires; a shorter one is padded with leading zeros.

The SDK checks the shape of what the YubiKey returns (the length of an RSA or Ed25519 signature, and well-formed
DER for ECDSA) before it hands it to you. It does not check that the signature verifies. Verify it with the public
key before you rely on it, as the program below does; that is also how you confirm that the key in the slot is the
one you think it is.

## The complete program

This `Program.cs` signs a short UTF-8 message with the key in slot 9C, verifies the signature with the slot's
public key and prints it in Base64. To sign a file, hash its contents instead. Slot 9C has PIN policy `Always`
by default, so the program verifies the PIN immediately before signing.

```csharp
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Sessions;
using Yubico.YubiKit.Piv;

var device = await YubiKeyManager.FindFirstAsync(
    interfaces: ConnectionType.SmartCard);

await using var session = await device.CreatePivSessionAsync(
    new SessionCreationOptions { UserPresencePrompt = new TouchPrompt() });

var metadata = await session.GetSlotMetadataAsync(Slot.Signature)
    ?? throw new InvalidOperationException("Slot 9C is empty.");

byte[] digest = metadata.KeyType switch
{
    KeyType.P256 => SHA256.HashData("message to sign"u8),
    KeyType.P384 => SHA384.HashData("message to sign"u8),
    _ => throw new NotSupportedException("Use a P-256 or P-384 key.")
};

using var verifier = ((ECPublicKey)metadata.GetPublicKey()).ToECDsa();

using (var pin = new ConsoleCredentialReader().ReadCredential(
           CredentialReaderOptions.ForPin()))
{
    if (pin is null)
        return;

    await session.VerifyPinAsync(pin.Memory);
}

var signature = await session.SignOrDecryptAsync(Slot.Signature, digest);

bool isValid = verifier.VerifyHash(
    digest, signature.Span, DSASignatureFormat.Rfc3279DerSequence);

Console.WriteLine(isValid
    ? Convert.ToBase64String(signature.Span)
    : "The signature did not verify.");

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

## What the program leaves to you

**Where the public key comes from.** The program verifies with the public key in the slot metadata, which
proves the YubiKey signed with the key it holds. Anyone who checks your signature later must use a public key they
already trust, normally from the certificate your certificate authority issued for this key, not one read from the
same YubiKey.

**Which signature format your protocol needs.** The YubiKey returns ECDSA signatures in DER. X.509 certificates,
CMS and most TLS-related formats use DER too. JSON Web Signatures, COSE and some other protocols expect the two
numbers `r` and `s` concatenated at fixed width instead (IEEE P1363 format). .NET verifies either form when you
pass the matching `DSASignatureFormat`, and the fragment in [Convert an ECDSA
signature](#convert-an-ecdsa-signature) converts between them.

**How to ask for the PIN and the touch.** The program reads the PIN with Core's `ConsoleCredentialReader`, which
masks the input and clears the buffer on disposal. The touch prompt prints a line whenever the key's touch policy
asks for a touch; for policy `Cached` the session cannot tell whether a recent touch still counts, so the message
may appear when no touch is needed. [Asking the user for PINs, keys and
touch](../../sdk-programming-guide/user-prompts.md) shows a prompt that handles that case.

## Sign with an RSA key

The YubiKey does not pad an RSA signature. You build the complete block, the same length as the modulus, and the
YubiKey applies the private key to it. PKCS#1 v1.5 padding is the simplest to build: the bytes `00 01`, then `FF`
bytes, then `00`, then the DER-encoded `DigestInfo` that names the hash algorithm and holds the digest. This
fragment builds that block for a SHA-256 digest. It assumes the key size in bytes, which is 256 for RSA 2048.

```csharp
static byte[] EncodePkcs1Sha256(ReadOnlySpan<byte> sha256Digest, int keySizeBytes)
{
    // DER encoding of DigestInfo for SHA-256, up to the 32 digest bytes.
    ReadOnlySpan<byte> prefix =
    [
        0x30, 0x31, 0x30, 0x0D, 0x06, 0x09, 0x60, 0x86, 0x48, 0x01,
        0x65, 0x03, 0x04, 0x02, 0x01, 0x05, 0x00, 0x04, 0x20
    ];

    byte[] block = new byte[keySizeBytes];
    int digestInfoStart = keySizeBytes - prefix.Length - sha256Digest.Length;
    block[0] = 0x00;
    block[1] = 0x01;
    block.AsSpan(2, digestInfoStart - 3).Fill(0xFF);
    block[digestInfoStart - 1] = 0x00;
    prefix.CopyTo(block.AsSpan(digestInfoStart));
    sha256Digest.CopyTo(block.AsSpan(digestInfoStart + prefix.Length));
    return block;
}
```

Pass the block to `SignOrDecryptAsync` and verify the result on the computer with
`RSA.VerifyHash(digest, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)`, using the public key
from the slot's metadata, cast to `RSAPublicKey` and converted with `ToRSA`, or from the certificate. For PSS
padding, build the PSS-encoded block as RFC 8017 describes; .NET has no public method that produces it without the
private key.

## Convert an ECDSA signature

The DER form holds `r` and `s` as two ASN.1 integers, each with a minimal length. The fixed-width form places them
side by side, each padded to the curve's size: 32 bytes for P-256 and 48 for P-384. This fragment converts a
DER signature from the YubiKey to the fixed-width form. Pass the `Memory<byte>` returned by `SignOrDecryptAsync`
directly to the method, along with the coordinate size in bytes.

```csharp
using System.Formats.Asn1;

static byte[] DerToFixedWidth(ReadOnlyMemory<byte> signature, int coordinateSize)
{
    var reader = new AsnReader(signature, AsnEncodingRules.DER);
    var sequence = reader.ReadSequence();
    byte[] result = new byte[2 * coordinateSize];

    for (int i = 0; i < 2; i++)
    {
        var value = sequence.ReadIntegerBytes().Span.TrimStart((byte)0);
        var coordinate = result.AsSpan(i * coordinateSize, coordinateSize);
        value.CopyTo(coordinate[^value.Length..]);
    }

    sequence.ThrowIfNotEmpty();
    reader.ThrowIfNotEmpty();
    return result;
}
```

## Sign on older firmware

Before firmware 5.3, the YubiKey cannot report a slot's key type or public key. Use the overload that takes the
key type, `SignOrDecryptAsync(slot, keyType, data)`, with the type you recorded when you generated the key, and
verify with the public key from that time or from the slot's certificate. The overload without a key type throws
`NotSupportedException` on such a YubiKey.

## When it fails

| Situation | What your code sees | What to do |
| --- | --- | --- |
| The PIN is wrong | `VerifyPinAsync` throws `PivAuthenticationException`; `RetriesRemaining` is the number of attempts left. | Ask again, with fresh input. See [Attempt counters and blocking](pin-puk-management-key.md#attempt-counters-and-blocking). |
| The PIN was not verified, or a policy `Always` key was already used once since it was | The YubiKey refuses; `SignOrDecryptAsync` throws `InvalidOperationException` saying PIN verification may be required. | Verify the PIN immediately before each signature with an `Always` key. |
| The slot is empty | The overload without a key type throws `InvalidOperationException` before signing. | Generate or import a key first. |
| The data is longer than the RSA modulus | `ArgumentException`, before anything is sent. | Pass exactly one padded block. |
| Nobody touches the YubiKey in time | The operation fails, and your prompt's `OnUserPresenceResolvedAsync` receives `UserPresenceOutcome.Failed`. | Ask the person to touch the YubiKey and sign again. |
| The signature does not verify on the computer | `VerifyHash` returns `false`. | Check that you hashed with the same algorithm, passed the right `DSASignatureFormat`, and used the public key for this slot. |

## Related

- [Access control](access-control.md): how long a verified PIN lasts.
- [Certificates](certificates.md): a certificate request signed by the key in a slot.
- [PIV package README](../../../../src/Piv/README.md#verify-the-pin-sign-and-verify-on-the-host).
- [PivTool example](../../../../src/Piv/examples/PivTool/README.md): `sign` and `verify-signature`.
