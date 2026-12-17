# WebAuthn Extension Processing

This document defines how the WebAuthn client turns relying-party extension inputs into CTAP2
extension requests and turns authenticator extension outputs into client extension results:

> Extension inputs are prepared **per ceremony attempt**, after the authenticator is known, after the
> UV decision and any required token acquisition. Defer credential-specific inputs until the
> credential is known unless the same input applies to every candidate in the request. Outputs are
> prepared before any acquired token is disposed. Each extension owns its own per-attempt state.

The processors and sessions are internal implementation components, not a public plugin interface.
The model separates client policy from wire encoding; it does not establish cross-SDK parity or full
WebAuthn conformance. See the [consumer guide](../../src/WebAuthn/README.md#use-extensions) for request
and result usage.

## Vocabulary

The SDK uses three names for three layers. Type names follow the layer they belong to.

| Term | Means | Where it lives |
| --- | --- | --- |
| **FIDO** | The umbrella (WebAuthn + CTAP) and the HID transport (CTAPHID framing, `FidoHidProtocol`) | `Yubico.YubiKit.Core` |
| **CTAP2** | The authenticator protocol: commands, CBOR codecs, `ExtensionBuilder`, PIN/UV protocols, `ClientPin`, `LargeBlobStorage` | `Yubico.YubiKit.Ctap2` (`Ctap2Session` / `ICtap2Session`) |
| **WebAuthn** | The client: ceremonies, RP-facing options and responses, extension *processing* | `Yubico.YubiKit.WebAuthn` |

A CTAP2 codec encodes one extension's wire shape and knows nothing about ceremonies. A WebAuthn
processor decides *what* to send and *when*, and may call the authenticator (key agreement, large-blob
reads and writes) to do so.

## Where code belongs

> `Yubico.YubiKit.Ctap2` contains what has a representation on the CTAP wire or in the
> CTAP specification. `Yubico.YubiKit.WebAuthn` contains everything that exists because a *client*
> sits between a relying party and an authenticator.

Test for any piece of code: *would a non-WebAuthn CTAP client (ykman, a CLI, a test harness) need this
exactly as written?* Yes: Ctap2. No: WebAuthn. A similar split appears in python-fido2 between
`fido2/ctap2` and `fido2/client`, and yubikit-android between `fido/ctap` and `fido/client`.

| Concern | Layer | Why |
| --- | --- | --- |
| `Ctap2Session` commands, CBOR request/response codecs, `CtapStatus`, `AuthenticatorInfo` | Ctap2 | CTAP2 authenticator operations |
| Validation of CTAP invariants on request construction (`up=false` at makeCredential, duplicate `pubKeyCredParams`) | Ctap2; WebAuthn adds selected typed errors | requirements apply to the actor building the CTAP message |
| `ExtensionBuilder` and the per-extension wire codecs (`hmac-secret`, `credProtect`, `credBlob`, `largeBlobKey`, `minPinLength`, `previewSign` CBOR) | Ctap2 | wire shapes; hmac-secret is CTAP2.1 §12.5, CTAP2.2/2.3 §12.7 |
| hmac-secret salt encryption and authentication (`WithHmacSecret(protocol, sharedSecret, keyAgreement, salt1, salt2)`) | Ctap2 | the same version-specific hmac-secret sections define it; raw clients need it |
| `ClientPin` key agreement and token minting, PIN/UV protocols, `LargeBlobStorage` (§6.10 array, compression, entry encryption) | Ctap2 | CTAP2.3 §6.5, §6.10 |
| WebAuthn PRF: salt derivation `SHA-256("WebAuthn PRF" ‖ 0x00 ‖ input)`, `evalByCredential`, `enabled`/`results` | WebAuthn (`PrfProcessor`) | WebAuthn L3 §10.1.4; CTAP has no "prf" |
| `largeBlob: {support}`, `read`/`write` client inputs, `supported`/`blob`/`written` outputs, "store after the assertion with largeBlobKey" | WebAuthn (`LargeBlobProcessor`) | WebAuthn L3 §10.1.5; this implementation uses `largeBlobKey` + `authenticatorLargeBlobs`, not CTAP's alternative direct extension |
| `credProps` | WebAuthn | client-derived, L3 §10.1.3 |
| previewSign `signByCredential[selected]`, inner attestation handling, flags from the UV preference | WebAuthn (`PreviewSignProcessor`) | the draft's "client extension processing" |
| Credential selection, exclude pre-flight, dummy descriptor | WebAuthn (`CredentialFilter`) | python-fido2 keeps `_filter_creds` in `client/` |
| UV decision, permissions union, PIN prompting, token lifetime, PUAT retry | WebAuthn | client policy |
| Options and response records, client data, RP ID validation, origin | WebAuthn | L3 §5 |

Consequences:

- `IWebAuthnBackend` is the ceremony I/O boundary into Ctap2. Processors never hold an
  `ICtap2Session`; the backend exposes what they need (PIN/UV protocol, key agreement, large-blob storage).
- `Ctap2Session` stays a standalone CTAP2 client. The WebAuthn package consumes it and never
  adds WebAuthn-flavoured parameters to it.
- Client-only vocabulary stays in WebAuthn. The `"prf"` identifier and PRF inputs/results, the
  `signByCredential` dictionary, and the `largeBlob: {support, read, write}` client inputs are WebAuthn
  types; Ctap2 exposes their CTAP counterparts (`hmac-secret`, `WithPreviewSign(PreviewSignSigningParams)`,
  `largeBlobKey` + `LargeBlobStorage`). WebAuthn delegates existing CTAP wire encoding rather than
  maintaining a duplicate encoder.

## Why inputs cannot be built up front

Several extensions need facts that only exist part-way through a ceremony:

| Extension | Needs at input time | Needs at output time |
| --- | --- | --- |
| `hmac-secret` (WebAuthn PRF) | a PIN/UV protocol and a fresh shared secret to encrypt the salts; for `evalByCredential`, the **selected credential** | the same shared secret to decrypt the result |
| `hmac-secret-mc` | as above, at makeCredential | as above |
| `previewSign` (authentication) | the **selected credential** to pick `signByCredential[selected]` | — |
| `largeBlob` (WebAuthn read/write) | capability checks and a request for the response's `largeBlobKey` | that returned key, plus the token with `LargeBlobWrite` permission for SDK writes |
| `credProps` | the effective `requireResidentKey` the client resolved against GetInfo | — |

A design that completes all extension work before the first authenticator call does not yet have
the shared secret, selected credential, response `largeBlobKey` or resolved `requireResidentKey`.
That is why extension handling is split into per-attempt processors with
separate input and output phases.

## Types

```
Yubico.YubiKit.WebAuthn.Extensions
├── Codec/                      pure, static, per extension: CBOR in/out only (no ceremony state)
└── Processing/
    ├── ExtensionContext        record: AuthenticatorInfo Info, IPinUvAuthProtocol? Protocol, IWebAuthnBackend Backend
    ├── IRegistrationExtensionProcessor   Name, Permissions, PrepareAsync, PrepareInputs, PrepareOutputsAsync
    ├── IAuthenticationExtensionProcessor same phases, with selected-credential context for inputs
    ├── RegistrationExtensionSession     one per ceremony attempt; owns the processors for the requested inputs
    ├── AuthenticationExtensionSession   same, for assertions
    └── Processors/                      one sealed class per extension (CredProtect, CredBlob, MinPinLength,
                                         CredProps, LargeBlob, Prf, PreviewSign)
Yubico.YubiKit.WebAuthn.Client
└── CredentialFilter            the up=false probe shared by the exclude-list pre-flight and allow-list selection
```

Rules:

- A **session** is created from typed inputs and an `ExtensionContext`, plus registration options and
  effective RK, or authentication's original allow list. Most processors are gated on advertised
  support, including previewSign; an unsupported previewSign request is omitted, not guaranteed to
  throw. credProps needs no advertisement, and largeBlob has separate support checks.
- `Permissions` is the union of the processors' permissions and is folded into the PIN/UV token request
  (`UvDecisionLogic.Decide(..., requestedPermissions: ceremony | session.Permissions)`). LargeBlob
  writes contribute `LargeBlobWrite`; PRF contributes no additional permissions.
- `PrepareAsync` performs authenticator-dependent setup, such as key agreement, before inputs are built.
- `PrepareInputs` writes into the CTAP2 `ExtensionBuilder`; it never encodes CBOR itself.
- `PrepareOutputsAsync` receives the CTAP response and its authenticator data already decoded by the
  ceremony, and fills the typed output record through a small internal builder. Outputs are typed
  records, not dictionaries. Per-processor `CborContentException`, `BadResponseException` and
  `InvalidOperationException` omit that processor's result; `ObjectDisposedException` propagates. This
  is SDK exception-isolation policy, not a rule quoted from
  WebAuthn §9.4. Other exceptions, including explicit previewSign errors,
  can propagate after the main authenticator operation succeeded.
- Processors are **single-use**. A PUAT retry creates a fresh extension session; fresh per-attempt key
  agreement and encrypted salts are prepared after token reacquisition, not derived from the token bytes.
- `ExtensionContext.Protocol` is available without a token; hmac-secret key agreement need not have
  a PUAT. The backend prefers protocol 2, then protocol 1, from GetInfo for this exchange and for token
  acquisition. A ceremony that needs neither does not require a mutual protocol.

[WebAuthn L3 REC §9 and §9.4](https://www.w3.org/TR/2026/REC-webauthn-3-20260825/#sctn-extensions)
describe extension optionality and client input/output transformation, including no output for ignored
extensions. They do not mandate this SDK's exact catch policy. A null input container produces a null
output container; a requested container can produce a record with every individual property null.
Explicit false enablement/support/write results remain different states.

## Ceremony flow

### Registration (`WebAuthnClient.MakeCredentialAsync`)

1. Validate options; build client data; read `GetInfo` once for this ceremony.
2. Resolve `requireResidentKey` against GetInfo.
3. Create the extension session with inputs, creation options, effective RK and context.
4. Decide UV using the ceremony and extension permissions; include `GetAssertion` for a nonempty
   exclude list. Acquire a token when the chosen method uses one: a caller PIN, otherwise built-in UV
   after the prompt approves it, falling back to a PIN. Required means verification:
   ordinary ceremonies can use configured built-in `uv:true` without a token. Extra permissions
   still require a permission-scoped token.
5. Run `PrepareAsync`. With tokenless built-in UV, carry the eligible exclude list into creation
   if the full request fits the count and message-size limits. Otherwise use a positive silent
   selection already obtained or check eligible entries with verified assertions. A silent miss
   is not proof of absence. On the ordinary path, probe with `up:false`, authenticated with the
   ceremony's makeCredential|getAssertion token when there is one.
6. Send `authenticatorMakeCredential` with the prepared extension inputs and required-UP policy.
   Reuse the probe's token and sign a fresh pinUvAuthParam over the real client-data hash.
   This reuse is pending hardware qualification on firmware 5.8: one test run saw `PinAuthInvalid`
   on makeCredential after a probe with the same token, while reusing a token across assertions is
   confirmed to work. Until an attended YubiKey Bio run settles it, the client keeps one token per
   attempt.
   If a probe was needed, carry the matched descriptor or an empty list into this command; do not
   reject directly from the probe or replay tokenless creation with a smaller list after a device error.
   Exclusion maps to `InvalidState`.
7. `session.PrepareOutputsAsync(response, token)` → `RegistrationExtensionOutputs`.
8. Dispose the token.

### Authentication (`WebAuthnClient.GetAssertionAsync`)

1. Validate options; build client data; read `GetInfo` once for this ceremony.
2. Create the extension session with inputs, original allow list and context.
3. Decide UV using `GetAssertion | session.Permissions`. Acquire a token when the chosen method uses one.
4. With a nonempty allow list, probe eligible entries in chunks with `up:false` and keep the first
   associated match. The authenticator chooses within each chunk. If built-in UV was selected without
   a token and the silent probe misses, check eligible chunks with the ceremony hash, `uv:true` and
   requested UP. Require both flags in a successful response and associate its ID with the sent chunk.
5. Prepare extension inputs for the selected credential. In verified fallback, send PRF in the first
   assertion only if the effective input is common to the chunk; defer differing per-ID inputs and
   previewSign when the credential is not yet known. If the selected credential needs a deferred input,
   discard the provisional assertion and send one more verified assertion for that credential. It can
   require another gesture and advance the counter again; the SDK does not cache gestures.
6. On the ordinary path, send `authenticatorGetAssertion` with the selected singleton. An ordinary
   miss instead sends a **dummy descriptor** (`id = 0x00`, the first entry's type) to request presence
   before returning no match. This does not prove equal timing or prompts. On verified fallback,
   return only the final associated assertion, or no match if the eligible entries are exhausted.
   With no allow list, `GetNextAssertion` can enumerate discoverable assertions.
7. For every returned assertion, `session.PrepareOutputsAsync(response, token)` runs **eagerly** while
   the token is live; the results are captured in `MatchedCredential`, whose `SelectAsync` performs
   no further authenticator work.
8. Dispose the token.

### `CredentialFilter`

For CTAP2.0 omission compatibility, the client can recover a missing descriptor only from the
single real descriptor sent on the wire. It copies that ID into the returned result. It never uses
a dummy or guesses from the original list. A present ID must agree with the selected credential.
RP verification remains mandatory.

The shared probe implementation:

- drops descriptors longer than `maxCredentialIdLength` (CTAP 2.1-2.3 §6.4);
- refuses a non-positive `maxCredentialCountInList` (§6.4 "MUST be greater than zero");
- probes chunks with `up:false` and, when there is a token, `pinUvAuthParam` over a 32-byte zero client-data hash; without a token, PIN-auth fields are omitted;
- on `CTAP2_ERR_REQUEST_TOO_LARGE` with a chunk larger than one, shrinks the chunk and retries;
- on `CTAP2_ERR_NO_CREDENTIALS` advances to the next chunk; any other status propagates.

Verified checks also respect the encoded message-size limit and refine or advance only on the
concrete CTAP session's current-exchange outcome. A thrown status from a custom `ICtap2Session`
does not establish that outcome: the verified fallback stops rather than trying another chunk.

## Flow invariants

- No extension CBOR is produced before `GetInfo` has been read.
- Most unadvertised extensions produce no input/output; client-derived credProps and largeBlob's
  separate support policy must not be forced into that rule.
- The ceremony's token request combines its own permission with the processors' requested permissions.
  Legacy PIN-token command fallback omits the explicit permission/RP request; a returned token does not
  prove that every requested operation is authorized.
- With an allow list, the real `getAssertion` carries exactly one descriptor.
- A `selected`-dependent input (`evalByCredential`, `signByCredential`) always names the selected credential.
- A PUAT retry never reuses a processor instance. It happens only after an attempt that carried no
  verification, and it keeps the ceremony's verification state (approval, single fingerprint attempt,
  caller PIN use and PIN prompt budget).
- A cached exclude-list match survives a PUAT retry; an unverified miss is probed again with the
  retry's token.
- Output preparation never outlives the token.

## Current policy and lifetime boundaries

Extension-session disposal releases per-attempt shared secrets; the ceremony owns and disposes its
token separately. Neither clears returned response buffers. PRF outputs are derived secrets exposed
through read-only result memory, with no SDK cleanup guarantee for returned or intermediate arrays.
Decrypted large/credential blobs can also be sensitive.
Clearing an application copy does not clear the SDK's original allocations.

Await and serialize the complete ceremony before disposing its client or borrowed connection. The
Core guard/drain covers a logical exchange, while probes, PIN/token acquisition, GetNext, extension
outputs, and blob workflows can span several exchanges. Presence `Completed` classifies the CTAP
exchange before typed decoding and extension/RP processing; it is not whole-ceremony or RP acceptance.
Keep prompt services alive through actual callback completion and schedule disposal outside callbacks.

Core ARKG helpers deliberately target `draft-bradleylundberg-cfrg-arkg-09` (July 7, 2025,
Internet-Draft, intended Informational, expired January 8, 2026), rather than a final standard. Their
context input provides domain separation, not a proof of injective key derivation. Selected point/handle
fixtures and sibling implementation agreement establish narrower structural evidence; the original
immutable Rust generator provenance remains unavailable. Provider/native copies and actual packaged
exports have separate qualification gaps. These facts neither establish full draft conformance nor
settle the WebAuthn actor, serializer, or result-disclosure policy.

The PRF salt mapping belongs in WebAuthn, but correct domain separation alone does not establish
conformance. [L3 REC §10.1.4](https://www.w3.org/TR/2026/REC-webauthn-3-20260825/#prf-extension)
requires the verified-use hmac-secret PRF. A supported evaluation forces Required UV and omits results
if the authenticator did not report verification; registration enablement alone does not force UV.

Enforced credProtect refuses creation when GetInfo does not advertise support. Required largeBlob
support refuses nondiscoverable creation. A requested read reports a null Blob when the storage route
is unsupported or the blob cannot be read; an empty stored blob is present with zero length. Writes
require a nonempty original allow list and use the selected assertion's key with a permission-scoped
token. Multi-entry allow lists for writes are an intentional divergence
from WebAuthn L3 §10.1.5. Callers own and clear the writable PRF and largeBlob plaintext results.

The previewSign processor follows the [vendor draft v4 §10.2.1](https://yubicolabs.github.io/webauthn-sign-extension/4/#sctn-sign-extension),
including multi-credential map coverage and selected-credential lookup. Its generated key is separate
from the credential key; inner attestation parsing is not trust verification. Explicit missing-output
client errors can propagate, while decoder CBOR/invalid-operation failures may omit results. The
experimental signing API requires the handle argument and sends it as a byte string under CTAP key 2,
including when empty. An empty handle relies on the selected credential and authenticator-held state,
not a global default key. Nonempty TBS and one complete CBOR `COSE_Sign_Args` map when args are present
are still required. MinPinLength requests disclosure only with IsRequested=true on an authenticator
that advertises it.

GetInfo and token CTAP statuses use the general mapper, separately from the main command's retry
and previewSign policy. Outputs deliberately run outside UV escalation so a failed read/parse cannot trigger
another credential creation. Keep these boundaries explicit when revisiting error policy. The
ceremony timer signals cooperative cancellation; successful device completion can win the race.

## Non-goals

- The direct CTAP2.2/2.3 §12.4 `largeBlob` extension, mutually exclusive with `largeBlobKey`.
  This implementation supports the latter route; do not infer universal device support.
- Credential selection UI. `SelectAsync` on `MatchedCredential` is the caller's choice among already
  computed assertions; it does not drive authenticator selection.
