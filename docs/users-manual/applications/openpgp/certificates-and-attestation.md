# OpenPGP: Certificates and attestation

Each OpenPGP key slot has room for an X.509 certificate next to the key. OpenPGP itself does not use X.509, so
most deployments leave these empty, but the YubiKey uses them for one important purpose: attestation. On request,
the YubiKey writes into a slot's certificate an attestation statement, signed by a key Yubico installed at the
factory, that proves the slot's key was generated on this YubiKey. This page shows how to attest the
Signature key and verifies the statement, then shows how to store and read certificates of your own.

## Before you start

You need:

- The `Yubico.YubiKit.OpenPgp` package, as described in the [OpenPGP overview](overview.md#what-you-need).
- A YubiKey with firmware 5.2 or later. Certificates and attestation both need it.
- A key generated on the YubiKey in the Signature slot. An imported key cannot be attested.
- The User PIN, to attest. Storing a certificate needs the Admin PIN instead.
- Yubico's root and intermediate certificates for OpenPGP attestation, from [Yubico's OpenPGP attestation
  page](https://developers.yubico.com/PGP/Attestation.html), downloaded once and checked through a channel you
  trust.

## What an attestation statement says

`AttestKeyAsync(slot)` asks the YubiKey to create an attestation statement for the key in the Signature,
Decryption or Authentication slot, and returns it as an `X509Certificate2`:

- Its public key is the attested key's public key, and its subject is `YubiKey OPGP Attestation` followed by the
  slot (`SIG`, `DEC` or `AUT`).
- It is signed by the attestation key in the `KeyRef.Att` slot, and its issuer is the subject of the attestation
  certificate stored with that key, which `GetCertificateAsync(KeyRef.Att)` reads. That certificate chains to a
  Yubico OpenPGP attestation authority and on to a Yubico root; YubiKeys with firmware 5.7.4 and later chain to
  Yubico Attestation Root 1 through intermediate certificates.
- Yubico-specific extensions describe the key and the YubiKey:

| Extension OID | Content | Trust it? |
| --- | --- | --- |
| `1.3.6.1.4.1.41482.5.2` | Where the key came from: `1` for generated on the YubiKey | Yes |
| `1.3.6.1.4.1.41482.5.3` | Firmware version, three bytes | Yes |
| `1.3.6.1.4.1.41482.5.7` | Serial number of the YubiKey | Yes |
| `1.3.6.1.4.1.41482.5.8` | The key's touch policy, one byte with the `Uif` values | Yes |
| `1.3.6.1.4.1.41482.5.9` | Form factor, one byte | Yes |
| `1.3.6.1.4.1.41482.5.6` | The key's signature counter | Yes |
| `1.3.6.1.4.1.41482.5.1` | Cardholder name | No: anyone with the Admin PIN can change it |
| `1.3.6.1.4.1.41482.5.4` | The key's fingerprint | No: anyone with the Admin PIN can change it |
| `1.3.6.1.4.1.41482.5.5` | The key's generation date | No: anyone with the Admin PIN can change it |

To tie the statement to an OpenPGP key, compare the attested public key itself, and compute the fingerprint from
it rather than reading the extension.

Two behaviors of the YubiKey shape how you call it. First, the YubiKey stores the statement in the attested slot's
certificate, replacing whatever certificate was there; the SDK keeps no copy of the old one. Second, attesting needs
the User PIN; verify it in signature mode (`useExtendedMode: false`). The operation follows the touch policy of the
attestation slot.

## Attest and verify the Signature key

Open an OpenPGP session as in [Generate a key](keys.md#the-complete-program). Supply the trusted Yubico root,
the required intermediate certificates and an unused backup path for any certificate already in the Signature
slot. You own the session and the certificates you supply. Dispose them after use.

The method saves the existing certificate before requesting attestation. It checks that the statement chains to
the trusted root and matches the key in the slot, then returns the attested serial number if present.

```csharp
using System.Formats.Asn1;
using System.Numerics;
using System.Security.Cryptography.X509Certificates;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.OpenPgp;
using Yubico.YubiKit.OpenPgp.Credentials;

static async Task<BigInteger?> VerifySigningKeyAsync(
    IOpenPgpSession session,
    X509Certificate2 trustedRoot,
    X509Certificate2Collection intermediates,
    string backupPath,
    CancellationToken ct)
{
    var keys = await session.ListKeyInformationAsync(ct);
    if (!keys.TryGetValue(KeyRef.Sig, out var status) || status != KeyStatus.Generated)
        throw new InvalidOperationException("The Signature key must be generated on the YubiKey.");

    using (var existing = await session.GetCertificateAsync(KeyRef.Sig, ct))
    {
        if (existing is not null)
            await File.WriteAllTextAsync(backupPath, existing.ExportCertificatePem(), ct);
    }

    using (var pin = new ConsoleCredentialReader().ReadCredential(
               OpenPgpCredentialOptions.ForOpenPgpPin(), ct))
    {
        if (pin is null)
            throw new OperationCanceledException();

        await session.VerifyPinAsync(pin.Memory, cancellationToken: ct);
    }

    using var statement = await session.AttestKeyAsync(KeyRef.Sig, ct);
    using var issuer = await session.GetCertificateAsync(KeyRef.Att, ct)
        ?? throw new InvalidOperationException("Missing attestation certificate.");

    using var chain = new X509Chain();
    chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
    chain.ChainPolicy.CustomTrustStore.Add(trustedRoot);
    chain.ChainPolicy.ExtraStore.Add(issuer);
    chain.ChainPolicy.ExtraStore.AddRange(intermediates);
    chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;

    if (!chain.Build(statement))
        throw new InvalidOperationException("The attestation chain is not trusted.");

    var slotKey = await session.GetPublicKeyAsync(KeyRef.Sig, ct);

    if (!statement.PublicKey.ExportSubjectPublicKeyInfo().AsSpan()
            .SequenceEqual(slotKey.ExportSubjectPublicKeyInfo()))
    {
        throw new InvalidOperationException("The attestation is for a different key.");
    }

    var serial = statement.Extensions["1.3.6.1.4.1.41482.5.7"];

    return serial is null
        ? null
        : new AsnReader(serial.RawData, AsnEncodingRules.DER).ReadInteger();
}
```

This method trusts only `trustedRoot`. The issuer and intermediate certificates help build the chain but do not
establish trust. `X509RevocationMode.NoCheck` skips revocation checks.

For enrollment, send the statement and attestation certificate to the server. Have the server verify the chain
against its own copy of the Yubico root and compare the attested public key with the key being enrolled. Never
accept a root certificate from the client being attested.

## After attestation

**The certificate it replaced.** After attesting, the Signature slot holds the statement. If the old certificate
matters, put it back with `PutCertificateAsync`, which needs the Admin PIN. Some deployments leave the statement in
place instead, so that anyone can read it from the YubiKey later.

**What a passing check proves.** A statement that chains to the Yubico root proves that the key was generated on a
YubiKey with that serial number and touch policy. It does not prove who holds the YubiKey. Your enrollment process
still has to tie the YubiKey to a person.

## Store and read certificates

`PutCertificateAsync(slot, certificate)` stores a certificate in a slot and needs the Admin PIN verified first.
`GetCertificateAsync(slot)` reads it without a PIN and returns `null` when there is none;
`DeleteCertificateAsync(slot)` removes it and needs the Admin PIN. The YubiKey does not check that the certificate
belongs to the slot's key, and storing or deleting a certificate never touches the key. Certificates you read are
new objects that you dispose.

The largest certificate a slot accepts is in `ExtendedCapabilities.CertificateMaxLength`, from
`GetApplicationRelatedDataAsync`. The certificate for the attestation slot can be at most 2,048 bytes.

Check the relevant size limit when accepting uploads. This fragment assumes an open `IOpenPgpSession session`
with the Admin PIN verified, a `KeyRef slot`, an `X509Certificate2 certificate` that fits the slot, and a
cancellation token `ct`. You own the session and the certificate you supply. Dispose both after use.

```csharp
using Yubico.YubiKit.OpenPgp;

await session.PutCertificateAsync(slot, certificate, ct);

using var stored = await session.GetCertificateAsync(slot, ct);
Console.WriteLine(stored?.Subject ?? "No certificate was returned.");
```

## When it fails

| Situation | What your code sees | What to do |
| --- | --- | --- |
| The User PIN was not verified | The YubiKey refuses; `AttestKeyAsync` throws `ApduException`. | Verify with `useExtendedMode: false` first. |
| The key was imported | The YubiKey refuses; `AttestKeyAsync` throws. | Generate the key on the YubiKey. |
| The firmware is older than 5.2 | `NotSupportedException`, before anything is sent. | Use a newer YubiKey. |
| The statement was written but could not be read back | `AttestKeyAsync` throws after the old certificate was replaced. | Read the slot's certificate with `GetCertificateAsync`. |
| The chain does not build | `chain.Build` returns `false`; `ChainStatus` says why. | Check that you supplied the right root and intermediates for the YubiKey's firmware. |
| The Admin PIN was not verified before storing | The YubiKey refuses; `PutCertificateAsync` throws `ApduException`. | Call `VerifyAdminAsync` first. |

## Related

- [Keys](keys.md): generating the key to attest.
- [Touch and signature policy](touch-and-signature-policy.md): the attestation slot's touch policy.
- [Yubico: OpenPGP attestation](https://developers.yubico.com/PGP/Attestation.html): the certificates and the
  extension formats.
- [OpenPGP package README](../../../../src/OpenPgp/README.md#store-certificates-and-attest-a-generated-key).
- [OpenPgpTool example](../../../../src/OpenPgp/examples/OpenPgpTool/README.md): `keys attest` and the
  `certificates` commands.
