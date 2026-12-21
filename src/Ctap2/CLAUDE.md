# CLAUDE.md - Ctap2 Module

This file provides Claude-specific guidance for working with the CTAP2 module. **Read the root [CLAUDE.md](../../CLAUDE.md) first** for general repository patterns.

## Module Context

### Naming boundaries

- `Yubico.YubiKit.Ctap2` is the namespace, assembly, and package; `Ctap2Session` and
  `ICtap2Session` expose CTAP2 operations. `CreateCtap2SessionAsync` opens a session and
  `GetCtap2InfoAsync` is the one-shot capability read.
- FIDO is the shared authenticator/application identity: keep `ApplicationIds.Fido`,
  `DeviceCapabilities.Fido2`, `UserPresenceApplications.Fido2`, and FIDO2 PIN prompts.
- CTAPHID is shared framing, not synonymous with CTAP2. Keep Core `Fido` connection/protocol
  names and `RawCtapHidSession`; backends call `IFidoHidProtocol.SendCommandAsync`.
- WebAuthn is the higher-level client/ceremony API. Keep standardized strings (`FIDO_2_0`,
  `FIDO_2_1_PRE`, `FIDO_2_1`, `FIDO_2_3`, `U2F_V2`, `fido-u2f`, `WebAuthn PRF`) unchanged.
- `CtapCommand`, `CtapStatus`, and `CtapException` belong directly to `Yubico.YubiKit.Ctap2`,
  even though their files remain in the module-local `Ctap/` source folder. Touch operation IDs use `UserPresenceOperations.Ctap2`.

The module exposes CTAP2 credential operations and selected CTAP 2.1/2.3 features. Revision advertisement,
optional capabilities, configured state, token permissions and firmware metadata are separate checks;
none alone proves per-device support or standards conformance. The session sends/parses protocol data,
not RP registration/sign-in verification. See the README for the complete protocol-demo/RP boundary.

**Transports Supported:**
- FIDO HID protocol over USB (primary transport)
- SmartCard (CCID) over NFC or USB when the connected authenticator exposes the FIDO AID
- USB SmartCard on firmware 5.8.0+; older USB-connected YubiKeys must use HID FIDO
- NFC SmartCard remains allowed when the current PC/SC connection reports `Transport.Nfc`; Core classifies PC/SC YubiKey transport from ATR evidence, not from model NFC capability

> **Important:** HID FIDO is the primary USB CTAP2 interface.
> USB SmartCard CTAP2 is also supported on firmware 5.8.0+ when the FIDO AID is exposed;
> older USB-connected YubiKeys must use `IFidoHidConnection`.
> The firmware gate runs after SmartCard FIDO AID selection because FIDO firmware is obtained from
> CTAP GetInfo on this transport.
> FIDO GetInfo can report a `0.x` sentinel firmware (for example `0.0.1`) on devices whose real
> firmware is available through Management. The USB gate admits present cached non-final qualifiers and
> major-zero metadata under a permissive SDK policy, not a verified modern-firmware check.
> SDK-managed opens claim the device view's known member interface IDs in this process. An overlapping
> connection claim is refused with `ConnectionInUseException`, and disjoint managed USB views of the same
> key can also conflict; direct factories and other processes need separate coordination. Each connection
> admits one live session.
> CTAP2/WebAuthn selects HID FIDO when exposed, otherwise SmartCard, and never switches
> transport after an opening or initialization failure.

## Architecture Overview

