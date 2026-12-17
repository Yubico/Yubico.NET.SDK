# V1 to V2 Feature/Behavior Gap Analysis (Handoff)

## Metadata

- **Generated**: 2026-07-21
- **Generated from working branch**: `yubico/fork-investigation-v2-readiness` @ `7bb8f7893aadc5c89836dffa4a2b021ca1354599`
- **v1 baseline**: `develop` @ `7a186deb97ef1484812e5da76a54843b911b4475`
- **v2 baseline**: `yubikit` @ `f807251434090393071e51b006aa3c319ce528aa` (matched `origin/yubikit` at analysis time)
- **Method**: 9 parallel read-only code-exploration agents diffed public API surface and observable behavior between the two branches, module by module. Library/package API surface only — CLI tooling and sample apps were explicitly out of scope.

## ⚠️ Caveat for whoever picks this up next

This was diffed against the `yubikit` **integration branch tip only, at the commit above**. It does **not** account for unmerged feature branches that may already close some of these gaps, including but not limited to:
`yubikit-piv`, `yubikit-oath`, `yubikit-openpgp`, `yubikit-hsmauth`, `yubikit-yubiotp`, `yubikit-transaction`, `yubikit-smartcard-improvements`, `yubikit-piv-example`, `yubikit-fido2-cli`, `yubikit-consolidation`, `yubikit-performance`, `yubikit-webauthn-puat-retry`, `yubikit-ctap-status-22-alignment`, `yubikit-ctaphid-sequence-wrap`, `yubikit-device-info-more-data-count`, `yubikit-apdu-always-append-le`, `yubikit-piv-9-byte-aid`.

**Any remediation work based on this report must re-verify each finding against the current `yubikit` tip (and any branches merged into it since) before planning or fixing it.** Treat this as a point-in-time snapshot, not current truth.

---

## Top-line: biggest risks to "v2 is better in almost every way"

Ranked roughly by blast radius. Full detail for each is in the module sections below.

| # | Gap | Module | Severity |
|---|-----|--------|----------|
| 1 | No .NET Framework/netstandard support — v2 is net10.0-only, v1 supported net472/netstandard2.0/2.1 | Cross-cutting | Blocker (for that consumer segment) |
| 2 | U2F protocol entirely removed — no register/authenticate, no `U2fSession` equivalent | FIDO2 | Major/Blocker for U2F-only consumers |
| 3 | PIV PIN-only mode gone — `PivSession.Pinonly.cs`/PIN-derived management key has no v2 equivalent | PIV | Major |
| 4 | `KeyCollector` delegate pattern removed — credential collection and retry remain mostly application-controlled. `ICredentialPrompt` is adopted by WebAuthn, while `IUserPresencePrompt` now provides shared touch notification across PIV, FIDO2/WebAuthn, OATH, OpenPGP, YubiOTP, and YubiHSM Auth. This is not PIN/PUK/password/key `KeyCollector` parity | Cross-cutting | Major |
| 5 | Legacy pre-5.0 firmware mode switching removed from public API (`SetLegacyDeviceConfiguration`) — YubiKey NEO/4 users can't reconfigure interfaces at all | Management | Major |
| 6 | Pluggable crypto primitives gone (`IAesGcmPrimitives`/`IEcdhPrimitives`/`ICmacPrimitives` extension points) | Core | Major |
| 7 | `TlvReader`/`TlvWriter` replaced by span-based public `TlvReader`/`TlvWriter` without typed helpers or `TlvObject`/`TlvObjects` | Core | Minor |
| 8 | `Base16`/`Bcd`/`ModHex` general-purpose codecs absent; Core provides a Base32 decoder | Core | Major |
| 9 | Exception hierarchy shrank (10→8 types) — `TlvException`, `SecureChannelException`, `KeyboardConnectionException` have no v2 equivalent; SecurityDomain/YubiOtp/OpenPgp/Management/YubiHsm/Oath have zero dedicated exception types | Cross-cutting | Major |
| 10 | PIV typed data objects gone (CHUID/CCC/AdminData/KeyHistory) — replaced by raw get/put-object with no parsed fields | PIV | Major |
| 11 | OATH loses `IsPasswordProtected` signal and auto-retry-on-lock behavior; exception on wrong password is now generic, not `SecurityException` | OATH | Major |
| 12 | YubiOTP still lacks NDEF read-back and some generation conveniences. Keyboard-aware static passwords and Yubico-OTP challenge-response were restored; touch notification now uses the shared `IUserPresencePrompt` | YubiOTP | Minor |
| 13 | YubiHSM Auth still lacks v1's interactive `Try*` retry loops. Typed retry reporting and touch notification were restored; touch now uses the shared `IUserPresencePrompt` rather than the removed alpha `OnTouchRequired` callback | YubiHsm | Major |
| 14 | Logging is silent by default — v1 auto-configured console logging at Error level; v2 defaults to `NullLoggerFactory` until explicitly configured | Core | Minor (but easy to miss) |
| 15 | No meta-package — v1 was 1 package, v2 is 9 with nothing bundling "all applets" | Cross-cutting | Minor |

---

## Module: Core / Discovery / Transport / Crypto Utilities

v1 locations: `Yubico.Core/src/Yubico/Core/**`, `Yubico.YubiKey/src/Yubico/YubiKey/{Pipelines,InterIndustry,DeviceExtensions,Utilities,Cryptography}/**`
v2 location: `src/Core/src/**`

