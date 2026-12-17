# Secure channels (SCP03 and SCP11)

Between your application and the YubiKey, every command and response passes through other software: the USB or
NFC driver, the operating system's smart card service, possibly a remote-desktop or virtual-machine redirection,
and over NFC, the air. A secure channel encrypts and authenticates that traffic so that only your application and
the YubiKey can read it or change it undetected. The YubiKey supports two kinds, both defined by GlobalPlatform:
SCP03, with shared symmetric keys, and SCP11, with elliptic-curve keys and certificates.

This page explains what a secure channel protects and what it does not, when you need one, and how to open a
session over one. Managing the keys stored on the YubiKey, rotating them and provisioning SCP11 certificates
belongs to the Security Domain application.

## What a secure channel protects

Once a session is set up over a secure channel, the SDK encrypts each command and adds a message authentication
code, and checks and decrypts each response. Anyone between your process and the YubiKey sees only ciphertext, and a command or response that is altered,
replayed or injected fails its check at the YubiKey or in the session. Setting up the channel also proves that the
YubiKey holds the expected key, so you know you are talking to the device you provisioned.

A secure channel does not:

- **Authenticate the person.** It says nothing about who is at the keyboard. PINs, passwords and management keys
  still work exactly as without it.
- **Protect against code in your own process.** Your application handles the plaintext before it is encrypted.
- **Authenticate your application to the YubiKey under SCP11b.** SCP11b proves the YubiKey to you, not you to the
  YubiKey. Only SCP03, SCP11a and SCP11c prove both sides.
- **Protect anything with publicly known keys.** A channel set up with the factory SCP03 keys is encrypted, but
  anyone can decrypt it.

A session's `IsAuthenticated` is `true` once its secure channel has been set up. It is not a statement about PINs
or about what your application is allowed to change.

## When you need one

You need a secure channel when the path between your application and the YubiKey is not under your control:

- the YubiKey is used over NFC, where the traffic crosses the air;
- you provision or manage YubiKeys remotely, relaying commands through a host, service or network you do not
  trust, even when that relay already uses TLS;
- a policy or certification requires protected provisioning of keys and credentials.

On a single computer where you trust the operating system, the drivers and everything with access to the USB
port, a secure channel adds little. It does add a few commands each time a session is set up.

## Which protocol

| | SCP03 | SCP11a | SCP11b | SCP11c |
| --- | --- | --- | --- | --- |
| Keys | Three 16-byte AES keys (ENC, MAC, DEK), shared by your application and the YubiKey | An elliptic-curve P-256 key pair on the YubiKey, and one for your application (the off-card entity, OCE) with its certificate chain | An elliptic-curve P-256 key pair on the YubiKey | As SCP11a |
| Who is authenticated | Both sides, by knowing the shared keys | Both sides, by certificates | The YubiKey only | Both sides, by certificates |
| What you supply | `Scp03KeyParameters` with a `StaticKeys` | `Scp11KeyParameters` with the YubiKey's public key, your private key, the reference of the CA key that checks your certificate, and your certificate chain | `Scp11KeyParameters` with the YubiKey's public key | As SCP11a |
| Key identifier (KID) | `ScpKid.SCP03` | `ScpKid.SCP11a` | `ScpKid.SCP11b` | `ScpKid.SCP11c` |
| Firmware | 5.3 or later | 5.7.2 or later | 5.7.2 or later | 5.7.2 or later |

SCP03 is the simplest, but every computer that opens a channel needs the secret keys, so distributing and
protecting them is your problem. SCP11 replaces shared secrets with certificates, which suits deployments where
many hosts talk to many YubiKeys. SCP11b needs nothing secret on the host: you only need to trust the YubiKey's
public key. SCP11c works like SCP11a and is designed so that a management server can prepare protected scripts for
many YubiKeys in advance, without being online when each runs.

