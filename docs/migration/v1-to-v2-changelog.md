# V1 to v2 migration documentation changelog

## 2026-12-14 - Exception contracts by layer

- Manual documentation update accompanying a source change; it does not advance `docs/migration/.state.yml`.
- Added "Current exception-contract migration" to `v1-to-v2.md` and the `core-apdu-and-bad-response-exceptions`
  map entry. The contract itself is in `docs/SDK-HOUSE-STYLE.md` § Error And Status Style.
- **Breaking API:** `ApduException` takes the status word in its constructors (`(sw, message)` and
  `(sw, message, innerException)`); its parameterless and message-only constructors are removed. `StatusWord` is a get-only
  `short` and is never 0x9000; constructors and factories reject 0x9000 with `ArgumentOutOfRangeException`.
  `OpenPgpAuthenticationException` and `HsmAuthAuthenticationException` take the status word as their first constructor argument.
- **Exception names:** replace `InvalidPinException`, `OpenPgpInvalidPinException`, `HsmAuthRetryException` and
  `WebAuthnClientError` with `PivAuthenticationException`, `OpenPgpAuthenticationException`,
  `HsmAuthAuthenticationException` and `WebAuthnClientException`, respectively. Keep `WebAuthnClientErrorCode`.
- **Behavior:** malformed or unverifiable device data throws `BadResponseException` across PIV, OpenPGP, CTAP2,
  WebAuthn, Security Domain, YubiHSM Auth and the Core SmartCard, SCP11, FIDO HID and OTP HID protocols. A Security
  Domain session opened with SCP key parameters wraps a malformed SCP11 public key or a short response during
  secure-channel setup in `SecureChannelException`, with the `BadResponseException` as `InnerException`.
  `TlvReader` and `Base32` throw `FormatException`; encoded key material throws `CryptographicException`; RSA
  key factories report a missing component as `ArgumentException`. A PIV or OpenPGP reset that sees the YubiKey
  accept the PIN or PUK sent to block it throws `InvalidOperationException` and sends no reset. The `yk` tool
  gives authentication failures exit code 4 and stops reporting other failures as authentication failures or
  empty PIV slots.
- **Migration:** pass the status word when constructing APDU exceptions. Replace `ApduException.SW` with
  `ApduException.StatusWord` and remove null checks. Keep `ApduResponse.SW` for raw responses. Review
  `catch` clauses and exception filters for operations that throw a different type.

## 2026-12-01 - Applet feature gates move into nested `Features` classes

- Manual documentation update accompanying a source change; it does not advance `docs/migration/.state.yml`.
- Every applet session now publishes its firmware feature gates the same way: a nested static `Features` class
  on the session, with properties named without the `Feature` prefix. Examples: `PivSession.Features.Metadata`,
  `OpenPgpSession.Features.Uif`, `HsmAuthSession.Features.PasswordChange`, `Ctap2Session.Features.BioEnrollment`,
  `SecurityDomainSession.Features.Scp11`.
- Renames: PIV's top-level `Yubico.YubiKit.Piv.Features` becomes `PivSession.Features`. The public
  `static readonly Feature FeatureX` fields on `OpenPgpSession`, `HsmAuthSession`, `Ctap2Session` and
  `SecurityDomainSession` become `XxxSession.Features.X` properties.
- Newly public: the OATH (`RenameCredential`, `Scp03`), Management (`DeviceInfo`, `SetConfig`, `NfcRestriction`,
  `DeviceReset`) and YubiOTP (`Serial`, `HmacSha1`, `YubicoOtpChallengeResponse`, `Update`, `Swap`, `Ndef`,
  `ScanMap`) gates, and OpenPGP `CachedAndAttestationUif`.
- No longer public: OpenPGP `FeatureSelectDataFix`, an internal protocol workaround the session applies itself.
- Removed: the obsolete `HsmAuthSession.FeatureGetChallengeNoPassword` alias. Use
  `HsmAuthSession.Features.GetChallengeWithPassword`.
- **Breaking, with no `[Obsolete]` forwarders.** Display names, firmware versions and the behavior of every gate are
  unchanged. **Migration**: replace `XxxSession.FeatureName` with `XxxSession.Features.Name`, and PIV's
  `Features.Name` with `PivSession.Features.Name`.

## 2026-11-10 - Snapshot-and-change streams

- Documented `DeviceChange` records with revisions, replay completion, metadata updates, and single-lifetime
  disposal. Earlier monitor cache access is replaced by a replay projection or one-off `FindAllAsync`.
- Documented `YubiKeyManager.WatchAsync` private ownership and shared monitor subscriptions:
  manager watch creates a producer; monitor watch subscribes to an existing one.
- Transport listeners now share payload-less `IDeviceChangeListener.Changed`; token-only Find overloads
  are removed (use `cancellationToken:`). This documentation pass does not advance `.state.yml`.

## 2026-11-05 - Independent Find and explicitly owned monitoring

- Updated current guide/map/highlights for `Find…Async(predicate, interfaces, cancellationToken)` with fresh
  per-call evidence, and `CreateMonitorAsync` returning an initialized, disposable `YubiKeyMonitor`.
  Current API: `WatchAsync` supplies atomic `DeviceAdded` replay, `SnapshotComplete`, and live changes;
  consumers build membership projections rather than reading a monitor cache property.
- Documented earlier-prerelease migration away from `ScanAsync`, `forceRescan`, and static monitoring/
  shutdown. Old result filters need All plus local filtering where full composite slots are required.
  Overflow recovery re-enumerates the same monitor rather than pairing independent Find with an event tail.
- Clarified optional last-known metadata versus live Management reads and independent object lifetimes.
  Added targeted two-key read-only hardware coverage; attended removal/reinsertion acceptance remains a
  separate pending pass gate. Historical changelog entries and `.state.yml` are unchanged; this is not a
  claim that the follow-up feature has merged.

## 2026-10-31 - Application-owned WebAuthn RP authorization