- **Feature/API**: `IAesGcmPrimitives`/`IEcdhPrimitives`/`ICmacPrimitives` pluggable crypto interfaces + `CryptographyProviders.*Creator` settable factories
  **v2 status**: The RNG, SHA and AES object factories are public. Replacement affects only callers of that factory: internal `AesUtilities` uses `AesCreator`. Other SDK code uses runtime crypto directly, including CTAP PIN/UV auth protocol crypto, CTAP nonce generation, CTAP large-blob and metadata crypto, SCP random challenges and AES, and the SCP X9.63 hash. ARKG, ECDH and CMAC primitive factories are internal.
  **User impact**: Review each operation before relying on a replacement provider. V1's public primitive extension points have no direct V2 equivalent.
  **Severity**: Major | **Confidence**: High

- **Feature/API**: `TlvReader`/`TlvWriter`/`TlvObject`/`TlvObjects` sequential typed TLV parsing API
  **v2 status**: Supported with a different API — public `TlvReader` and `TlvWriter` in `Yubico.YubiKit.Core.Utilities` read elements in order (`TryRead`, `ReadValue`, `ThrowIfNotEmpty`), look them up by tag (`GetValue`, `TryGetValue`), and write elements, nested elements (`PushNested`), headers and raw bytes. `TlvReader` is a `ref struct` over `ReadOnlySpan<byte>`; `TlvWriter` is `IDisposable` and clears its buffer.
  **User impact**: Rewrite TLV code against the new types. There is no `TlvObject`/`TlvObjects`, no typed helpers (`ReadByte`, `ReadUInt16`, `ReadString`, `WriteUInt16` and so on; decode the value bytes with `BinaryPrimitives` or `Encoding`), and no `PeekTag`/`HasData` (use `TryRead`). Values are spans, so finish reading before any `await`. Dispose the writer, and keep it undisposed until a command that uses `WrittenMemory` has been sent. A tag looked up with `GetValue`/`TryGetValue` that occurs more than once throws `FormatException` unless `TlvReaderOptions.AllowDuplicateTags` is set, which gives v1 `DecodeDictionary`'s last-wins result. See [Reading and writing TLV data](../usage/tlv-processing.md).
  **Severity**: Minor (API adaptation) | **Confidence**: High

- **Feature/API**: `DisposableTlvDictionary`
  **v2 status**: Resolved — the commented-out class has been deleted; `TlvReader` lookups replace it.
  **User impact**: None.
  **Severity**: None | **Confidence**: High

