# Extensions

FIDO2 extensions let a relying party ask for more than a plain credential: a stricter protection policy, a small
piece of data stored with the credential, a secret derived from it, or a report of the YubiKey's PIN policy. This
page covers the extensions the WebAuthn client supports, what each is for, and how requests and results behave. It is
about the WebAuthn client layer; the CTAP2 layer exposes the same extensions in their raw form through
`ExtensionBuilder`, without the client's processing. The extension your relying party asks for matters to you as soon
as it sends one: your application passes the request on and returns the result, and for some extensions it also
handles a secret.

## Requests and results

Set `Extensions` on `PublicKeyCredentialCreationOptions` (a `RegistrationExtensionInputs`) or on
`PublicKeyCredentialRequestOptions` (an `AuthenticationExtensionInputs`) before you start the ceremony. Results come
back in `ClientExtensionResults` on the response.

An extension input is a request, not a guarantee. The client sends a request only when the YubiKey advertises the
extension in its capabilities; otherwise it leaves that request out and the ceremony continues without it. Results
follow the same logic:

- If you set no `Extensions` at all, `ClientExtensionResults` is `null`.
- If you set them, `ClientExtensionResults` is present, and each extension's result is `null` when the YubiKey did
  not support it, returned nothing for it, or returned something the client could not read.
- A result that is present can still say no, for example `Prf.Enabled == false` or `LargeBlob.Supported == false`.
  That is an answer from the YubiKey, not a missing result.

So check each result you care about, and decide in your own code what an absent one means. A few requests fail the
ceremony instead of being dropped; they are noted below.

| Extension | Registration input | Sign-in input | What it is for |
| --- | --- | --- | --- |
| `credProps` | `CredProps` | | Learning whether the new credential is discoverable |
| `credProtect` | `CredProtect` | | Requiring user verification before the credential can be used or found |
| `credBlob` | `CredBlob` | `GetCredBlob` | Storing a few bytes with the credential and reading them back |
| `largeBlob` | `LargeBlob` (`Support`) | `LargeBlob` (`Read` or `Write`) | Storing larger data for a discoverable credential |
| `prf` | `Prf` | `Prf` | Deriving a secret from the credential, for example an encryption key |
| `minPinLength` | `MinPinLength` | | Reporting the YubiKey's minimum PIN length to an authorized relying party |

## credProps

`credProps` reports whether the credential the client created is discoverable, in
`ClientExtensionResults.CredProps.ResidentKey`. The client answers it itself from the choice it made, so it works on
every YubiKey and costs nothing. Request it whenever you set `ResidentKey` to `Preferred`, because only then can the
outcome go either way.

## credProtect

`credProtect` sets how strongly the YubiKey protects a new credential. It takes one of three policies,
`CredProtectPolicy` values from `Yubico.YubiKit.Ctap2.Extensions`:

| Policy | Without user verification, the credential… |
| --- | --- |
| `UserVerificationOptional` | can be used and found as usual. This is the YubiKey's default. |
| `UserVerificationOptionalWithCredentialIdList` | can be used only when the relying party names it in the allow list; a sign-in without an allow list does not find it. |
| `UserVerificationRequired` | cannot be used at all. Every sign-in with it requires the PIN or a fingerprint. |

The middle level stops someone who holds the YubiKey, but not the PIN, from learning which accounts it has passkeys
for. The top level makes the credential useless without verification.

`ClientExtensionResults.CredProtect.Policy` reports the policy the YubiKey actually applied. If the YubiKey does not
support `credProtect`, the client creates the credential without it, unless you set
`EnforceCredentialProtectionPolicy` to `true`; then registration fails with `NotSupported` and nothing is created.
The client checks only that the YubiKey advertises the extension; read the returned policy if you must be sure.

## credBlob

`credBlob` stores a small piece of data with a credential when it is created. Set `CredBlob` to a `CredBlobInput`
with the bytes at registration; `ClientExtensionResults.CredBlob.Stored` tells you whether the YubiKey kept them. At
sign-in, set `GetCredBlob` to `true`, and the blob comes back in `ClientExtensionResults.CredBlob.Blob`.