```
Yubico.YubiKit.Ctap2/
├── src/
│   ├── Ctap2Session.cs              # Main session class (entry point)
│   ├── ICtap2Session.cs             # Session interface
│   ├── AuthenticatorInfo.cs        # GetInfo response parsing
│   ├── IYubiKeyExtensions.cs       # Extension methods for IYubiKey
│   ├── Backend/                    # Transport backends
│   │   ├── ICtap2Backend.cs
│   │   ├── HidBackend.cs           # HID transport
│   │   └── SmartCardBackend.cs     # SmartCard/CCID transport
│   ├── Cbor/                       # CBOR serialization
│   │   ├── CtapRequestBuilder.cs   # Fluent CBOR request builder
│   │   └── CtapResponseParser.cs   # CBOR response parsing utilities
│   ├── Cose/                       # Public-key carriers, including experimental ARKG seed keys
│   ├── Arkg/                       # Experimental offline derivation convenience
│   ├── Config/                     # authenticatorConfig; per-subcommand advertised support
│   │   ├── ConfigSubCommand.cs
│   │   └── AuthenticatorConfig.cs
│   ├── CredentialManagement/       # Credential enumeration/management; standard and opt-in prototype requests
│   │   ├── CredManagementSubCommand.cs
│   │   ├── CredentialEnumerationResult.cs
│   │   ├── CredentialManagement.cs
│   │   ├── CredentialManagementModels.cs
│   │   ├── RelyingPartyEnumerationResult.cs
│   │   └── StoredCredentialInfo.cs
│   ├── Credentials/                # MakeCredential/GetAssertion types
│   │   ├── AuthenticatorData.cs
│   │   ├── AttestedCredentialData.cs
│   │   ├── GetAssertionOptions.cs
│   │   ├── MakeCredentialOptions.cs
│   │   ├── MakeCredentialResponse.cs
│   │   ├── GetAssertionResponse.cs
│   │   └── PublicKeyCredentialTypes.cs
│   ├── Crypto/                     # Offline encrypted GetInfo metadata helpers
│   │   └── EncryptedMetadataDecryptor.cs
│   ├── Ctap/                       # CTAP protocol types
│   │   ├── CtapCommand.cs
│   │   ├── CtapStatus.cs
│   │   └── CtapException.cs
│   ├── Extensions/                 # WebAuthn/CTAP extension types
│   │   ├── Shared/                 # ExtensionBuilder, identifiers, output parser
│   │   ├── CredProtect/            # credProtect policy
│   │   ├── CredBlob/               # credBlob inputs and outputs
│   │   ├── HmacSecret/             # hmac-secret inputs and outputs
│   │   ├── MinPinLength/           # minPinLength inputs and outputs
│   │   └── PreviewSign/            # previewSign types and internal registration wire parser
│   ├── BioEnrollment/              # Fingerprint APIs; standard and opt-in prototype requests
│   │   ├── BioEnrollmentSubCommand.cs
│   │   ├── BioEnrollmentModels.cs
│   │   └── FingerprintBioEnrollment.cs
│   ├── LargeBlobs/                 # Large blob storage
│   │   ├── LargeBlobData.cs        # Entry/Array types
│   │   └── LargeBlobStorage.cs     # Storage API
│   └── Pin/                        # PIN/UV authentication
│       ├── IPinUvAuthProtocol.cs
│       ├── PinUvAuthProtocolV1.cs
│       ├── PinUvAuthProtocolV2.cs
│       ├── ClientPin.cs
│       └── ClientPinSubCommand.cs   # Includes PinUvAuthTokenPermissions
└── tests/
    ├── Yubico.YubiKit.Ctap2.UnitTests/
    └── Yubico.YubiKit.Ctap2.IntegrationTests/
```

## Key Patterns

### Session Creation

`ApplicationSession` prepares the HID channel before GetInfo. `Ctap2Session` calls `SelectApplicationAsync`
only on `SmartCardBackend`; neither `ICtap2Backend` nor `HidBackend` exposes selection. SCP on HID is rejected
before channel initialization or GetInfo; SmartCard selection and firmware discovery still precede SCP establishment.

```csharp
// With IYubiKey yubiKey in an async method; this factory owns the opened connection.
await using var session = await yubiKey.CreateCtap2SessionAsync();
```

Alternatively, pass an existing supported `IConnection connection` to
`Ctap2Session.CreateAsync(connection)`. That session borrows the connection; keep the caller's disposal
scope outside the session's. Do not append the direct factory or a one-shot GetInfo helper while another
connection-owning session is live on the same key. SCP03 requires an authorized SmartCard key configured
with the supplied keys; own/dispose `Scp03KeyParameters` outside the secure session scope.

Serialize and fully await complete operations and helper workflows before disposal. The Core guard
drains one admitted exchange; it does not join ClientPin's multiple exchanges, begin/next enumeration,
blob read-modify-write, or post-exchange parsing and callbacks. Keep borrowed inputs, protocols, tokens
and caller-owned prompts usable through their last continuation. A callback must not reenter or dispose
the session awaiting it. Prefer async disposal, but do not treat it as a whole-workflow completion join.

Cached device firmware and its qualifier, then GetInfo firmware if the cache is absent, gate USB
SmartCard. Configuration instead prefers numeric GetInfo over a major-zero cache, or uses the
explicit override without changing the gate. SCP checks the explicit override if supplied; otherwise
major-zero firmware or a present non-final qualifier admits an SCP attempt independently of framing.
A direct connection factory has no device cache.
HID INIT vendor bytes and Management firmware are separate observations. Initial SmartCard
SELECT/GetInfo precede options-based configuration; major-zero configuration selects APDU format from
connection support before ordinary `ForceShortApdus` handling. SCP setup rebinds the backend without
another SELECT or protected CTAP probe. Applet-selection survival and FIDO-over-SCP product acceptance
remain device/profile qualifications; `IsAuthenticated` is not CTAP PIN/UV authorization.

### GetInfo (No User Presence Required)

```csharp
// Get authenticator capabilities
var info = await session.GetInfoAsync();

// Check versions
bool ctap2_1 = info.Versions.Contains("FIDO_2_1");

// Check supported extensions
bool hasHmacSecret = info.Extensions.Contains("hmac-secret");

// Check options
bool hasRk = info.Options.TryGetValue("rk", out var rk) && rk;
```

