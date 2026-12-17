# CLAUDE.md - YubiHSM Auth Module

This file provides Claude-specific guidance for working with the YubiHSM Auth module. For overall repo conventions, see the repository root [CLAUDE.md](../../CLAUDE.md).

## Module Context

The YubiHSM Auth module manages the **YubiHSM Auth applet** on a YubiKey. It enrolls credentials and
calculates session keys used to authenticate to a YubiHSM 2. The application owns matching HSM object
enrollment, connector communication and handshake completion. LIST and retry reads return public metadata;
enrollment and calculation paths handle management keys, credential passwords and cryptographic material.

**Key characteristics:**
1. **SmartCard-only** — No HID or OTP transport; `HsmAuthBackend` owns applet select/send mechanics over `ISmartCardProtocol`
2. **Applet-owned backend** — Session code keeps APDU construction, retry extraction, and sensitive-buffer lifecycle; backend remains a thin SmartCard transport wrapper
3. **Two credential types** — Symmetric (AES-128, all firmware) and Asymmetric (EC P256, firmware 5.6.0+)
4. **Owned-buffer cleanup** — Session methods clear encoded requests and derived keys in `finally`; `CredentialPassword` and `SessionKeys` clear their owned arrays on disposal. Caller-owned inputs and additional copies have separate lifetimes.
5. **User presence** — Session-key calculations retain the caller-owned `SessionCreationOptions.UserPresencePrompt` for notifications around CALCULATE.

**Key Files:**
- [`HsmAuthSession.cs`](src/HsmAuthSession.cs) - Main session class (all APDU operations)
- [`HsmAuthBackend.cs`](src/Backend/HsmAuthBackend.cs) - SmartCard select/send backend for the YubiHSM Auth applet
- [`IHsmAuthSession.cs`](src/IHsmAuthSession.cs) - Public interface contract
- [`SessionKeys.cs`](src/SessionKeys.cs) - Disposable session key container (S-ENC, S-MAC, S-RMAC)
- [`HsmAuthAlgorithm.cs`](src/HsmAuthAlgorithm.cs) - Algorithm enum with C# 14 extension properties
- [`HsmAuthCredential.cs`](src/HsmAuthCredential.cs) - Credential record (from LIST response)
- [`IYubiKeyExtensions.cs`](src/IYubiKeyExtensions.cs) - `IYubiKey` convenience methods

## Firmware Feature Gates

Asymmetric, challenge and password-change operations use feature gates; base operations rely on successful
applet selection. An explicit override wins, else cached device firmware if available, else the applet version
from SELECT. Major-zero, a present non-final qualifier, or missing/malformed version metadata admit applet
and SCP version gates optimistically. A missing qualifier is not evidence that a known version is non-final.
The protocol uses the known numeric version for framing, or the 5.4.3 applet floor when it is unknown.
This feature policy does not prove availability. A failed or cancelled required SELECT still propagates.
A confirmed reset retires
the old protocol and clears ready/auth state. The same session reselects over a fresh protocol and reauthenticates
with the caller's retained SCP parameters, if supplied. A refresh failure ends the session without masking
the primary exception; completing RESET alone does not establish a new channel.
No PC/SC transaction is created by this protocol path. Inherited IsAuthenticated records SCP setup,
not applet management/password authority, live channel health or external HSM authentication.

| Feature | Version | Methods |
|---------|---------|---------|
| `HsmAuthSession.Features.HsmAuth` | 5.4.3 | Base applet support |
| `HsmAuthSession.Features.Asymmetric` | 5.6.0 | `PutCredentialAsymmetricAsync`, `GenerateCredentialAsymmetricAsync`, `CalculateSessionKeysAsymmetricAsync`, `GetPublicKeyAsync` |
| `HsmAuthSession.Features.GetChallenge` | 5.6.0 | `GetChallengeAsync` |
| `HsmAuthSession.Features.GetChallengeWithPassword` | 5.7.1 | `GetChallengeAsync` with credential password |
| `HsmAuthSession.Features.PasswordChange` | 5.8.0 | `ChangeCredentialPasswordAsync`, `ChangeCredentialPasswordAdminAsync` |

## Wire Protocol

All communication uses ISO 7816-4 APDUs with CLA=0x00.

**Instruction Set:**

