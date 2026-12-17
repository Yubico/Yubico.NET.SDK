# PIV: Generate, import and manage keys

A PIV slot is useful only once it holds a key. This page builds a program that generates a key pair in a slot and
prints its public key, ready for a certificate request. It then shows how to import a key you already have, how to
read a key's public key later, and how to move and delete keys on firmware that supports it.

## Before you start

You need:

- The `Yubico.YubiKit.Piv` package, as described in the [PIV overview](overview.md#what-you-need).
- A YubiKey with firmware 5.3 or later for the program. Reading a public key after generation needs 5.3, and moving and
  deleting keys, Ed25519, X25519 and RSA 3072 and 4096 need 5.7.
- The management key for operations that change what PIV holds. Connect only the YubiKey you intend to change.
- A decision on the slot and on the key's [PIN and touch policies](pin-and-touch-policies.md). The policies cannot
  be changed later.

## Generate or import?

When the YubiKey **generates** a key, the private key is created inside the YubiKey and can never be read out, not
even by you. Only generated keys can be [attested](attestation.md), which is how a relying party learns that a key
really lives in a YubiKey. Generate unless you have a reason not to.

When you **import** a key, it exists outside the YubiKey first, so you can keep a copy. That is the usual reason
to import: a decryption key held in escrow, so that data encrypted to it can still be read if the YubiKey is lost.
Whoever has the copy has the key, so protect it accordingly.

Either way, the new key replaces whatever key the slot held, without a warning from the YubiKey or the SDK. The
slot's certificate stays; replace it once you have a certificate for the new key.

The YubiKey supports these key types, named by `KeyType` from `Yubico.YubiKit.Core.Cryptography`:

| `KeyType` | Firmware | Use |
| --- | --- | --- |
| `Rsa2048` | 5.0 | Signing and decryption. |
| `Rsa3072`, `Rsa4096` | 5.7 | Signing and decryption. Generating an RSA 4096 key can take more than 30 seconds. |
| `P256`, `P384` | 5.0 | ECDSA signing and ECDH key agreement. |
| `Ed25519` | 5.7 | Signing only. |
| `X25519` | 5.7 | Key agreement only. |
| `Rsa1024` | 5.0 | Too short for new keys. |

The SDK checks the firmware version for the newer types and throws `NotSupportedException` before anything is
sent.

## The complete program

The program generates a P-256 key in the PIV Authentication slot (9A) with PIN policy `Once` and touch policy
`Cached`, and prints the public key as PEM. It refuses to overwrite an existing key. It is a complete `Program.cs`
for a project created with `dotnet new console`, and reads the management key as hexadecimal with Core's
`ConsoleCredentialReader`.

```csharp
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Piv;

var device = await YubiKeyManager.FindFirstAsync(
    interfaces: ConnectionType.SmartCard);
await using var session = await device.CreatePivSessionAsync();

const Slot slot = Slot.Authentication;

if (!session.IsSupported(PivSession.Features.Metadata))
{
    Console.WriteLine("This example needs firmware 5.3 or later to check the slot.");
    return;
}

if (await session.GetSlotMetadataAsync(slot) is not null)
{
    Console.WriteLine("Slot 9A already holds a key.");
    return;
}

KeyType type = session.ManagementKeyType
    ?? throw new NotSupportedException("Unknown management-key algorithm.");

var options = CredentialReaderOptions.ForHexKey(type.GetKeySizeBytes()) with
{
    Prompt = "Management key (hex): "
};

using (var key = new ConsoleCredentialReader().ReadCredential(options))
{
    if (key is null)
        return;

    await session.AuthenticateAsync(key.Memory);
}

var policies = new KeyCreationOptions
{
    PinPolicy = PinPolicy.Once,
    TouchPolicy = TouchPolicy.Cached
};

var publicKey = await session.GenerateKeyAsync(slot, KeyType.P256, policies);
Console.WriteLine(PemEncoding.Write("PUBLIC KEY", publicKey.ExportSubjectPublicKeyInfo()));
```

The management key is cleared as soon as authentication finishes, because the session needs it only for
`AuthenticateAsync`; from then on the session is authenticated until it is disposed. `GenerateKeyAsync` returns
the public key as an `IPublicKey`. `ExportSubjectPublicKeyInfo` gives the standard X.509 encoding, which other
libraries and certificate authorities understand; the concrete type, such as `ECPublicKey` or `RSAPublicKey`,
gives the key's parameters.

Key generation also works on earlier firmware. The program requires 5.3 or later because it checks whether slot
9A is empty before generating a key. On earlier firmware, check your provisioning records to make sure the slot
is available. Save the public key at generation time, because you cannot read it back later.

## Import a key

`PutKeyAsync` takes an `IPrivateKey` from `Yubico.YubiKit.Core.Cryptography`. Build one from PKCS#8 with
`RSAPrivateKey.CreateFromPkcs8`, `ECPrivateKey.CreateFromPkcs8` or `Curve25519PrivateKey.CreateFromPkcs8`, or from
.NET objects with `ECPrivateKey.CreateFromECDsa`, `RSAPrivateKey.CreateFromRSA` and the `CreateFromParameters`
methods. The private key object holds secret material: keep it for no longer than the import and dispose it
afterwards, which clears it. RSA keys must use the public exponent 65537.

This fragment imports an EC key into the Key Management slot (9D). Supply an open `IPivSession session` with the
management key authenticated, the key as `ReadOnlyMemory<byte> pkcs8` and a cancellation token `ct`. You own the
session and clear the PKCS#8 buffer after the call. Check that 9D is available before importing.

```csharp
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Piv;

using var privateKey = ECPrivateKey.CreateFromPkcs8(pkcs8);

var policies = new KeyCreationOptions
{
    PinPolicy = PinPolicy.Once,
    TouchPolicy = TouchPolicy.Never
};

await session.PutKeyAsync(Slot.KeyManagement, privateKey, policies, ct);
```

`PutKeyAsync` returns nothing: you already have the public key, in the private key you imported.

## Read the public key later

On firmware 5.3 and later, `GetSlotMetadataAsync` returns the public key of any key in a slot, generated or
imported. `SlotMetadata.GetPublicKey()` decodes it into an `IPublicKey`, the same kind of object that
`GenerateKeyAsync` returns, for every PIV key type: an `RSAPublicKey`, an `ECPublicKey`, or a `Curve25519PublicKey`
for Ed25519 and X25519. `ExportSubjectPublicKeyInfo` on it gives the standard encoding. To verify signatures with
.NET, cast it and call `ToECDsa` on an `ECPublicKey` or `ToRSA` on an `RSAPublicKey`; each returns a new .NET
object that you dispose.

This fragment reads the key in the Digital Signature slot (9C). It assumes an open PIV session on firmware 5.3 or
later and a `cancellationToken`, with `Yubico.YubiKit.Core.Cryptography` and `System.Security.Cryptography` in
scope.

```csharp
SlotMetadata? metadata = await session.GetSlotMetadataAsync(Slot.Signature, cancellationToken);
if (metadata?.GetPublicKey() is ECPublicKey ecKey)
{
    using ECDsa verifier = ecKey.ToECDsa();
    // Verify signatures from slot 9C with verifier.VerifyHash.
}
```

`SlotMetadata.RawPublicKey` holds the YubiKey's own encoding of the key, for an algorithm the SDK does not know;
`GetPublicKey` throws `NotSupportedException` for such a key.

## Move and delete keys

On firmware 5.7 and later, `MoveKeyAsync(source, destination)` moves a key to an empty slot, and
`DeleteKeyAsync(slot)` deletes one. Both need the management key. A moved key keeps its PIN and touch policies.

Neither method touches certificates. After a move, the old certificate is still in the source slot and the
destination has none; after a delete, the certificate for the deleted key is still there. This fragment moves the
key from 9D to the first retired slot, as you would before generating a new Key Management key, and moves its
certificate with it. It assumes an open PIV session on firmware 5.7 or later whose management key is authenticated,
owned by its caller.

```csharp
using System.Security.Cryptography.X509Certificates;
using Yubico.YubiKit.Piv;

static async Task RetireKeyManagementKeyAsync(IPivSession session, CancellationToken cancellationToken)
{
    await session.MoveKeyAsync(Slot.KeyManagement, Slot.Retired1, cancellationToken);

    using X509Certificate2? certificate = await session.GetCertificateAsync(Slot.KeyManagement, cancellationToken);
    if (certificate is not null)
    {
        await session.StoreCertificateAsync(Slot.Retired1, certificate, cancellationToken: cancellationToken);
        await session.DeleteCertificateAsync(Slot.KeyManagement, cancellationToken);
    }
}
```

On older firmware, a key cannot be moved or deleted. Generate or import a new key over it to replace it, or reset
PIV to clear every slot. The attestation key in slot F9 cannot be moved; `MoveKeyAsync` refuses it.

## When it fails

| Situation | What your code sees | What to do |
| --- | --- | --- |
| The management key was not authenticated in this session | `InvalidOperationException`, before anything is sent. | Call `AuthenticateAsync` first, or `RecoverPinOnlyModeAsync` on a [PIN-protected](pin-protected-management-key.md) YubiKey. |
| The management key is wrong | `AuthenticateAsync` throws `ApduException`, and `IsManagementKeyAuthenticated` stays `false`. | Ask again. The management key has no attempt counter. |
| The management key requires touch and nobody touches the YubiKey | `AuthenticateAsync` fails. The session does not call your touch prompt for it. | Tell the person to touch the YubiKey before you call it, and try again. |
| The key type or operation needs newer firmware | `NotSupportedException`, before anything is sent. | Check with `session.IsSupported` and offer only what the YubiKey supports. |
| A `MatchOnce` or `MatchAlways` policy on a YubiKey without a fingerprint sensor | `NotSupportedException`, before the key is generated or imported. | Use `Once` or `Always`. |
| An RSA key with a public exponent other than 65537 | `PutKeyAsync` throws `NotSupportedException`. | Generate the key with exponent 65537. |
| The destination of a move already holds a key | `MoveKeyAsync` throws `ApduException`. | Delete or move the destination key first. |
| The YubiKey refuses a policy, for example `Never` on a FIPS YubiKey | `ApduException`. | Choose a policy the product allows. |
| You cancel while the YubiKey generates an RSA key | Cancellation is checked before the command is sent. Once the YubiKey has the command, the call returns only when generation finishes. | Wait for the call to return, then check the slot before you try again. |

## Related

- [Slots](slots.md): which slot to choose.
- [Certificates](certificates.md): the next step after generating a key.
- [PIV package README](../../../../src/Piv/README.md#choose-policies-and-import-an-existing-key).
- [PivTool example](../../../../src/Piv/examples/PivTool/README.md): `key-generate` generates a key from the
  command line.
- [Migrating from v1: generate a key pair](../../../migration/v1-to-v2.md#piv-generate-a-key-pair).
