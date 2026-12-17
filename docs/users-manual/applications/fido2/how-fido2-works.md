# How FIDO2 works

This page explains FIDO2 itself: who takes part, what happens when a person registers a YubiKey with a service and
later signs in with it, what attestation proves, and the difference between discoverable and non-discoverable
credentials. It applies to both layers of the SDK, the WebAuthn client and the CTAP2 session, and it matters to you
as soon as you decide which options to send or how to handle what comes back: almost every option in a FIDO2 request
exists because of one of the mechanisms below.

## The parties

Three parties take part in every FIDO2 ceremony, and a fourth, the person, takes part in most:

- **The relying party** is the service the person signs in to. Its server issues a fresh random *challenge* for
  every ceremony, decides which options to ask for, and verifies what comes back. It is identified by its
  *relying-party ID* (RP ID), normally a domain name such as `example.com`.
- **The client** sits between the relying party and the authenticator. On the web it is the browser; in a native
  application it is your code, usually through the SDK's `WebAuthnClient`. The client knows where the request really
  came from, its *origin*, and it is responsible for refusing to act for a relying party that origin may not use.
- **The authenticator** holds the private keys and does the signing. Here, that is the YubiKey's FIDO2
  application. It talks to the client using CTAP2, the Client to Authenticator Protocol.
- **The person** proves they are present by touching the YubiKey, and, when the relying party asks for it, proves who
  they are with a PIN or a fingerprint.

WebAuthn is the W3C specification for the relying-party-to-client half; CTAP2 is the FIDO Alliance specification for
the client-to-authenticator half. FIDO2 is the name for both together.

## Registration

Registration creates a new credential, a key pair that belongs to one account at one relying party.

1. The relying party sends the client a challenge, its RP ID and display name, a *user entity* (an opaque, stable
   *user handle* for the account plus a name and display name), the signature algorithms it accepts, and its
   preferences: whether the credential should be discoverable, whether the person must be verified, which kind of
   attestation it wants, and which credentials it already knows (the *exclude list*, so the same YubiKey is not
   registered twice).
2. The client checks that its origin may act for that RP ID, then builds the *client data*: a small JSON document
   holding the ceremony type, the challenge and the origin. It sends the authenticator a SHA-256 hash of the client
   data together with the relying party's options.
3. The authenticator waits for the person to touch it, verifies the PIN or fingerprint if verification was asked
   for, generates a new key pair, and returns the *credential ID*, the public key and the *authenticator data*. The
   authenticator data contains a hash of the RP ID, flags saying whether the person was present and verified, and a
   signature counter. The response is signed in an *attestation statement*, described below.
4. The client passes the client data and the authenticator's response to the relying party. The relying party
   checks the challenge, the origin, the RP ID hash, the flags and the attestation, then stores the credential ID
   and public key with the account.

Until the relying party has verified and stored the credential, nothing is registered. A credential the
authenticator created but the relying party never accepted is only an unused key pair.

## Authentication

Authentication proves that the person holds the private key of a credential the relying party already stored.

1. The relying party sends a new challenge, its RP ID, and optionally an *allow list* of credential IDs it accepts
   for this account.
2. The client checks the origin against the RP ID again, builds client data for the new challenge, and sends its
   hash to the authenticator.
3. The authenticator looks for a credential that belongs to that RP ID, and, if there is an allow list, appears on
   it. If it finds none, it returns an error and signs nothing. Otherwise it waits for a touch, verifies the person
   if asked, and signs the authenticator data together with the client data hash. The result is an *assertion*.
4. The relying party verifies the signature with the public key it stored at registration and checks the challenge,
   origin, RP ID hash and flags.

Two properties make this resistant to phishing. The authenticator binds every credential to the RP ID it was created
for, so a look-alike site with a different RP ID cannot get an assertion for the real one. And the client writes the
real origin into the signed client data, so the relying party can see where the request came from. Both depend on
the client doing its part: a client that agreed to act for any RP ID a page asked for would undo the protection.
That check is your application's responsibility when you use the SDK; see
[Relying-party authorization](relying-party-authorization.md).

## Presence and verification

FIDO2 separates two things the authenticator can prove about the person:

- **User presence (UP)** means someone interacted with the authenticator during the ceremony: on a USB YubiKey, a
  touch; over NFC, holding the YubiKey to the reader. It proves a human is there, not who.
- **User verification (UV)** means the authenticator checked who it is: the person entered the FIDO2 PIN or matched
  an enrolled fingerprint. The authenticator verifies the PIN or fingerprint itself; the relying party learns only
  the UV flag in the authenticator data.

Registration and authentication always require presence. Whether they also require verification depends on what the
relying party asks for, how the credential was created, and how the YubiKey is configured.
[PIN and user verification](pin-and-user-verification.md) explains the rules.

## Attestation

Attestation lets the relying party learn what kind of authenticator created a credential. At registration the
YubiKey signs the new public key and the authenticator data with an attestation key that is shared by many YubiKeys
of the same model, and includes a certificate for that key that chains to a Yubico root. The authenticator data also
carries the model's *AAGUID*, a 16-byte identifier of the authenticator model.

A relying party that needs to know it is dealing with a genuine YubiKey, for example to meet a regulatory
requirement, asks for *direct* attestation and checks the certificate chain. Most relying parties do not need it and
ask for *none*, in which case the client strips the statement before returning it. Because the attestation key is
shared across a model, attestation identifies a model, not an individual YubiKey.

*Enterprise attestation* is a separate mode in which the statement can identify an individual YubiKey, for
deployments where an organization tracks its own keys. Only YubiKeys provisioned for it support it, and only for the
relying parties the YubiKey was provisioned with; see [Configure the authenticator](authenticator-config.md).

## Discoverable and non-discoverable credentials

The relying party chooses, at registration, whether the new credential is discoverable.

| | Discoverable credential (passkey) | Non-discoverable credential |
| --- | --- | --- |
| What the YubiKey stores | The private key, the RP ID and the user entity | Nothing. The credential ID itself carries the key material, encrypted so that only this YubiKey can use it |
| How sign-in finds it | The YubiKey looks up every credential it holds for the RP ID; no allow list needed, so the person need not type a user name | The relying party must send its credential ID in the allow list, so it must know the account first |
| How many | Limited by storage: up to 25 on firmware before 5.7, up to 100 on 5.7 and later | Unlimited |
| Can be listed and deleted on the YubiKey | Yes, through credential management | No; it stops working only when the authenticator is reset |

Discoverable credentials are what make passwordless, username-less sign-in possible, and they are what the industry
calls passkeys. Non-discoverable credentials suit second-factor use, where the person has already identified
themselves with a user name and password. Earlier versions of the specifications called discoverable credentials
*resident keys*; the term survives in option names such as `ResidentKey` and `rk`.

When several discoverable credentials match an authentication request without an allow list, for example two
accounts at the same relying party, the authenticator returns an assertion for each, and the client shows the person
an account picker.

## Related

- [FIDO2 overview](overview.md): which SDK package does what.
- [Registration and sign-in with the WebAuthn client](webauthn-client.md): these ceremonies in code.
- The [WebAuthn Level 3](https://www.w3.org/TR/webauthn-3/) and
  [CTAP 2.1](https://fidoalliance.org/specs/fido-v2.1-ps-20210615/fido-client-to-authenticator-protocol-v2.1-ps-errata-20220621.html)
  specifications.