The blob is fixed for the life of the credential: it can be set only at creation. Its size is limited by the
YubiKey's `MaxCredBlobLength`, which is at least 32 bytes on any YubiKey that supports the extension; YubiKeys with
firmware 5.5 and later do. An empty blob, or one larger than the limit, fails the registration before the YubiKey is
asked to create the credential.
The YubiKey returns the blob with any assertion for the credential, so for anything sensitive, also request
`credProtect` with `UserVerificationRequired` and enforcement.

## largeBlob

`largeBlob` stores up to a few kilobytes of data for a discoverable credential, for example a certificate. The
YubiKey keeps one shared storage area for all credentials, and each credential's data is encrypted with a key only
that credential can reveal. The client uses the YubiKey's `largeBlobKey` extension and its large-blob storage, which
is available when the YubiKey advertises both.

- **At registration**, set `LargeBlob` to a `LargeBlobInput` with `Support` set to `Required` or `Preferred`, and
  make the credential discoverable (`ResidentKey = Required` when blob support matters). `Required` together with
  `ResidentKey = Discouraged` fails before anything is sent. Read `ClientExtensionResults.LargeBlob.Supported`
  afterwards: `true` means the credential can store a blob. `Required` does not guarantee a failure when it cannot,
  so check the result either way.
- **At sign-in**, set `Read = true` to read the blob, or `Write` to the bytes to store. A read returns the data in
  `LargeBlob.Blob`, or `null` if there is none or it could not be read; an empty blob comes back as a present,
  zero-length value. A write reports `LargeBlob.Written`. A write needs a non-empty allow list, so the relying party
  must name the credential, and it always requires user verification, because the YubiKey accepts writes only with a
  PIN/UV auth token that carries write permission.

`Written == false` does not prove that nothing was written; if it matters, read the blob back in a later sign-in.
The returned `Blob` buffer is yours: clear it when you are done if it holds anything sensitive. Deleting a credential
does not delete its blob from the shared storage.

## prf

The `prf` extension derives secrets from a credential: given the same input, the same credential always returns the
same 32-byte output, and no other credential, and nobody without the YubiKey, can compute it. Applications use it to
derive a key that encrypts data at rest, unlocked by the person's passkey. It is built on the YubiKey's
`hmac-secret` extension.

**Enable it at registration.** Set `Prf` to `new PrfInput()`. `ClientExtensionResults.Prf.Enabled` tells you
whether the credential supports it. If you also set `First`, and the YubiKey advertises `hmac-secret-mc`, the
YubiKey evaluates the PRF at creation and the outputs come back in `Prf.Results`; otherwise they are `null`, and you
evaluate at the first sign-in.

**Evaluate it at sign-in.** Set `First`, and optionally `Second`, to your inputs. `Second` without `First` is not
evaluated. To use different inputs for different credentials, set `EvalByCredential`, keyed by each credential ID in
unpadded base64url; it needs an allow list that contains every credential it names. The outputs come back in
`ClientExtensionResults.Prf.Results.First` and `Second`.

Choose inputs deliberately. The output depends only on the credential and the input, so the input is what separates
one use from another: use a fixed, application-specific value for each purpose, store it alongside the data it
protects, and use a new one when you rotate the key. The client hashes each input with a WebAuthn-specific prefix
before it reaches the YubiKey, so the outputs differ from raw `hmac-secret` outputs for the same bytes, and a PRF
input cannot reproduce a secret that another program derives with raw `hmac-secret`. `PrfInput.ComputeSalt` computes
that hash if you need to match an existing `hmac-secret` integration.

**Verification is always required.** The YubiKey computes a different PRF when the person is verified than when
they are not, so the WebAuthn specification allows only the verified one. When a PRF evaluation applies, the client
requires verification for the ceremony whatever `UserVerification` says, and it returns no outputs if the YubiKey
does not report the person as verified. Enabling PRF at registration does not require verification on its own.

**The outputs are secrets.** `First` and `Second` are writable buffers that belong to you. Never log them, and clear
each with `CryptographicOperations.ZeroMemory` after its last use; disposing the client does not clear them. The
fragment below reads the first output into an `AesGcm` key and clears the buffers. It assumes a `client` and
`challenge` as in [Registration and sign-in with the WebAuthn client](webauthn-client.md), the `credentialId` of a
credential with PRF enabled, a fixed `prfInput` for this purpose, and the default implicit usings.

