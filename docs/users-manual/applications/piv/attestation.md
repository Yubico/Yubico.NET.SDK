# PIV: Attestation

A certificate authority that issues a certificate for a PIV key usually wants to know more than the public key:
was the private key generated inside a YubiKey, where it cannot be copied, or was it created on a computer and
imported? Attestation answers that question. On request, the YubiKey issues a certificate for a key in one of its
slots, signed by a key that Yubico installed at the factory, stating that the key was generated on this YubiKey
and with which policies. This matters to you when you run a certificate authority or enrollment service that must
accept only hardware-bound keys, or when you build the client that proves it to one.

## What an attestation statement says

`AttestKeyAsync(slot)` returns an attestation statement: an X.509 certificate that the YubiKey creates on the spot.

- Its public key is the public key of the key in the slot, the attested key.
- Its subject is `YubiKey PIV Attestation` followed by the slot number, the same on every YubiKey. It names the
  process that created the key, not a person.
- Its issuer is the subject of the attestation certificate in slot F9, and it is signed with the attestation key
  in F9.
- Yubico-specific extensions carry the details:

| Extension OID | Content |
| --- | --- |
| `1.3.6.1.4.1.41482.3.3` | Firmware version, three bytes, for example `05 07 04` for 5.7.4 |
| `1.3.6.1.4.1.41482.3.7` | Serial number of the YubiKey, as an integer |
| `1.3.6.1.4.1.41482.3.8` | PIN policy and touch policy of the attested key, one byte each |
| `1.3.6.1.4.1.41482.3.9` | Form factor, one byte |

The attestation certificate in F9 can carry two more extensions, `1.3.6.1.4.1.41482.3.10` on FIPS-certified
YubiKeys and `1.3.6.1.4.1.41482.3.11` on CSPN-certified YubiKeys.

The YubiKey creates a statement only for a key it generated itself. For an imported key, the request fails, which
is the point: an imported key might exist elsewhere too. `AttestKeyAsync` needs neither the PIN nor the management
key.

## The chain of trust

A statement is worth only as much as the chain behind it. Verify it as you would any certificate:

1. The statement is signed by the attestation key in slot F9. Read the F9 certificate with
   `GetCertificateAsync(Slot.Attestation)`.
2. The F9 certificate is issued by a Yubico PIV certificate authority, through one or more intermediate
   certificates on YubiKeys with firmware 5.7.4 and later.
3. Those chain to a Yubico root certificate. YubiKeys with firmware 5.7.4 and later chain to Yubico Attestation
   Root 1; older YubiKeys chain to the Yubico PIV Root CA.

