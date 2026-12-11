# OpenPGP: Generate, import and inspect keys

An OpenPGP card holds one key for each job: signing, decryption and authentication. This page builds a program
that generates a signing key on the YubiKey, records its creation time, and prints its public key. It then shows
how to import a key you already have, what metadata the YubiKey keeps about each key, and which parts of turning a
card key into a usable OpenPGP key are your application's job.

## Before you start

You need:

- The `Yubico.YubiKit.OpenPgp` package, as described in the [OpenPGP overview](overview.md#what-you-need).
- A YubiKey with firmware 5.2 or later for elliptic-curve keys, as in the program. RSA keys work from 5.0.
- The Admin PIN. Every operation that changes a key needs it.
- If you use a [KDF](kdf.md), set it up before you create keys.

## The key slots

`KeyRef` names the slots:

| `KeyRef` | Slot | Used by | User PIN mode |
| --- | --- | --- | --- |
| `Sig` | Signature | `SignAsync` or `SignDigestAsync`: signing messages, commits and other keys | Signature (`useExtendedMode: false`) |
| `Dec` | Decryption | `DecryptAsync`: RSA decryption and ECDH | Other (`useExtendedMode: true`) |
| `Aut` | Authentication | `AuthenticateAsync` or `AuthenticateDigestAsync`: signing challenges, for example for SSH | Other (`useExtendedMode: true`) |
| `Att` | Attestation (Yubico) | The YubiKey, to sign [attestation statements](certificates-and-attestation.md) | |

The slots are fixed to their jobs: `SignAsync` always uses the Signature key, `DecryptAsync` the Decryption key,
and `AuthenticateAsync` the Authentication key. The Attestation slot holds a key that Yubico installed at the
factory; leave it alone unless you have decided to replace it, because Yubico's key cannot be put back.

## Choose an algorithm

The algorithm of each slot is described by its algorithm attributes. You choose them when you generate a key:

- **RSA:** `RsaAttributes.Create(RsaSize.Rsa2048)`, or `Rsa3072` or `Rsa4096`.
- **Elliptic curves:** `EcAttributes.Create(slot, keyType)` with a `KeyType` from
  `Yubico.YubiKit.Core.Cryptography`: `P256`, `P384`, `P521`, `Secp256k1`, `BrainpoolP256r1`, `BrainpoolP384r1`,
  `BrainpoolP512r1`, `Ed25519` or `X25519`.

For curves such as `P256`, the slot decides how the key is used: ECDSA in the Signature and Authentication slots,
ECDH in the Decryption slot. `Ed25519` is for signing and authentication, and `X25519` for decryption.

Which of these a YubiKey accepts depends on its firmware. `GetSupportedAlgorithmsAsync` returns one
`SupportedAlgorithm` per accepted combination of slot (`KeyRef`) and `Attributes`: on firmware 5.2 and later, the
list the YubiKey reports; on older firmware, a built-in list of the RSA sizes. Offer only what is in that list.

## The complete program

Connect only the YubiKey you intend to change. This `Program.cs` uses the P-256 signing attributes returned by
`GetSupportedAlgorithmsAsync`. It checks that the Signature slot is empty, generates a key, records the creation
time and prints the public key as PEM.

```csharp
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.OpenPgp;
using Yubico.YubiKit.OpenPgp.Credentials;

var device = await YubiKeyManager.FindFirstAsync(
    interfaces: ConnectionType.SmartCard);
await using var session = await device.CreateOpenPgpSessionAsync();

var keys = await session.ListKeyInformationAsync();
if (!keys.TryGetValue(KeyRef.Sig, out var status) || status != KeyStatus.None)
{
    Console.WriteLine("Cannot confirm that the Signature slot is empty.");
    return;
}

var supported = await session.GetSupportedAlgorithmsAsync();
var attributes = supported
    .Where(entry => entry.KeyRef == KeyRef.Sig)
    .Select(entry => entry.Attributes)
    .OfType<EcAttributes>()
    .FirstOrDefault(entry => entry.KeyType == KeyType.P256);

if (attributes is null)
{
    Console.WriteLine("This YubiKey does not support P-256 signing keys.");
    return;
}

using (var pin = new ConsoleCredentialReader().ReadCredential(
           OpenPgpCredentialOptions.ForOpenPgpAdminPin()))
{
    if (pin is null)
        return;

    await session.VerifyAdminAsync(pin.Memory);
}

var publicKey = await session.GenerateKeyAsync(KeyRef.Sig, attributes);

uint created = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
await session.SetGenerationTimeAsync(KeyRef.Sig, created);

Console.WriteLine(PemEncoding.Write("PUBLIC KEY", publicKey.ExportSubjectPublicKeyInfo()));
Console.WriteLine("Record the key's fingerprint next.");
```

`GenerateKeyAsync` returns the public key as an `IPublicKey`, and `GetPublicKeyAsync` reads it again whenever you
need it, without a PIN. Both decode the card's own format, a `7F49` template, using the slot's algorithm
attributes, and return an `RSAPublicKey`, an `ECPublicKey` or a `Curve25519PublicKey`. `ExportSubjectPublicKeyInfo`
gives the standard encoding. For an algorithm the SDK does not know, `GetPublicKeyAsync` throws
`NotSupportedException`, and `GetRawPublicKeyAsync` returns the template itself; [TLV](../../support/tlv.md)
explains how to read its fields.

## What the program leaves to you

**The fingerprint.** OpenPGP software, GnuPG included, identifies the keys on a card by the fingerprints stored
with them. An OpenPGP fingerprint is a hash over the OpenPGP encoding of the public key and its creation time, and
the YubiKey does not compute it. Build the OpenPGP public key with your OpenPGP library, using the public key and
the same creation time you stored with `SetGenerationTimeAsync`, then write the 20-byte fingerprint with
`SetKeyFingerprintAsync(KeyRef.Sig, fingerprint)`. Until you do, the slot's fingerprint is all zeros.

**The OpenPGP key itself.** A key on the card is only the private half. User IDs, self-signatures and subkey
bindings are OpenPGP packets that your OpenPGP library creates. Use `SignAsync` for the data to sign or
[`SignDigestAsync`](signing-and-decryption.md#what-each-operation-takes-and-returns) for an RSA or ECDSA digest.

**The Admin PIN.** The program reads it with Core's `ConsoleCredentialReader`, using the limits from
`OpenPgpCredentialOptions`, and clears it as soon as it has been verified.

## Import a key

`PutKeyAsync(slot, privateKey)` imports an `IPrivateKey` from `Yubico.YubiKit.Core.Cryptography`, overwriting any
key in the slot. Build the private key from PKCS#8 with `RSAPrivateKey.CreateFromPkcs8`,
`ECPrivateKey.CreateFromPkcs8` or `Curve25519PrivateKey.CreateFromPkcs8`. RSA keys must use the public exponent
65537. The session sets the slot's algorithm attributes from the key, then imports it. The private key object
holds secret material: dispose it as soon as the import finishes.

This fragment imports an RSA key into the Decryption slot. Check that the slot is available, then supply an open
`IOpenPgpSession session` with the Admin PIN verified, the key as `ReadOnlyMemory<byte> pkcs8` and a cancellation
token `ct`. You own the session and clear the PKCS#8 buffer after the call.

```csharp
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.OpenPgp;

using var privateKey = RSAPrivateKey.CreateFromPkcs8(pkcs8);
await session.PutKeyAsync(KeyRef.Dec, privateKey, ct);
```

An imported key needs a creation time and a fingerprint just like a generated one; use the values from the
existing OpenPGP key, so that its fingerprint stays the same.

## What the YubiKey records about each key

| Metadata | Read with | Written by |
| --- | --- | --- |
| Whether a slot holds a key, and whether it was generated or imported | `ListKeyInformationAsync`, as a `KeyStatus` per slot | The YubiKey |
| The algorithm | `GetAlgorithmAttributesAsync(slot)` | Generation and import |
| The creation time, in seconds since 1970 | `GetGenerationTimesAsync` | `SetGenerationTimeAsync`; `0` means unset |
| The 20-byte fingerprint | `GetKeyFingerprintsAsync` | `SetKeyFingerprintAsync` |
| How many signatures the Signature key has made | `GetSignatureCounterAsync` | The YubiKey; generating or importing a Signature key starts it again at zero |

The creation time and the fingerprint are whatever your application writes; the YubiKey does not check them
against the key. Use `KeyStatus` to find out whether a slot holds a key: an empty slot and a slot with an unset
fingerprint both show twenty zero bytes.

## Replace and delete keys

Generating or importing a key replaces the key in the slot without a warning. The YubiKey writes the new algorithm
attributes first, and changing them already erases the old key, so if generation or import then fails, the slot
may be empty. Read `ListKeyInformationAsync` again before you retry.

`DeleteKeyAsync(slot)` deletes a key, by changing the slot's algorithm twice. It needs the Admin PIN. It does not
delete the slot's certificate; delete that separately with `DeleteCertificateAsync` if it should go too.

## When it fails

| Situation | What your code sees | What to do |
| --- | --- | --- |
| The Admin PIN was not verified | The YubiKey refuses; the method throws `ApduException`. | Call `VerifyAdminAsync` first. |
| The Admin PIN is wrong | `VerifyAdminAsync` throws `OpenPgpAuthenticationException` with the attempts left. | Ask again. A blocked Admin PIN can be cleared only by a reset. |
| Elliptic-curve keys on firmware before 5.2 | `NotSupportedException`, before anything is sent. | Use RSA, or a newer YubiKey. |
| The YubiKey does not accept the algorithm in that slot | `ApduException`. The slot may already have lost its old key. | Check `GetSupportedAlgorithmsAsync` first, and `ListKeyInformationAsync` after a failure. |
| An RSA key with an exponent other than 65537 | `PutKeyAsync` throws `NotSupportedException`, before anything is sent. | Use a key with exponent 65537. |
| You cancel while the YubiKey generates an RSA key | Once the YubiKey has the command, the call returns only when generation finishes. | Wait for the call to return, then check the slot. |

## Related

- [Signing and decryption](signing-and-decryption.md): using the keys.
- [Certificates and attestation](certificates-and-attestation.md): proving a key was generated on the YubiKey.
- [OpenPGP package README](../../../../src/OpenPgp/README.md#generate-or-import-an-ordinary-slot-key).
- [OpenPgpTool example](../../../../src/OpenPgp/examples/OpenPgpTool/README.md): `keys generate` and `keys import`.