| INS | Name | P1 | P2 | Description |
|-----|------|----|----|-------------|
| 0x01 | PUT | 0 | 0 | Store credential (symmetric or asymmetric) |
| 0x02 | DELETE | 0 | 0 | Delete credential |
| 0x03 | CALCULATE | 0 | 0 | Calculate session keys |
| 0x04 | GET_CHALLENGE | 0 | 0 | Get host challenge / EPK-OCE |
| 0x05 | LIST | 0 | 0 | List credentials |
| 0x06 | RESET | 0xDE | 0xAD | Factory reset |
| 0x07 | GET_VERSION | 0 | 0 | Protocol instruction; this SDK resolves version from SELECT instead |
| 0x08 | PUT_MANAGEMENT_KEY | 0 | 0 | Change management key |
| 0x09 | GET_MANAGEMENT_KEY_RETRIES | 0 | 0 | Get retry counter |
| 0x0A | GET_PUBLIC_KEY | 0 | 0 | Get EC public key |
| 0x0B | CHANGE_CREDENTIAL_PASSWORD | 0/1 | 0 | Change password (P1=0 user, P1=1 admin) |

**TLV Tags:** 0x71 (Label), 0x72 (LabelList), 0x73 (CredentialPassword), 0x74 (Algorithm), 0x75 (KeyEnc), 0x76 (KeyMac), 0x77 (Context), 0x78 (Response/CardCryptogram), 0x79 (Version), 0x7A (Touch), 0x7B (ManagementKey), 0x7C (PublicKey), 0x7D (PrivateKey).

## Security Patterns

### Credential Password Handling

The caller supplies a `CredentialPassword` via `FromUtf8` (at most 16 encoded bytes, padded) or `FromRaw`
(exactly 16 bytes). Both copy the input and neither modifies it. The caller owns the source and holder,
keeps the holder alive through the operation, then disposes it and clears the separate source. The SDK
borrows the holder and clears its encoded request buffers. The PBKDF2 derivation password remains a
separate borrowed UTF-8 byte buffer.
- Never log password values — log operation metadata only.

Keep acquisition and all later failures inside the caller's clearing scope. The README's typed enrollment
sketch borrows management/password inputs while owning the generated K-ENC/K-MAC buffer. Its provisioning
callback completes matching HSM enrollment and recovery storage before that buffer is cleared.

`label` is public LIST metadata and stays `string`.

### Management Key Verification
- Failed management key attempts return SW 0x63Cx (x = remaining retries)
- `ThrowOnManagementKeyFailure()` extracts retry count and throws `HsmAuthAuthenticationException`, an `ApduException`
- Always call with `throwOnError: false` to allow retry extraction
- Enrollment, DELETE, management-key/password changes and CALCULATE use the retry helper.
  GET_CHALLENGE uses ordinary backend error handling, including when a password is transmitted.
- Yubico's descriptive applet overview says successful authentication before exhaustion restores the
  corresponding counter to eight. Exhausted credential retries delete that credential; exhausted
  management retries block management operations until destructive applet reset.

### Session Keys Lifecycle
Keep the returned `SessionKeys` in a `using` scope through the host's HSM task. `Parse` copies three
16-byte slices into owned arrays. Disposal clears those arrays, including storage viewed by existing spans,
and rejects later property access. The Parse input and any additional caller/connector copies require
separate clearing. Calculation returns key material; the HSM library completes host authentication.
The calculation helper's final-response cleanup reaches the actual raw owner, including status bytes,
after Parse/callback success or failure, using `ApduResponse.Clear()`. Earlier transport/fragment/decrypted arrays remain independent,
and retry/backend errors before that try have a different scope. Keep standalone Parse input cleanup separate.
The session passes the leading 48 CALCULATE data bytes to the strict key-region parser. It rejects
short responses with `BadResponseException`, logs only the data length for longer responses, and
clears the entire final owner including the suffix. Do not assign the extra bytes a meaning or firmware
boundary; software key extraction establishes no authenticated HSM handshake.

For symmetric and asymmetric CALCULATE operations, a listed credential with
`IsTouchRequired=true` maps to `PolicyRequires`; `false` is silent. A missing credential is also silent;
unknown touch values on a found credential and LIST failures map conservatively to `PolicyMayRequire`. Requests use
`Application="YubiHSM Auth"` and the credential label as scope, occur immediately before the
CALCULATE APDU, and are resolved once with `CancellationToken.None`. Do not report `TimedOut`
without a hardware status that confirms a touch timeout.
LIST cancellation propagates. A session without a prompt skips this notification lookup. Keep callbacks
prompt and non-reentrant. After cancellation is requested, await the operation's terminal result and
cleanup; an admitted SmartCard exchange can drain until a device response and end with an APDU failure.
Follow that outcome for recovery rather than promising native device interruption.
Await the entire public workflow before disposal or another call. LIST policy lookup and CALCULATE are
separate exchanges; parsing, callbacks and finally cleanup are outside Core's per-exchange guard. Keep
borrowed inputs/prompt resources alive through actual completion, not an outer cancelled wait.

