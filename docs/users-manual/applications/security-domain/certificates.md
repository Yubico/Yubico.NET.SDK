# Security Domain: SCP11 certificates and trust

SCP03 rests on shared secrets: whoever holds the keys is trusted. SCP11 replaces those secrets with certificates,
and that only works once each side knows which certificates to trust. This matters to you if you use SCP11a or
SCP11c, where the YubiKey must check your application's certificate, or if hosts that never saw your provisioning
process must check the YubiKey's SCP11 key. This page explains which keys, certificates and identifiers play which
role, what the YubiKey stores for each, and how allowlists narrow the certificates it accepts.

## Two directions of trust

An SCP11 channel always proves the YubiKey to your application. SCP11a and SCP11c also prove your application to
the YubiKey. GlobalPlatform calls your application the off-card entity (OCE). Each direction needs its own trust
anchor:

**Your application trusts the YubiKey** by its SCP11 public key. You either keep the public key that
`GenerateKeyAsync` returned during provisioning, as [Keys](keys.md#generating-an-scp11-key) describes, or you
read a certificate chain for the key from the YubiKey and check it against a root you trust. The YubiKey stores
such a chain for each SCP11 key: `StoreCertificatesAsync` writes it and `GetCertificatesAsync` reads it. The
factory SCP11b key on firmware 5.7.2 and later comes with a chain already stored;
[Secure channels](../../sdk-programming-guide/secure-channel.md#sample-trusting-a-yubikeys-scp11b-key) shows how to
check it.

**The YubiKey trusts your application** by a certificate authority. During SCP11a or SCP11c setup, your
application presents its certificate chain, and the YubiKey checks it against the public key of a CA that you
imported earlier. This CA is called the CA-KLOC (the CA for key loading OCE certificates), and its public key lives
under `ScpKid.CaKloc` (KID 0x10) with a KVN you choose.

| Material | Where it lives | Role |
| --- | --- | --- |
| The YubiKey's SCP11a, SCP11b or SCP11c key pair | Private key on the YubiKey; you keep the public key | Proves the YubiKey to your application. |
| Certificate chain for that key | On the YubiKey, stored with `StoreCertificatesAsync` | Lets any host check the YubiKey's public key against a root it trusts. |
| CA-KLOC public key | On the YubiKey, under KID 0x10, imported with `PutKeyAsync` | Lets the YubiKey check your application's certificate chain (SCP11a and SCP11c). |
| CA identifiers | On the YubiKey, stored with `StoreCaIssuerAsync` | Name the authorities by their Subject Key Identifier, so a host can tell which CA a key belongs to. |
| Your application's private key and certificate chain | With your application only | Passed in `Scp11KeyParameters` when you open an SCP11a or SCP11c session. Never stored on the YubiKey. |

## Certificate bundles

`StoreCertificatesAsync` stores a list of certificates under the reference of one of the YubiKey's SCP11 keys, in
order from the issuer nearest the root to the YubiKey's own certificate, which comes last. It replaces whatever
was stored for that reference. The SDK sends each certificate's DER encoding as it is and checks nothing: not the
signatures, not the order, and not that the last certificate belongs to the key.

`GetCertificatesAsync` returns the stored certificates in the order the YubiKey sends them. You own them and must
dispose them. It also checks nothing, so before you trust the public key in the last certificate, build the
chain against your own root, as the sample on the secure-channel page does. Reading needs no secure channel;
storing needs a session with authority over the Security Domain.

## CA identifiers

The YubiKey keeps two kinds of CA identifier, each the Subject Key Identifier (SKI) of a CA certificate paired with
a key reference:

- **KLOC** identifiers name the CA whose public key checks your application's certificates.
- **KLCC** identifiers name the CA that issued the YubiKey's own SCP11 certificate.

`StoreCaIssuerAsync(reference, ski)` stores an identifier. The reference decides the kind: the reference of an
SCP11a, SCP11b or SCP11c key stores a KLCC identifier, and any other reference, such as the CA-KLOC key at KID
0x10, stores a KLOC identifier. Storing an identifier imports no key and establishes no trust on its own.
`GetCaIdentifiersAsync(CaIdentifierType.Kloc | CaIdentifierType.Klcc)` reads them back as `CaIdentifier` values,
KLOC identifiers first.

## Provisioning SCP11a

To let your application open SCP11a sessions, the YubiKey needs an SCP11a key pair, the CA-KLOC public key, and
its identifier. This method provisions all three under KVN 0x03 and returns the YubiKey's public key. It assumes
an open `session` over SCP03 with your keys, owned by its caller, your OCE CA's certificate in `caCertificate`
(with an EC P-256 key and a Subject Key Identifier extension), and the default implicit usings. Extract and check
the CA public key and identifier before changing the Security Domain:

```csharp
using System.Security.Cryptography.X509Certificates;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Core.Protocols.SmartCard.Scp;
using Yubico.YubiKit.SecurityDomain;

static async Task<ECPublicKey> ProvisionScp11aAsync(
    SecurityDomainSession session,
    X509Certificate2 caCertificate,
    CancellationToken ct)
{
    var deviceReference = new KeyReference(ScpKid.SCP11a, 0x03);
    var caReference = new KeyReference(ScpKid.CaKloc, 0x03);

    var caPublicKey = ECPublicKey.CreateFromSubjectPublicKeyInfo(
        caCertificate.PublicKey.ExportSubjectPublicKeyInfo());
    if (caPublicKey.KeyType != KeyType.P256)
        throw new ArgumentException("The CA must use P-256.", nameof(caCertificate));

    var identifier = caCertificate.Extensions
        .OfType<X509SubjectKeyIdentifierExtension>()
        .Single();

    var devicePublicKey = await session.GenerateKeyAsync(
        deviceReference, KeyReplacement.New, ct);

    await session.PutKeyAsync(caReference, caPublicKey, KeyReplacement.New, ct);
    await session.StoreCaIssuerAsync(caReference, identifier.SubjectKeyIdentifierBytes, ct);

    return devicePublicKey;
}
```

Your application then opens SCP11a sessions with
`new Scp11KeyParameters(deviceReference, devicePublicKey, ocePrivateKey, caReference, oceCertificates)`:
the YubiKey's key reference (`ScpKid.SCP11a`, KVN 0x03) and the public key the method returned, your application's
`ECPrivateKey`, the reference of the CA-KLOC key that checks it, and your certificate chain, ending with your
application's own certificate. The parameters dispose the private key and certificates when they are disposed;
see
[Who owns the keys](../../sdk-programming-guide/secure-channel.md#who-owns-the-keys). SCP11c works the same way
with `ScpKid.SCP11c`.

## Allowlists

Without an allowlist, the YubiKey accepts any certificate chain that the CA-KLOC key verifies. An allowlist
narrows that to the certificates whose serial numbers you list. The YubiKey checks the certificate that the CA
signed directly: your application's own certificate, or, when your chain has intermediates, the first
intermediate. An allowlist therefore binds the YubiKey to particular OCEs or particular intermediate CAs, not to
every leaf below them.

`StoreAllowListAsync(caReference, serials)` stores the list under the CA-KLOC reference and replaces any earlier list.
Each serial number is a hexadecimal string, as `X509Certificate2.SerialNumber` returns it. The list must not be
empty: to remove the restriction, call `ClearAllowListAsync(caReference)`, after which every certificate the CA signed
is accepted again. Clearing the list is not a way to reject everything; to stop trusting a CA, delete its key with
`DeleteKeyAsync`. Allowlists need firmware 5.7.2 or later and a session with authority over the Security Domain.

## Related

- [Keys](keys.md): key references, generating SCP11 keys, and deleting keys.
- [Secure channels (SCP03 and SCP11)](../../sdk-programming-guide/secure-channel.md): opening sessions with
  `Scp11KeyParameters`, and checking a YubiKey's certificate chain.
- [Yubico.YubiKit.SecurityDomain README](../../../../src/SecurityDomain/README.md#understand-scp11ac-provisioning-roles):
  the provisioning roles in brief.
