# FIDO2 overview

FIDO2 lets a person sign in to a website or service with a key pair that lives on their YubiKey instead of a
password. The service, called the *relying party*, stores only the public key; the private key never leaves the
YubiKey, and the YubiKey uses it only for the service that registered it. A discoverable FIDO2 credential, one the
YubiKey stores together with the account it belongs to, is what most services call a *passkey*. This section
explains how FIDO2 works and how to use it from .NET, whether your application signs people in to a relying party
or manages the YubiKey's FIDO2 authenticator itself.

## Two layers, two packages

The SDK gives you FIDO2 at two levels. Choose by what your application does, not by how much control you want.

| Your application | Use | Package |
| --- | --- | --- |
| Registers passkeys with a relying party, or signs people in with them, outside a browser | The WebAuthn client, `WebAuthnClient` | `Yubico.YubiKit.WebAuthn` |
| Sets or changes the FIDO2 PIN, lists or deletes stored passkeys, enrolls fingerprints, changes authenticator settings, or resets the authenticator | The CTAP2 session, `Ctap2Session`, and its helpers | `Yubico.YubiKit.Ctap2` |

**The WebAuthn client** plays the part a browser plays on the web. It builds the client data the relying party will
verify, chooses a fingerprint or PIN when verification is needed, translates WebAuthn extensions into what the
YubiKey understands, and applies the ceremony rules: which credential to use, what to do when the YubiKey wants
more verification, how a timeout ends. Most applications that sign people in should use it. You still decide
which relying parties your application may act for (see
[Relying-party authorization](relying-party-authorization.md)), and your relying party still verifies every response.

**The CTAP2 session** speaks the protocol the YubiKey itself implements, the Client to Authenticator Protocol
(CTAP2). Each method sends one command and returns the YubiKey's answer. Managing the authenticator happens here:
PINs, stored credentials, fingerprints, configuration and reset. You can also create credentials and assertions
directly with it, but then you build client data, obtain PIN/UV auth tokens and handle extensions yourself, which is
exactly the work the WebAuthn client exists to do.

The WebAuthn client is built on the CTAP2 session and does not duplicate it. It has no methods for PIN changes,
credential management or reset; for those, dispose the client and open a CTAP2 session. Installing
`Yubico.YubiKit.WebAuthn` brings `Yubico.YubiKit.Ctap2` and `Yubico.YubiKit.Core` with it.

## What you need

- .NET 10 and `Yubico.YubiKit.WebAuthn` for sign-in, or `Yubico.YubiKit.Ctap2` if you only need to manage
  the authenticator. WebAuthn brings in CTAP2. See [How to install](../../getting-started/how-to-install.md).
- A YubiKey or Security Key with firmware 5.0 or later and FIDO2 enabled. Some features need later
  firmware: credential management and fingerprint enrollment need 5.2, authenticator configuration 5.4. The pages
  that use them say so, and explain how to check what the YubiKey you are talking to supports.
- An interface the SDK can reach FIDO2 through. Over USB that is the FIDO HID interface, or the smart card interface
  on firmware 5.8 and later; over NFC it is the smart card interface through a reader.
  [USB and NFC interfaces](../../yubikey-reference/transports.md) explains the difference. On Linux, set up
  [udev rules for HID access](../../../linux-setup.md#udev-rules-for-hid-device-access) and, for NFC,
  [PC/SC](../../../linux-setup.md#pcsc-for-smartcard-access).
- For the WebAuthn client, a relying party that issues challenges and verifies responses. The SDK is the client; it
  does not include a relying-party server.

A new YubiKey has no FIDO2 PIN. Many relying parties ask for one, and the authenticator-management operations need
one, so setting a PIN is usually the first thing a person does with FIDO2.
[PIN and user verification](pin-and-user-verification.md) explains how.

## Reading order

Start with [How FIDO2 works](how-fido2-works.md) if FIDO2 is new to you: the parties, registration and
authentication, attestation and discoverable credentials. Then read the group for your layer.

**Sign in with WebAuthn** (`Yubico.YubiKit.WebAuthn`):

1. [Registration and sign-in with the WebAuthn client](webauthn-client.md): the complete flow from your
   application's side.
2. [Relying-party authorization](relying-party-authorization.md): what the client checks and what your application
   must decide. Security-critical; read it before you ship.
3. [Extensions](extensions.md): credential protection, blobs, PRF and the other extensions the client supports.

**Manage the authenticator with CTAP2** (`Yubico.YubiKit.Ctap2`):

1. [PIN and user verification](pin-and-user-verification.md): the FIDO2 PIN, fingerprints, retries and blocking.
   WebAuthn applications should read it too, because the client asks for the PIN and fingerprint described here.
2. [PIN/UV auth tokens](pin-uv-auth-tokens.md): how a verified PIN or fingerprint becomes permission for a
   command.
3. [Manage stored credentials](credential-management.md): list, delete and rename passkeys.
4. [Enroll and manage fingerprints](bio-enrollment.md): on a YubiKey Bio.
5. [Configure the authenticator](authenticator-config.md): minimum PIN length, always-UV and enterprise
   attestation.
6. [Reset the authenticator](reset.md): what it erases and how to time it.

## Related

- [Yubico.YubiKit.WebAuthn README](../../../../src/WebAuthn/README.md): the client at package level.
- [Yubico.YubiKit.Ctap2 README](../../../../src/Ctap2/README.md): the CTAP2 session at package level.
- [FidoTool](../../../../src/Ctap2/examples/FidoTool/README.md): a command-line example for PINs, credentials,
  fingerprints, configuration and reset.
- Migrating from v1: [FIDO2](../../../migration/v1-to-v2.md#fido2) and
  [WebAuthn](../../../migration/v1-to-v2.md#webauthn).
- [Asking the user for PINs, keys and touch](../../sdk-programming-guide/user-prompts.md): the prompts the
  WebAuthn client calls.