- YESDK-1623 / audit 15 replaces `PublicSuffixChecker`, `EnterpriseRpIds`, and `WebAuthnOrigin.IsRpIdValid` with required synchronous `WebAuthnClientOptions.RpIdValidator(WebAuthnOrigin origin, string rpId)` returning bool. Applications own RP validity (including domain/URI syntax) AND caller/RP binding. The SDK checks only nonempty RP text that can be encoded faithfully as UTF-8, and adds no independent domain/URI parser, IDNA, PSL, or browser syntax/binding policy. The approved callback-owned validity boundary supersedes the earlier independent syntax gate.
- Both ceremonies present wire-valid RP text unchanged to the callback before device I/O. False/non-cancellation exceptions map to `Security`; cancellation propagates; null/empty RP IDs and invalid UTF-16 use `InvalidRequest` without callback invocation. Callbacks from earlier development builds that checked only authorization must also own RP validity. Origin parsing is unchanged and still cannot represent arbitrary native origins. The module README includes exact-RP, origin/RP allowlist, application-service, migration, and independent RP-server checks, without a blanket browser-conformance claim.
- Updated current guide/map signatures and added `webauthn-application-rp-authorization`. Earlier changelog/construction entries remain historical; this update does not advance `.state.yml` or claim a merged commit.

## 2026-10-14 - CTAP2 semantic naming

- Added `ctap2-semantic-rename` to the map for the current package/namespace rename from `Yubico.YubiKit.Fido2` to `Yubico.YubiKit.Ctap2`, and the `Ctap2Session`/`ICtap2Session`, `CreateCtap2SessionAsync`, `GetCtap2InfoAsync`, and `Ctap2CredentialOptions.ForCtap2Pin` names. This documentation update does not advance `.state.yml` or claim a merged commit.
- `CtapCommand`, `CtapStatus`, and `CtapException` move directly into the CTAP2 namespace. Internal backend/request-encoding/transport-order names follow CTAP2; shared FIDO transport names do not. `IFidoHidProtocol.SendVendorCommandAsync` becomes `SendCommandAsync` to describe shared CTAPHID dispatch.
- Core raw FIDO HID access is named `RawCtapHidSession`/`CreateRawCtapHidSessionAsync`, not `RawCtap2HidSession`. Replace `ApplicationIds.Fido2` with `ApplicationIds.Fido` for the shared smart-card AID; `FidoU2f` is its explicit alias. `DeviceCapabilities.Fido2` and `UserPresenceApplications.Fido2` (value `FIDO2`) retain their application-level meaning.
- Update presence-operation references to `UserPresenceOperations.Ctap2` and persisted/compared operation strings to `Ctap2.Method`. Update renamed public named arguments, including `ctap2Session` where that is the signature's new spelling; positional arguments and the PIN encoding/ownership contracts do not change.
- Historical v1 snippets, removed factory/DI API names, commit subjects, stable map IDs, external `python-fido2`/`libfido2` names, and FIDO/CTAPHID wire identifiers retain their original spelling. The rename changes naming only, not runtime features or protocol bytes.

## 2026-06-30 - Initial baseline snapshot

- Created the initial migration guide, mapping seed, and automation state for branch `yubikit` at commit `e348013685d92a6a665cd0b8bd7e8b05850fddd5`.
- Recorded high-confidence package and namespace split guidance from `Yubico.YubiKey.*` and `Yubico.Core` to `Yubico.YubiKit.*` packages.
- Added manual-review guidance for device discovery, transport selection, applet session lifecycle, and raw APDU or low-level command migrations.
- Established automation expectations: PR preview comments for pull requests targeting `yubikit`, post-merge documentation PRs for pushes to `yubikit`, and weekly reconciliation.

## 2026-07-03 - Post-merge update through commit 5a82db9b

- Analyzed range `e348013685d92a6a665cd0b8bd7e8b05850fddd5..5a82db9bce05addc0385162e9f085adbc2366c5b` (479 commits, 1388 changed files).
- Added an assisted, high-confidence mapping (`session-creation-extension-methods`) documenting that every v2 applet package now exposes an `IYubiKey.Create{Applet}SessionAsync(...)` extension method as the standard v2 session-construction entry point, and referenced it from the Session Lifecycle section of the migration guide.
- The bulk of the analyzed range is v2-internal: device discovery/composite-device internals, APDU/CTAPHID protocol fixes, WebAuthn Swift/Rust exploration and documentation, previewSign/ARKG experimental API notes, and documentation/CI automation tooling. None of this required new v1-to-v2 mapping guidance beyond the session-construction update above; existing manual-review guidance for device discovery, transport selection, and security-sensitive flows still applies.
- Advanced `docs/migration/.state.yml` `last_analyzed_commit` to `5a82db9bce05addc0385162e9f085adbc2366c5b`.

## 2026-07-03 - Lightweight recipe examples

- Grounded recipe guidance in the existing analyzed migration state commit `5a82db9bce05addc0385162e9f085adbc2366c5b`. This was a manual documentation-authoring change and did not advance `docs/migration/.state.yml`.
- Added a `Common Migration Recipes` section to `v1-to-v2.md` with source-backed before/after examples for device discovery, device info, applet session creation, PIV key generation, FIDO2 authenticator info, OATH credential add/calculate, and YubiOTP HMAC-SHA1 challenge-response.
- Added recipe-backed mapping entries for the concrete v1 and v2 APIs used by those examples.
- Kept mutating and security-sensitive flows marked as manual review rather than automatic migrations.

## 2026-07-06 - HID listener rescan hint migration note

- Added `hid-listener-rescan-hints` migration guidance for the change from v1 `Yubico.Core.Devices.Hid.HidDeviceListener.Arrived`/`Removed` events (`EventHandler<HidDeviceEventArgs>`) to rescan hints. Current v2 listeners use `IDeviceChangeListener.Changed` (`Action?`); hint details are internal.
- Clarified that v2 HID listener hints are rescan triggers only; public `YubiKeyManager.WatchAsync` remains repository-diffed Added/Removed truth.

## 2026-07-28 - SCP protocol construction closure

- Added `scp-protocol-construction` migration guidance: the v2 SCP wrapper `Yubico.YubiKit.Core.Protocols.SmartCard.Scp.PcscProtocolScp` keeps a public type surface, but its constructor is now internal, so `await protocol.WithScpAsync(scpKeyParameters, cancellationToken)` is the only supported construction path.
- Recorded the reason in the migration guide rather than as a bare API note: the wrapper must adopt the exchange gate of the concrete `PcscProtocol` whose connection its SCP processor drives, otherwise plain and encrypted exchanges could interleave on the wire.
- Noted that applet callers normally reach SCP through key parameters passed to `Create{Applet}SessionAsync(...)` instead of wrapping a protocol by hand.

## 2026-07-30 - Gap-remediation restorations (PIV, OATH, YubiOTP, YubiHSM, SecurityDomain, OpenPGP)