GetInfo decoding requires a nonempty `Versions` list and a 16-byte `Aaguid`. It rejects trailing bytes
and preserves unknown fields in `RawData`. Absent `EncIdentifier` and `EncCredStoreState` remain null;
an empty byte string is present but does not establish support or decryptability.

### PIN/UV Auth Protocols

There is no separate initialization step. The protocol object is stateless with respect to the
authenticator; `ClientPin` performs the `getKeyAgreement` round trip and ECDH encapsulation
internally on each token request.

```csharp
// Fragment: session, byte[] pin, string rpId, byte[32] clientDataHash,
// MakeCredentialOptions options, RP/user entities and CancellationToken cancellationToken are supplied.
// Requires mutually supported protocol 2; this constructor does not negotiate it.
using var protocol = new PinUvAuthProtocolV2();
using var clientPin = new ClientPin(session, protocol);

// Get PIN token with permissions. rpId is required for MakeCredential/GetAssertion permissions.
byte[]? pinToken = null;
byte[]? authParam = null;
try
{
    pinToken = await clientPin.GetPinUvAuthTokenUsingPinAsync(
        pin,
        PinUvAuthTokenPermissions.MakeCredential,
        rpId,
        cancellationToken);

    // Authenticate command
    authParam = protocol.Authenticate(pinToken, clientDataHash);
    options.WithPinUvAuth(authParam, protocol.Version);
    // Keep options.UserVerification null; even uv:false is mutually exclusive with token auth.
    await session.MakeCredentialAsync(
        clientDataHash, rp, user, [PublicKeyCredentialParameters.CreateES256()], options,
        cancellationToken);
}
finally
{
    if (pinToken is not null) CryptographicOperations.ZeroMemory(pinToken);
    if (authParam is not null) CryptographicOperations.ZeroMemory(authParam);
}
```

This composable fragment sends a creation command but does not verify RP registration. Supply a fresh
exact client-data hash and RP/account context as described in the README, or demo inputs on the dedicated
evaluation key. The PIN is borrowed; the caller clears it after the final await.
`ClientPin.Dispose` disposes its supplied protocol, not the session. The returned token is caller-owned;
zero it when done (see
`examples/FidoTool/FidoExamples/MakeCredential.cs`). On authenticators that do not advertise the
`pinUvAuthToken` option, `GetPinUvAuthTokenUsingPinAsync` falls back to the legacy
`getPinToken` subcommand with the same protocol; requested permissions/RP do not apply. This is not V1
negotiation or general administrative authorization. Built-in UV token acquisition needs configured UV,
token capability and any permission-specific gates, and can require biometric interaction without an
SDK presence notification. Token issuance/lifetime and host buffer lifetime are different boundaries.

### Extensions (WebAuthn)

Compose CTAP extension bytes with `ExtensionBuilder`; some overloads take typed inputs such as
`HmacSecretInput` and `PreviewSignRegistrationInput`. Building bytes does not negotiate support, enforce
RP policy or perform a ceremony. Client-side WebAuthn transformations belong in the WebAuthn package.

#### Available Extensions

| Extension | Builder Method | Description | Availability check |
|-----------|---------------|-------------|------------|
| credProtect | `.WithCredProtect(...)` | Requests policy; `enforcePolicy` is currently not honored | Extension support and applicable UV policy |
| hmac-secret | `.WithHmacSecret()` / `.WithHmacSecret(...)` | Registration enablement / assertion encrypted salts | Advertised extension, protocol and UP |
| hmac-secret-mc | `.WithHmacSecretMakeCredential(input)` | Encrypted evaluation during creation; also emits hmac-secret=true | Separate advertisement; firmware metadata alone is insufficient |
| credBlob | `.WithCredBlob(blobData)` / `.WithGetCredBlob()` | Store at creation / retrieve at assertion | Advertised extension and maxCredBlobLength |
| largeBlobKey | `.WithLargeBlobKey()` | Key in response envelope; `LargeBlobStorage` reads/writes shared array | Extension plus largeBlobs option and discoverable credential |
| minPinLength | `.WithMinPinLength()` | Reports existing code-point minimum during creation, only to authorized RP IDs | Extension plus configured disclosure RP list |
| thirdPartyPayment | `.WithThirdPartyPayment()` | Marks a credential for third-party payment at creation; `TryGetThirdPartyPayment` reads the assertion Boolean | Advertised extension; the builder does not check |
| previewSign | `.WithPreviewSign(...)` | Generated-key signing in experimental vendor draft | Advertised previewSign and algorithm support |