Download the root and intermediate certificates from [Yubico's PIV attestation
page](https://developers.yubico.com/PIV/Introduction/PIV_attestation.html) once, check them through a channel you
trust, and ship them with your verifier. Never accept a root certificate from the client that is being attested.

A statement that verifies proves that the attested key was generated on a YubiKey made by Yubico, with the serial
number and policies in the extensions. It does not prove who holds that YubiKey. Your enrollment process still
has to tie the YubiKey to a person, for example by checking the serial number against your inventory, and has to
check that the certificate it is about to issue is for the attested public key, not some other key the client
sent.

## Verify an attestation

This method attests the key in a slot and checks it the way an enrollment service would. It builds the chain from
the statement through the F9 certificate and Yubico's intermediates to a Yubico root you trust, checks that the
attested public key is the one you expect, and returns the YubiKey's serial number from the extension. It assumes
an open PIV session, owned by its caller; the expected public key in SubjectPublicKeyInfo form, for example from
the certificate request; and the Yubico root and intermediate certificates, loaded by the caller. In a real
deployment, the client sends the statement and the F9 certificate to the server, and the server runs the checks;
here both halves run in one place.

```csharp
using System.Formats.Asn1;
using System.Numerics;
using System.Security.Cryptography.X509Certificates;
using Yubico.YubiKit.Piv;

static async Task<BigInteger> VerifyAttestationAsync(
    IPivSession session, Slot slot, ReadOnlyMemory<byte> expectedPublicKey,
    X509Certificate2 yubicoRoot, X509Certificate2Collection yubicoIntermediates,
    CancellationToken cancellationToken)
{
    using X509Certificate2 statement = await session.AttestKeyAsync(slot, cancellationToken);
    using X509Certificate2 attestationCertificate = await session.GetCertificateAsync(Slot.Attestation, cancellationToken)
        ?? throw new InvalidOperationException("Slot F9 has no attestation certificate.");

    using var chain = new X509Chain();
    chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
    chain.ChainPolicy.CustomTrustStore.Add(yubicoRoot);
    chain.ChainPolicy.ExtraStore.Add(attestationCertificate);
    chain.ChainPolicy.ExtraStore.AddRange(yubicoIntermediates);
    chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
    if (!chain.Build(statement))
    {
        string reasons = string.Join(", ", chain.ChainStatus.Select(status => status.StatusInformation.Trim()));
        throw new InvalidOperationException($"The attestation does not chain to the Yubico root: {reasons}");
    }

    if (!statement.PublicKey.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(expectedPublicKey.Span))
        throw new InvalidOperationException("The attested key is not the key in the request.");

    X509Extension serial = statement.Extensions["1.3.6.1.4.1.41482.3.7"]
        ?? throw new InvalidOperationException("The attestation has no serial number.");
    return new AsnReader(serial.RawData, AsnEncodingRules.DER).ReadInteger();
}
```

The method turns revocation checking off; turn it on if your policy requires it and the certificates in your
chain publish revocation information. Read the other extensions the same way, from `statement.Extensions`, when
your policy depends on them, for example to accept only keys with a PIN policy of `Once` or `Always` and a touch
policy of `Always`.

## Replacing the attestation key

The attestation key and certificate in F9 survive a PIV reset. You can replace them by importing a key with
`PutKeyAsync(Slot.Attestation, ...)` and storing a matching certificate with `StoreCertificateAsync`, both with
the management key. Some organizations do this so that statements chain to their own certificate authority.

Think hard before you do. The Yubico key is gone for good once replaced, and the YubiKey can no longer prove to
anyone who trusts Yubico that its keys were generated on a YubiKey. If you replace it anyway:

- Use an RSA 2048, 3072 or 4096, or an ECC P-256 or P-384 key.
- Use an X.509 version 2 or 3 certificate. A certificate without extensions is often version 1, which the YubiKey
  cannot use; add at least one extension, such as Basic Constraints.
- Keep the certificate under 3,052 bytes and its encoded subject name under 1,029 bytes.
- Check that the certificate's public key belongs to the private key yourself. The YubiKey does not check it, and
  a mismatched pair produces statements that do not verify.
- Import the same key and certificate on many YubiKeys rather than generating one per YubiKey. You then need one
  certificate from your authority, not one per device.

## When it fails

| Situation | What your code sees | What to do |
| --- | --- | --- |
| The key in the slot was imported, or the slot is empty | The YubiKey refuses; `AttestKeyAsync` throws. | Generate a new key on the YubiKey, then attest it. |
| The chain does not build | `chain.Build` returns `false`; `ChainStatus` says why. | Check that you supplied the right root and intermediates for the YubiKey's firmware, and that the F9 certificate is Yubico's. |
| The attested public key differs from the one in the request | The comparison fails. | Refuse the request: the client is not asking for the key it attested. |

## Related

- [Keys](keys.md): only generated keys can be attested.
- [Certificates](certificates.md): the request that the attestation accompanies.
- [Yubico: PIV attestation](https://developers.yubico.com/PIV/Introduction/PIV_attestation.html): the root and
  intermediate certificates.
- [PivTool example](../../../../src/Piv/examples/PivTool/README.md): attestation retrieval.
