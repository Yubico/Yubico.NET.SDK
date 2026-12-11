# Relying-party authorization

Before a WebAuthn client acts for a relying party, someone has to decide whether the application asking may act for
that relying party at all. In a browser, the browser decides. With the SDK's WebAuthn client, your application
decides, in the `RpIdValidator` callback you must supply when you create the client. This page explains what that
decision protects, what the client checks for you and what it leaves to you, and how to write a validator. It is
about the WebAuthn client layer; read it before you ship anything that uses `WebAuthnClient`, because a permissive
validator quietly removes one of FIDO2's main protections.

## What the decision protects

A FIDO2 credential is bound to an RP ID such as `example.com`. The YubiKey uses a credential only for a request that
names the RP ID it was created for, and it trusts the client to name the right one. On the web, the browser enforces
that a page may only name its own domain or a parent of it: a page on `login.example.com` can ask for `example.com`,
but not for `bank.test`. That rule is what stops a phishing site from obtaining assertions for the real site.

Your application takes the browser's place. If it passed on whatever RP ID a request named, then anyone who could
influence that request, a compromised options endpoint, a malicious server your application talks to, or a crafted
deep link, could have the person's YubiKey:

- sign an assertion with the person's credential for another relying party;
- reveal the names of the person's accounts at another relying party, through the account picker;
- return secrets bound to another relying party's credentials, such as PRF outputs, credential blobs or large blobs,
  which that relying party's server never gets a chance to check;
- create credentials in another relying party's name, filling the YubiKey's storage.

The relying party's own checks do not cover all of these. Its server sees the origin in the client data and can
reject an assertion from the wrong origin, but secrets returned through extensions never reach it, and an account
picker has already shown the names by then.

## What the client checks, and what it does not

The client checks only that the RP ID can be sent to the YubiKey at all: it must not be empty, and it must be text
that converts to UTF-8 without loss. A request that fails this fails with `WebAuthnClientErrorCode.InvalidRequest`,
and your validator is not called.

Every other RP ID reaches your validator unchanged: with surrounding spaces, in mixed case, as an internationalized
domain name, or as a string that is not a domain at all. The client does not parse domains or URIs, convert
internationalized names, consult the Public Suffix List, or apply any rule about which origin may use which RP ID.
After you approve an RP ID, the client sends it to the YubiKey exactly as written, without case folding or
normalization.

So the validator owns two decisions:

1. **Is this a valid RP ID?** Under the WebAuthn specification, an RP ID is a valid domain string or a URI. Reject
   anything that is not, rather than relying on the YubiKey or the relying party to reject it later.
2. **May this origin act for it?** Decide whether your application, at the origin you configured, is allowed to use
   credentials for this relying party.

## How the validator is called

`RpIdValidator` is a delegate, `(WebAuthnOrigin origin, string rpId) => bool`, set in
`WebAuthnClientOptions.RpIdValidator`. The options cannot be built without it.

- The client calls it once for each registration and each sign-in, with the origin the client was created with and
  the RP ID from the request, before it sends anything to the YubiKey: before reading the YubiKey's capabilities,
  before probing for credentials, and before asking for a PIN.
- It runs synchronously, before the ceremony's `Timeout` starts. Keep it
  quick and local: decide from policy your application has already loaded, and never wait on a network call. If
  several clients share one validator, it must be safe to call from several threads at once.
- Returning `true` lets the ceremony continue. Returning `false` or throwing stops it with
  `WebAuthnClientErrorCode.Security`; an exception you throw becomes the error's `InnerException`. Throwing
  `OperationCanceledException` stops the ceremony as a cancellation instead. In every case, nothing is sent to the
  YubiKey.

## Writing a validator

Choose the narrowest policy your application can live with.

**One relying party.** An application that signs in to a single service compares both values with constants:
`(origin, rpId) => origin.StringValue == "https://login.example.com" && rpId == "example.com"`. This is the
validator in the samples throughout this section. It is complete: only the one known-valid pair passes.

**A fixed list of relying parties.** An application that serves several relying parties keeps a list of the RP IDs
it trusts, loaded from configuration it controls before it creates the client, and never modified while ceremonies
run. Check each entry against your binding rules when you load it. The fragment below combines that list with the
browser's rule that the origin's host must be the RP ID or a subdomain of it. It assumes the default implicit usings.

```csharp
using Yubico.YubiKit.WebAuthn.Client;

static RpIdValidator CreateValidator(IReadOnlySet<string> trustedRpIds) =>
    (origin, rpId) =>
        trustedRpIds.Contains(rpId)
        && (origin.Host.Equals(rpId, StringComparison.OrdinalIgnoreCase)
            || origin.Host.EndsWith("." + rpId, StringComparison.OrdinalIgnoreCase));
```

Because every RP ID on the list is one you validated and trust, this validator needs no public-suffix check: an RP ID
such as `com` cannot pass unless you put it on the list. Pass an immutable set, such as a `FrozenSet<string>`, so
that nothing changes it while a ceremony is reading it.

**An existing policy service.** If your application already has a component that decides which relying parties a
caller may use, bind its method directly: `RpIdValidator = policy.IsRpIdAllowedForOrigin`. That component must check
both decisions above. If it is meant to behave like a browser, it must implement the WebAuthn RP ID rules, including
the Public Suffix List and, if you need them, related origins; the SDK provides none of these. A native application
may use a different binding model, but its RP IDs must still be valid domain strings or URIs.

An RP ID that is not the origin's domain or a parent of it, such as a partner's domain, needs a deliberate decision:
the client will accept it if your validator does, but the browser rule would not, and the relying party's server must
also be configured to accept your origin.

## The origin

`WebAuthnOrigin.TryParse` accepts HTTPS origins, and HTTP only for `localhost` and names ending in `.localhost`. It
keeps the scheme, host and port and drops the rest of the URL. Origins of other kinds, such as a custom URL scheme
for a native application, cannot be represented, and authorizing an RP ID written as a URI does not change that. Use
the web origin your relying party expects to see in the client data.

## What the relying party must still check

Your validator authorizes your application to use a relying party's credentials. It does not make a response
acceptable to that relying party, and it does not change the origin written into the client data. The relying
party's server must still check, for every response, the challenge and ceremony type, the origin (and the
cross-origin fields if it uses them), the RP ID hash, the user-presence and user-verification flags, the signature or
attestation under its own policy, and that the credential belongs to the account.

## At the CTAP2 layer

`Ctap2Session.MakeCredentialAsync` and `GetAssertionAsync` take an RP ID directly and have no validator. Code that
uses them plays the client's part in full: it must make the same two decisions before every call, and build the
client data that the relying party will check.

## Related

- [Registration and sign-in with the WebAuthn client](webauthn-client.md): where the validator fits in a ceremony.
- [WebAuthn README: RP authorization](../../../../src/WebAuthn/README.md#rp-authorization-belongs-to-the-application):
  the allowlist and policy-service forms at package level.
- The WebAuthn [RP ID definition](https://www.w3.org/TR/webauthn-3/#rp-id) and the
  [Public Suffix List](https://publicsuffix.org/).
