# PIN/UV auth tokens

A FIDO2 PIN does not unlock the YubiKey the way a PIV PIN does. Instead, the PIN, or a fingerprint, earns a
short-lived *PIN/UV auth token* that authorizes particular commands, sometimes only for one relying party. This page
explains how tokens are obtained, what their permissions and scopes mean, when they stop working, and how each layer
of the SDK handles them. The WebAuthn client obtains tokens for you, one ceremony at a time. At the CTAP2 layer you
obtain them yourself and pass them to the management helpers, so this matters to you as soon as your code manages
credentials, fingerprints or configuration, or when you need to explain why the person was asked for the PIN twice.

## How a token is obtained and used

The exchange has three steps, and the PIN itself never travels in the clear:

1. **Key agreement.** The client and the YubiKey each contribute an elliptic-curve key pair (P-256) and derive a
   shared secret that only the two of them know. This happens afresh for every token request.
2. **Token request.** The client sends the YubiKey a hash of the PIN encrypted under the shared secret, together with
   the permissions it wants and, for some permissions, an RP ID. If the PIN is right, the YubiKey generates a random
   token, records its permissions and RP ID, and returns it encrypted under the shared secret. With built-in user
   verification, the client sends no PIN; the YubiKey waits for a matching fingerprint instead.
3. **Authorized commands.** For each command that needs authorization, the client computes a message authentication
   code over the command's parameters with the token as its key, the *pinUvAuthParam*, and sends it with the command.
   The YubiKey checks the code and the token's permissions before it acts.

Asking the YubiKey for a new token invalidates the previous one: there is only ever one ordinary token in force.

## Two protocols

The specifications define two versions of this exchange, PIN/UV auth protocol 1 and protocol 2. Both use the same
key agreement; protocol 2 derives separate keys for encryption and authentication and uses a random initialization
vector for each encryption. A
YubiKey lists the versions it supports in `AuthenticatorInfo.PinUvAuthProtocols`. YubiKeys that support protocol 2
also support protocol 1.

In the SDK each version is a class, `PinUvAuthProtocolV1` or `PinUvAuthProtocolV2`, both implementing
`IPinUvAuthProtocol`. `ClientPin` uses the one you give it and does not negotiate: read `PinUvAuthProtocols` and
choose protocol 2 when it is listed, protocol 1 otherwise. The WebAuthn client makes the same choice by itself.

## Permissions and RP IDs

A token carries one or more permissions, `PinUvAuthTokenPermissions` flags that you combine with `|`. Some
permissions also bind the token to one relying party:

| Permission | Authorizes | RP ID |
| --- | --- | --- |
| `MakeCredential` | Creating a credential | Required; the token works only for that relying party |
| `GetAssertion` | Getting an assertion | Required; the token works only for that relying party |
| `CredentialManagement` | Reading, deleting and updating stored credentials | Optional. Without one, the token covers every relying party; with one, only credentials of that relying party |
| `BioEnrollment` | Enrolling, renaming and removing fingerprints | Ignored |
| `LargeBlobWrite` | Writing the large-blob storage | Ignored |
| `AuthenticatorConfig` | Changing authenticator configuration | Ignored |
| `CredentialManagementRO` | Reading stored credentials only, with a persistent token (below) | Ignored |

The RP rules decide how many tokens a task needs. Reading credential metadata and listing relying parties need a
`CredentialManagement` token with no RP ID, while `GetAssertion` needs one with an RP ID, so a task that does both
needs two tokens, and therefore asks for the PIN, or a fingerprint, twice. The SDK does not hold on to a PIN to hide
this; if your application keeps the PIN between requests to avoid asking again, that is your decision, and it should
keep the PIN only as long as the task lasts and clear it afterwards.

To use a fingerprint for `BioEnrollment` or `AuthenticatorConfig`, the YubiKey must also report the `uvBioEnroll` or
`uvAcfg` option. Otherwise those permissions need the PIN.

## When a token stops working

A host-side copy of a token stays readable until you clear it, but the YubiKey decides whether it still works. The
YubiKey can:

- expire it after a time limit;
- remove every permission except `LargeBlobWrite` once it has been used for a command that collected the person's
  presence, so one token normally covers one registration or one sign-in;
- invalidate it when a new token is issued, the PIN changes, the YubiKey is power-cycled or the authenticator is
  reset.

You cannot ask a YubiKey whether a token is still valid. Use it, and if the YubiKey rejects it, typically with
`CtapStatus.PinAuthInvalid`, obtain a new one. Permissions that do not involve presence, such as
`CredentialManagement` or `BioEnrollment`, survive across many commands, so one token can cover a whole management
task.

## Older YubiKeys and legacy tokens

