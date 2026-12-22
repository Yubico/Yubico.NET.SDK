# PIV: Certificate requests and certificates

A key in a PIV slot becomes useful to other people once a certificate binds its public key to a name. The usual
path is to generate the key on the YubiKey, send a certificate signing request (CSR) to a certificate authority,
and store the certificate it issues in the same slot. The private key never leaves the YubiKey, so the YubiKey has
to sign the request itself. This page builds a program that creates a CSR for the key in the PIV Authentication
slot, then shows how to store the issued certificate safely and how large a certificate can be.

## Before you start

You need:

- The `Yubico.YubiKit.Piv` package, as described in the [PIV overview](overview.md#what-you-need).
- A YubiKey with firmware 5.3 or later. The program reads the slot's public key from its metadata.
- A P-256 or P-384 key in the PIV Authentication slot (9A). [Keys](keys.md) generates one.
- The PIN, to sign the request. Storing the certificate later needs the management key.

## How the request gets signed

.NET builds certificate requests with `CertificateRequest`, from `System.Security.Cryptography.X509Certificates`.
Normally you give it a key object that holds the private key and it signs the request itself. With a YubiKey,
you give it only the public key and pass an `X509SignatureGenerator` to `CreateSigningRequest`. .NET then calls the
generator's `SignData` with the bytes to sign, and the generator hashes them and asks the YubiKey for the
signature. The SDK does not include such a generator; the program below contains one for ECDSA keys, and the
PivTool example contains generators for both ECDSA and RSA keys.

`X509SignatureGenerator` is synchronous, so the generator waits for the YubiKey to finish. In an application with
a user interface, call `CreateSigningRequest` from a background thread so the interface stays responsive. Verify
the PIN before you call it, because .NET gives the generator no way to ask for one.

## The complete program

This `Program.cs` creates a CSR for the key in slot 9A and prints it as PEM. Replace `CN=PIV Authentication`
with the subject your certificate authority expects. The program uses SHA-256 for a P-256 key and SHA-384 for a
P-384 key.

```csharp
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Piv;

var device = await YubiKeyManager.FindFirstAsync(
    interfaces: ConnectionType.SmartCard);
await using var session = await device.CreatePivSessionAsync();

var metadata = await session.GetSlotMetadataAsync(Slot.Authentication)
    ?? throw new InvalidOperationException("Slot 9A is empty.");

var hash = metadata.KeyType switch
{
    KeyType.P256 => HashAlgorithmName.SHA256,
    KeyType.P384 => HashAlgorithmName.SHA384,
    _ => throw new NotSupportedException("Use a P-256 or P-384 key.")
};

using var publicKey = ((ECPublicKey)metadata.GetPublicKey()).ToECDsa();
var request = new CertificateRequest("CN=PIV Authentication", publicKey, hash);

using (var pin = new ConsoleCredentialReader().ReadCredential(
           CredentialReaderOptions.ForPin()))
{
    if (pin is null)
        return;

    await session.VerifyPinAsync(pin.Memory);
}

var generator = new PivSignatureGenerator(session, publicKey);
byte[] csr = request.CreateSigningRequest(generator);

Console.WriteLine(PemEncoding.Write("CERTIFICATE REQUEST", csr));

sealed class PivSignatureGenerator(
    IPivSession session, ECDsa publicKey) : X509SignatureGenerator
{
    private readonly X509SignatureGenerator _template =
        X509SignatureGenerator.CreateForECDsa(publicKey);

    protected override PublicKey BuildPublicKey() => _template.PublicKey;

    public override byte[] GetSignatureAlgorithmIdentifier(HashAlgorithmName hash) =>
        _template.GetSignatureAlgorithmIdentifier(hash);

    public override byte[] SignData(byte[] data, HashAlgorithmName hash)
    {
        byte[] digest = CryptographicOperations.HashData(hash, data);
        return session.SignOrDecryptAsync(Slot.Authentication, digest)
            .GetAwaiter().GetResult().ToArray();
    }
}
```

`CertificateRequest` can also produce a self-signed certificate with the same generator: call
`request.Create(subject, generator, notBefore, notAfter, serialNumber)`. A self-signed certificate is useful for
testing, and for software that needs some certificate in the slot but does not check who issued it.

For an RSA key, the generator's `SignData` must build the padded block itself, because the YubiKey does not pad;
[Signing](signing.md#sign-with-an-rsa-key) shows the PKCS#1 v1.5 encoding. Create the template with
`X509SignatureGenerator.CreateForRSA(publicKey, RSASignaturePadding.Pkcs1)`, using the `RSA` object that `ToRSA`
returns for the slot's `RSAPublicKey`.

## Store the certificate

`StoreCertificateAsync` writes a certificate to a slot, and `GetCertificateAsync` reads it back, or returns
`null` when the slot has none. Storing needs the management key; reading needs nothing. The YubiKey does not check
that the certificate belongs to the key in the slot, and neither does the SDK. A certificate for the wrong key is
stored without complaint, and every program that uses the slot then fails in confusing ways. Compare the public
keys before you store.

This fragment stores an issued certificate in slot 9A after checking that its public key matches the slot's. It
assumes an open PIV session on firmware 5.3 or later whose management key is authenticated, owned by its caller,
and the certificate, which its caller disposes. The comparison works for every key type.

```csharp
using System.Security.Cryptography.X509Certificates;
using Yubico.YubiKit.Piv;

static async Task StoreIssuedCertificateAsync(
    IPivSession session, X509Certificate2 certificate, CancellationToken cancellationToken)
{
    SlotMetadata key = await session.GetSlotMetadataAsync(Slot.Authentication, cancellationToken)
        ?? throw new InvalidOperationException("Slot 9A has no key.");

    if (!certificate.PublicKey.ExportSubjectPublicKeyInfo().AsSpan()
            .SequenceEqual(key.GetPublicKey().ExportSubjectPublicKeyInfo()))
    {
        throw new InvalidOperationException("The certificate is for a different key than the one in slot 9A.");
    }

    await session.StoreCertificateAsync(Slot.Authentication, certificate, cancellationToken: cancellationToken);
}
```

The certificate object you pass stays yours; dispose it when you are done. `GetCertificateAsync` returns a new
`X509Certificate2` that you dispose too. `DeleteCertificateAsync` removes a slot's certificate and leaves its key.

## How large a certificate can be

On the models below, a single PIV certificate can take up to 3,052 bytes. The command, including the bytes
that wrap the certificate, must also fit the connection's size limit. If you plan to fill all 24 slots, aim
for a smaller average certificate size. Only 16 certificates of the maximum size fit.

| YubiKey model (firmware 5.x) | Approximate space for certificates | Average size per certificate for 24 slots |
| --- | ---: | ---: |
| YubiKey 5 Series | 50,000 bytes | 2,084 bytes |
| YubiKey 5 FIPS Series | 49,890 bytes | 2,079 bytes |
| YubiKey Bio Series ([Multi-protocol Edition](../../sdk-programming-guide/yubikey-bio-mpe.md)) | 50,000 bytes | 2,084 bytes |

PIV certificates, including the attestation certificate, share 51,200 bytes with [data objects](data-objects.md).
The more data you store in those objects, the less room you have for certificates. Once the space is full,
the YubiKey refuses further certificates even when slots are empty.

The size of a certificate depends mostly on its key (an RSA 4096 key makes a much larger certificate than a P-256
key) and on its extensions.

`StoreCertificateAsync` stores the DER bytes uncompressed by default (`CertificateCompression.Never`),
regardless of size. To save space, pass `CertificateCompression.Always` to use GZip for every certificate or
`CertificateCompression.Automatic` to compress only when the DER encoding exceeds 1,856 bytes. At exactly
1,856 bytes, `Automatic` stores the original DER.

`GetCertificateAsync` decompresses certificates for you. Before choosing compression, check that every other
program that reads your certificates can handle GZip. The SDK never retries a failed write with compression.

## When it fails

| Situation | What your code sees | What to do |
| --- | --- | --- |
| The PIN was not verified before `CreateSigningRequest` | The YubiKey refuses to sign; the generator throws `InvalidOperationException` saying PIN verification may be required, and `CreateSigningRequest` passes it on. | Verify the PIN first. |
| The management key was not authenticated before storing | `StoreCertificateAsync` throws `InvalidOperationException`, before anything is sent. | Call `AuthenticateAsync` first. |
| The command exceeds the connection's size limit | `NotSupportedException` before the SDK sends the command. | Reduce the certificate size or request compression. |
| The slot cannot hold the certificate or storage is full | `ApduException` from the YubiKey. | Use fewer extensions, delete unused certificates or request compression. |
| The stored certificate uses a format the SDK does not read | `GetCertificateAsync` throws `NotSupportedException` or `InvalidDataException`. | Read the raw object with `GetObjectAsync`. |
| The YubiKey asks for a touch while signing | The generator waits until the touch arrives or the YubiKey stops waiting. | Show your own message before `CreateSigningRequest`, or pass a touch prompt when you create the session. |

## Related

- [Keys](keys.md): generate the key first.
- [Attestation](attestation.md): prove to the certificate authority that the key was generated on a YubiKey.
- [PIV package README](../../../../src/Piv/README.md#store-and-read-a-certificate).
- [PivTool example](../../../../src/Piv/examples/PivTool/README.md): `cert-csr`, `cert-self-sign` and
  `cert-import`, including an RSA signature generator.