Each `KeyReference` pairs a KID, which identifies the key's role, with a key version number (KVN), which tells
keys with the same role apart. `KeyReference.Default` is the factory SCP03 key set, KID 0x01 and KVN 0xFF.
Use `ScpKid.SCP03` to open the channel. `ScpKid.SCP03Mac` and `ScpKid.SCP03Dek` identify individual keys when
you [list the set](../applications/security-domain/keys.md#listing-the-installed-keys). For SCP11a and SCP11c,
use `ScpKid.CaKloc` for the CA public key that checks your application's certificates.

## Where it applies

A secure channel runs only over the smart card interface, over USB or NFC. Every application session that uses the
smart card interface accepts `ScpKeyParameters` in `SessionCreationOptions`: Management, PIV, OATH, OpenPGP,
YubiOTP, YubiHSM Auth, Security Domain, CTAP2 and, through CTAP2, WebAuthn. When you pass keys and no
`PreferredConnectionType`, factories that could use HID pick the smart card interface instead. CTAP2 over the smart
card interface of a USB YubiKey needs firmware 5.8 or later; over NFC, earlier firmware works. OATH accepts a
secure channel only on firmware 5.6.3 or later, for SCP03 and SCP11 alike.

For a raw smart-card session, pass the parameters to the `CreateRawSmartCardSessionAsync` or
`RawSmartCardSession.CreateAsync` overload that takes them; see [Raw access](raw-access.md).

## The factory keys

Most YubiKeys leave the factory with an SCP03 key set whose three keys are the publicly documented bytes
`40 41 42 … 4F`. `Scp03KeyParameters.Default` holds them, and each read of the property returns a new object you
dispose. Use them only to evaluate the SDK, or to authenticate the Security Domain once so that you can replace them.
A channel set up with them is not secret, and a YubiKey that still has them is unprotected. YubiKeys can also be
ordered from Yubico with custom key sets already installed.

For this fragment, supply a discovered `IYubiKey device` and `CancellationToken cancellationToken`.
Use the imports in the next example.

```csharp
// Evaluation only: these keys are published, so this channel protects nothing.
using Scp03KeyParameters defaults = Scp03KeyParameters.Default;
await using PivSession piv = await device.CreatePivSessionAsync(
    new SessionCreationOptions { ScpKeyParameters = defaults },
    cancellationToken);
```

## Sample: a PIV session over SCP03

This method opens a PIV session over SCP03 with keys from your key store and reads the serial number through the
channel. It assumes a discovered `device`, the key version your keys were installed under, the 48 bytes of key
material, and the default implicit usings. The caller owns `keyMaterial` and clears it after the method returns.

```csharp
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Protocols.SmartCard.Scp;
using Yubico.YubiKit.Core.Sessions;
using Yubico.YubiKit.Piv;

static async Task<int> ReadSerialOverScp03Async(
    IYubiKey device, byte keyVersion, ReadOnlyMemory<byte> keyMaterial, CancellationToken cancellationToken)
{
    // keyMaterial holds the ENC, MAC and DEK keys, 16 bytes each, from your key store.
    // StaticKeys copies them; disposing the parameters clears that copy.
    using var parameters = new Scp03KeyParameters(
        new KeyReference(ScpKid.SCP03, keyVersion),
        new StaticKeys(keyMaterial.Span[..16], keyMaterial.Span[16..32], keyMaterial.Span[32..48]));

    // Declared after the parameters, so the session is disposed first.
    await using PivSession piv = await device.CreatePivSessionAsync(
        new SessionCreationOptions { ScpKeyParameters = parameters },
        cancellationToken);

    // Every command and response in this session is now encrypted and authenticated.
    return await piv.GetSerialNumberAsync(cancellationToken);
}
```

## Sample: trusting a YubiKey's SCP11b key

For SCP11b you need the YubiKey's public key, and you must know it is genuine; otherwise a device in the middle
could hand you its own. The YubiKey can store a certificate chain for its SCP11 key in the Security Domain. This
method reads that chain without a secure channel, checks it against a root certificate you trust, and returns the
public key only if the check passes.

The chain the YubiKey stores does not have to reach the root by itself. For the SCP11b key that Yubico installs,
Yubico publishes the rest: the root, Yubico Attestation Root 1, in
[yubico-ca-1.pem](https://developers.yubico.com/PKI/yubico-ca-1.pem) (also in the signed
[yubico-ca-certs.txt](https://developers.yubico.com/PKI/yubico-ca-certs.txt)), and the intermediate certificates in
[yubico-intermediate.pem](https://developers.yubico.com/PKI/yubico-intermediate.pem). Trust only the root, and pass
the intermediates as extra certificates the check may use; `X509Certificate2Collection.ImportFromPemFile` loads
them. For keys and certificates you provisioned yourself, pass your own root and intermediates instead.

The method assumes the reference of the SCP11b key, the root and intermediates you loaded, and the default implicit
usings.

```csharp
using System.Security.Cryptography.X509Certificates;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Core.Protocols.SmartCard.Scp;
using Yubico.YubiKit.SecurityDomain;

static async Task<ECPublicKey> ReadTrustedScp11bKeyAsync(
    IYubiKey device,
    KeyReference keyReference,
    X509Certificate2 trustedRoot,
    X509Certificate2Collection intermediates,
    CancellationToken cancellationToken)
{
    IReadOnlyList<X509Certificate2> certificates;
    await using (SecurityDomainSession securityDomain =
                 await device.CreateSecurityDomainSessionAsync(cancellationToken: cancellationToken))
    {
        // Read without a secure channel; the chain check below is what makes the key trustworthy.
        certificates = await securityDomain.GetCertificatesAsync(keyReference, cancellationToken);
    }

    try
    {
        if (certificates.Count == 0)
        {
            throw new InvalidOperationException("The YubiKey stores no certificate for this key.");
        }

        // The YubiKey's own certificate is stored last.
        X509Certificate2 leaf = certificates[^1];
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(trustedRoot);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.ExtraStore.AddRange(intermediates);
        foreach (X509Certificate2 issuer in certificates.Take(certificates.Count - 1))
        {
            chain.ChainPolicy.ExtraStore.Add(issuer);
        }

        if (!chain.Build(leaf))
        {
            throw new InvalidOperationException(
                "The YubiKey's certificate does not chain to the trusted root: " +
                string.Join(", ", chain.ChainStatus.Select(status => status.StatusInformation.Trim())));
        }

        return ECPublicKey.CreateFromSubjectPublicKeyInfo(leaf.PublicKey.ExportSubjectPublicKeyInfo());
    }
    finally
    {
        foreach (X509Certificate2 certificate in certificates)
        {
            certificate.Dispose();
        }
    }
}
```

The SDK returns the certificates exactly as stored and checks nothing about them: not the signatures, not the
order, and not that the last one belongs to the key you asked about. That is why the sample builds the chain
itself. `X509Chain` also checks each certificate's validity period and that every issuer is allowed to issue
certificates; if the check fails, the exception lists the reasons `ChainStatus` gives. You own the returned
certificates and must dispose them. Once you have a trusted key, keep it, for example alongside the YubiKey's
serial number, so later sessions need not read the chain again.

To open a PIV session,
use the imports from both examples above. Supply `IYubiKey device`, `KeyReference keyReference`, the verified
`ECPublicKey trustedKey` and `CancellationToken cancellationToken`:

```csharp
using var parameters = new Scp11KeyParameters(keyReference, trustedKey);
await using PivSession piv = await device.CreatePivSessionAsync(
    new SessionCreationOptions { ScpKeyParameters = parameters },
    cancellationToken);
```

## Who owns the keys

The session borrows the parameters: it uses them to set up the channel, and some applications use them again
during the session, for example OATH after a reset. It never disposes them. Keep them alive until every session
that uses them has been disposed, then dispose them, as the samples do by declaring them first.

- `StaticKeys` copies the bytes you give it, and disposing it clears its copy. Clear your source buffer yourself.
- `Scp03KeyParameters` disposes the `StaticKeys` object it holds.
- `Scp11KeyParameters` holds your private key and certificates without copying them, and disposes them when it is
  disposed. It does not dispose the YubiKey's public key.

## What happens if…

- **…the keys are wrong.** For SCP03, session creation throws `BadResponseException`: the YubiKey's answer did not
  prove that it holds the same keys. Nothing else was sent.
- **…the YubiKey has no key at that reference.** Session creation throws `ApduException` with the YubiKey's status.
- **…the firmware is too old for the protocol, or the YubiKey has no Security Domain.** Session creation throws
  `NotSupportedException`.
- **…you ask for a HID interface together with secure-channel keys.** Session creation throws
  `NotSupportedException` before sending anything.
- **…the channel is set up for a Security Domain session.** Failures while setting up the channel arrive as
  `SecureChannelException` (namespace `Yubico.YubiKit.SecurityDomain`), with the original exception as
  `InnerException` and the YubiKey's status, if any, in `StatusWord`.
- **…a response fails its integrity check during the session.** The operation throws `BadResponseException`.
  Dispose the session and open a new one; the channel cannot be resumed.

## Related

- [Security Domain](../applications/security-domain/overview.md): managing the keys this page uses, including
  [replacing the factory SCP03 keys and generating SCP11 keys](../applications/security-domain/keys.md) and
  [provisioning SCP11a and SCP11c certificates](../applications/security-domain/certificates.md).
- [Security Domain README](../../../src/SecurityDomain/README.md): the same operations at package level.
- [Core README: use a secure channel](../../../src/Core/README.md#use-a-secure-channel): parameter ownership in
  detail.
- [Migrating from v1: secure channel](../../migration/v1-to-v2.md#secure-channel-scp-session-construction): how
  v1 SCP code maps to session options.