YubiKeys that implement only CTAP 2.0 have no permissions: they report no `pinUvAuthToken` option and issue a
single kind of token. `ClientPin.GetPinUvAuthTokenUsingPinAsync` reads the YubiKey's capabilities first and, on such
a YubiKey, requests that legacy token instead, dropping the permissions and RP ID you asked for. `GetPinTokenAsync`
requests one explicitly. To check a PIN on its own, as `FidoTool access verify-pin` does, use `GetPinTokenAsync`
without permissions or an RP ID, then clear the returned bytes. On a YubiKey that supports permissions, a
legacy token is limited to `MakeCredential` and `GetAssertion` and binds to the first relying party it is used
for, so it cannot manage credentials, fingerprints or configuration. The CTAP 2.1 pre-release
[credential-management command](credential-management.md#what-the-yubikey-does) uses a token without permissions.

## The persistent read-only token

CTAP 2.2 adds a second kind of token, requested with the `CredentialManagementRO` permission alone. It authorizes
only reading stored credentials, not deleting or changing them, and it is meant to outlive ordinary tokens: the
YubiKey keeps it valid until the PIN changes, a PIN change is forced, or the authenticator is reset. It exists
alongside an ordinary token rather than replacing it. Only YubiKeys that report the `perCredMgmtRO` option issue it;
YubiKeys with firmware 5.8 and later do. `ClientPin` requests it as it would any token but does not check those
conditions or keep track of the token for you.

## How each layer handles tokens

**The WebAuthn client** obtains a token when the ceremony needs one. For registration with an exclude list, it
requests both `GetAssertion` and `MakeCredential` for the same RP ID. It uses the same token to check the list
silently and to create the credential. For sign-in it requests `GetAssertion`, plus `LargeBlobWrite` for a
large-blob write. It clears a prompted PIN as soon as the token request finishes and clears the token when the
ceremony ends. The next ceremony starts with a fresh check of the YubiKey's capabilities.

**At the CTAP2 layer** the SDK keeps no token. `ClientPin` returns each token as a new `byte[]` that belongs to you.
`CredentialManagement`, `FingerprintBioEnrollment`, `AuthenticatorConfig` and `LargeBlobStorage` borrow the token
you pass to their constructor: they never request, refresh or check it, and disposing them neither clears it nor
revokes it on the YubiKey. For `MakeCredentialAsync` and `GetAssertionAsync`, compute the pinUvAuthParam yourself
with `IPinUvAuthProtocol.Authenticate(token, clientDataHash)`, attach it with `WithPinUvAuth`, and leave
`UserVerification` unset, because the specifications forbid sending the `uv` option together with a pinUvAuthParam.

A token is a secret for as long as it may be valid. Keep it unchanged while a helper uses it, then clear it with
`CryptographicOperations.ZeroMemory` in a `finally` block, together with any pinUvAuthParam you computed.

This fragment obtains a token by fingerprint when the YubiKey can verify one, and with the PIN otherwise. Use it
when the PIN can authorize the requested permissions. Check `ForcePinChange` first, and for registration or sign-in
check that `noMcGaPermissionsWithClientPin` is not enabled. Supply an open `ClientPin`, the `AuthenticatorInfo`
from the same session and the PIN as UTF-8 bytes. The method checks `uvBioEnroll` for enrollment
and `uvAcfg` for configuration. You own the PIN buffer and the returned token. Clear each after its last use.

```csharp
using Yubico.YubiKit.Ctap2;
using Yubico.YubiKit.Ctap2.Pin;

static async Task<byte[]> GetTokenAsync(
    ClientPin clientPin,
    AuthenticatorInfo info,
    ReadOnlyMemory<byte> pin,
    PinUvAuthTokenPermissions permissions,
    string? rpId,
    CancellationToken ct)
{
    var options = info.Options;

    bool canUseFingerprint =
        options.GetValueOrDefault("uv") &&
        options.GetValueOrDefault("pinUvAuthToken") &&
        (!permissions.HasFlag(PinUvAuthTokenPermissions.BioEnrollment) ||
            options.GetValueOrDefault("uvBioEnroll")) &&
        (!permissions.HasFlag(PinUvAuthTokenPermissions.AuthenticatorConfig) ||
            options.GetValueOrDefault("uvAcfg"));

    if (canUseFingerprint)
    {
        Console.WriteLine("Place your finger on the YubiKey.");

        try
        {
            return await clientPin.GetPinUvAuthTokenUsingUvAsync(
                permissions, rpId, ct);
        }
        catch (CtapException ex) when (
            ex.Status is CtapStatus.UvInvalid or CtapStatus.UvBlocked)
        {
            Console.WriteLine("Using the PIN instead.");
        }
    }

    return await clientPin.GetPinUvAuthTokenUsingPinAsync(
        pin, permissions, rpId, ct);
}
```

## Related

- [PIN and user verification](pin-and-user-verification.md): the PIN's rules, retries and blocking.
- [Manage stored credentials](credential-management.md): a complete program that obtains and clears a
  `CredentialManagement` token.
- [Yubico.YubiKit.Ctap2 README: Verify the user with a PIN](../../../../src/Ctap2/README.md#verify-the-user-with-a-pin):
  a credential created and asserted with tokens at the CTAP2 layer.
- The [CTAP 2.1 PIN/UV auth protocols](https://fidoalliance.org/specs/fido-v2.1-ps-20210615/fido-client-to-authenticator-protocol-v2.1-ps-errata-20220621.html#authenticatorClientPIN).