- **Feature/API**: `Base16`/`Base32`/`Bcd`/`ModHex`/`ITextEncoding` standalone codec utilities
  **v2 status**: `Yubico.YubiKit.Core.Utilities.Base32` provides decoding and is used by OATH. The other general-purpose codec APIs have no direct equivalent.
  **User impact**: Use [Core's Base32 decoder](../../src/Core/README.md#decode-base32-text) for Base32 input. Choose a separate codec for Base32 encoding, ModHex, or BCD.
  **Severity**: Major | **Confidence**: High

- **Feature/API**: `Log`/`Logger` static façade with automatic `appsettings.json` discovery and default console-at-Error fallback
  **v2 status**: Behavior-changed (Degraded default) — `YubiKitLogging.LoggerFactory` defaults to `NullLoggerFactory.Instance` (silent) until explicit `Configure(...)`; no JSON auto-discovery; `CreateLogger<T>()` is internal.
  **User impact**: Apps upgrading without an explicit `YubiKitLogging.Configure(...)` call silently lose all SDK diagnostics they got "for free" in v1.
  **Severity**: Minor | **Confidence**: High

- **Feature/API**: `TlvException` (`InvalidOperationException` subclass for TLV parse errors)
  **v2 status**: Different type — `TlvReader` throws `FormatException` for malformed data, a missing or unexpected tag, a repeated tag it looks up, and leftover bytes; `TlvWriter` throws `ArgumentException` for a malformed tag. Application sessions report a malformed device response as `Yubico.YubiKit.Core.BadResponseException` and keep the `FormatException` as an inner exception.
  **User impact**: Catch `FormatException` where v1 code caught `TlvException` around its own `TlvReader` calls; catch `BadResponseException` around application session calls.
  **Severity**: Minor | **Confidence**: Medium

**Verified API parity/improvement, no gap**: device discovery/hot-plug (owned `YubiKeyMonitor.WatchAsync` for `await foreach` after awaited `YubiKeyManager.CreateMonitorAsync`, with initial replay and no third-party dependency; current lifecycle changes still require attended hardware acceptance); USB HID/CCID/NFC transports; Windows/macOS/Linux platform interop; APDU chaining (`ApduException` gains `FromResponse`/`FromStatusWord` factories); crypto key-handling types (RSA/EC/Curve25519, ASN.1, HKDF) fully ported plus new COSE/ARKG types; `SCardException`/`PlatformApiException` parity.

---

## Module: PIV

v1 location: `Yubico.YubiKey/src/Yubico/YubiKey/Piv/**`
v2 location: `src/Piv/src/**`

- **Feature/API**: PIN-only mode (PIN-protected / PIN-derived management key) — `GetPinOnlyMode()`, `TryRecoverPinOnlyMode()`, `SetPinOnlyMode()` (`PivSession.Pinonly.cs`, `PivPinOnlyMode.cs`, ~1700 lines)
  **v2 status**: Supported with a different API — `GetPinOnlyModeAsync`, `RecoverPinOnlyModeAsync`, `EnablePinProtectedModeAsync`, and `DisablePinOnlyModeAsync` support protected-mode setup, disabling, and recovery of existing protected or derived keys. Enabling legacy PIN-derived mode is intentionally unavailable.
  **User impact**: Migrate to async calls with explicit caller-owned credentials. Existing PIN-derived keys can be recovered, but new setup must use PIN-protected mode.
  **Severity**: Minor (API adaptation and legacy derived-mode setup restriction) | **Confidence**: High

- **Feature/API**: `KeyCollector` delegate pattern driving interactive PIN/PUK/management-key collection with retry/cancel semantics, used across nearly every PIV operation
  **v2 status**: Partially addressed — callers still pass PIN/PUK/management-key bytes directly with no built-in retry-loop callback. Touch notification is separate and now uses `SessionCreationOptions.UserPresencePrompt`/`IUserPresencePrompt`; the alpha-only `PivSession.OnTouchRequired` callback was removed outright.
  **User impact**: Apps must hand-roll retry loops around each async call using `InvalidPinException.RetriesRemaining`.
  **Severity**: Major | **Confidence**: High

- **Feature/API**: Typed PIV data object model — `CardholderUniqueId` (CHUID), `CardCapabilityContainer` (CCC), `AdminData`, `KeyHistory`, `PinProtectedData`, base `PivDataObject` with `Encode()`/`Decode()`/`TryDecode()`
  **v2 status**: Different shape — `DataObject.cs` holds tag constants and `DataObjectProtocol.cs` provides raw GET/PUT exchanges. Typed `DataObjects.CardholderUniqueId`, `CardCapabilityContainer`, `AdminData`, and `KeyHistory` models provide parsed field access without the V1 `PivDataObject` base-class hierarchy; PIN-protected management material is handled by session workflows rather than a public `PinProtectedData` model.
  **User impact**: Use the typed models/session accessors for their fixed provisioning shapes and raw objects for other encodings. Adapt the V1 base-class hierarchy; use session workflows for protected keys. ADMIN timestamp byte order differs from Python; coordinate cross-tool writes.
  **Severity**: Minor (API shape change) | **Confidence**: High

- **Feature/API**: MSROOTS support (`WriteMsroots`, `WriteMsrootsStream`, `ReadMsroots`, `ReadMsrootsStream`, `DeleteMsroots`) for Windows minidriver root-cert bundle storage
  **v2 status**: Missing — no trace in `src/Piv`.
  **User impact**: Integrations pushing/pulling the Windows minidriver MSROOTS object have no v2 equivalent.
  **Severity**: Minor (niche/Windows-minidriver specific) | **Confidence**: High

- **Feature/API**: PIV data object tag coverage — `IrisImages`, `BiometricGroupTemplate`, `SecureMessageSigner`, `PairingCodeReferenceData`
  **v2 status**: Missing named constants — raw numeric tags still usable via `GetObjectAsync`/`PutObjectAsync`, just no discoverable named constant.
  **Severity**: Cosmetic | **Confidence**: High

- **Feature/API**: `ReplaceAttestationKeyAndCertificate(...)`/`GetAttestationCertificate()` convenience methods for the F9 attestation key/cert
  **v2 status**: Present-but-renamed — reachable via generic `GetCertificateAsync(Slot.Attestation)`/`PutKeyAsync(Slot.Attestation, ...)`, just without dedicated named methods/docs.
  **Severity**: Cosmetic | **Confidence**: Medium

- **Feature/API**: Certificate compression default behavior
  **v2 status**: Supported with a different API — `StoreCertificateAsync` stores DER uncompressed by default (`CertificateCompression.Never`), matching v1's `ImportCertificate` default of `compress: false`. Pass `CertificateCompression.Always` where v1 passed `compress: true`. `CertificateCompression.Automatic` uses GZip only above 1856 DER bytes; that threshold is SDK policy based on a recommended PIV length, not a hard device maximum.
  **Severity**: Minor | **Confidence**: High

- **Feature/API**: Non-throwing `Try*` family — `TryVerifyPin`, `TryChangePin`, `TryChangePuk`, `TryResetPin`, `TryAuthenticateManagementKey`, `TryChangeManagementKey`, `TryReadObject<T>` with `out int? retriesRemaining`
  **v2 status**: Behavior-changed — only throwing variants exist; retry info surfaced via `InvalidPinException.RetriesRemaining` or `GetPinMetadataAsync`/`GetPukMetadataAsync`. Deliberate async/exception-first style shift, not a capability loss.
  **Severity**: Minor | **Confidence**: Medium

**Source-present surface**: key generation/import (including firmware-gated Ed25519/X25519), 20 retired slots,
Move/Delete, attestation, metadata, AES/Triple-DES management, PIN/PUK operations and biometric UV/temporary PIN.
Shared `IUserPresencePrompt` and metadata-driven private-key operations are also present. These are source/API
observations; product-profile, Bio, transport and platform qualification remain separate. See the PIV guide
for reset/F9 scope, partial PIN-only transitions, crypto formats and result ownership.

---

## Module: FIDO2 / U2F / WebAuthn

v1 locations: `Yubico.YubiKey/src/Yubico/YubiKey/Fido2/**`, `.../U2f/Commands/**`
v2 locations: `src/Fido2/src/**`, `src/WebAuthn/src/**`

- **Feature/API**: U2F/CTAP1 register+authenticate (raw U2F protocol) — `U2fSession`, `RegisterCommand`, `AuthenticateCommand`
  **v2 status**: Missing — no `U2f` folder or `U2fSession` anywhere in `yubikit`. `"fido-u2f"` only exists as a CTAP2 *attestation format string*, not the legacy wire protocol.
  **User impact**: Consumers relying on `U2fSession.Register()`/`Authenticate()` (legacy U2F-only relying parties, non-CTAP2 browsers/servers) have no migration path — the entire U2F application surface is gone.
  **Severity**: Major (Blocker for U2F-only consumers) | **Confidence**: High

- **Feature/API**: `KeyCollector` delegate for PIN/touch/UV prompts on `Fido2Session`
  **v2 status**: Split by responsibility — `FidoSession` exposes explicit async PIN/UV methods (`SetPinAsync`, `ChangePinAsync`, `GetPinUvAuthTokenUsingPinAsync/UsingUvAsync`). At the WebAuthn layer, `ICredentialPrompt` is an optional async SDK-to-application PIN prompt with a bounded retry loop and a fresh, zeroed secret for each attempt. The synchronous `ISecureCredentialReader` remains an application-initiated terminal helper.
  Touch notification uses the separate `IUserPresencePrompt` supplied through `SessionCreationOptions`. FIDO HID and therefore WebAuthn over HID report the authenticator's live `DeviceWaiting` signal; smart-card FIDO notification is policy-based. WebAuthn ceremonies remain plain awaitable methods with cancellation, not progress streams.
  There is no one-to-one `KeyCollector` analog for PIN/UV collection, but touch is no longer a gap.
  **Severity**: Minor (migration friction, not capability loss) | **Confidence**: High

- **Feature/API**: COSE named constants `Es512` (-36) and `EcdhEsHkdf256` (-25)
  **v2 status**: Resolved — `CoseAlgorithm.Es512` and `CoseAlgorithm.EcdhEsHkdf256` are named constants; `IsKnown` is true for both, and `ToString()` returns `ES512` and `ECDH-ES + HKDF-256`.
  **Severity**: None | **Confidence**: High

**Verified improvement, no gap**: full CTAP2 GetInfo/AuthenticatorInfo parity; PIN protocols 1&2; credential management; bio enrollment; config (enterprise attestation, always-UV, min PIN length); large blob; credProtect; hmac-secret; reset; HID + SmartCard/NFC/CCID transports; attestation format coverage (packed/fido-u2f/none/apple/android-key/android-safetynet/tpm, plus forward-compat `Other(string)`).

---

## Module: OATH

v1 location: `Yubico.YubiKey/src/Yubico/YubiKey/Oath/**`
v2 location: `src/Oath/src/**`

- **Feature/API**: `IsPasswordProtected` persistent flag (device has a password configured, independent of current session unlock state)
  **v2 status**: Missing — v2's only related member, `IsLocked`, becomes `false` after a successful `ValidateAsync`, so a consumer can no longer distinguish "no password" from "password already unlocked this session."
  **User impact**: Breaks "remove password" vs "device isn't protected" UI, and key-change flows that decide whether to prompt for the current password.
  **Severity**: Major | **Confidence**: High

- **Feature/API**: Automatic `KeyCollector`-driven authentication retry (auto-prompt + transparent retry on `AuthenticationRequired`)
  **v2 status**: Missing/Behavior-changed — all operations let a locked-device error surface as a raw `ApduException`; caller must know to call `ValidateAsync` first.
  **User impact**: Consumers must reimplement "catch auth-required, prompt, validate, retry" logic themselves.
  **Severity**: Major | **Confidence**: High

- **Feature/API**: Descriptive `SecurityException` + status-word-to-message mapping on wrong/locked password
  **v2 status**: Behavior-changed/Degraded — v2 throws generic `ArgumentException`/`InvalidOperationException`/`BadResponseException` with no dedicated exception type or OATH-specific status-word mapping.
  **User impact**: Callers catching `SecurityException` for "wrong password" handling get nothing meaningful in v2.
  **Severity**: Major | **Confidence**: Medium

- **Feature/API**: Firmware feature gating for touch-required and SHA-512 credentials on Put (clear client-side exception before sending APDU)
  **v2 status**: Missing — `PutCredentialAsync` sends unconditionally with no `IsSupported`/`EnsureSupports` check (unlike rename/SCP03 paths, which do check).
  **User impact**: Older YubiKeys get an opaque device-level APDU error instead of a clear client-side exception.
  **Severity**: Minor | **Confidence**: High

- **Feature/API**: Client-side credential name length validation (`MaximumNameLength = 64`, pre-flight exception)
  **v2 status**: Missing — over-length names sent straight to the device, fail with a raw device status word.
  **Severity**: Minor | **Confidence**: High

- **Feature/API**: Convenience "add/remove/calculate by parts" overloads (build a `Credential` from issuer/account/type/period without contacting the device)
  **v2 status**: Missing/renamed-with-friction — v2's public `Credential` constructor requires the exact wire-format `Id`; the ID-computing helper is `internal`. Consumers typically must call `ListCredentialsAsync` first.
  **Severity**: Minor | **Confidence**: Medium

- **Feature/API**: `AddCredential` returning the created `Credential`
  **v2 status**: Missing — `PutCredentialAsync` returns `Task`, not `Task<Credential>`; caller must re-list to get a usable object.
  **Severity**: Minor | **Confidence**: High

- **Feature/API**: "Full" (untruncated) one-call response format for calculate operations (`ResponseFormat.Full`/`Truncated`)
  **v2 status**: Missing-but-equivalent-exists — raw HMAC still obtainable via `CalculateAsync` (P2=0x00), just without the one-call formatted convenience.
  **Severity**: Cosmetic | **Confidence**: High

**Verified improvement, no gap**: CredentialType/HashAlgorithm/Period parity plus v2 lifts the 15/30/60-second period restriction; `otpauth://` URI parsing present (renamed, expanded); PBKDF2 derivation matches (1000 rounds/SHA1/16-byte) plus v2 uses `ReadOnlyMemory<byte>` password for explicit zeroing; Reset command parity; calculate-all HOTP/touch handling equivalent (cleaner `Code?` nullable expression).

---

## Module: YubiOTP

v1 location: `Yubico.YubiKey/src/Yubico/YubiKey/Otp/**`
v2 location: `src/YubiOtp/src/**`

- **Feature/API**: Static password from human-readable string with keyboard-layout translation (`SetPassword(ReadOnlyMemory<char>)`, `WithKeyboard(KeyboardLayout)`, `GeneratePassword(...)`)
  **v2 status**: String/layout construction is restored through `StaticPasswordSlotConfiguration(string, KeyboardLayout)`; generation helpers remain absent from the library. The string is immutable and cannot be cleared by disposal. The raw overload copies already translated scan codes, not UTF-8 bytes. OtpTool's static command currently passes UTF-8 bytes to that raw overload and ignores its layout option; use the public string/layout constructor instead.
  **Severity**: Minor for missing generation; sample encoding defect | **Confidence**: High

- **Feature/API**: Yubico-OTP-algorithm challenge-response (config + calculate) and TOTP-style challenge convenience (`UseYubiOtp()`, `UseTotp()`, `WithPeriod()`, `GetCode()`)
  **v2 status**: AES challenge-response is restored through `YubicoOtpChallengeResponseSlotConfiguration` and `CalculateYubicoOtpAsync`: exact 16-byte key, six-byte challenge, 16-byte encrypted Yubico ticket. Repeated challenges need not produce equal tickets; the application verifies decrypted challenge, CRC and replay policy. TOTP time/period/truncation/code conveniences remain absent; OtpTool's `--totp` does not implement them. See the [HMAC length convention](../../src/YubiOtp/README.md#calculate-an-hmac-sha1-response) before building a time-based application.
  **Severity**: Minor for remaining convenience gap | **Confidence**: High

- **Feature/API**: Touch-required notification callback during challenge-response (`UseTouchNotifier(Action)`)
  **v2 status**: Restored through `SessionCreationOptions.UserPresencePrompt`/`IUserPresencePrompt` for both calculations. OTP HID reports `DeviceWaiting` from live status; SmartCard emits `PolicyRequires` from a cached keyboard-trigger indicator, not a verified read-back of challenge-response `RequireTouch`. Unknown/non-triggered SmartCard status stays silent.
  **Severity**: Minor | **Confidence**: Medium

- **Feature/API**: Reading back a programmed NDEF tag over NFC (`ReadNdefTag()`)
  **v2 status**: Missing — v2 only exposes write/configure (`SetNdefConfigurationAsync`), no read-back/select-NDEF-file API.
  **Severity**: Minor | **Confidence**: High

- **Feature/API**: NDEF URI well-known-prefix compression and text language-code/UTF-16 configuration
  **v2 status**: URI prefix compression is present and automatic (longest case-sensitive ordinal table match). URI remainder allows 53 UTF-8 bytes; text allows 51 UTF-8 bytes with fixed English (`en`) metadata. Arbitrary language and UTF-16 options remain missing. Null sends an all-zero disable request, distinct from an empty URI/text configuration; verify on-tap effects on the target NFC-capable key. No read-back API is supplied.
  **Severity**: Minor | **Confidence**: Medium

- **Feature/API**: "Use device serial number as Yubico OTP public ID" convenience (`UseSerialNumberAsPublicId`)
  **v2 status**: Missing from the library configuration API. OtpTool and `yk` build the six-byte public ID as `FF 00` followed by the 4-byte big-endian serial, as v1 does; callers can implement that convention explicitly using raw public-ID bytes (the key emits modhex characters).
  **Severity**: Minor | **Confidence**: High

- **Feature/API**: In-builder cryptographically random key/private-ID/IMF generation helpers (`GenerateKey`, `GeneratePrivateId`)
  **v2 status**: Missing as session/config API — callers must bring their own CSPRNG.
  **Severity**: Minor | **Confidence**: Medium

- **Feature/API**: Exact-size key validation for HMAC-SHA1/Yubico OTP keys (throws on wrong length)
  **v2 status**: Restored — HMAC keys must be exactly 20 bytes and AES keys exactly 16; wrong lengths are rejected before device I/O, not silently normalized. Configuration objects copy inputs and must be disposed; callers separately clear source buffers and successful calculation output. Invalid access-code preflight still has internal temporary-buffer cleanup gaps.
  **Severity**: No key-normalization gap; cleanup limitation remains | **Confidence**: High

- **Feature/API**: HOTP initial moving factor and full keyboard scan-map programming
  **v2 status**: Present with implementation limitations. Nonzero HOTP IMF is scaled by 65,536 instead of the vendor protocol's 16; use the default zero and synchronize the verifier. `SetScanMapAsync` enforces 38 bytes versus the vendor's 45-entry map; do not truncate a map to fit. Type-level firmware checks also do not validate every selected flag or password length.
  **Severity**: Major | **Confidence**: High

- **Feature/API**: Slot flag updates and access-code retention
  **v2 status**: Updates send complete masked values, not patches. Keep intended flags in application state. Supply `currentAccessCode` to authenticate and repeat it as the new `accessCode` to retain protection; omission sends zeros where firmware allows removal. OtpTool does not preserve this protection automatically. Legacy code-change restrictions are not fully gated by the SDK.
  **Severity**: Manual migration required | **Confidence**: High

- **Feature/API**: FIPS-mode query (`QueryFipsModeCommand`)
  **v2 status**: Missing from YubiOtp session — not verified whether it moved to Management.
  **Severity**: Minor | **Confidence**: Medium (unverified relocation)

- **Feature/API**: Get-device-info/legacy-config commands issued via the OTP application (`GetDeviceInfoCommand`, `SetLegacyDeviceConfigCommand`)
  **v2 status**: Degraded/Missing at YubiOtp-session level — not verified against `src/Management`.
  **Severity**: Minor | **Confidence**: Low (unverified relocation)

**Present surfaces**: typed flags, cached config-state, and swap/delete/update operations. SmartCard and OTP HID sessions are supported, but this does not establish per-command device parity across USB CCID/NFC/HID. Use explicit OTP HID for the documented USB challenge recipe. Configured-bit/response-length tests alone do not prove keyboard output or cryptographic correctness. FIPS and legacy-command relocation above remains unverified.

---

## Module: SecurityDomain / SCP

v1 locations: `Yubico.YubiKey/src/Yubico/YubiKey/Scp/**`, `.../Scp03/**`
v2 location: `src/SecurityDomain/src/**`

Overall: **strong parity**. SCP03 and SCP11(a/b/c) authentication, static key management, EC key put/generate, certificate store operations, CA identifiers, allow-lists, GetData/StoreData, factory reset, and the "SCP session composed into an app session" pattern are all present and closely match v1 behavior.

- **Feature/API**: `Scp03KeyParameters.FromStaticKeys(StaticKeys)` convenience factory
  **v2 status**: Missing — only `Default` remains; no `FromStaticKeys`.
  **Severity**: Cosmetic | **Confidence**: High

- **Feature/API**: `StaticKeys.AreKeysSame(StaticKeys?)` equality helper
  **v2 status**: Missing — v2's `StaticKeys` has no equality/comparison method.
  **Severity**: Cosmetic | **Confidence**: High

- **Feature/API**: Public introspection of SCP key parameters used to establish a connection (`IScpYubiKeyConnection.KeyParameters`)
  **v2 status**: Missing — `PivSession` stores `_scpKeyParams` as a private field with no public accessor; `PcscProtocolScp` exposes only `GetDataEncryptor()`.
  **User impact**: Can't ask an already-open SCP-secured session "which SCP key/KID/KVN authenticated this?" for diagnostics/audit logging.
  **Severity**: Minor | **Confidence**: Medium (spot-checked PivSession only)

- **Feature/API**: Synchronous API surface (all v1 SCP methods are blocking)
  **v2 status**: Behavior-changed — v2 exposes awaitable SCP session operations (`*Async(..., CancellationToken)`), not synchronous applet facades. Mechanical migration cost, not a functional loss; this does not imply native I/O can always be interrupted by cancellation.
  **Severity**: Minor | **Confidence**: High

No genuine SCP03/SCP11 protocol, key-management, or certificate-chain regressions found.

---

## Module: YubiHSM Auth

v1 location: `Yubico.YubiKey/src/Yubico/YubiKey/YubiHsmAuth/**`
v2 location: `src/YubiHsm/src/**`

Scope confirmed identical on both branches: YubiHSM Auth *applet* operations only (credential put/delete/list, management-key ops, session-key derivation) — not full HSM connector/object management.

**Current reading of this historical section:** enrollment, deletion, management-key changes, CALCULATE
and password changes translate retry-count status words to `HsmAuthAuthenticationException`. `GetChallengeAsync`
uses general `ApduException` errors, including password failures. Retry loops belong to the application.
Initialization resolves the SELECT applet version or a caller override; `ResetAsync` reselects while
retaining that policy. The SDK exposes password change behind its 5.8.0 gate. Development-build metadata
alone provides no operation-level qualification; use the actual applet response and operation evidence.
`SessionKeys` disposal clears its owned arrays; callers clear input buffers and additional copies separately.
The entries below retain the earlier analysis and subsequent remediation history.

- **Feature/API**: Interactive `KeyCollector` + auto-retrying `Try*` overloads (`TryAddCredential`, `TryDeleteCredential`, `TryChangeManagementKey`, `TryGetAes128SessionKeys`, `TryGetEccP256SessionKeys`)
  **v2 status**: Missing — every operation in v2 is single-attempt with no retry loop.
  **Severity**: Major | **Confidence**: High

- **Feature/API**: Touch-required notification callback before/during physical touch wait
  **v2 status**: Restored through `SessionCreationOptions.UserPresencePrompt`/`IUserPresencePrompt`. Known touch-required credentials report `PolicyRequires`; an unknown touch value on a found credential or an unavailable credential list reports `PolicyMayRequire`; and a label absent from a successful list remains silent. The intermediate alpha `HsmAuthSession.OnTouchRequired` callback was removed outright with no adapter.
  **User impact**: Applications can use one prompt implementation across applets, but should debounce advisory `PolicyMayRequire` notifications.
  **Severity**: No remaining touch gap | **Confidence**: High

- **Feature/API**: Structured retry-count reporting (`out int? retriesRemaining` / typed `RetriesRemaining` property)
  **v2 status**: Behavior-changed — single-attempt operations throw `HsmAuthRetryException` with a typed `RetriesRemaining` property. Automatic retry loops remain application-owned.
  **Severity**: Minor | **Confidence**: Medium

- **Feature/API**: `ListCredentials` trailing-byte semantics (retries remaining before deletion)
  **v2 status**: Fixed and hardware-verified — the field decremented after a failed credential-password attempt and was renamed `HsmAuthCredential.RetriesRemaining` to match v1 semantics.
  **Severity**: No remaining gap | **Confidence**: High

- **Feature/API**: Explicit live application-version query (`GetApplicationVersion()`)
  **v2 status**: Missing as public method — `FirmwareVersion` exposes the session's resolved SELECT/override policy. Reset reselects the applet and retains that policy; create a new session to resolve it again.
  **Severity**: Cosmetic | **Confidence**: Medium

- **Feature/API**: Strongly-typed reusable credential value objects (`Credential`, `CredentialWithSecrets`, `Aes128CredentialWithSecrets`, `EccP256CredentialWithSecret`)
  **v2 status**: Missing — replaced by raw parameter lists on `PutCredentialSymmetricAsync`/`PutCredentialAsymmetricAsync`; no pre-constructible/reusable credential model.
  **Severity**: Cosmetic | **Confidence**: High

- **Feature/API**: Zeroable credential passwords — v1 accepted `ReadOnlyMemory<byte> credentialPassword` (`YubiHsmAuthSession.Symmetric.cs`, `Aes128CredentialWithSecrets.cs`).
  **v2 status**: **Regressed, now fixed (2026-08-31).** v2 originally shipped these as `string`, which callers cannot wipe — the only module in the SDK still doing so after the `75353fd1` Fido2/OpenPgp/Oath sweep, which missed `src/YubiHsm/` because it landed seven days earlier. Nine members now take UTF-8 `ReadOnlyMemory<byte>`, restoring v1 parity. Padding and PBKDF2 behavior are unchanged. The parameters are named plainly (`credentialPassword` and friends), with the UTF-8 and ownership contracts documented on each `<param>`.
  **Severity**: Major (while it lasted) | **Confidence**: High

**Implemented SDK additions beyond v1**: `ChangeCredentialPasswordAsync`/`ChangeCredentialPasswordAdminAsync`
(5.8.0 SDK gate), `GenerateCredentialAsymmetricAsync` (on-device EC keygen), `PutCredentialDerivedAsync`
(PBKDF2-derived symmetric credential), and disposable `SessionKeys` with owned-array clearing. These surface
additions have their documented version and ownership conditions; qualify interoperability through the
intended HSM enrollment and handshake workflow.

---

## Module: Management / Device Info

v1 location: `Yubico.YubiKey/src/Yubico/YubiKey/Management/**` + `IYubiKeyDevice.cs`
v2 location: `src/Management/src/**`

- **Feature/API**: Legacy pre-firmware-5 mode switching (`SetLegacyDeviceConfiguration`, interface byte-mapping for OTP/CCID/FIDO U2F combos)
  **v2 status**: Missing from public surface — the underlying `SetModeAsync(byte[])` exists in backend classes but `IManagementBackend` is `internal`, unreachable from `ManagementSession` consumers; no interface-code translation table anywhere in v2.
  **User impact**: YubiKey NEO / YubiKey 4 (pre-5.0 firmware) users cannot reconfigure enabled USB interfaces, legacy challenge-response timeout, touch-eject flag, or auto-eject timeout at all.
  **Severity**: Major | **Confidence**: High

- **Feature/API**: `SetTemporaryTouchThreshold(int)` (manufacturing/test-only capacitive touch threshold override)
  **v2 status**: Missing — no corresponding TLV tag (0x85) or method anywhere in v2 Management.
  **Severity**: Minor | **Confidence**: High

- **Feature/API**: Granular one-purpose config setters (`SetEnabledUsbCapabilities`, `SetEnabledNfcCapabilities`, `SetChallengeResponseTimeout`, `SetAutoEjectTimeout`, `SetDeviceFlags`, `SetIsNfcRestricted`, `LockConfiguration`/`UnlockConfiguration`)
  **v2 status**: Present-but-consolidated — collapsed into a single `SetDeviceConfigAsync(DeviceConfig, ...)` built via `DeviceConfig.Builder`. Functional coverage intact; more verbose per-call-site migration, and reboot semantics must now be explicit.
  **Severity**: Minor | **Confidence**: High

- **Feature/API**: Per-field firmware-version gating on device-config writes (e.g. NFC-restricted requires ≥5.7.0)
  **v2 status**: Degraded — `SetDeviceConfigAsync` only gates on one blanket 5.0.0 feature check, no field-specific gates.
  **User impact**: Setting `IsNfcRestricted` on firmware 5.0.0–5.6.x could hit an on-device protocol failure instead of the clear typed `NotSupportedException` v1 raised pre-flight.
  **Severity**: Minor | **Confidence**: Medium

- **Feature/API**: `ChallengeResponseTimeout` type — `byte` in v1; v2's read-side `DeviceInfo` now uses `byte?` instead of `ReadOnlyMemory<byte>`.
  **v2 status**: Timeout alias removed. A reported byte is preserved, and omission is `null`. The write-side `DeviceConfig` contract is unchanged.

**Verified improvement, no gap**: full device-info read parity (firmware version, form factor, serial, USB/NFC capability bitmasks, FIPS capable/approved, reset-blocked, PIN complexity, part number, NFC-restricted, auto-eject/challenge-response timeouts, device flags, FPS/STM versions) across SmartCard/FIDO HID/OTP HID transports, including multi-page reads.

---

## Cross-cutting Developer Experience

- **Target framework**: v1 targeted `netstandard2.0;netstandard2.1;net472`; v2 is `net10.0`-only across all 9 packages (confirmed via `Directory.Build.props` and every module `.csproj`).
  **User impact**: Any consumer on .NET Framework, older .NET (Core 3.1/5/6/8), or netstandard2.0 library authors cannot adopt v2 until their host app is on .NET 10.
  **Severity**: Blocker (for that segment) | **Confidence**: High

- **Exception hierarchy**: v1 has 10 dedicated exception types (`ApduException`, `TlvException`, `SCardException`, `PlatformApiException`, `Ctap2DataException`, `Fido2Exception`, `KeyboardConnectionException`, `MalformedYubiKeyResponseException`, `SecureChannelException` ×2). v2 has 8 (`BadResponseException`, `PlatformInteropException`, `SCardException`, `PlatformApiException`, `ApduException`, `CtapException`, `InvalidPinException`, `WebAuthnClientError`). No v2 equivalent for `TlvException`, `KeyboardConnectionException`, or either `SecureChannelException`; `Fido2Exception`/`Ctap2DataException`'s two-level hierarchy collapses into one flat `CtapException`. SecurityDomain, YubiOtp, OpenPgp, Management, YubiHsm, and Oath have **zero** dedicated exception types.
  **Current OpenPGP qualification**: The zero-type statement above describes the historical snapshot.
  Current `OpenPgpAuthenticationException` exposes nullable retry counts for selected VERIFY, CHANGE and
  Reset-Code failures. Both User VERIFY references use the User counter. Preserve the status and diagnose
  ambiguity before retrying. Other statuses retain general APDU errors. See the [OpenPGP guide](../../src/OpenPgp/README.md).
  **User impact**: Consumers catching specific v1 exception types lose that precision and fall back to broad/generic catching.
  **Severity**: Major | **Confidence**: High

- **Synchronous applet API availability**: v1 has synchronous applet operations; v2 has no synchronous applet facades. The lower-level public API still includes synchronous HID report access, SmartCard transaction begin, and disposal; see [raw access tiers](../architecture/raw-access-tiers.md#retained-synchronous-compatibility-paths). An async signature does not itself prove native I/O is nonblocking or immediately cancellable.
  **User impact**: Simple synchronous console-app/script consumers must adopt async/await for applet operations, including `await using` for disposal — a non-trivial rewrite for straightforward use cases v1 didn't require.
  **Severity**: Major (understandable architecturally, but a real DX cost) | **Confidence**: High

- **`KeyCollector` delegate pattern**: removed entirely. V1 used it for both credential acquisition and touch. V2 splits those responsibilities. Most applets still take PIN, PUK, password, and key material as direct parameters; `ICredentialPrompt` is currently consumed by `WebAuthnClient`, and retry behavior remains applet-specific. `ISecureCredentialReader` remains a separate synchronous, application-initiated terminal helper.
  Touch is mostly addressed: `IUserPresencePrompt` is one async, cancellable request/resolution contract wired through `SessionCreationOptions.UserPresencePrompt` across PIV, FIDO2/WebAuthn, OATH, OpenPGP, YubiOTP, and YubiHSM Auth. HID FIDO and OTP paths can report `DeviceWaiting`; smart-card paths use policy certainty, with cached or unknown policy reported as `PolicyMayRequire` and no inferred timeout.
  **User impact**: A caller can wire one touch prompt across the supported applets, but cannot treat it as credential collection or PIN `KeyCollector` parity.
  **Severity**: Major | **Confidence**: High

- **Logging**: not a regression — both v1 and v2 use a global static logger factory (no per-instance DI). v2 additionally adds `UseTemporary(ILoggerFactory)` for test isolation. (Separate from the "silent by default" finding under Core above, which is a real behavior change in default output, not architecture.)
  **Severity**: N/A (parity/improvement) | **Confidence**: High

- **NuGet package count**: v1 = 2 packages (`Yubico.Core`, `Yubico.YubiKey`). v2 = 9 packages (Core, Management, Piv, Fido2, WebAuthn, Oath, YubiOtp, OpenPgp, SecurityDomain, YubiHsm), confirmed no meta-package referencing all 9.
  **User impact**: Consumers wanting "all applet support" (v1's default) must now explicitly add/version-manage up to 9 references; footprint-conscious single-applet consumers benefit.
  **Severity**: Minor | **Confidence**: High

- **XML doc coverage**: comparable overall density, via a different pattern (docs on interfaces + `<inheritdoc/>` on implementations vs. v1's docs-on-concrete-class). Legitimate convention, not a real discoverability regression. One concrete gap: `BadResponseException` has zero XML docs, and `CS1591` is globally suppressed in `Directory.Build.props`, so such gaps produce no build warning and can silently persist.
  **Severity**: Minor/Cosmetic | **Confidence**: Medium (2 modules spot-checked)

---

## Verified strong/full parity summary (no action needed)

- Device discovery/hot-plug, transports (HID/CCID/NFC), platform interop (Windows/macOS/Linux)
- PIV key management, algorithms, slots, metadata, attestation (v2 adds shared touch notification + algorithm auto-detection)
- FIDO2 CTAP2 surface (GetInfo, PIN protocols, live HID touch notification, bio enrollment, credential mgmt, config, largeBlob, extensions)
- SCP03/SCP11 core protocol, key management, cert store
- Management device-info read / device-config write (firmware ≥5.0 path)
- OATH credential types/algorithms, PBKDF2, calculate-all semantics
- Cross-applet touch notification for PIV, FIDO2/WebAuthn, OATH, OpenPGP, YubiOTP, and YubiHSM Auth
- YubiHSM Auth's new capabilities (password change, on-device EC keygen, derived credentials, zeroizing `SessionKeys`)

## Items needing hardware/live verification before acting

1. **YubiOtp FIPS-mode query and legacy device-info/config commands** — unverified whether these relocated to `Management` or were dropped entirely.

User-presence callback ordering and debounce behavior have no-hardware coverage. Live timing and physical-touch
behavior remain separate human-coordinated hardware verification.
