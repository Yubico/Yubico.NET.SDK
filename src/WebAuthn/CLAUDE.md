# CLAUDE.md - WebAuthn Module

This file provides module-specific guidance for working in **Yubico.YubiKit.WebAuthn**.
For overall repo conventions, see the repository root [CLAUDE.md](../../CLAUDE.md).

## Module Context

The WebAuthn module provides client-side Web Authentication ceremonies over CTAP2. Level 3 informs its
contracts, but current limitations below preclude a blanket conformance claim. It provides:
- **High-level WebAuthn API**: `WebAuthnClient` orchestrates credential registration and authentication
- **Extension Processing**: Internal per-attempt processors translate typed WebAuthn inputs/results to CTAP2 extensions, including the experimental Yubico sign-extension draft v4 (`previewSign`)
- **Backend Abstraction**: `IWebAuthnBackend` (internal) routes operations through `ICtap2Session`
- **Credential Prompting**: Optional `ICredentialPrompt` supplies a PIN on demand and approves built-in verification; the SDK owns the retry loop

**Key Dependencies:**
- **One-way dependency on Ctap2**: WebAuthn builds on CTAP2 primitives; Ctap2 does not depend on WebAuthn
- **Core**: Shared types, logging, memory management, `ICredentialPrompt`, `IUserPresencePrompt`

**Key Directories:**
```
src/
├── Client/                       # WebAuthn Client API
│   ├── WebAuthnClient.cs                 # ctors, disposal, shared state
│   ├── WebAuthnClient.Registration.cs    # MakeCredential ceremony
│   ├── WebAuthnClient.Authentication.cs  # GetAssertion ceremony
│   ├── WebAuthnClient.Ceremony.cs        # shared attempts, probes, UV escalation
│   ├── WebAuthnClient.PinUvAuth.cs       # PIN/UV token acquisition and prompting
│   ├── WebAuthnClient.Validation.cs      # option validation and CTAP error mapping
│   ├── WebAuthnClientOptions.cs
│   ├── RpIdValidator.cs          # public application-authorization delegate
│   ├── WebAuthnBackend.cs        # internal
│   ├── IWebAuthnBackend.cs       # internal
│   ├── PinUvAuthTokenSession.cs  # internal
│   ├── PinUvSharedSecret.cs      # internal shared-secret owner
│   ├── CeremonyDeadline.cs       # cooperative cancellation timer
│   ├── CredentialFilter.cs       # exclude/allow-list probes
│   ├── WebAuthnClientData.cs
│   ├── WebAuthnOrigin.cs
│   ├── UserVerification/         # UV/PIN decision logic
│   │   └── UvDecision.cs
│   ├── Registration/             # Registration options and responses
│   │   ├── PublicKeyCredentialCreationOptions.cs
│   │   └── RegistrationResponse.cs
│   └── Authentication/           # Authentication options and responses
│       ├── PublicKeyCredentialRequestOptions.cs
│       ├── AuthenticationResponse.cs
│       ├── CredentialMatcher.cs
│       └── MatchedCredential.cs
├── Attestation/                  # Attestation object types
│   └── WebAuthnAttestationObject.cs
├── Extensions/                   # WebAuthn client extension processing
│   ├── Codec/                    # per-extension translation, delegates wire CBOR to Ctap2
│   ├── Inputs/  Outputs/
│   ├── PreviewSign/              # previewSign extension types
│   └── Processing/               # sessions, interfaces, output builders, Processors/
├── Preferences/                  # AttestationPreference, ResidentKeyPreference,
│                                 # UserVerificationPreference
├── WebAuthnAuthenticatorData.cs
└── WebAuthnClientException.cs        # Error handling
```

## Logging

Use the public `YubiKitLogging.LoggerFactory.CreateLogger<T>()` route when adding WebAuthn logging.
Core's `YubiKitLogging.CreateLogger<T>()` helper is internal and unavailable to this assembly;
the general preference for that helper applies only where it is accessible. There is no `LoggingFactory`.

Keep the logger in a static readonly field so it is created once for the type's category. Configure the
factory before that field is initialized, and keep the application-owned factory and its providers
usable while the logger is in use. Replacing the factory affects newly created loggers, not an already
cached static logger; the module does not own or dispose the application's logging infrastructure.

The WebAuthn source currently contains no logger calls. This does not guarantee that the underlying
CTAP2/Core layers or application logging are silent, and it is not a sensitive-data logging audit.

This implementation fragment belongs inside `PreviewSignProcessor`: declare the field at class scope
and call `LogDebug` inside a method with `selectedAlgorithm` in scope. Import
`Microsoft.Extensions.Logging` for `ILogger`, `CreateLogger<T>()` and `LogDebug`, and
`Yubico.YubiKit.Core` for `YubiKitLogging`, using file-scope `using` directives.
```csharp
private static readonly ILogger Logger = YubiKitLogging.LoggerFactory.CreateLogger<PreviewSignProcessor>();

Logger.LogDebug("Selected algorithm: {Algorithm}", selectedAlgorithm);
```