The symmetric context is `hostChallenge[8] || hsmChallenge[8]`; the HSM challenge and optional
card cryptogram are generated by the HSM and relayed by its connector. The asymmetric context is
`epkOce[65] || epkSd[65]`. Validate exact context lengths before calculation I/O and use the actual HSM
half for a live handshake. The asymmetric static public-key input identifies the trusted HSM; GET_PUBLIC_KEY
exports the YubiKey credential's PK-OCE for enrollment. Validate both static public keys as uncompressed
on-curve P-256 points; point validation does not establish key provenance. Optional symmetric cryptogram omission skips that
applet verification step. GET_CHALLENGE response shape and asymmetric point/cryptogram validation remain
partly delegated to the integration layer/device; preserve that distinction in public contracts.

### EC Key Handling
- `PutCredentialAsymmetricAsync` borrows a P-256 `ECPrivateKey` and writes `Parameters.D` straight into the
  request writer, which clears its copy; the caller disposes the key. `ECPrivateKey.Parameters` throws
  `ObjectDisposedException` after `Dispose()`, so a disposed key fails before any APDU is sent.
  `SecurityDomainSession.PutKeyAsync(ECPrivateKey)` behaves the same way.
- `GetPublicKeyAsync` and `CalculateSessionKeysAsymmetricAsync` use `ECPublicKey`, whose construction checks
  point framing, coordinate widths and that the point is on P-256. `GetPublicKeyAsync` maps a rejected response
  point to `BadResponseException`; an off-curve HSM key fails when the caller creates the `ECPublicKey`.
- `GenerateCredentialAsymmetricAsync` generates on-device — private key never leaves the YubiKey

## PBKDF2 Key Derivation

`PutCredentialDerivedAsync` derives symmetric keys from a password:
- Algorithm: PBKDF2-HMAC-SHA256
- Salt: `"Yubico"` (UTF-8)
- Iterations: 10,000
- Output: 32 bytes → K-ENC[0..16], K-MAC[16..32]
- Derived key buffer zeroed in `finally`
- `DeriveKeys(ReadOnlyMemory<byte>)` passes the password span to PBKDF2 without an explicit helper-owned
  input copy. The caller clears the input. `Pbkdf2DerivationTests` checks fixed ASCII and UTF-8 vectors
  independently calculated by Python's `hashlib.pbkdf2_hmac`, with the expressions recorded alongside the vectors.

## Test Infrastructure

### Unit Tests
Located in `tests/Yubico.YubiKit.YubiHsm.UnitTests/`. Pure helpers and recording-connection tests run without hardware:

- `SessionKeysTests` — Parse/dispose/zeroing behavior
- `CredentialPasswordTests` — UTF-8 encoding, padding, validation
- `LabelValidationTests` — Label length and encoding constraints
- `RetryExtractionTests` — Status word 0x63Cx parsing
- `HsmAuthCredentialTests` — Label ordering and all-property record equality
- `Pbkdf2DerivationTests` — Derivation parameters, split shape and repeatability
- `HsmAuthSessionByteLevelTests` — Headers, selected TLV bytes/order, context and EC key guards, GET PUBLIC KEY parsing, management-key retry response lengths and reset override policy
- `HsmAuthCommandBytesTests` — Complete command data for every TLV command, clearing of secret-carrying commands, LIST and SELECT-version parsing
- `HsmAuthAuthenticationExceptionTests` — Typed retry translation for nine operation paths, excluding GET_CHALLENGE
- `TouchNotificationTests` — Recording-prompt policy mapping, request/resolution lifecycle, and no-hardware CALCULATE ordering

### Integration Tests
Located in `tests/Yubico.YubiKit.YubiHsm.IntegrationTests/`. Require a physical YubiKey with firmware 5.4.3+.
Read each assertion for its scope: symmetric calculation checks key lengths, derived enrollment checks
algorithm metadata, and the two touch-tagged cases check stored policy only. The asymmetric dummy flow
contains several invalid handshake inputs and checks an exact general APDU exception with nonzero status.
These are applet tests; use a real HSM handshake to establish authenticated interoperability. The helper
resets before the body by default and disposes resources afterward; arrange explicit post-run applet
cleanup/readback when persistent credentials or a replacement management key remain.

## Maintenance constraints

The demo tool uses `ConsoleCredentialReader` for passwords and keys and prints generated long-lived/session
keys with a demo-only warning. It is not a production cleanup or provisioning template. Its calculation menu
filters to symmetric credentials and wires the shared console user-presence prompt.

Use the retry-checking send helper for operations whose public contract exposes typed retry failures.
Ordinary backend error throwing bypasses the helper's status parsing, as the current GET_CHALLENGE path
illustrates. Keep feature gates aligned with the actual operation and resolved applet policy.

Vendor manuals describe product behavior and pinned vendor encoders corroborate wire choices. Preserve
that source strength: neither establishes conformance to a versioned normative applet specification.