```csharp
using System.Security.Cryptography;
using Yubico.YubiKit.Ctap2.Credentials;
using Yubico.YubiKit.WebAuthn.Client;
using Yubico.YubiKit.WebAuthn.Client.Authentication;
using Yubico.YubiKit.WebAuthn.Extensions;
using Yubico.YubiKit.WebAuthn.Extensions.Inputs;
using Yubico.YubiKit.WebAuthn.Extensions.Outputs;

static async Task<AesGcm?> UnlockVaultKeyAsync(
    WebAuthnClient client,
    ReadOnlyMemory<byte> challenge,
    ReadOnlyMemory<byte> credentialId,
    ReadOnlyMemory<byte> prfInput,
    CancellationToken cancellationToken)
{
    var request = new PublicKeyCredentialRequestOptions
    {
        Challenge = challenge,
        RpId = "example.com",
        AllowCredentials = [new PublicKeyCredentialDescriptor(credentialId)],
        Extensions = new AuthenticationExtensionInputs(Prf: new PrfInput { First = prfInput })
    };

    IReadOnlyList<MatchedCredential> matches =
        await client.GetAssertionAsync(request, cancellationToken: cancellationToken);
    if (matches.Count == 0)
    {
        return null;
    }

    AuthenticationResponse assertion = await matches[0].SelectAsync(cancellationToken);
    if (assertion.ClientExtensionResults?.Prf?.Results is not PrfEvaluationResults results)
    {
        return null; // The YubiKey did not evaluate the PRF for this credential.
    }

    try
    {
        return new AesGcm(results.First.Span, AesGcm.TagByteSizes.MaxSize); // AesGcm keeps its own copy.
    }
    finally
    {
        CryptographicOperations.ZeroMemory(results.First.Span);
        if (results.Second is { } second)
        {
            CryptographicOperations.ZeroMemory(second.Span);
        }
    }
}
```

At the CTAP2 layer, `ExtensionBuilder.WithHmacSecret` and `WithHmacSecretMakeCredential` send raw `hmac-secret`
requests, and you perform the key agreement and decryption yourself; the client exists so that you need not.

## minPinLength

`minPinLength` asks the YubiKey to report its minimum PIN length, in Unicode code points, with a new credential, so a
relying party can refuse YubiKeys whose PIN policy is too weak. Set `MinPinLength` to a `MinPinLengthInput` with
`IsRequested = true`. The YubiKey answers only if the RP ID is on its list of relying parties allowed to see the
value; that list is set through [authenticator configuration](authenticator-config.md) or
preconfigured by Yubico. Otherwise `ClientExtensionResults.MinPinLength` is `null`. The extension only reports the
policy; it does not change it.

## thirdPartyPayment at the CTAP2 layer

To mark a credential for payments on behalf of another party, use CTAP2 directly. The WebAuthn client has no
input for `thirdPartyPayment`. Check that `AuthenticatorInfo.Extensions` contains
`ExtensionIdentifiers.ThirdPartyPayment` before calling `ExtensionBuilder.WithThirdPartyPayment()`. The builder
leaves that check to you.

Request the extension at registration to mark the credential. Registration returns no result for it. Request it
again at sign-in and call `ExtensionOutput.TryGetThirdPartyPayment(out bool isEnabled)` on the assertion output.
If the method returns `true`, `isEnabled` tells you whether the credential is marked. A return value of `false`
means there was no Boolean answer. When listing stored credentials, read `StoredCredentialInfo.ThirdPartyPayment`
for the same setting, or `null` if the YubiKey omitted it.

## What the client does not support

- **`appid` and `appidExclude`**, which let a relying party keep using credentials it registered through FIDO U2F.
- **The direct `largeBlob` extension** of CTAP 2.2 and later. The client implements large blobs through
  `largeBlobKey` and the YubiKey's large-blob storage, as described above.
- **Raw `hmac-secret` at the WebAuthn layer.** Use `prf`, or the CTAP2 layer.

## Related

- [WebAuthn README: Use extensions](../../../../src/WebAuthn/README.md#use-extensions): the inputs and outputs at
  package level.
- [PIN/UV auth tokens](pin-uv-auth-tokens.md): why large-blob writes always need verification.
- The [WebAuthn Level 3](https://www.w3.org/TR/webauthn-3/) and
  [CTAP 2.1](https://fidoalliance.org/specs/fido-v2.1-ps-20210615/fido-client-to-authenticator-protocol-v2.1-ps-errata-20220621.html)
  specifications, which define each extension.
