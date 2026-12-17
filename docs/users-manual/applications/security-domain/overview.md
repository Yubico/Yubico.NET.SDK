# Security Domain

The Security Domain is the part of the YubiKey that holds the keys for secure channels. When a session for PIV,
OATH, OpenPGP or any other smart-card application runs over SCP03 or SCP11, the YubiKey's end of that channel
uses keys stored here. The Security Domain is defined by GlobalPlatform, the standards body behind both
protocols, and it is an application of its own, with its own session in the SDK.

[Secure channels (SCP03 and SCP11)](../../sdk-programming-guide/secure-channel.md) explains what a secure channel
protects, when you need one, and how to open a session over one. This section covers the other side: the keys and
certificates on the YubiKey that those sessions depend on. You manage them when you move a YubiKey off its
publicly known factory keys before relying on a secure channel, when you provision SCP11 keys and the trust
needed for certificate-based channels, when you rotate keys as part of your key-management policy, and when you
return a YubiKey's Security Domain to its factory state.

## What it holds

| Item | What it is for |
| --- | --- |
| SCP03 key sets | Up to three sets of three AES-128 keys (ENC, MAC and DEK) that your application shares with the YubiKey. A YubiKey leaves the factory with one set whose keys are published. |
| SCP11 keys | Elliptic-curve P-256 key pairs for SCP11a, SCP11b and SCP11c, generated on the YubiKey or imported. The private key stays on the YubiKey; you keep the public key. YubiKeys with firmware 5.7.2 and later also have an SCP11b key from the factory. |
| CA public keys | For SCP11a and SCP11c: the public key of the certificate authority that issues your application's certificates, so the YubiKey can check them. |
| Certificates and CA identifiers | A certificate chain for each SCP11 key, which hosts read to decide whether to trust the YubiKey, and identifiers of the authorities involved. |
| Allowlists | For SCP11a and SCP11c: the certificate serial numbers the YubiKey accepts from a given authority. |

Keys are addressed by a `KeyReference`, a key identifier (KID) that selects the protocol and a key version number
(KVN) that tells several keys of the same protocol apart. [Keys](keys.md) explains both.

## What you need

- The `Yubico.YubiKit.SecurityDomain` package, which brings `Yubico.YubiKit.Core` with it. See
  [How to install](../../getting-started/how-to-install.md).
- A YubiKey with firmware 5.3 or later for the Security Domain and SCP03, and 5.7.2 or later for SCP11.
- The smart card interface, over USB or NFC. The Security Domain is not reachable over HID.
- No PIN and no touch. What authorizes a change is the secure channel itself, as described below.

## The Security Domain session and who may change what

`device.CreateSecurityDomainSessionAsync()` opens a `SecurityDomainSession`. Without a secure channel, the
session can read: `ListKeyInformationAsync` lists the installed keys, `GetCertificatesAsync` and
`GetCaIdentifiersAsync` read the stored certificates and CA identifiers, and `GetCardRecognitionDataAsync` returns
the GlobalPlatform card recognition data. For a single listing, `device.ListKeyInformationAsync()` opens and
closes the session for you. A reset, described in [Reset](reset.md), also needs no channel.

Every other change needs a session opened over a secure channel that gives your application authority over the
Security Domain: SCP03 with a key set installed on the YubiKey, including the factory set while it is still
there, or SCP11a with a certificate the YubiKey accepts. Pass the keys in `SessionCreationOptions.ScpKeyParameters`,
as for any other application. SCP11b does not give this authority: it proves the YubiKey to you, not you to the
YubiKey, so the YubiKey refuses changes over it. The YubiKey, not the SDK, decides what it accepts; a refused
command arrives as an `ApduException`.

The session's `IsAuthenticated` is `true` once a secure channel is set up. It says that the channel exists, not
that the YubiKey will accept a particular change.

Some details differ from other applications:

- The Security Domain cannot report its own firmware version. The session uses the version that discovery read
  for the YubiKey, or `SessionCreationOptions.FirmwareVersionOverride` when you set one; see
  [Maintaining compatibility across firmware versions](../../sdk-programming-guide/compatibility.md#where-the-firmware-version-comes-from).
- When setting up the session's own secure channel fails, the factory throws `SecureChannelException`, with the
  original exception as `InnerException` and the YubiKey's status, if any, in `StatusWord`.
- `UserPresencePrompt` is never called; no Security Domain operation waits for a touch.

Every change is persistent and affects every application on the YubiKey that uses a secure channel. A key you
delete or overwrite cannot be recovered from the YubiKey, so keep a copy of any key your systems still need before
you change it.

## Pages in this section

- [Keys](keys.md): key references, SCP03 key sets, replacing the factory keys, generating SCP11 keys, and
  deleting keys.
- [SCP11 certificates and trust](certificates.md): the roles of the keys and certificates in SCP11a and SCP11c, CA
  identifiers, certificate bundles and allowlists.
- [Reset](reset.md): returning the Security Domain to its factory state, and what that restores.

## Related

- [Secure channels (SCP03 and SCP11)](../../sdk-programming-guide/secure-channel.md): opening any application
  session over a secure channel.
- [Yubico.YubiKit.SecurityDomain README](../../../../src/SecurityDomain/README.md): the package's operations and
  constraints in brief.
- [Migrating from v1: Security Domain](../../../migration/v1-to-v2.md#security-domain).