**Security:** Never log PINs, derived secrets, keys, or sensitive `tbs`/argument payloads. Prefer lengths
and algorithm IDs. Public protocol identifiers can still identify or correlate accounts; apply
redaction/access policy rather than asserting that credential IDs are safe to log.

## Critical Patterns

### WebAuthn Client Usage

The [README demo](README.md#getting-started) is the composable consumer example. The following is an
implementation-oriented fragment: `ctap2Session`, `origin`, prompts and ceremony options are supplied
by the application. Production challenges, account user handles, policies and credential lists come
from the RP; responses still need an application handoff and independent RP verification.

```csharp
// Alternative 1: transfer an existing CTAP2 session on successful construction.
// The application owns RP validity and authorization of each origin/RP pair.
// WebAuthnClientOptions and its RpIdValidator are required. CredentialPrompt remains optional.
await using var client = new WebAuthnClient(
    ctap2Session,
    origin,
    new WebAuthnClientOptions
    {
        RpIdValidator = (requestOrigin, rpId) =>
            requestOrigin.StringValue == "https://example.com" && rpId == "example.com",
        CredentialPrompt = myCredentialPrompt,
        MaxPromptAttempts = 3
    });

// Registration
var createOptions = new PublicKeyCredentialCreationOptions
{
    Rp = new PublicKeyCredentialRpEntity("example.com", "Example"),
    User = new PublicKeyCredentialUserEntity(userId, "user@example.com", "User"),
    Challenge = registrationChallenge,
    PubKeyCredParams = [CoseAlgorithm.Es256],
    Extensions = registrationExtensions
};

// Pass pinBytes to supply a PIN directly, or leave it null to use the configured prompt.
var credential = await client.MakeCredentialAsync(createOptions, pinBytes: null);

// Authentication
var requestOptions = new PublicKeyCredentialRequestOptions
{
    Challenge = authenticationChallenge,
    RpId = "example.com",
    AllowCredentials = [new PublicKeyCredentialDescriptor(credential.CredentialId)],
    Extensions = authenticationExtensions
};

var matches = await client.GetAssertionAsync(requestOptions, pinBytes: null);
if (matches.Count == 0)
    return; // Normal no-match path; no response to submit.
var assertion = await matches[0].SelectAsync();
```

Alternatively, replace the constructor above with the device factory; do not append another live
client/session for the same key:

```csharp
await using var client = await yubiKey.CreateWebAuthnClientAsync(
    origin,
    clientOptions: new WebAuthnClientOptions
    {
        RpIdValidator = rpValidationService.IsRpValidForOrigin,
        CredentialPrompt = myCredentialPrompt
    },
    sessionOptions: new SessionCreationOptions
    {
        PreferredConnectionType = ConnectionType.SmartCard,
        ScpKeyParameters = scpKeyParameters
    });
```

Use `matches.Count` to distinguish zero, one, and multiple matches. `MatchedCredential` deliberately has no
`RequiresSelection` property; selection is a property of the returned list. A nonempty allow list selects
at most one credential, without continuation; an absent allow list can yield multiple
discoverable assertions. Device work and extension outputs finish before the public call returns.
`SelectAsync` retrieves the cached response without device I/O; its internal lazy task wrapper is
idempotent and cancellation-aware while waiting, not lazy authenticator work. Registration and
authentication extension outputs are non-positional records with optional init properties that default to null.

The device factory takes two independent configuration carriers, and mixing them up is the easy mistake:
required `clientOptions` (`WebAuthnClientOptions`) is forwarded to the created `WebAuthnClient`, while optional
`sessionOptions` (`SessionCreationOptions`) is forwarded unchanged to `CreateCtap2SessionAsync`.
The origin and client options are required; `RpIdValidator` is required within the client options,
while `CredentialPrompt` is optional.

Use the client one ceremony at a time; fully await the entire ceremony before starting the next one
or disposing the client. Concurrent use is unsupported. Core drains individual exchanges,
not the complete probing, PIN-token, assertion or extension-output workflow; the client has no
whole-ceremony disposal join. Keep borrowed inputs and caller-owned prompts usable through their last
actual continuation, including late PIN-prompt completion after cancellation. Callbacks must not
reenter or dispose the client awaiting them. Session adoption does not acquire a borrowed connection.
SDK-managed connection exclusion covers overlapping known member interface IDs and conflicting managed
USB views of the same key in this process; coordinate direct factories and other processes separately.

### Registration transport metadata

`MakeCredentialCoreAsync` already obtains the ceremony's `AuthenticatorInfo` through `IWebAuthnBackend.GetInfoAsync`
(one read per ceremony). Pass that same info into response construction and snapshot its string transport list as `WebAuthnTransport`
values, deduplicated and sorted with `StringComparer.Ordinal`, in independently owned read-only storage.
Do not query GetInfo again, infer transports from the live connection, or introduce a CTAP2 dependency
on WebAuthn. CTAP2's transport model stays a string list, preserving unknown names.

`RegistrationResponse.Transports` is non-nullable and defaults to `[]`; absent GetInfo metadata yields
an empty response list. These are advertised authenticator hints for the relying party, not a host
reachability check or session transport-selection policy. The public client/fake-session regression
tests in `Client/RegistrationTransportTests.cs` cover per-ceremony info reuse, all known and future names,
missing metadata, ordinal deduplication, and snapshot independence.

Use `WebAuthnTransport.FromValue(value)` for known and unknown strings; transport values use exact string
equality. Handle absent registration transport metadata as an empty list. Descriptor input hints are optional.

Reference precedent: [Android cached-info forwarding](https://github.com/Yubico/yubikit-android/blob/76b89d35142d9a4937b6b72e5c840e057a280620/fido/src/main/java/com/yubico/yubikit/fido/client/Ctap2Client.java#L240-L244).
The [WebAuthn response contract](https://www.w3.org/TR/2026/REC-webauthn-3-20260825/#dom-authenticatorattestationresponse-gettransports)
requires unique, lexicographically ordered names, empty when unavailable; [CTAP GetInfo transports](https://fidoalliance.org/specs/fido-v2.3-ps-20260226/fido-client-to-authenticator-protocol-v2.3-ps-20260226.html#getinfo-transports)
requires tolerance of unknown values.

### Credential Prompting

A PIN reaches the client one of two ways: the caller passes `pinBytes`, or the client was
constructed with `WebAuthnClientOptions.CredentialPrompt` (an `ICredentialPrompt` from
`Yubico.YubiKit.Core.Credentials`) and asks for one when the ceremony needs it. There is no
other secret-input callback; presence notifications use the separate session prompt.

```csharp
public interface ICredentialPrompt
{
    ValueTask<IMemoryOwner<byte>?> RequestSecretAsync(
        CredentialPromptContext context,
        CancellationToken cancellationToken);

    ValueTask<bool> RequestUserVerificationAsync(
        UserVerificationContext context,
        CancellationToken cancellationToken) =>
        cancellationToken.IsCancellationRequested ? ValueTask.FromCanceled<bool>(cancellationToken) : new(true);
}
```

`RequestUserVerificationAsync` is called at most once per ceremony, before built-in verification,
and never when the caller passed `pinBytes` that the key can use (PIN set, permitted for the
permissions, no forced change). `true` tries built-in UV, `false` goes to the PIN,
`OperationCanceledException` abandons the ceremony, and any other exception, including a
`CtapException`, propagates unchanged (never a PIN fallback). The same holds for `RequestSecretAsync`
and for the returned memory owner: CTAP statuses are mapped only at backend calls. `UserVerificationContext` carries `Operation` (`UserPresenceOperations.Ctap2.MakeCredential`
or `.GetAssertion`), `Scope` (RP ID) and `CanUsePin`.

Contract:

- Returning `null` means **the user declined**, and nothing else; the ceremony fails with
  `PinRequired`. It is not a channel for
  "cancelled" or "failed" — cancellation throws, and failures throw.
- `RequestSecretAsync` returns its `ValueTask` promptly, never blocks the calling thread while
  obtaining the secret, and honors the supplied cancellation token. `WaitAsync` bounds only the
  SDK's wait after the task has been returned; it cannot bound synchronous work inside the call.
- The returned `Memory<byte>` must be **exactly** the secret's length. Use
  `DisposableArrayPoolBuffer.CreateFromSpan`, whose `Memory` already slices exactly; a
  pool-sized buffer with trailing slack will be read as part of the secret.
- The prompt owns a returned buffer until its task completes successfully. Ownership then transfers
  to the SDK. A null, faulted, or cancelled result transfers no ownership.
- **The SDK owns the retry loop.** On a rejected PIN it zeroes the secret, never resubmits it, and
  calls the prompt again with a fresh `CredentialPromptContext` carrying `IsRetry = true` and the
  refreshed `RetriesRemaining`. Implementations must not retry internally.
- `WebAuthnClientOptions.MaxPromptAttempts` (default 3) limits SDK prompt attempts and is rejected
  at options construction if it is not positive. The authenticator separately enforces and reports
  its own retry state.
- WebAuthn additionally zeroes and disposes late-returned PIN buffers after cancellation when the
  prompt task eventually completes. There is no Core-wide tracking guarantee for a prompt that
  never completes; implementations must honor cancellation.

`CredentialPromptContext` carries `Kind`, `Scope` (the RP ID), `RetriesRemaining`, `IsRetry`,
`MinLengthCodePoints`, `MaxLengthBytes`, and `RequiresConfirmation`. CTAP reports its minimum in
Unicode code points while its encoded PIN limit is expressed in UTF-8 bytes.

### User Verification Decision

`UvDecisionLogic.Decide` (`src/Client/UserVerification/UvDecision.cs`) answers two questions in
order: **whether** the ceremony needs verification, then **how** to satisfy it (a PIN/UV token or
built-in verification on the credential command).

"Configured" throughout means the option is advertised **and** enabled. A YubiKey with no PIN set
still advertises `clientPin: false`, so testing for the key's presence rather than its value reads
as "verification is available" on a key that has none.

| Preference | Verification policy |
|---|---|
| `Required` | Requires verification, not necessarily a token. Throws `PinRequired` if a usable PIN is set but cannot be obtained, `NotSupported` if the PIN may not carry the permissions, otherwise `NotAllowed` if no method can satisfy it. |
| `Preferred` | Tries configured verification when a method is obtainable; can continue without verification when it is not. |
| `Discouraged` | Normally skips verification. With verification configured, `alwaysUv` or makeCredential without enabled `makeCredUvNotRqd` can still request it. Extra permissions such as `LargeBlobWrite` require verification regardless of preference. |

WebAuthn L2 [§5.8.6](https://www.w3.org/TR/2021/REC-webauthn-2-20210408/#enumdef-userverificationrequirement)
defines preference intent. The enabled-option checks, method order and availability fallback
are SDK policy, not a quotation of that section. Method order: caller `pinBytes` (when the PIN is set,
`noMcGaPermissionsWithClientPin` does not refuse it and no forced change is pending), then built-in UV,
then a prompted PIN. `UvDecisionLogic.ClassifyPin` (unset / prohibited / forced change / usable) drives
both the choice and `CanUsePin`. Configured
`clientPin` without PIN bytes/prompt is not an obtainable method.

Built-in UV with `pinUvAuthToken` (`WebAuthnClient.PinUvAuth.cs`, `VerificationState`): read
getUVRetries (zero skips UV; `INVALID_COMMAND`, `INVALID_SUBCOMMAND` or `UNSUPPORTED_OPTION` means
unknown and allows one attempt; other statuses map), ask the prompt once, then make one
getPinUvAuthTokenUsingUvWithPermissions request. Only a decline, zero retries, `UV_INVALID` or
`UV_BLOCKED` from that request moves to the PIN; moving on after one `UV_INVALID` is SDK policy. Other
statuses (including `OPERATION_DENIED`, a refusal of the requested permissions before verification,
CTAP 2.2 §6.5.5.7.3) map to `NotAllowed`. Cancellation, transport errors, `BadResponseException` and
callback faults propagate. PIN fallback stops before PIN entry when the PIN is unset or refused, or when
`forcePINChange` is set (`NotAllowed`); the UV failure stays the inner exception in each case. Without `pinUvAuthToken`, an approved ceremony
sends `uv: true` and has no PIN replay. Each ceremony reads GetInfo once and passes it everywhere; the
PIN token path uses the internal snapshot overload of `ClientPin.GetPinUvAuthTokenUsingPinAsync`.

Errors: `PinRequired` (no PIN obtained, `RetriesRemaining` null); terminal `PIN_INVALID`/`UV_INVALID`
map to `NotAllowed` with the count re-read from the key (null if that read fails, never computed);
`PIN_BLOCKED`/`UV_BLOCKED` to `NotAllowed` with 0; `PIN_AUTH_BLOCKED`/`PIN_AUTH_INVALID` to `NotAllowed`
with null. The `CtapException` stays the `InnerException`. The backend uses GetInfo to prefer protocol 2 over 1 for tokens and key agreement.
Built-in UV needs `pinUvAuthToken` for token acquisition; ordinary commands can use `uv: true` without it.
Extra permissions require a permission token. See the CTAP module for current-PIN and legacy token rules.

Backstop: if the client's model of the authenticator is wrong and the key answers
`CTAP2_ERR_PUAT_REQUIRED` (0x36) to an attempt that carried neither a token nor `uv: true`,
`ShouldRetryWithRequiredUv` escalates to `Required` and retries the ceremony once. An attempt that already
requested verification (`CeremonyAuth.RequestsVerification`) uses `Required` error mapping, so its PUAT_REQUIRED maps to `NotAllowed`.
`CeremonyAuth` owns one `VerificationState` per ceremony and escalation never resets it:

| State | Rule |
|---|---|
| Application approval | Asked at most once; the tokenless `uv: true` path reuses the answer. |
| Fingerprint token | At most one `GetPinUvTokenAsync(Uv)` per ceremony. |
| Caller PIN | Sent at most once; never replaced by a prompt. |
| Prompt budget | `MaxPromptAttempts` counts every prompt in the ceremony. |

The backend reads the UV token's key agreement itself and
maps its CTAP failure, so it cannot be mistaken for a rejected fingerprint.

Exclude-list probe cache: a match is kept across escalation; a miss from an unverified probe is probed
again when the escalated attempt has a token (credProtect level 3 hides credentials from unverified probes).

**Registration token reuse is pending hardware qualification on firmware 5.8.** The exclude-list probe
and the makeCredential sign with the same makeCredential|getAssertion token. Commit dc2ed141d saw
`PinAuthInvalid` on makeCredential after a probe with the same token; commit 91254cca6 confirmed reuse
across assertions works. The behavior is kept until the
attended runs of `WebAuthnBioUserVerificationTests.MakeCredential_ExcludeListProbeThenCreate_ReusesOneFingerprintToken`
(fingerprint token), `MakeCredential_ExcludeListProbeThenCreateWithPin_ReusesOnePinToken` (the historical
PIN scenario) and `MakeCredential_ExcludeListWithMatchingCredential_ReportsCredentialExcluded` on a 5.8
YubiKey Bio settle it. They skip unless the key has permission tokens, a supported PIN/UV protocol and room
for 64-byte credential IDs, and they write the firmware version to the test output. Do not add a unit test that fails on reuse.

Both ceremonies union extension permissions before the decision; largeBlob writes contribute
`LargeBlobWrite`. The SDK requires a permission-scoped token for those writes, even though CTAP permits an
unconfigured-authenticator exception. PRF contributes no extra permission. Supported evaluation
requires UV under WebAuthn L3 §10.1.4; registration enablement alone does not.

### User-presence notification

WebAuthn ceremonies remain plain awaitable methods with no progress stream. A CTAP2 session created
with `SessionCreationOptions.UserPresencePrompt` now provides touch notifications underneath
`MakeCredentialAsync` and `GetAssertionAsync`: HID reports the authoritative CTAPHID wait signal,
while SmartCard reports the effective required-UP policy before its APDU. Device-factory callers pass
the prompt in the `SessionCreationOptions` already forwarded to CTAP2; callers supplying an existing
`ICtap2Session` must configure the prompt when that session is created.

The prompt is informational, not a user-verification input. To abandon a ceremony, cancel its token.
A PIN still comes only from `pinBytes` or `WebAuthnClientOptions.CredentialPrompt`.

Terminal notification describes CTAP status before typed decoding and extension-output preparation,
not complete ceremony or RP success. Resolution uses an uncancelled token and can delay return after
cancellation. A failed request callback disables resolution. The caller owns both prompt services
and keeps their resources usable through actual remaining callbacks.

### RP ID Validation

`WebAuthnClient.Validation.cs` checks only nonempty, faithfully UTF-8 encodable RP text,
then invokes the required synchronous `Client/RpIdValidator.cs` delegate
with the configured origin and unchanged RP ID. Both ceremonies do this once before any backend
call, including GetInfo, PIN/UV, extensions, and credential probing. Approval is not overridden by
SDK domain/URI syntax, IDNA, domain-suffix, or Public Suffix List policy. The callback owns RP validity
(including syntax) AND caller/RP authorization. False and non-cancellation exceptions map to
`Security` (exception retained); callback cancellation propagates and blocks device I/O. Null/empty
RP IDs and invalid UTF-16 map to `InvalidRequest` without invoking the callback. The callback executes before
the deadline starts and must be prompt/local; shared callbacks must handle concurrency.

**Approved boundary:** callback owns RP validity. Do not add a domain/URI parser, IDNA converter,
PSL check, or hidden browser syntax policy. Every RP ID passing the wire checks reaches the callback
unchanged, including `x:credential`, `http:credential`, IDNs, and malformed domain strings. A permissive
callback does not establish browser conformance. Exact-RP and origin/RP allowlists are complete policies
when their trusted entries are validated; an application-service validator must validate both RP syntax
and caller/RP binding under the applicable specification. CTAP message/credential limits remain in CTAP2.

Applications supply any required browser public-suffix and related-origin rules in `RpIdValidator`.
Exact-RP, origin/RP allowlist, and existing application-service examples are in [README.md](README.md#rp-authorization-belongs-to-the-application).

WebAuthn L3 [RP ID](https://www.w3.org/TR/webauthn-3/#rp-id) permits other native binding models but
still requires domain-string or URI RP syntax. python-fido2's pinned
[`ClientDataCollector`](https://github.com/Yubico/python-fido2/blob/9d5991d6785e20bd487c8b6c996df6ce2226642a/fido2/client/__init__.py)
delegates authorization to application logic. No SDK policy framework or network lookups are added.
`WebAuthnOrigin.TryParse` is unchanged: HTTPS or HTTP localhost / *.localhost only, serialized as
scheme://host[:port], stripping path/query/fragment. Native/opaque/custom-scheme origins remain
unrepresentable; accepting a URI RP ID does not expand this origin boundary.

The callback is a client-side authorization boundary, not RP-server verification. The configured
origin still enters signed client data; servers independently check origin, challenge/type, RP ID hash,
signature/attestation policy, UP/UV, cross-origin context, and credential/account binding.

### Extension Processing

Extensions follow the processor model described in
[docs/architecture/webauthn-extension-processing.md](../../docs/architecture/webauthn-extension-processing.md)
(a per-attempt processor design analogous to other YubiKit clients, not a cross-SDK parity claim):

- `Extensions/Codec/*` are pure static CBOR encoders/decoders for one extension each. No ceremony state.
- `Extensions/Processing/Processors/*` are single-use, one sealed class per extension. They implement
  `IRegistrationExtensionProcessor` / `IAuthenticationExtensionProcessor`: `Permissions` (folded into the
  PIN/UV token request), `PrepareAsync` (authenticator-dependent setup), `PrepareInputs(builder, [selected,] token)` and
  `PrepareOutputsAsync(response, token, outputs, ct)`.
- `RegistrationExtensionSession` / `AuthenticationExtensionSession` are created per ceremony attempt from the
  typed inputs and an `ExtensionContext` (GetInfo, PIN/UV protocol, backend), plus creation/effective-RK
  or allow-list context. Most unsupported requests, including previewSign, are omitted. credProps is
  client-derived; largeBlob has separate support checks. Inspect optional outputs. Per-processor
  `CborContentException`, `BadResponseException` and `InvalidOperationException` (except
  `ObjectDisposedException`) suppress that output as SDK isolation policy,
  not a WebAuthn §9.4 mandate. Other exceptions, including explicit previewSign errors, can propagate.
- `Client/CredentialFilter` shares eligibility, ordered chunking and association for allow/exclude checks.
  Its `up:false` probe uses a zero client-data hash, authenticated only if a token is available;
  registration requests one makeCredential|getAssertion token and reuses it for the creation, signing a
  fresh pinUvAuthParam over the real client-data hash. Keep a positive silent selection. When built-in UV
  is already selected without a token, silence cannot rule out `credProtect` level 3: check allow-list
  misses with the real ceremony hash, `uv:true` and requested UP. Require both flags and associate the
  response against the actual sent chunk before passing a selection to `CredentialMatcher`.
  Only the concrete CTAP session's current-exchange result can authorize device-status refinement
  or advancement during verified fallback; arbitrary callback exceptions cannot do so. Custom
  `ICtap2Session` implementations retain legacy silent behavior, but the verified fallback stops on
  thrown errors, even when they carry a retryable CTAP status.
  Send PRF before selection only for a common effective input; defer differing per-ID inputs and
  unresolved previewSign. Only the selected credential can justify a second verified request. It may
  cost another gesture or counter advance; never process outputs from a discarded assertion.
- With tokenless built-in UV and a nonempty exclude list, registration sends the eligible list if the
  full canonical makeCredential fits count and message-size limits. Otherwise use a positive silent
  result or interactive verified checks, then send one makeCredential. A silent negative is not
  evidence of absence. Do not retry creation with a smaller list after a device error.

Adding an extension: a codec, a processor, a line in each session's factory, a property on the typed
input/output records, unit tests for the codec and for the processor against a mocked backend, and a
hardware test if a test key advertises it.

**previewSign Example:**
```csharp
// Registration: request a generated signing key.
var registrationExtensions = new RegistrationExtensionInputs(
    PreviewSign: PreviewSignRegistrationInput.GenerateKey(CoseAlgorithm.Es256));

// Authentication: provide keyHandle, algorithm-specific tbs, and optional raw additionalArgs.
var signingParams = new PreviewSignSigningParams(
    keyHandle: generatedKey.KeyHandle,
    tbs: toBeSigned,
    additionalArgs: algorithmSpecificAdditionalArgs);

var authenticationExtensions = new AuthenticationExtensionInputs(
    PreviewSign: new PreviewSignAuthenticationInput(
        new Dictionary<ReadOnlyMemory<byte>, PreviewSignSigningParams>
        {
            [credentialId] = signingParams
        }));
```

## previewSign Extension

The previewSign surface uses `YKEXP001`; keep opt-ins local to consumers of the draft extension.

**Purpose:** Generate a separate signing key associated with a WebAuthn credential, then use its handle
for algorithm-specific signing during authentication. This is the experimental
[Yubico WebAuthn sign-extension draft v4, §10.2.1](https://yubicolabs.github.io/webauthn-sign-extension/4/#sctn-sign-extension),
not CTAP v4 or an adopted W3C signing standard.

**Wire Format:** previewSign extension identifier `previewSign`.

**Key Features:**
- **Registration:** Generates a new signing key pair, returns public key + keyHandle
- **Authentication:** Signs algorithm-specific `tbs` (to-be-signed) bytes using keyHandle and optional raw `additionalArgs`
- **Multi-credential probe:** A nonempty allow list needs one signing-parameter map entry per descriptor; the probe-selected credential chooses its parameters. The public input snapshots the credential IDs and compares them by byte content. It rejects duplicate IDs and borrows the signing-parameter buffers.
- **Algorithm agility:** `tbs` and `additionalArgs` are algorithm-specific values and are passed through unchanged

**Current Status:**
- Both paths are capability-gated. Unsupported requests are omitted, not guaranteed to throw `NotSupported`; callers must check optional outputs.
- Registration flags derive from the ceremony UV preference: Required selects UP+UV, other preferences select UP. The public flags enum is not a request setter.
- `FullCeremony_RegisterWithPreviewSign_ThenSign_ReturnsSignature` exercises registration, ARKG derivation, signing and offline verification when run on suitable hardware. Do not infer device/firmware qualification from the test's existence.
- Present `additionalArgs` must be an algorithm-appropriate CBOR `COSE_Sign_Args` map; TBS/prehashing is algorithm-specific. Raw pass-through does not validate semantics. Selected signing `Algorithm` may differ from the public key's `alg`.
- Generated inner attestation is parsed/repacked, not trust-verified. The RP must verify it when required by its policy. An empty generated handle is still sent as a byte string for the selected credential; it is not a default-key selector.
- ARKG helpers: **WARNING -- EXPERIMENTAL --** public experimental conveniences; not the generic previewSign API contract; not ready for production use and must not be treated as production cryptographic guidance

**Key Files:**
- `src/Extensions/Processing/Processors/PreviewSignProcessor.cs` — per-attempt orchestration
- `src/Extensions/Codec/PreviewSignCodec.cs` — WebAuthn/CTAP2 translation
- `../Ctap2/src/Extensions/PreviewSign/` — canonical CTAP2 types and encoder
- `src/Extensions/PreviewSign/PreviewSignAuthenticationInput.cs` — WebAuthn authentication input
- [Versioned vendor draft](https://yubicolabs.github.io/webauthn-sign-extension/4/#sctn-sign-extension) — input/output and actor requirements

**Architectural Note:** The CTAP2 input types encode directly through `ExtensionBuilder`, and the
WebAuthn codec shares the internal CTAP2 registration and signature decoders. WebAuthn owns its typed
attestation and error mapping. Generic signing params carry raw `additionalArgs`; call
`CoseSignArgs.ToAdditionalArgs()` to encode typed arguments. ARKG and previewSign use `YKEXP001` and
are not production guidance.

### Extension policy and result-lifetime limitations

Keep these conditions attached to public guidance when changing extension flow:

- PRF requires verification for applicable, supported evaluation. For authentication, the selected
  credential's PRF input or fallback `eval` controls the PRF-specific override and key agreement.
  Other ceremony UV requirements still apply. PRF result spans and the decrypted largeBlob
  span are caller-owned on success. Clear SDK-owned unpublished buffers, not verification bytes
  handed to the caller. Record copies alias the same writable memory; no result type is disposable.
- Enforced credProtect requires advertised support before creation (CTAP2.3 §12.1). Optional requests
  are omitted on unsupported authenticators. Advertisement is not independent proof of enforcement.
- LargeBlob uses largeBlobKey/storage-array operations, not the alternative direct extension.
  Required support needs discoverable creation: a discouraged resident key is rejected before GetInfo;
  a preferred resident key needs advertised `rk` support. A missing returned key reports unsupported.
  Writes deliberately accept multi-entry allow lists, unlike L3 §10.1.5. Use the final assertion's
  credential-bound key, never the first original entry. Reject a missing or empty original allow list
  for writes before GetInfo. A requested read preserves the extension with a null Blob on unsupported
  routing, missing key/data, or storage I/O/decoding failure. Empty stored data is present;
  cancellation propagates.
- Only a minPinLength input with `IsRequested = true` requests the extension on a supporting key.
  The value reports existing policy only for authorized RP IDs, not a policy-setting operation.
- Null input containers yield null result containers; requested containers can yield records with null
  individual outputs. Explicit false enablement/support/write results have their own meanings.

## Security Boundary

**Sensitive Data Handling:**
- **PINs:** Never logged, zeroed via `CryptographicOperations.ZeroMemory` after use
- **Private keys:** Authenticator-generated credential/signing private keys are not returned; signing uses CTAP2 commands
- **`tbs` and `additionalArgs` payloads (previewSign auth):** Algorithm-specific bytes; NOT logged; caller is responsible for semantic validation
- **Credential IDs:** Nonsecret protocol identifiers that can expose account identity/correlation; apply logging/redaction/access policy

**Memory Management:**
- Follow root `CLAUDE.md` memory hierarchy (Span > Memory > ArrayPool > Array)
- Zero sensitive buffers with `CryptographicOperations.ZeroMemory`
- Use `ArrayPool<byte>.Shared` for >512 byte temp buffers

**Error Handling:**
- GetInfo, token acquisition and extension preparation use the general CTAP status mapper, not
  previewSign policy or command escalation. Only the main credential command uses the previewSign
  mapper when its request encoded the extension. Output preparation is outside the retry scope so
  an output failure cannot cause repeated credential creation. Lower-level exceptions can escape.
- Caller cancellation propagates `OperationCanceledException`. A resulting timeout cancellation maps
  to `NotAllowed` only when the caller token was not cancelled; success can win the race. The timer
  starts after validation/RP callback, is cooperative, and caps only the upper bound at 600,000 ms.
- Exclusion maps to `InvalidState`; main authentication NoCredentials/InvalidCredential returns no
  matches. Do not promise universal `WebAuthnClientException` normalization or rollback of side effects.

**Other public boundaries:** Default None attestation removes non-self statements while retaining the
packed/zero-AAGUID/no-certificate self-attestation exception and leaving the returned AAGUID unchanged.
Indirect passes through the statement without anonymization. Enterprise sends CTAP vendor-facilitated
mode (1) only with GetInfo `ep: true`, leaving the enterprise decision to the authenticator.
Client-data escaping follows CCDToString. Attestation Decode
borrows outer CBOR/statement slices: keep caller input unchanged; parsing is not verification.
`default(Aaguid)` is the 16-byte all-zero value. For CTAP2.0 singleton omission compatibility, recover
an omitted final descriptor only from the wire singleton, never a dummy or an original list guess.

## Test Infrastructure

### Integration Tests

**Location:** `tests/Yubico.YubiKit.WebAuthn.IntegrationTests/`

**Test Helpers:**
- `WebAuthnTestHelpers.NormalizePinAsync(Ctap2Session)` — Uses fixed `KnownTestPin`, sets/verifies it and handles ForcePinChange; does not accept a caller PIN or cancellation token. Requires explicit approval for that device state.
- `WebAuthnTestHelpers.DeleteAllCredentialsForRpAsync(Ctap2Session, string rpId, CancellationToken)` — Cleanup helper

**Traits:**
- `[Trait(TestCategories.Category, TestCategories.RequiresUserPresence)]` — Tests requiring touch
- `[Trait(TestCategories.Category, TestCategories.Slow)]` — RSA 3072/4096 keygen or >5s tests (skipped by `--smoke`)

**Coordination lanes:**

| Lane | Examples | Agent-runnable? | Rule |
|------|----------|-----------------|------|
| Unit/fake-backend | WebAuthn client, origin, extension processor unit tests | Yes | Run through `dotnet toolchain.cs -- test --project WebAuthn` |
| Integration smoke without UP | factory/session checks that do not ask for touch | Yes | Use `--smoke` or `Category!=RequiresUserPresence` |
| User Presence | registration/authentication ceremonies, previewSign hardware checks | No by default | Mark with `Category=RequiresUserPresence`; run only with a human present |
| User Verification / PIN | PIN normalization, UV-required/preferred flows | No by default | Requires explicit human approval and known PIN/device state |
| Reset/destructive cleanup | reset or broad persistent credential deletion | No | Human-approved destructive run only |

Agents must not run WebAuthn User Presence, UV/PIN, reset, insert/remove, or destructive hardware checks unless a human explicitly approves the exact command and is physically present for the interaction.

**Key Pattern:**
```csharp
[SkippableTheory]
[WithYubiKey]
[Trait(TestCategories.Category, TestCategories.RequiresUserPresence)]
public async Task Registration_WithPreviewSign_ReturnsGeneratedSigningKey(YubiKeyTestState state)
{
    // Test setup mutates PIN state; run only with the approval described above.
    await using (var setupSession = await state.Device.CreateCtap2SessionAsync())
    {
        await WebAuthnTestHelpers.NormalizePinAsync(setupSession);
    }

    if (!WebAuthnOrigin.TryParse(WebAuthnTestHelpers.TestOriginUrl, out var origin))
        throw new InvalidOperationException("Unsupported test origin.");
    await using var client = await state.Device.CreateWebAuthnClientAsync(
        origin,
        new WebAuthnClientOptions
        {
            RpIdValidator = (requestOrigin, rpId) =>
                requestOrigin.StringValue == WebAuthnTestHelpers.TestOriginUrl && rpId == WebAuthnTestHelpers.TestRpId
        });

    // Test logic...
}
```

**Running Tests:**
```bash
# All WebAuthn unit tests
dotnet toolchain.cs -- test --project WebAuthn

# Integration tests (no UP)
dotnet toolchain.cs -- test --integration --project WebAuthn --filter "Category!=RequiresUserPresence"

# Integration tests (with UP, human-coordinated only)
dotnet toolchain.cs -- test --integration --project WebAuthn --filter "Category=RequiresUserPresence"

# Smoke tests only (skip Slow and RequiresUserPresence)
dotnet toolchain.cs -- test --integration --project WebAuthn --smoke
```

## Peer Module Pointers

**Related Modules:**
- **Yubico.YubiKit.Ctap2** — Lower-level CTAP protocol; WebAuthn builds on top of `ICtap2Session`
- **Yubico.YubiKit.Core** — Shared types, logging (`YubiKitLogging`), memory utilities

**Integration:**
- WebAuthn → Ctap2 (depends on)
- Ctap2 does not depend on WebAuthn

## Known Gotchas

1. **previewSign maps cover the allow list** — require one parameter entry per allowed descriptor and select by the recognized credential, including multi-entry requests
2. **Extension inputs must reach the backend** — Assert on encoded extension maps because a missing processor call can silently omit an extension
3. **previewSign registration flags belong to the inner attestation** — The draft's signed registration extension value supplies the selected algorithm at key 3. Policy flags belong inside the generated-key attestation. The CTAP decoder's tolerated outer key 4 is not a standard optional field or evidence of a beta/device variant.
4. **No LoggingFactory** — WebAuthn uses the public `YubiKitLogging.LoggerFactory.CreateLogger<T>()` extension with `Microsoft.Extensions.Logging` imported; Core's helper is internal.
5. **CBOR key constants are context-specific** — key `7` means authentication `additionalArgs` in GetAssertion input and attestation object in MakeCredential unsigned output; keep parsing paths context-specific
6. **The client asks for a PIN and for built-in UV approval only** — input comes from `pinBytes` or
   `WebAuthnClientOptions.CredentialPrompt`; abandonment comes from the cancellation token or an
   `OperationCanceledException` from `RequestUserVerificationAsync`.
7. **User presence and user verification are distinct** — final commands retain required-UP policy.
   Presence need not mean a fresh physical button touch on every transport. The SDK omits makeCredential
   `up` for CTAP2.0 compatibility; CTAP2.1/2.3 allow true, not false. Silent exclude/allow-list probes
   use `up:false` in `Client/CredentialFilter.cs`. Notifications prove neither a gesture nor authorization.
8. **Touch notification comes from the CTAP2 session** — configure
   `SessionCreationOptions.UserPresencePrompt`; `WebAuthnClientOptions` does not duplicate it.