- Analyzed range `5a82db9bce05addc0385162e9f085adbc2366c5b..e042280ed7ec03a0250745ff3ff272680e5570b9` (80 commits, 482 changed files; PR #535 "yubikit-gaps" merge). The automated diff context for this range truncated before reaching any `src/` files, so this update was grounded directly in current source (`src/Piv`, `src/Oath`, `src/YubiOtp`, `src/YubiHsm`, `src/SecurityDomain`, `src/OpenPgp`) and in `docs/plans/yubikit-gaps-remediation/ISA.md`, the in-repo remediation record for this merge, rather than the truncated `diff.patch`.
- This range closes several confirmed v1-parity gaps recorded in `docs/migration/v1-to-v2-gaps.md`. Added map entries and migration-guide notes for: PIV PIN-only management-key mode and typed CHUID/CCC/AdminData/KeyHistory data objects; OATH `IsPasswordProtected`, `AuthenticateAndRetryAsync`, and the dedicated `OathException`; YubiOTP keyboard-aware static passwords and Yubico-OTP-algorithm challenge-response; YubiHSM Auth's `HsmAuthRetryException`, `OnTouchRequired` callback, and the hardware-verified `HsmAuthCredential.Counter` to `RetriesRemaining` rename; and new dedicated exception types for SecurityDomain (`SecureChannelException`) and OpenPGP (`OpenPgpInvalidPinException`).
- Added two new Common Migration Recipes: PIV PIN-only mode enablement and OATH password-protection-check-plus-retry, each backed by a corresponding `v1-to-v2-map.yml` entry.
- U2F/CTAP1 restoration, .NET Framework/netstandard targets, legacy pre-5.0 Management mode switching, synchronous facades, and a global cross-applet `KeyCollector` remain explicitly out of scope per `docs/plans/yubikit-gaps-remediation/ISA.md`; these are unchanged manual-review/non-goals, not new gaps.
- Advanced `docs/migration/.state.yml` `last_analyzed_commit` to `e042280ed7ec03a0250745ff3ff272680e5570b9`.

## 2026-08-06 - No-impact: alpha release packaging (no-op)

- Analyzed range `e042280ed7ec03a0250745ff3ff272680e5570b9..2bf3364889cd479aa9c7a7fe83bfc80a51fdb255` (12 commits, 19 changed files; PR #546 "yubikit-alpha-release" merge plus a GitHub Pages deploy fix).
- The range is entirely v2-internal release/packaging infrastructure: the version bump from `2.0.0-preview.1`/`2.0.0-preview` to `2.0.0-alpha.2` (`Directory.Packages.props`, `AGENTS.md`, `src/Cli/YkTool/Program.cs`), the new anonymous alpha NuGet feed and its bootstrap scripts (`scripts/alpha/*`, `nuget.config`, `.github/workflows/publish-alpha-feed.yml`), packaging metadata additions (`PACKAGE_README.md`, `Directory.Build.props` `PackageReadmeFile`/`PackageReleaseNotes`), alpha disclaimers in `README.md`/`PACKAGE_README.md`, and a GitHub Pages deploy workflow fix (`.github/workflows/build.yml`, `ecadb876`).
- No public API, package-identity, namespace, or behavior changes: `api-added.txt`, `api-removed.txt`, and `public-api-candidates.txt` were empty for this range, and `package-changes.txt` showed no package/namespace-shape changes (only a version-number bump, which does not change any v1-to-v2 mapping).
- No migration guide or map updates were needed; the existing `v1-to-v2.md` and `v1-to-v2-map.yml` guidance is unaffected.
- Advanced `docs/migration/.state.yml` `last_analyzed_commit` to `2bf3364889cd479aa9c7a7fe83bfc80a51fdb255`.

## 2026-08-20 - Raw access tier internalization closes the SCP construction gap

- Analyzed range `2bf3364889cd479aa9c7a7fe83bfc80a51fdb255..9347ee29bb628d0904a968d70c9e06572d34a0d2` (133 commits, 495 changed files). `diff.patch` truncated at 250000 of 4912687 bytes for this range, so `api-added.txt`/`api-removed.txt` missed most content; findings below were grounded directly in current `src/Core` source and the individual commits that made the change, not the truncated diff.
- The bulk of the range is v2-internal: connection-ownership/contention hardening, device-identity and composite-device fixes, macOS/Windows HID transport fixes, test-infrastructure and CI/documentation-automation work, and the yubikit-session-contention and raw-access-tiers effort logs. None of that required new migration guidance.
- Corrected the `scp-protocol-construction` map entry, which had gone stale: `refactor(core): internalize protocol machinery` (931e911d) made `PcscProtocolScp`, `ISmartCardProtocol`, and `ProtocolFactory` fully internal, so the previously documented `ISmartCardProtocol.WithScpAsync(...)` path is no longer public. The entry now points to the public `RawSmartCardSession`, constructed via `IYubiKey.CreateRawSmartCardSessionAsync(scpKeyParameters, firmwareVersion, protocolConfiguration, cancellationToken)`. `v1-to-v2.md`'s "Secure Channel (SCP) Session Construction" section already documented this raw-session path (added directly by the raw-access-tiers commits `fc95114b`/`291498c1` within this same range), so no guide prose changes were needed, only the backing map entry.
- Reinforced the `session-creation-extension-methods` map entry: `refactor(piv)!: make the PivSession constructor internal` (e03d01bb) closed the one remaining gap where an applet session (`PivSession`) still had a public constructor, so `Create{Applet}SessionAsync(...)` is now the only public construction entry point across every applet package. `v1-to-v2.md`'s existing PIV recipes already showed `CreatePivSessionAsync(...)` rather than `new PivSession(...)`, so no guide prose changes were needed.
- No new Common Migration Recipes were added; both updates reused existing, precise map entries per the anti-hallucination reuse rule rather than adding new ones for the same construction pattern.
- Advanced `docs/migration/.state.yml` `last_analyzed_commit` to `9347ee29bb628d0904a968d70c9e06572d34a0d2`.

## 2026-08-20 - No migration impact

- Analyzed range `9347ee29bb628d0904a968d70c9e06572d34a0d2..HEAD`; no migration-relevant source, package, namespace, or project-shape changes were found.
- Advanced `docs/migration/.state.yml` `last_analyzed_commit` to `5d22b610f09ae99f82c1071a2550f1a221ea46d0`.

## 2026-08-21 - No migration impact

- Analyzed range `5d22b610f09ae99f82c1071a2550f1a221ea46d0..HEAD`; no migration-relevant source, package, namespace, or project-shape changes were found.
- Advanced `docs/migration/.state.yml` `last_analyzed_commit` to `2bc278899bbab87cc12793a4e9727c6e0622ad67`.

## 2026-08-24 - No migration impact

- Analyzed range `2bc278899bbab87cc12793a4e9727c6e0622ad67..HEAD`; no migration-relevant source, package, namespace, or project-shape changes were found.
- Advanced `docs/migration/.state.yml` `last_analyzed_commit` to `6608d9bc51748d9cdb771dafbae445bc8a9d82cf`.

## 2026-08-25 - No migration impact

- Analyzed range `6608d9bc51748d9cdb771dafbae445bc8a9d82cf..HEAD`; no migration-relevant source, package, namespace, or project-shape changes were found.
- Advanced `docs/migration/.state.yml` `last_analyzed_commit` to `570db241ec23534ac0b45a658b4db7522ca642b6`.

## 2026-08-31 - No migration impact

- Analyzed range `570db241ec23534ac0b45a658b4db7522ca642b6..HEAD` (30 changed files). The range is entirely v2-internal: test-seam visibility changes from `private` to `internal` (`PivCertificateProtocol.GetCertificateObjectId`, `WebAuthnClient.MapCtapStatusToWebAuthnError`, `LinuxHidDevice.ParseHidDescriptorBytes`, `LinuxHidIOReportConnection.ParseReportSizes`, `LibcHelpers.GetErrnoString(int)`), a new internal `HidReportDescriptorReader` shared HID short-item walker replacing two duplicated hand-rolled parsers, an internal `ResolveRemainingRetriesAsync` extraction in OpenPGP PIN verification (behavior unchanged, confirmed by reading the diff), a `crap.cs`/`toolchain.cs` code-complexity dev-tool addition, and new unit tests for all of the above.
- One behavior fix: `FidoHidProtocol.ReceiveResponse` now sends `CTAPHID_CANCEL` when the caller's `cancellationToken` is signaled while a keep-alive is pending, so an abandoned ceremony does not strand the authenticator on a busy channel. `SendVendorCommandAsync`'s public signature (`byte command, ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default`) is unchanged, so this is not a v1-to-v2 API or mapping change.
- `api-added.txt`, `api-removed.txt`, and `package-changes.txt` showed no public API or package/namespace-shape changes for this range.
- No migration guide or map updates were needed; the existing `v1-to-v2.md` and `v1-to-v2-map.yml` guidance is unaffected.
- Advanced `docs/migration/.state.yml` `last_analyzed_commit` to `6e8cf371214436beb36755abf0c82522d481f603`.

## 2026-09-03 - Curve25519 private-value validation

- Manually added for this focused correction: Core now accepts any exactly 32-byte X25519 private value, including RFC 7748 values whose stored bytes are not pre-clamped, and preserves those bytes across PKCS#8 import and export. Scalar masking remains the responsibility of the X25519 operation.
- `Curve25519PrivateKey.CreateFromValue` now rejects incompatible key types and Curve25519 values whose length is not exactly 32 bytes with `ArgumentException`.
- Accessing `Curve25519PrivateKey.PrivateKey` after disposal now throws `ObjectDisposedException`
  instead of exposing the zeroed owned buffer.

## 2026-08-31 - YubiHSM Auth credential passwords move from `string` to `ReadOnlyMemory<byte>`

- Manual documentation update accompanying a source change; it does not advance `docs/migration/.state.yml`.
- `Yubico.YubiKit.YubiHsm` was the last shipping module whose public API accepted a secret as a `string`. Nine members on `IHsmAuthSession`/`HsmAuthSession` (11 parameters in total) now take UTF-8 `ReadOnlyMemory<byte>` instead: `PutCredentialSymmetricAsync`, `PutCredentialDerivedAsync`, `CalculateSessionKeysSymmetricAsync`, `CalculateSessionKeysAsymmetricAsync`, `GetChallengeAsync`, `PutCredentialAsymmetricAsync`, `GenerateCredentialAsymmetricAsync`, `ChangeCredentialPasswordAsync`, and `ChangeCredentialPasswordAdminAsync`. Parameters are named plainly (`credentialPassword`, `derivationPassword`, `currentPassword`, `newPassword`, `password`); the UTF-8 encoding contract and the borrowed-buffer ownership contract live in each parameter's XML documentation. See the 2026-09-05 entry, which applied the same naming to Fido2, OpenPgp, and Oath.
- This finishes the sweep started by `75353fd1` ("security(fido2,openpgp,oath): replace string PIN/password APIs with `ReadOnlyMemory<byte>`", 2026-04-09), which did not reach `src/YubiHsm/` because that module had landed seven days earlier. The rationale is unchanged: .NET strings are immutable and cannot be securely wiped, so callers could not zero credential passwords after use.
- **This closes a v1 regression, it does not introduce one.** The legacy .NET SDK already exposed `ReadOnlyMemory<byte> credentialPassword` here (`YubiHsmAuthSession.Symmetric.cs`, `Aes128CredentialWithSecrets.cs`), so v2's `string` surface was strictly worse than v1 on this point. See the corresponding note in `v1-to-v2-gaps.md`.
- **Breaking, with no `[Obsolete]` overloads.** Overloads were rejected because `TreatWarningsAsErrors=true` means every in-repo `CS0618` fails the build anyway, and because `GetChallengeAsync`'s password parameter is optional — a byte overload with a default value would make existing `GetChallengeAsync(label)` calls ambiguous (`CS0121`). The package is `2.0.0-alpha.2` and documented as subject to breaking change.
- **Behavior is unchanged.** Credential passwords are still validated at *at most* 16 UTF-8 bytes and null-padded to exactly 16 before transmission, matching the retired `ParseCredentialPassword(string)` and the Python canonical SDK's `str` path. PBKDF2-HMAC-SHA256 / salt `"Yubico"` / 10,000 iterations / 32 bytes is untouched; the byte-span `Rfc2898DeriveBytes.Pbkdf2` overload was already what bound.
- **Migration**: pass `Encoding.UTF8.GetBytes(password)` and zero the resulting array in a `finally`, or use an owning buffer type that zeros on disposal.
- Session-key context lengths are now validated before device I/O. Symmetric callers pass the 8-byte host challenge followed by the actual 8-byte HSM challenge from the connector. Asymmetric callers pass the 65-byte EPK-OCE followed by the connector's 65-byte EPK-SD.
- Corrected the `GetChallengeAsync` firmware boundary: firmware 5.6.0 supports the command without a credential password, while firmware 5.7.1 adds the optional password field. `FeatureGetChallengeWithPassword` names that capability; the former `FeatureGetChallengeNoPassword` field remains as an obsolete compatibility alias.

## 2026-09-05 - Secret parameters drop the `...Utf8` suffix across Fido2, OpenPgp, and Oath

- Manual documentation update accompanying a source change; it does not advance `docs/migration/.state.yml`.
- Finishes the naming convention started in YubiHSM Auth. The SDK briefly carried two spellings for the same kind of UTF-8 secret across sibling modules; every public secret parameter is now named plainly, and the UTF-8 encoding contract plus the borrowed-buffer ownership contract live in each parameter's XML documentation instead of in the identifier.
- `Yubico.YubiKit.Fido2` — `ClientPin.SetPinAsync` (`newPinUtf8` to `newPin`), `ClientPin.ChangePinAsync` (`currentPinUtf8`/`newPinUtf8` to `currentPin`/`newPin`), `ClientPin.GetPinTokenAsync` and `ClientPin.GetPinUvAuthTokenUsingPinAsync` (`pinUtf8` to `pin`).
- `Yubico.YubiKit.OpenPgp` — `IOpenPgpSession`/`OpenPgpSession`: `VerifyPinAsync` and `VerifyAdminAsync` (`pinUtf8` to `pin`), `ChangePinAsync` and `ChangeAdminAsync` (`currentPinUtf8`/`newPinUtf8` to `currentPin`/`newPin`), `SetResetCodeAsync` (`resetCodeUtf8` to `resetCode`), `ResetPinAsync` (`resetCodeUtf8`/`newPinUtf8` to `resetCode`/`newPin`). The public abstract `Kdf.Process` renames `pinUtf8Bytes` to `pin`.
- `Yubico.YubiKit.Oath` — `IOathSession.DeriveKey`/`OathSession.DeriveKey` (`passwordUtf8` to `password`).
- **Breaking for named arguments only, with no `[Obsolete]` aliases.** Positional calls are unaffected; callers using named arguments must update the name. The package is `2.0.0-alpha.2` and documented as subject to breaking change.
- **Behavior is unchanged.** No encoding, ownership, padding, zeroization, or CTAP/OpenPGP wire behavior was touched.
- Fixed a latent `ArgumentException.ParamName` defect surfaced by the rename: `ClientPin.ValidatePin` is a shared private helper, so `SetPinAsync` and `ChangePinAsync` previously reported the helper's own local name rather than the public parameter the caller supplied. The helper now takes an explicit `paramName`, matching `HsmAuthSession.ValidateCredentialPassword`.

## 2026-09-07 - Post-merge update through commit 277920d9 (physical device correlation, FIDO2 raw-response escape hatch, WebAuthn options/stream removal, YubiHSM Utf8-suffix map correction)

- Analyzed range `c3b7e206fd900413cf0a64b0efa75badbe71fd49..277920d9de48d4aedad7ecc5d00201a015b5a297` (179 changed files; PRs #629, #636, #639, #641, #643, #646, #645). `diff.patch` truncated at 250000 of 1389196 bytes before reaching any `src/` file, so findings below were grounded directly in `git diff` against the individual changed files and current source, not the truncated automated diff.
- Added `core-device-serial-and-correlation`: the public `IYubiKey` interface gains two additive default-implemented members, `SerialNumber` (`int?`, populated by discovery without opening a session) and `SameDeviceAs(IYubiKey)` returning a new tri-state `Yubico.YubiKit.Core.Abstractions.DeviceCorrelation` enum (`Unknown`/`Same`/`Different`). V1 had no equivalent - physical-key correlation across discovery events required an explicit Management session read or ad hoc device-path comparison. This complements, not replaces, the existing `recipe-management-device-info` entry. Added a "Physical Device Correlation" subsection to `v1-to-v2.md`.
- Added `fido2-forward-compat-raw-data`: `feat(fido2): expose safe raw responses` (`9f221bc4`) added `RawData` (`ReadOnlyMemory<byte>`) to `AuthenticatorInfo`, `FingerprintSensorInfo`, `EnrollmentSampleResult`, `CredentialMetadata`, and `RelyingPartyInfo`, preserving the original CBOR envelope for fields not yet modeled by typed properties. Referenced from the FIDO2 section of `v1-to-v2.md`. The entry also carries a lower-confidence behavior note: the same range's COSE key decoding refactor (`48d49523`, `01eff955`) made `CoseKey.Decode` skip unexpected CBOR value types for unmodeled parameters/labels instead of throwing `InvalidOperationException`; code relying on that exception to detect malformed-shaped keys will no longer see it.
- Added `webauthn-client-construction-and-streams` and updated the `webauthn-credential-prompt` notes/evidence to match: `WebAuthnClient`'s constructors and `IYubiKeyExtensions.CreateWebAuthnClientAsync` replaced positional `enterpriseRpIds`/`prompt` parameters with a single `WebAuthnClientOptions` record (`MaxPromptAttempts` now caller-configurable, default 3; `CredentialPrompt`; `EnterpriseRpIds`), and `refactor(webauthn)!: remove the ceremony status streams` (`485330e0`) deleted `WebAuthnClient.MakeCredentialStreamAsync`/`GetAssertionStreamAsync` and the public `WebAuthnStatus` type family outright, with no shim. Both are v2-internal evolution of an alpha-only, no-v1-equivalent package, recorded because they change shapes this guide had already documented. Updated the WebAuthn section of `v1-to-v2.md` to match.
- Corrected the `yubihsm-credential-password-bytes` map entry, which had gone stale: its `v2` line still said the credential-password parameters were "renamed with the `...Utf8` suffix", but `refactor(yubihsm,core): drop Utf8 param suffix and split prompt types` (`c5dc3aec`, in this range) dropped that suffix in favor of plain names (`credentialPassword`, `derivationPassword`, `currentPassword`, `newPassword`, `password`), matching the parallel Fido2/OpenPgp/Oath rename already recorded in the 2026-09-05 entry below. The changelog prose itself was already correct; only the map entry's `v2` line and notes needed the fix. No guide prose change was needed.
- Confirmed no new migration-relevant content in this range for YubiHSM Auth or the Fido2/OpenPgp/Oath `...Utf8` parameter rename beyond the map correction above: the diff in this range is those same already-documented changes (2026-08-31, 2026-09-03, 2026-09-05 entries) landing on `yubikit` later than they were manually written up, not new substance.
- No-impact items confirmed in this range that need no guide or map changes: the previously-public `IYubiKeyFactory`/`YubiKeyFactory` types (`src/Core/src/Devices/YubiKeyFactory.cs`) were deleted in favor of internal construction reached via the public static `YubiKeyManager` facade - this guide never referenced the factory types; `CompositeYubiKey`/`HidYubiKey`/`PcscYubiKey` were already `internal` and are replaced by `internal` `YubiKeyDevice`, while the already-internal `DeviceEventBroadcaster`/`DeviceEventStream` publication responsibilities now live in `DeviceChangeFeed` - these implementation types are invisible to public consumers; `ICredentialPrompt.cs` split `CredentialKind`/`CredentialPromptContext` into their own files with byte-for-byte identical content (pure code motion); `IWebAuthnBackend`/`PinUvAuthTokenSession`/the renamed `WebAuthnBackend` (formerly a differently-shaped session backend) all flipped `public` to `internal` or were already internal, consistent with the house style that backend/protocol machinery stays internal; and the `...Utf8`-suffix `paramName` threading fix for `ClientPin.ValidatePin` (Fido2) was already recorded in the 2026-09-05 entry.
- `api-added.txt`/`api-removed.txt`/`public-api-candidates.txt` only surfaced an unrelated test-method rename (`DeviceChanges_DetectsRemoval` to `WatchAsync_DetectsRemoval` in `YubiKeyManagerStaticTests.cs`, following the `DeviceChanges` removal already documented in the 2026-09-04 entry); `namespace-changes.txt` and `package-changes.txt` were empty for this range.
- Advanced `docs/migration/.state.yml` `last_analyzed_commit` to `277920d9de48d4aedad7ecc5d00201a015b5a297`.

## 2026-09-04 - Post-merge update through commit c3b7e206 (WebAuthn credential prompt, dependency-free device events, HID interface type, YubiHSM map backing)

- Analyzed range `6e8cf371214436beb36755abf0c82522d481f603..c3b7e206fd900413cf0a64b0efa75badbe71fd49` (~100 commits, 181 changed files). `diff.patch` truncated at 250000 of 1153663 bytes; `api-added.txt`/`public-api-candidates.txt` were dominated by the unrelated `crap.cs` coverage-report dev tool added in this range, so findings below were grounded directly in the individual commits and current source rather than the truncated automated diff.
- Several changes in this range were already documented directly in this changelog and in `v1-to-v2.md` by the commits that made them - YubiHSM Auth credential-password bytes, the `GetChallengeAsync` firmware boundary correction, session-key context validation (all three above), the Curve25519 private-value entry above, and the HID Listener Callbacks `IObservable`/Rx clarification (`9ba0f45e`) - without advancing `last_analyzed_commit`. This update adds the corresponding `v1-to-v2-map.yml` entries so that guidance has structured, source-backed evidence instead of prose only, and folds in the remaining migration-relevant changes found in the range.
- Added `webauthn-credential-prompt`: v2 introduces `Yubico.YubiKit.WebAuthn` (`feat(credentials): add ICredentialPrompt and adopt it in WebAuthn`, `a614d707`), a new package with no v1 equivalent, whose `WebAuthnClient` accepts an optional `ICredentialPrompt` (`Yubico.YubiKit.Core.Credentials`) that supplies a PIN on demand and owns a bounded (`MaxPromptAttempts = 3`) retry loop, replacing the global, unbounded `Fido2Session.KeyCollector` pattern v1 FIDO2 code used for interactive PIN retry. Added a `### WebAuthn` subsection to `v1-to-v2.md`'s Application Sections referencing this entry.
- Added `hid-usage-page-to-interface-type`: v1's `IHidDevice.UsagePage` (`HidUsagePage`: `Unknown`/`Fido`/`Keyboard`, with `Keyboard` actually meaning the Generic Desktop usage page) maps to v2's `IHidInterface.InterfaceType` (`HidInterfaceType`: `Unknown`/`Fido`/`Otp`), which classifies from the full UsagePage+Usage pair via `HidInterfaceClassifier`. V2 briefly carried an obsolete, same-shaped `HidUsagePage` as a near-direct v1 port; `refactor(core)!: remove the three obsolete public members` (`0e9eb18e`) deleted it in this range because it had zero callers, removing what would otherwise be a same-named decoy for a migrator searching v2 source for `HidUsagePage`. Added a `### HID Interface Type Classification` subsection to `v1-to-v2.md`.
- Added `yubihsm-credential-password-bytes`, backing the already-written 2026-08-31/2026-09-03/2026-09-04 changelog prose above about YubiHSM Auth credential passwords moving from `string` to UTF-8 `ReadOnlyMemory<byte>`, the `GetChallengeAsync` firmware boundary correction, and session-key context-length validation, so the guidance has a structured map entry rather than prose only. Appended a referencing sentence to the YubiHSM section of `v1-to-v2.md`.
- Strengthened `hid-listener-rescan-hints`: added evidence for the new internal `DeviceEventBroadcaster`/`DeviceEventStream` split and the `YubiKeyManager.WatchAsync` addition (`refactor(core): remove System.Reactive dependency`, `feat(core): add WatchAsync async-enumerable device event stream`) that back `v1-to-v2.md`'s existing Rx/`IObservable` clarification sentence, and noted the new `WatchAsync` entry point in the guide text. Bumped `last_reviewed_commit`.
- No-impact items confirmed in this range that need no guide or map changes: Native AOT compatibility enablement across SDK libraries (PR #578), a new v2-only capability with no v1 point of comparison; TLV output-ownership (`9a9d5ef6`), SCP11 TLV disposal (`97aa86a1`), and HID long-item parsing (`999517ab`) bugfixes with unchanged public signatures; and CLI/`Cli.Shared` prompt-and-credential-input hardening (`PinPrompt`, `SecureCredential`, `a68a3cb9` and related), which is example tooling, not an SDK package covered by this guide.
- `api-removed.txt`, `package-changes.txt`, and `namespace-changes.txt` showed no public SDK API removals or package/namespace-shape changes for this range.
- Advanced `docs/migration/.state.yml` `last_analyzed_commit` to `c3b7e206fd900413cf0a64b0efa75badbe71fd49`.

## 2026-09-11 - Post-merge update through commit 76164376 (WebAuthn factory parameter rename)

- Analyzed range `277920d9de48d4aedad7ecc5d00201a015b5a297..761643765ec63e619df029a1d7ef686b77bbde63` (213 changed files). `diff.patch` truncated at 250000 of 1119129 bytes, so findings below were confirmed directly against the individual commits and current source rather than the truncated automated diff.
- Confirmed the range's `feat(applets)!: accept session options in every one-shot convenience` (`611f8c29`), `refactor(core,applets): copy session options instead of rebuilding them` (`bdeedf36`), `fix(core)!: stop exposing application identifiers as mutable arrays` (`b040dad6`), and `fix(yubiotp)!: stop handing out references to slot key material` (`1452dd00`) are already fully captured by the existing "2.0.0-alpha.2 -> 2.0.0-alpha.3" section of `v1-to-v2.md` (added by the prior `docs: record the resolved public API decisions` commit, `e29c7478`, which landed after all four); no further guide or map changes were needed for them.
- Updated the `webauthn-client-construction-and-streams` map entry and added a row to `v1-to-v2.md`'s "2.0.0-alpha.2 -> 2.0.0-alpha.3" table: `refactor(webauthn)!: name the factory's two options clientOptions and sessionOptions` (`95b83655`), which landed after `e29c7478` and was therefore not yet recorded, renamed `IYubiKeyExtensions.CreateWebAuthnClientAsync`'s `WebAuthnClientOptions` parameter from `options` to `clientOptions` so it would not share a name with the `SessionCreationOptions` convention used by other one-shot factories. Breaking for named-argument call sites only; the `WebAuthnClient` constructor's own `options` parameter is unchanged.
- No-impact items confirmed in this range that need no guide or map changes: `fix(piv): treat an alpha or beta key as at least firmware 5.8.0` (`73c9069b`) and `fix(yubihsm,openpgp): keep the firmware override across a reset` (`23097afb`) are internal behavior corrections with unchanged public signatures - the first fixes a management-key-type default for development firmware, the second makes `SessionCreationOptions.FirmwareVersionOverride` survive a reset as this guide already describes it, rather than changing what the guide says; `fix: reconcile the applet API consolidation with the rebased trunk` (`8bb67505`) is a merge-conflict fix producing the same shapes recorded above; `build(tests): stop generating a second entry point for the test project` (`aa8df8a0`) and `test(securitydomain,yubihsm): make integration suites order-independent` (`8ac650f4`) are test/build-only; `docs: refresh v2 highlights and comparison for current yubikit` (`8cad63ed`) updates `docs/v2-highlights.md` and `docs/v1-to-v2-comparison.md`, which are outside this guide's v1-to-v2 API mapping scope; `build: drop Microsoft.SourceLink.GitHub to clear CVE-2026-62900` (`76164376`) is a build-dependency change with no public API impact.
- `api-added.txt`/`api-removed.txt`/`public-api-candidates.txt` only surfaced the `CustomSlotConfiguration`/`SessionCreationOptions`/`YkDeviceContext` shapes already covered by the prior range's changelog entry and the alpha.2 -> alpha.3 table; `namespace-changes.txt` showed only an unrelated test-project using-directive addition; `package-changes.txt` showed only the `Microsoft.SourceLink.GitHub` removal noted above.
- Advanced `docs/migration/.state.yml` `last_analyzed_commit` to `761643765ec63e619df029a1d7ef686b77bbde63`.

## 2026-09-12 - Unified user-presence prompt

- Added `SessionCreationOptions.UserPresencePrompt` and the shared `IUserPresencePrompt` request/resolution
  contract for PIV, FIDO2/WebAuthn, OATH, OpenPGP, YubiOTP, and YubiHSM Auth touch notifications.
- FIDO HID and OTP HID can report a live `DeviceWaiting` signal. Smart-card paths report policy certainty;
  cached or unknown policy is advisory and does not infer a smart-card timeout.
- Removed the alpha-only PIV and YubiHSM Auth `OnTouchRequired` callbacks outright. Migrate them, v1
  `TouchNotificationCallback`, and YubiOTP `UseTouchNotifier` to the session option; no compatibility adapter was
  added.
- Credential acquisition remains distinct: most applet PIN, PUK, password, and key parameters stay explicit,
  while `ICredentialPrompt` remains the on-demand credential contract used by WebAuthn.
- Incidental bug fix: OTP HID restarts its response timeout after a completed touch wait, so time spent waiting
  for touch no longer consumes the post-touch response budget. This timing behavior remains deferred for live
  hardware verification; no deterministic clock seam was added solely for this polling detail.

## 2026-09-14 - WebAuthn required client options

- Reviewed the WebAuthn construction records against base commit
  `a05f96552f504a031823fd8c315df4e37656abff` and updated them for the v2 development change moving the public-suffix checker
  into required `WebAuthnClientOptions`; no merged commit is claimed for the working-tree refactor.

## 2026-09-14 - Post-merge update through commit 0501f516 (FindFirstAsync discovery helpers)

- Analyzed range `761643765ec63e619df029a1d7ef686b77bbde63..0501f516e7877188e6d8977cc799f04a837cffed` (154 changed files). `diff.patch` truncated at 250000 of 830154 bytes for this range.
- Confirmed the range's two other migration-relevant merges already carried their own migration-documentation updates in the same commit, so no further changes were needed for them: `feat(applets)!: unify user-presence notifications` (`d628ce5f`, PR #656) fully backs the `user-presence-prompt` map entry and the 2026-09-12 changelog entry above; `refactor(webauthn)!: move suffix checker into required client options` (`2176675b`, PR #664) fully backs the `webauthn-client-construction-and-streams`/`webauthn-credential-prompt` map entries and the 2026-09-14 entry immediately above, now confirmed merged rather than working-tree-only. `docs(migration): correct the stale Utf8 secret-parameter guidance` (`8382be40`, PR #655) was also a self-contained migration-guide correction within this range.
- Added `core-find-first-discovery-helpers`: `feat(core): add first-key discovery helpers` (`6cb3875f`, merged via PR #661/#663) adds `YubiKeyManager.FindFirstAsync(predicate, cancellationToken)` (throws `InvalidOperationException` when no device matches) and `FindFirstOrDefaultAsync(predicate, cancellationToken)` (returns `null`) as one-shot convenience queries over `FindAllAsync`. The same commit had already updated the Common Migration Recipes' Device Info snippet to use `FindFirstAsync`, but left that change without a backing map entry; this update adds the entry and cross-references it from both the Device Discovery and Device Info recipes in `v1-to-v2.md`.
- No-impact items confirmed in this range that need no guide or map changes: ~25 commits reshaping module `README.md`/`PACKAGE_README.md` files to a shared structure, adding package-page readmes, fixing repository links, and slimming the root `README.md` and `docs/DEV-GUIDE.md` (docs-only, outside this guide's v1-to-v2 API mapping scope); `build: read YubiKitDocsBranch from MSBuild evaluation, not the props file` (`5a32475a`) and `build: single source of truth for the v2 documentation branch` (`3c323d1d`) are build/tooling-only; `docs(oath): state the firmware floor the code actually enforces` (`19603b95`) and `docs: correct stale API claims in contributor docs and a doc comment` (`91d8c943`) touch contributor-facing docs, not this guide.
- `package-changes.txt` was empty for this range; `namespace-changes.txt` showed only test-project and example-tool using-directive churn already covered by the user-presence and find-first changes above.
- Advanced `docs/migration/.state.yml` `last_analyzed_commit` to `0501f516e7877188e6d8977cc799f04a837cffed`.

## 2026-09-16 - Post-merge update through commit 2f1d912a (public return-contract renames)

- Analyzed range `0501f516e7877188e6d8977cc799f04a837cffed..2f1d912a1c8d4779c7e6a9ca9b7753417287f99c` (83 changed files). `diff.patch` truncated at 250000 of 276360 bytes for this range; the truncated tail (remaining SecurityDomain test diffs and the WebAuthn `MatchedCredential`/`WebAuthnExtensionOutputs`/`ExtensionPipeline` diffs) was independently confirmed by reading the current working-tree files instead of the diff.
- The range's only functional commit, `refactor(applets)!: clarify public return contracts` (`84889b92`, PR #667, merged via `2f1d912a`), already updated `docs/migration/v1-to-v2.md` in the same commit with a "Current public return-contract migration" table (Security Domain and OpenPGP renames) and a "Result-contract migration" table (Fido2, OpenPGP algorithm listing, and WebAuthn), so the guide prose needed no further changes. Neither table had a backing `v1-to-v2-map.yml` entry, which the guide's own convention requires; this update adds the missing map entries instead of rewriting the guide.
- Added `security-domain-openpgp-key-info-rename`: backs the "Current public return-contract migration" table. `ISecurityDomainSession`/`SecurityDomainSession.GetKeyInfoAsync` and the device extension `GetSecurityDomainKeyInfoAsync` were renamed to `ListKeyInformationAsync` (return shape unchanged). OpenPGP's `KeyInformation`, `Fingerprints` (renamed `KeyFingerprints`), and `GenerationTimes` stopped publicly inheriting mutable `Dictionary<TKey, TValue>` and became sealed `IReadOnlyDictionary` implementations with internal constructors; `DiscretionaryDataObjects.Fingerprints`/`CaFingerprints`/`KeyInfo`, `IOpenPgpSession.GetKeyInformationAsync`/`GetFingerprintsAsync`/`SetFingerprintAsync`, and `KeyRefExtensions.FingerprintDo` were renamed to match.
- Added `fido2-openpgp-webauthn-typed-result-contracts`: backs the "Result-contract migration" table. `ClientPin.GetPinRetriesAsync`/`GetUvRetriesAsync` now return `PinRetryStatus`/`UserVerificationRetryStatus` instead of tuples; `IOpenPgpSession.GetAlgorithmInformationAsync` (tuple list) became `GetSupportedAlgorithmsAsync` returning `IReadOnlyList<SupportedAlgorithm>`; `CredentialManagement.EnumerateRelyingPartiesAsync`/`EnumerateCredentialsAsync` now return `RelyingPartyEnumerationResult`/disposable `CredentialEnumerationResult` instead of a bare list, adding `ReportedTotal`; the same commit added `StoredCredentialInfo.RawData` and made `StoredCredentialInfo` disposable; WebAuthn's `RegistrationExtensionOutputs`/`AuthenticationExtensionOutputs` moved from positional to non-positional records, and `MatchedCredential.RequiresSelection` was removed outright.
- No-impact items confirmed in this range: the `docs/plans/2026-09-14-public-return-contracts.md` implementation plan added by the same commit is planning material, not itself a migration-relevant API surface, and is only cited as supporting evidence above; module `CLAUDE.md`/`README.md` touch-ups in Fido2/OpenPgp/SecurityDomain/WebAuthn describing these same renames are contributor-facing documentation already covered by the two map entries above.
- `package-changes.txt` was empty for this range; `namespace-changes.txt` showed only new-file `namespace` declarations for the added OpenPGP collection types and Fido2/PublicApi test files, already covered by the entries above.
- Advanced `docs/migration/.state.yml` `last_analyzed_commit` to `2f1d912a1c8d4779c7e6a9ca9b7753417287f99c`.

## 2026-09-21 - No migration impact

- Analyzed range `2f1d912a1c8d4779c7e6a9ca9b7753417287f99c..HEAD`; no migration-relevant source, package, namespace, or project-shape changes were found.
- Advanced `docs/migration/.state.yml` `last_analyzed_commit` to `a7f2cae8c32ad6e0ada55e404f85442f6a266f6c`.

## 2026-09-30 - User-presence operation and intent reporting

- Analyzed range `a7f2cae8c32ad6e0ada55e404f85442f6a266f6c..a58815339e8b0569e5988a07c675392f413718c5` (31 changed files; PRs #681 "report operation in user-presence context" and #682 "let apps attach intent to user-presence prompts").
- `UserPresenceContext` gained two optional fields on the existing `SessionCreationOptions.UserPresencePrompt` contract: `Operation`, a stable per-applet identifier set by the SDK from the new `UserPresenceOperations` constants (grouped by the existing `UserPresenceApplications` identifiers), and `Intent`, application-supplied display text captured from the innermost active `UserPresenceIntent.BeginScope("...")` scope when the SDK operation starts. Both additions are purely additive to the already-documented `user-presence-prompt` mapping and have no v1 analog, so no new "V1 -> V2" recipe was added; added `user-presence-operation-and-intent` in `v1-to-v2-map.yml` instead and cross-referenced it from `user-presence-prompt` and from the Session Lifecycle section of `v1-to-v2.md`.
- `docs/usage/user-interaction.md` (project usage doc, not a migration artifact) was updated in the same range with the full `Operation`/`Intent` contract and examples; used as source evidence for the new map entry rather than duplicated into the migration guide.
- No-impact items confirmed in this range: `ConsoleUserPresencePrompt`'s new `Touch your YubiKey to {intent}.` wording is the reference terminal implementation adopting the new fields, not an API surface change; the PIV/FIDO2/OATH/OpenPGP/YubiOTP/YubiHSM session-file and test-file diffs in this range only thread the new optional fields/scopes through existing touch-notification call sites already covered by `user-presence-prompt` and its per-applet notes.
- Advanced `docs/migration/.state.yml` `last_analyzed_commit` to `a58815339e8b0569e5988a07c675392f413718c5`.