`previewSign` follows the experimental [Yubico sign-extension draft v4](https://yubicolabs.github.io/webauthn-sign-extension/4/#sctn-sign-extension)
(Editor's Draft, 2025-08-26), not CTAP v4 or an adopted W3C signing standard. CTAP overloads take
`PreviewSignRegistrationInput` or `PreviewSignSigningParams`; `PreviewSignAuthenticationInput` is a
WebAuthn-layer type. Generic `tbs` and optional `additionalArgs` are encoded unchanged; callers must
provide algorithm-appropriate TBS/prehashing and a CBOR COSE_Sign_Args map when required. Inner attestation
is parsed, not trust-verified. **WARNING -- EXPERIMENTAL --** Public ARKG conveniences are not ready for
production and must not be treated as production cryptographic guidance. Convert typed arguments with
`CoseSignArgs.ToAdditionalArgs()`. The seed algorithm placeholder -65700 and BL=-1/KEM=-2
labels agree with ARKG Internet-Draft -10, as does the example's derived ESP256=-9. The SDK's outer kty=2
and byte-string-wrapped nested maps differ from the draft's kty=-65537/direct maps; the SDK also requires
an integer derived algorithm where the draft permits an optional int/text value. This partial agreement
is not full-profile conformance; the draft's stated expiry is 2026-08-31. Signing and derived-key
identifiers remain distinct; the convenience verifier handles raw
messages with P-256/SHA-256 and strict DER signatures, not arbitrary generic TBS algorithms.

Read the generated key with `PreviewSignGeneratedKey.TryFromMakeCredentialResponse`. The result carries
the outer signing algorithm, the inner handle and decoded public key, and the draft's text-keyed attestation
encoding. Match `ArkgP256GeneratedKey` before calling `DerivePublicKey`; its `DerivedKeyAlgorithm` comes
from the seed key, not the outer response. Other key types use the generic result without derivation.
Read a returned assertion signature with `ExtensionOutput.TryGetPreviewSign`. The input types write directly
into `ExtensionBuilder`'s writer; the internal registration parser and signature decoder reuse
`CtapResponseParser.ReadIntKeyMap` and share the wire decoding with WebAuthn.

#### Example Usage

```csharp
// Builder fragment: ReadOnlyMemory<byte> blobData and the hmac-secret inputs below are caller-supplied.
// Build extensions for MakeCredential
var extensions = new ExtensionBuilder()
    .WithCredProtect(CredProtectPolicy.UserVerificationRequired)
    .WithCredBlob(blobData)
    .Build();

var options = new MakeCredentialOptions
{
    Extensions = extensions,
    ResidentKey = true
};

// For GetAssertion: encrypted salts under the shared secret from key agreement
// protocol/sharedSecret/keyAgreement and 32-byte salt1/salt2 belong to the caller.
var assertionExtensions = new ExtensionBuilder()
    .WithHmacSecret(protocol, sharedSecret, keyAgreement, salt1, salt2)
    .Build();
```

Keep borrowed extension inputs unchanged through encoding/transmission and clear caller-owned secrets.
For sensitive/PII credBlob content the RP must request level-3 credProtect with enforcement; the current
builder does not enforce that policy, so this composition alone is not a safe sensitive-storage recipe.
Use nonsensitive demo blobData unless support/policy prevention is independently handled.

#### hmac-secret vs WebAuthn PRF

`hmac-secret` is the CTAP2 extension (2.1 §12.5; 2.3 §12.7) and lives here. Its credential-scoped random
secrets have separate verified/unverified variants; repeatability depends on credential, salt and UV
mode, not on the PIN/biometric value. Salt authentication under the shared secret differs from command
token authentication over clientDataHash. WebAuthn's `prf` extension (L3 §10.1.4) is a
*client* extension built on top of it: the WebAuthn package hashes the relying party's inputs into salts
(`SHA-256("WebAuthn PRF" || 0x00 || input)`), performs key agreement, encrypts and authenticates the salts
with `WithHmacSecret(...)`, and decrypts the result. There is no `"prf"` key on the CTAP wire, so this
package has no PRF types; see `Yubico.YubiKit.WebAuthn.Extensions.Inputs.PrfInput` and
docs/architecture/webauthn-extension-processing.md ("Where code belongs").

The WebAuthn adapter requires verified PRF when supported evaluation actually applies: at authentication
it resolves the selected credential's entry or fallback `eval` before the PRF-specific UV override and
key agreement. It never publishes an unverified PRF result. Independent ceremony UV policy still applies.
For large blobs, the SDK uses largeBlobKey/storage rather than the standard direct largeBlob extension.
`ExtensionOutput.TryGetLargeBlobSupport` reads only a legacy registration boolean, never a storage write or key.
The direct route does define makeCredential support input; its absence here is an SDK-route limitation,
not a claim that CTAP forbids it or that every current YubiKey lacks it.

### Credential Management

```csharp
// With live session/protocol, authorized borrowed pinToken, returned RP hash and descriptor credentialId.
using var credMgmt = new CredentialManagement(session, protocol, pinToken);

// Get credential metadata
var metadata = await credMgmt.GetCredentialsMetadataAsync();

// Enumerate RPs. ReportedTotal is copied from the first response and can be null.
var rpResult = await credMgmt.EnumerateRelyingPartiesAsync();
var rps = rpResult.RelyingParties;

// Enumerate credentials for an RP
using var credentialResult = await credMgmt.EnumerateCredentialsAsync(rpIdHash);
var creds = credentialResult.Credentials;

// Delete credential
await credMgmt.DeleteCredentialAsync(credentialId);
```

Credential-management enumeration results own read-only collection storage. A
`CredentialEnumerationResult` also owns its `StoredCredentialInfo` entries and must be disposed after their
raw or secret-bearing views are no longer needed. `StoredCredentialInfo.Decode` borrows its input and returns
an independently disposable owner for direct decoder callers. The reported total is not recomputed from the
collection count. `ClientPin.GetPinRetriesAsync` and `GetUvRetriesAsync` return the property-based
`PinRetryStatus` and `UserVerificationRetryStatus` models; their response parsers retain the existing protocol
behavior.

Use the returned 32-byte RP hash unchanged: RP display text can be truncated. Enumeration eagerly sends
an authenticated begin, then `total - 1` subcommand-only next calls. A successful begin must report 1–65535 entries (SDK limit);
`NoCredentials` on begin is the empty result. RP enumeration also returns an empty result (`ReportedTotal` 0) for a
successful begin with totalRPs 0, which firmware 5.4.3 sends on 0x41 with no stored credentials; credential
enumeration keeps rejecting a zero total because both specs require `NoCredentials` there. Do not interleave other device operations. A continuation failure throws rather than
returning partial results. `CredentialManagement.Dispose` rejects subsequent operations but neither
owns nor clears the borrowed token, and does not end device authorization. Config/bio/storage
helpers also borrow these dependencies. `SetAlwaysUvAsync` reads current state before sending a toggle;
after an uncertain outcome, repeat with the same desired state. `SetMinPinLengthAsync` can omit the
length, send an empty RP list or send explicit false. An empty list is not a revocation request:
CTAP updates the stored recipient list only for an array containing at least one string.

`CredentialManagement(..., usePreviewCommand: true)` changes only the command byte (0x41 instead of 0x0A);
subcommands, CBOR and the `subCommand || params` auth transcript are identical, and unit tests pin both
forms. The prototype defines subcommands 0x01-0x06 only, so `UpdateUserInformationAsync` throws
`NotSupportedException` before sending. The caller chooses the mode from GetInfo; the helper never probes.

Standard bio requests authenticate modality, subcommand and the exact encoded parameter map when present.
The opt-in prototype command retains its previous wire profile; it is not a fallback.
Do not claim interoperable enrollment from fake fixtures or sensor metadata. Retain the template ID from
`EnrollmentBeginResult` for continuation; `EnrollmentSampleResult` contains feedback without an ID.
`IsComplete` means that the authenticator reports zero remaining samples. .NET cancellation does not
automatically send enrollment cancel. Blob updates
are shared-array read-modify-write operations without whole-sequence conflict protection or rollback.
The SDK requires protocol/token authorization for writes, stricter than CTAP's conditional rule. The
SDK enforces a symmetric 1 MiB plaintext cap and bounds the serialized array by the device limit (when
present), 16 MiB, and the capacity of 32768 reads including the terminating short/empty fragment.
A bad array hash is treated as empty; malformed CBOR behind a valid hash throws.

### User-presence notifications

Supply `SessionCreationOptions.UserPresencePrompt` when creating a `Ctap2Session` to receive touch
notifications. On HID, `FidoHidProtocol` requests the operation's shared notification handle with
`DeviceWaiting` when CTAPHID keep-alive status `0x02` is first observed. `HidBackend` owns terminal
resolution after the response is fully drained and the CTAP status is known. SmartCard has no
equivalent in-flight signal, so `SmartCardBackend` owns both the policy request and resolution;
MakeCredential and GetAssertion emit `PolicyRequires` immediately before the APDU unless their
effective `UserPresence` option is `false`. Their scope is the RP ID.
Successful response ownership transfers only after terminal resolution succeeds. The backends clear
their untransferred response view after resolution on failure, including secret-derived extension
output. Cleanup runs even when notification resolution fails. A callback or logger failure does not
replace a primary exchange error; secondary failures are recorded in its exception data.
APDU failures before a backend receives a response and independent report/APDU/decoded copies also
remain outside that view's cleanup scope.

Resolution uses an uncancelled token and can delay return after cancellation; a failed request callback
disables resolution. Completed describes CTAP status before decoding, not an entire WebAuthn ceremony
or RP acceptance. The built-in Windows FIDO HID owner requests cancellation of dispatched report I/O
via `CancelIoEx` and waits for native completion and request retirement. Native success can win.
Keep this report-level cancellation separate from CTAPHID keep-alive cancellation. Neither cancellation
nor async disposal imposes a completion deadline. Dispose and reopen after uncertain framing, transport
or teardown state.

Selection and Reset carry null-scope context for an authoritative HID keep-alive, but do not predict
touch on SmartCard. Once typed Reset observes a successful status, it rebuilds the protocol, reselects
on SmartCard, refreshes GetInfo-derived limits and reestablishes any configured SCP channel on the same
session. FIDO reset does not reset Security Domain keys; keep caller-owned SCP parameters alive through
reset. A refresh failure ends the session without undoing the reset. Generic `SendCborRequestAsync`
calls do not infer touch semantics or run typed reset recovery. Bio enrollment
and other helpers that currently route through that generic API remain silent until their individual
user-presence behavior is modeled explicitly.

## CBOR Encoding Pattern

Use `CtapRequestBuilder` for all CTAP commands:

```csharp
var request = CtapRequestBuilder.Create(CtapCommand.ClientPin)
    .WithInt(1, protocol.Version)
    .WithInt(2, ClientPinSubCommand.GetRetries)
    .Build();

var response = await session.SendCborRequestAsync(request);
```

Key rules:
- Parameters are **integer keys** (not strings) for CTAP
- Use **Ctap2Canonical** conformance mode (map keys sorted by encoded type/length/bytes, not numeric or alphabetical order; the current writer sorts at map completion)
- Build request returns command byte + CBOR payload
- Use `.WithValue(key, writer => ...)` for complex values or sensitive byte spans that should be written directly instead of copied through `.WithBytes(...)`
- Keep operation-level request builders as pure encoding helpers; do not introduce operation-specific CTAP command classes
- Builders are single-use, including after a failed Build. WithBytes and WithEncodedValue copies are
  cleared when replaced, built or disposed; dispose a builder if abandoning it. WithValue callbacks
  borrow their inputs until Build returns. Clear caller-owned encoded request arrays after the awaited send.
  The session enforces GetInfo maxMsgSize (1024 bytes if absent) on typed and raw sends, including
  the command byte. Canonical encoding alone does not enforce command schema, CTAP depth or full input exhaustion.

## Forward compatibility and escape hatches

Valid authenticator response data that is not yet modeled must remain usable without relaxing malformed or security-critical data checks. The CTAP2 and WebAuthn response escape hatches are:

- `RawData` on response owners such as `AuthenticatorInfo`, credential metadata, relying-party information, `StoredCredentialInfo`, `FingerprintSensorInfo`, and `EnrollmentSampleResult` preserves the complete response envelope. Dispose `StoredCredentialInfo` directly, or its owning `CredentialEnumerationResult`, because its envelope can contain secret fields.
- `AttestedCredentialData.CredentialPublicKey`, with `CoseOtherKey.RawCbor` when an unmodeled key type is not claimed by a modeled algorithm. COSE keys must still report an algorithm.
- AuthenticatorData raw extension bytes and `WebAuthnAuthenticatorData.ParsedExtensions` expose encoded
  extension data. Both `ExtensionOutput.Decode` overloads preserve exact encoded values as borrowed
  slices; keep the input unchanged while using those views.
- `ICtap2Session.SendCborRequestAsync` for explicitly constructed raw CTAP CBOR requests and responses.

PIN/UV key agreement is a separate security-critical boundary: do not relax required P-256 key type,
curve, coordinates or protocol structure for forward compatibility. The helper requires all three
peer labels and validates coordinate widths before point import. Unknown response
fields must not be blindly copied into requests. Credential/GetInfo decoders also have known required-
field/envelope-validation gaps; preserve valid unknown data without promising universal malformed rejection.

Add `RawData` to models that own a complete, non-secret authenticator response. For credential creation and
assertion, result buffers are caller-owned writable memory; signed extensions alias the raw authenticator data.
The session clears its typed-response input after parsing; public decoders don't clear borrowed input. No
complete credential response envelope is exposed. `StoredCredentialInfo` owns one private complete
response clone; `LargeBlobKey` is a view into it, and disposal clears that clone, including unknown fields.
The public decoder never clears its borrowed input, and the session's read-only response contract is unchanged,
so this is not an end-to-end cleanup guarantee. Do not duplicate the same buffer on nested entities.
Use `RawCbor` only for an encoded nested CBOR structure, such as an attestation statement or unsupported COSE key; it may be a slice of its parent buffer rather than a separately owned copy.

## Security Requirements

### Memory Handling

This synchronous fragment illustrates cleanup of a caller-owned PIN and its derived hash, not the
complete ClientPin protocol. Small synchronous buffers use stack allocation; bytes crossing an await
need Memory/owned storage instead. Never log the PIN, hash, tokens or secret-derived extension output.

```csharp
// With byte[] pinBytes supplied by the caller, in a synchronous method.
Span<byte> pinHash = stackalloc byte[32];
try
{
    SHA256.HashData(pinBytes, pinHash);
}
finally
{
    CryptographicOperations.ZeroMemory(pinHash);
    CryptographicOperations.ZeroMemory(pinBytes);
}
```

### Protocol Disposal

```csharp
using var protocol = new PinUvAuthProtocolV2();
// Dispose() only marks the instance disposed; it holds no key material to release.
```

The ephemeral ECDH key pair lives entirely inside a single `Encapsulate` call:
`PinUvAuthHelpers.PerformEcdhKeyAgreement` creates it with `using var ecdh = ...`; after the helper
returns, `Encapsulate` zeroes raw `z` in its `finally`. The helper allocates its public map before deriving
the secret; this does not guarantee clearing of provider-internal copies. `Encapsulate` hands the derived shared secret
to the caller, who owns it — `ClientPin` zeroes it in its own `finally`. Still use `using` on the
protocol so its crypto methods reject disposed-instance use; Version/AuthenticationTagLength remain readable.

## Test Patterns

### Unit Tests (No Hardware)

`Ctap2SessionLinuxCrossLayerTests` complements the macOS HID cross-layer suite using actual Linux
interfaces/slots, `YubiKeyDevice` and production native owners with report/readiness fakes underneath.
It pins held creation/GetInfo, a multi-report MakeCredential request followed by exactly one CANCEL,
terminal presence only after response drain, correlated GetInfo reuse, borrowed idle sessions, and
owned pending-exchange disposal with claim retention through true quiescence. It does not fake
`IFidoHidConnection`, operate a device, or attest native Linux/AOT behavior. See
[L6a managed evidence](../../docs/research/linux-managed-acceptance.md).

```csharp
[Fact]
public void AuthenticatorInfo_Decode_ParsesVersions()
{
    var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
    writer.WriteStartMap(2);
    writer.WriteInt32(1);
    writer.WriteStartArray(1);
    writer.WriteTextString("FIDO_2_0");
    writer.WriteEndArray();
    writer.WriteInt32(3);
    writer.WriteByteString(new byte[16]);
    writer.WriteEndMap();
    byte[] cborData = writer.Encode();
    
    // Act
    var info = AuthenticatorInfo.Decode(cborData);
    
    // Assert
    Assert.Contains("FIDO_2_0", info.Versions);
}
```

### CBOR Test Mock Patterns

When testing classes that send CBOR commands via `ICtap2Session`:

The following complete method belongs in the CTAP UnitTests project with xUnit v3, NSubstitute,
System.Formats.Cbor and PIN namespaces imported. It checks a real helper request, not biometric or
cryptographic interoperability. Mock `ICtap2Session`, not the sealed `Ctap2Session`.

```csharp
[Fact]
public async Task PinRetries_EncodesProtocolAndSubcommand()
{
    var session = Substitute.For<ICtap2Session>();
    ReadOnlyMemory<byte> mockResponse = new byte[] { 0xA1, 0x03, 0x08 }; // {pinRetries: 8}
    ReadOnlyMemory<byte> capturedRequest = default;
    session.SendCborRequestAsync(
        Arg.Do<ReadOnlyMemory<byte>>(value => capturedRequest = value),
        Arg.Any<CancellationToken>()).Returns(mockResponse);
    using var protocol = new PinUvAuthProtocolV2();
    using var clientPin = new ClientPin(session, protocol);

    var retries = await clientPin.GetPinRetriesAsync(TestContext.Current.CancellationToken);

    Assert.Equal(8, retries.RetriesRemaining);
    Assert.Equal(CtapCommand.ClientPin, capturedRequest.Span[0]);
    var reader = new CborReader(capturedRequest.Slice(1), CborConformanceMode.Ctap2Canonical);
    Assert.Equal(2, reader.ReadStartMap());
    Assert.Equal(1, reader.ReadInt32());
    Assert.Equal(protocol.Version, reader.ReadInt32());
    Assert.Equal(2, reader.ReadInt32());
    Assert.Equal(ClientPinSubCommand.GetRetries, reader.ReadInt32());
    reader.ReadEndMap();
}
```

**Common gotcha:** Tests may fail if they parse `capturedRequest` directly without skipping the command byte prefix.

### Hardware Integration Tests

Tests requiring user presence must be marked and excluded from unattended runs:

Use the xUnit v2 IntegrationTests project with Tests.Shared, its Infrastructure namespace and Core
Devices/Sessions namespaces imported. This direct-session example has no PIN-normalizing helper setup:

```csharp
[SkippableTheory]
[WithYubiKey(ConnectionType = ConnectionType.HidFido)]
public async Task GetInfoAsync_Returns_Aaguid(YubiKeyTestState state)
{
    await using var session = await state.Device.CreateCtap2SessionAsync(
        new SessionCreationOptions { PreferredConnectionType = ConnectionType.HidFido });
    var info = await session.GetInfoAsync();
    Assert.Equal(16, info.Aaguid.Length);
}
```

For a meaningful marked creation example, use [tests/CLAUDE.md](tests/CLAUDE.md#user-interaction-and-coordination-lanes).
Keep its actual setup, arguments, assertion and cleanup in the real test-project context. Most existing
`WithCtap2SessionAsync` calls default to PIN normalization before the callback; even a final GetInfo can
therefore set/change a PIN or consume a retry. Smoke filters do not make those paths read-only. Preserve
the existing module human-coordination policy; GetInfo itself needs no new approval gate.

From the repository root, the first command selects units only; the second includes unit/integration
projects then filters to integration smoke. The latter still requires inspecting actual setup for PIN/
state work under the existing coordination policy; it is not an unattended safety guarantee.
```bash
dotnet toolchain.cs -- test --project Ctap2
dotnet toolchain.cs -- test --integration --project Ctap2 --smoke --filter "FullyQualifiedName~Yubico.YubiKit.Ctap2.IntegrationTests"
```

## Feature Flags

The following schematic declarations summarize actual `Ctap2Session` firmware metadata, not a new class
to paste into the library. They do not check model hardware, advertised command/extension or permission:

```csharp
public sealed class Ctap2Session : ApplicationSession, ICtap2Session
{
    public static class Features
    {
        public static Feature Fido2 { get; } = new("FIDO2", 5, 0, 0);
        public static Feature BioEnrollment { get; } = new("Bio Enrollment", 5, 2, 0);
        public static Feature CredentialManagement { get; } = new("Credential Management", 5, 2, 0);
        public static Feature HmacSecretMc { get; } = new("hmac-secret-mc", 5, 4, 0);
        public static Feature AuthenticatorConfig { get; } = new("Authenticator Config", 5, 4, 0);
        public static Feature CredBlob { get; } = new("credBlob", 5, 5, 0);
        public static Feature EncIdentifier { get; } = new("Encrypted Identifier", 5, 7, 0);
    }
}
```

Inside the session, refer to a gate as `Features.Name`; elsewhere use `Ctap2Session.Features.Name`. The
USB SmartCard gate (`FeatureFido2UsbSmartCard`, 5.8.0) is a private transport check and stays outside
`Features`.

With a `FirmwareVersion firmwareVersion`, a threshold comparison can rule out known older firmware.
Major-zero sentinel/default metadata passes `IsSupportedByFirmware`; this is not qualified feature support:
```csharp
if (!Ctap2Session.Features.BioEnrollment.IsSupportedByFirmware(firmwareVersion))
{
    throw new NotSupportedException("Bio enrollment requires firmware 5.2+");
}
```

## Common Pitfalls

1. **CBOR Key Order**: CTAP2 canonical keys sort by encoded type/length/bytes, not numeric value.
   Use `CborConformanceMode.Ctap2Canonical`; the current writer sorts completed maps automatically.

2. **PIN Padding**: ClientPin normalizes a new UTF-8 PIN to NFC, validates code-point and byte limits,
   and right-zero-pads to 64 bytes before encryption. Non-ASCII requires a working normalization backend;
   device-specific PIN policy still applies. AES uses no padding, not PKCS#7.

3. **Protocol Reuse**: PIN/UV auth protocols are stateless with respect to the authenticator; token requests perform key agreement internally. Dispose the protocol when done.

4. **User Presence**: Configure `SessionCreationOptions.UserPresencePrompt` for SDK notifications; do not infer touch from generic CBOR traffic. Hardware tests that actually require touch must still use the `RequiresUserPresence` trait.

5. **Extension Order**: Canonical output uses encoded-key order, not numeric/alphabetical insertion;
   the current Ctap2Canonical writer sorts completed maps. Do not infer broken update-user wire from insertion order.

## References

### Shared key metadata

Active `CoseKey` models carry kty as Core `Cryptography.Cose.CoseKeyType` and crv as `CoseEcCurve`. Decode casts
the wire integer, so values the enums do not name survive decode and encode; `CoseUnknownValueRoundTripTests`
pins this. Use CTAP2's open `CoseAlgorithm` for every algorithm in the public API, including
`PublicKeyCredentialParameters`; Core has no COSE algorithm type. Do not cast Core concrete `KeyType`
values to wire IDs. `CryptographicDefinitions.Keys` exposes optional `Core.Cryptography.Cose.CoseKeyInfo`
with kty/crv and no intrinsic algorithm. `Algorithms.FindForKey` is structural applicability, not CTAP2
capability or a default. Never force decoded keys through the finite Core registry. Preserve unknown numeric
kty/crv/alg and opaque bytes, and strict PIN/UV P-256/-25 checks. At the PIN/UV boundary the COSE key stays a
public, deliberately untyped `int`-keyed dictionary: `IPinUvAuthProtocol.Encapsulate`, the
`ExtensionBuilder.WithHmacSecret` and `WithHmacSecretMakeCredential` overloads that take a key agreement, and
`HmacSecretInput.KeyAgreement`. See [Core catalog](../Core/README.md#cryptographic-metadata).

- [CTAP 2.1 Specification](https://fidoalliance.org/specs/fido-v2.1-ps-20210615/fido-client-to-authenticator-protocol-v2.1-ps-errata-20220621.html)
- [WebAuthn Level 2](https://www.w3.org/TR/webauthn-2/)
- [COSE Key Registry](https://www.iana.org/assignments/cose/cose.xhtml)
