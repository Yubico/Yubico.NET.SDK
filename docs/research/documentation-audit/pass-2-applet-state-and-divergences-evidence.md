# Evidence: differences from the sibling SDKs

Companion to [pass-2-applet-state-and-divergences.md](pass-2-applet-state-and-divergences.md). For each
row ID it lists the internal decision IDs (ledger cards and agreements) and the source lines behind each
cell. .NET paths are relative to this repository at `0cf033db0`. Sibling paths are relative to each
repository root at the commits listed in the main document: `yubikey-manager` `4ca60f70`, `python-fido2`
`5bc9d3a1c`, `yubikey-manager-rust-auto` `90940e9bb`, `yubikit-android` `f46268563` and `yubikit-swift`
`03fe66d15b6`. Section-local abbreviations (such as `py`, `PF` or `sw`) are defined at the start of each
section.

## OATH

| Row | Internal refs |
| --- | --- |
| OA1 | OATH-DEC-002, A4; [#789][oath] |
| OA2 | OATH-DEC-003; [#789][oath] |
| OA3 | OATH-DEC-003; [#789][oath] |
| OA4 | OATH-DEC-003, AG-20; [#789][oath] |
| OA5 | OATH-DEC-003; [#789][oath] |
| OA6 | none; [#789][oath] |
| OA7 | none; [#789][oath] |
| OA8 | OATH-DEC-001; [#789][oath] |
| OA9 | X2, AG-22, AG-31; [#789][oath] |
| OA10 | X2, AG-31, OATH-DEC-001; [#789][oath] |

### Source lines

Prefixes: `.NET` = this repository (paths below start at `src/`); `py` = `yubikey-manager/yubikit/`; `rust` = `yubikey-manager-rust-auto/crates/yubikit/src/`; `cli` = `yubikey-manager-rust-auto/crates/ykman-cli/src/`; `and` = `yubikit-android/oath/src/main/java/com/yubico/yubikit/oath/`; `sw` = `yubikit-swift/YubiKit/YubiKit/`.

| Row | Cell | Evidence |
| --- | --- | --- |
| OA1 | .NET | `src/Oath/src/OathSession.cs:724` (ValidateAsync), `:807` (SetKeyAsync); `src/Oath/src/OathConstants.cs:22` |
| OA1 | Python | `py/oath.py:333-351` (validate), `:353-376` (set_key): no length check |
| OA1 | Rust | `rust/oath.rs:128-131` (`OathAccessKey::new`), `:699`, `:722` |
| OA1 | Android | `and/OathSession.java:328-331` (setAccessKey), `:270-298` (unlock takes `AccessKey` callback) |
| OA1 | Swift | `sw/OATH/OATHSession.swift:493-511` (setAccessKey), `:524-535` (unlock): no length check |
| OA2 | .NET | `src/Oath/src/CredentialData.cs:184-189` |
| OA2 | Python | `py/oath.py:145` (`params.get("issuer", issuer)`) |
| OA2 | Rust | `cli/oath.rs:959`, `:993-994` |
| OA2 | Android | `and/CredentialData.java:97`, `:306-311` (query issuer only when label has no colon) |
| OA2 | Swift | `sw/OATH/OATHSession+Extensions.swift:314-319` |
| OA3 | .NET | `src/Oath/src/CredentialData.cs:223-225`; `src/Oath/src/OathConstants.cs:59` |
| OA3 | Python | `py/oath.py:64`, `:144` |
| OA3 | Rust | `cli/oath.rs:958` |
| OA3 | Android | `and/CredentialData.java:39`, `:130` |
| OA3 | Swift | `sw/OATH/OATHSession+Extensions.swift:422-427` |
| OA4 | .NET | `src/Oath/src/CredentialData.cs:224` (`int.Parse`), `:289-292`; `src/Oath/src/OathSession.cs:309` (`WriteInt32BigEndian`) |
| OA4 | Python | `py/oath.py:144`, `:407-408` (`d.counter > 0`, `>I`) |
| OA4 | Rust | `rust/oath.rs:402`, `:419-420`, `:524` |
| OA4 | Android | `and/CredentialData.java:130`; `and/OathSession.java:581-584` |
| OA4 | Swift | `sw/OATH/OATHSession+Extensions.swift:45`, `:422` |
| OA5 | .NET | `src/Oath/src/CredentialData.cs:279-282`; `src/Oath/src/OathSession.cs:251` (`ValidateRequest` on PUT) |
| OA5 | Python | `py/oath.py:142`, `:401`; CLI `yubikey-manager/ykman/_cli/oath.py:449-452` |
| OA5 | Rust | `rust/oath.rs:399`, `:520` (library: no range check); `cli/oath.rs:129-131` and `cli_enums.rs:244-260` (`--digits` limited to 6/7/8); `cli/oath.rs:955-956`, `:978-982` (URI parse: `u8`, no range check) |
| OA5 | Android | `and/CredentialData.java:124-127`; constructor `:156-172` has no check |
| OA5 | Swift | `sw/OATH/OATHSession+Extensions.swift:329-332` (parse), `:353-381` (public init) takes any `UInt8` |
| OA6 | .NET | `src/Oath/src/OathSession.cs:269`, `:306` |
| OA6 | Python | `py/oath.py:407-408` |
| OA6 | Rust | `rust/oath.rs:419-420` |
| OA6 | Android | `and/OathSession.java:581-584` |
| OA6 | Swift | `sw/OATH/OATHSession.swift:212-213` |
| OA7 | .NET | `src/Oath/src/OathSession.cs:309` |
| OA7 | Python | `py/oath.py:408` (`struct.pack(">I")`) |
| OA7 | Rust | `rust/oath.rs:420` (`to_be_bytes`) |
| OA7 | Android | `and/OathSession.java:584` (`ByteBuffer.putInt`, default big-endian) |
| OA7 | Swift | `sw/OATH/OATHSession.swift:213`; `sw/Utilities/Data+Extensions.swift:161-165` (`Data(bytes:&int)` copies in-memory order) |
| OA8 | .NET | `src/Oath/src/OathSession.cs:765-768` |
| OA8 | Python | `py/oath.py:346-350` |
| OA8 | Rust | `rust/oath.rs:711-715` |
| OA8 | Android | `and/OathSession.java:289-298` |
| OA8 | Swift | `sw/OATH/OATHSession.swift:557-563` |
| OA9 | .NET | `src/Oath/src/OathSession.cs:668-695` |
| OA9 | Python | `py/oath.py:316-324` |
| OA9 | Rust | `rust/oath.rs:679-691`; `rust/smartcard.rs:719-722` |
| OA9 | Android | `and/OathSession.java:199-212` |
| OA9 | Swift | `sw/OATH/OATHSession.swift:143-156` (doc says discard; no reselect) |
| OA10 | .NET | `src/Oath/src/OathSession.cs:696-701` |
| OA10 | Python | `py/oath.py:316-324` (no catch, session untouched) |
| OA10 | Rust | `rust/oath.rs:679-691` |
| OA10 | Android | `and/OathSession.java:209-217` |
| OA10 | Swift | `sw/OATH/OATHSession.swift:151-156` (no refresh exists) |

## CTAP2

| Row | Internal refs |
| --- | --- |
| CT1 | CTAP-IMP-006, AG-19/20 [#790][ctap] |
| CT2 | CTAP-IMP-006, AG-19/20 [#790][ctap] |
| CT3 | CTAP-IMP-006, AG-19/20 [#790][ctap] |
| CT4 | CTAP-IMP-006, AG-19/20 [#790][ctap] |
| CT5 | CTAP-IMP-006, AG-20 [#790][ctap] |
| CT6 | CTAP-IMP-006, AG-20 [#790][ctap] |
| CT7 | CTAP-IMP-010, AG-21 [#790][ctap] |
| CT8 | CTAP-IMP-010, AG-21 [#790][ctap] |
| CT9 | CTAP-IMP-007, AG-20 [#790][ctap] |
| CT10 | CTAP-IMP-007, AG-20 [#790][ctap] |
| CT11 | CTAP-IMP-008, AG-10/21 [#790][ctap] |
| CT12 | CTAP-IMP-008 [#790][ctap] |
| CT13 | CTAP-IMP-009, AG-10 [#790][ctap] |
| CT14 | CTAP-IMP-001, AG-19 [#790][ctap] |
| CT15 | CTAP-IMP-001, AG-19 [#790][ctap] |
| CT16 | CTAP-IMP-001 [#790][ctap] |
| CT17 | CTAP-IMP-043, AG-19 [#790][ctap] |
| CT18 | CTAP-IMP-028, AG-12 [#790][ctap] [#798][wa] |
| CT19 | CTAP-IMP-019, AG-19 [#790][ctap] |
| CT20 | CTAP-IMP-019, AG-19/31 [#790][ctap] |
| CT21 | CTAP-IMP-019 [#790][ctap] |
| CT22 | CTAP-IMP-012, AG-16 [#790][ctap] |
| CT23 | CTAP-IMP-012, AG-16 [#790][ctap] |
| CT24 | CTAP-IMP-014, AG-25 [#790][ctap] |
| CT25 | CTAP-IMP-013, AG-25 [#790][ctap] |
| CT26 | CTAP-IMP-026 [#790][ctap] |
| CT27 | CTAP-IMP-015, AG-12 [#790][ctap] |
| CT28 | CTAP-IMP-016, AG-21 [#790][ctap] |
| CT29 | CTAP-IMP-016, AG-21 [#790][ctap] |
| CT30 | CTAP-IMP-016, AG-21 [#790][ctap] |
| CT31 | CTAP-IMP-016 [#790][ctap] |
| CT32 | CTAP-IMP-016 [#790][ctap] |
| CT33 | CTAP-IMP-037, AG-12/19 [#790][ctap] [#798][wa] |
| CT34 | CTAP-IMP-036, AG-19 [#790][ctap] |
| CT35 | CTAP-IMP-037, AG-12 [#790][ctap] [#798][wa] |
| CT36 | CTAP-IMP-036, AG-19 [#790][ctap] |
| CT37 | CTAP-IMP-036, AG-19 [#790][ctap] |
| CT38 | CTAP-IMP-038, AG-12 [#790][ctap] |
| CT39 | CTAP-IMP-038, AG-12 [#790][ctap] |
| CT40 | CTAP-IMP-029/040, AG-11/32 [#798][wa] |
| CT41 | CTAP-IMP-029, AG-11 [#790][ctap] |
| CT42 | CTAP-IMP-039, AG-25 [#790][ctap] |

### Source lines

Prefixes: `N` = `src/Ctap2/src/` (.NET); `NW` = `src/WebAuthn/src/` (.NET); `PF` = `fido2/ctap2/` (python-fido2); `RS` = `crates/yubikit/src/ctap2/` (Rust); `AN` = `fido/src/main/java/com/yubico/yubikit/fido/ctap/` (Android); `ANX` = `fido/src/main/java/com/yubico/yubikit/fido/client/extensions/` (Android); `SW` = `YubiKit/YubiKit/FIDO/CTAP/` (Swift).

- **CT1**: .NET `N/Pin/ClientPin.cs:578-607,609-641`. py `PF/pin.py:51-59` (no normalization). Rust `RS/client_pin.rs:47-58`. Android `AN/ClientPin.java:400-417`. Swift `SW/ClientPIN/ProtocolVersion+Crypto.swift:173-188` (line 175).
- **CT2**: .NET `N/Pin/ClientPin.cs:626-629,643-647`. py `PF/pin.py:54` (`len(str)`). Rust `RS/client_pin.rs:48` (`pin.len()` bytes). Android `AN/ClientPin.java:401-402` (`char[]` length). Swift `ProtocolVersion+Crypto.swift:176` (`unicodeScalars.count`).
- **CT3**: .NET `ClientPin.cs:645,609-641`. py `PF/pin.py:56-59`. Rust `RS/client_pin.rs:52-55,162-178`. Android `AN/ClientPin.java:54,407-408`. Swift `ProtocolVersion+Crypto.swift:181-183`.
- **CT4**: .NET `ClientPin.cs:597,629,645`. py `PF/pin.py:51-59`. Rust `RS/client_pin.rs:47-58`. Android `AN/ClientPin.java:400-417`. Swift `ProtocolVersion+Crypto.swift:173-188` (no NUL test in any of them).
- **CT5**: .NET `ClientPin.cs:255,330,421,572-576`. py `PF/pin.py:304,429`. Rust `RS/client_pin.rs:350-354,359` (hash of `pin.as_bytes()`). Android `AN/ClientPin.java:159,163,344,353`. Swift `SW/../Session/CTAPSession+ClientPIN.swift:194-195,333-334`.
- **CT6**: .NET `ClientPin.cs:241,316,392,572-576`. py `PF/pin.py:291-330,429`. Rust `RS/client_pin.rs:47-58` (same `Ctap2Pin` used for current PIN, `:350-354`). Android `AN/ClientPin.java:159,344,400-417`. Swift `CTAPSession+ClientPIN.swift:333-335` (no `padPin` call for current PIN).
- **CT7**: .NET `ClientPin.cs:399-407`. py `PF/pin.py:307`. Rust `RS/client_pin.rs:363`. Android `AN/ClientPin.java:168-170`. Swift `SW/../Session/CTAPSession.swift:162-166`; `CTAPSession+ClientPIN.swift:198-216`.
- **CT8**: .NET `ClientPin.cs:311-348`. py `PF/pin.py:307-315`. Rust `RS/client_pin.rs:363-372`. Android `AN/ClientPin.java:180-181`. Swift `SW/ClientPIN/Commands+CBOR.swift:62-70`.
- **CT9**: .NET `N/Pin/PinUvAuthHelpers.cs:86-89,125-128`. py `PF/pin.py:123-124`. Rust `RS/pin_protocol.rs:69-70`. Android `AN/PinUvAuthProtocolV1.java:91-94`. Swift `ProtocolVersion+Crypto.swift:38`; `SW/../COSE/COSE.swift:228-253`.
- **CT10**: .NET `PinUvAuthHelpers.cs:64-84`. py `PF/pin.py:123-125`. Rust `RS/pin_protocol.rs:72-74`. Android `AN/PinUvAuthProtocolV1.java:91-98`. Swift `SW/../Crypto/Keys+Crypto.swift:54-62`; `ProtocolVersion+Crypto.swift:53`.
- **CT11**: .NET `ClientPin.cs:663-700` (676-681). py `PF/pin.py:368-381` (raw CBOR value). Rust `RS/client_pin.rs:253-262`. Android `AN/ClientPin.java:270-271`; `AN/../Cbor.java:219-238` (int32 decoder, signed via nint). Swift `SW/ClientPIN/Commands+CBOR.swift:109-118`; `SW/../CBOR/CBORValue.swift:92-101`.
- **CT12**: .NET `ClientPin.cs:132,663-700` (`bool?`). py `PF/pin.py:379`. Rust `RS/client_pin.rs:259-262`. Android `AN/ClientPin.java:271`. Swift `Commands+CBOR.swift:117`.
- **CT13**: .NET `ClientPin.cs:729-755`. py `PF/pin.py:146-148,206-208,322-324`. Rust `RS/pin_protocol.rs:178-195`; `RS/client_pin.rs:395`. Android `AN/ClientPin.java:189` (none). Swift `CTAPSession+ClientPIN.swift:257-269`.
- **CT14**: .NET `N/AuthenticatorInfo.cs:517-519`. py `PF/base.py:87` (required field, no default). Rust `RS/mod.rs:487-496,563` (`get_strings`, default empty). Android `AN/Ctap2Session.java:759,723`. Swift `SW/GetInfo/GetInfoResponse+CBOR.swift:26-29`.
- **CT15**: .NET `AuthenticatorInfo.cs:520-521`. py `PF/base.py:89`; `fido2/webauthn.py:64-67`. Rust `RS/mod.rs:526-529`. Android `AN/Ctap2Session.java:761,725`. Swift `GetInfoResponse+CBOR.swift:32-34,92-97`; `GetInfoResponse.swift:19,231`.
- **CT16**: .NET `AuthenticatorInfo.cs:79,339-350`. py `PF/base.py:68-117`; `fido2/utils.py:279-300`. Rust `RS/mod.rs:526-596`. Android `AN/Ctap2Session.java:755-815`. Swift `GetInfoResponse+CBOR.swift:41-77`.
- **CT17**: .NET `N/Crypto/EncryptedMetadataDecryptor.cs:118-119,131-135`. py `PF/base.py:119-136`. Rust `RS/mod.rs:621-640`. Android `AN/Ctap2Session.java:1213-1222`. Swift `SW/GetInfo/GetInfoResponse.swift:231,265-290`.
- **CT18**: .NET `AuthenticatorInfo.cs:207,463,592-602`. py `PF/base.py:107`. Rust `RS/mod.rs:455,505-513`. Android `AN/Ctap2Session.java:679,783`; `AN/../Cbor.java:219-234`. Swift `GetInfoResponse.swift:178`; `GetInfoResponse+CBOR.swift:62`.
- **CT19**: .NET `N/CredentialManagement/CredentialManagement.cs:313-318`. py `PF/credman.py:159,202`. Rust `RS/credential_management.rs:209-210,234-235`. Android `AN/CredentialManagement.java:152,184`. Swift `SW/CredentialManagement/CredentialManagement+AsyncSequence.swift:113,196`.
- **CT20**: .NET `CredentialManagement.cs:205,227-230`. py `PF/credman.py:172-175,216-219`. Rust `RS/credential_management.rs:198-210,223-235`. Android `AN/CredentialManagement.java:148-152,183-184`. Swift `CredentialManagement+AsyncSequence.swift:97-101,180-184`; `CredentialManagement+Types+CBOR.swift:69,93`.
- **CT21**: .NET `CredentialManagement.cs:181-183`. py `PF/credman.py:178-192`. Rust `RS/credential_management.rs:216-221`. Android `AN/CredentialManagement.java:173-181`. Swift `CredentialManagement+AsyncSequence.swift:47-49,204-212`.
- **CT22**: .NET `N/BioEnrollment/BioEnrollmentSubCommand.cs:20-26`; `FingerprintBioEnrollment.cs:284-303,305-333,353-357`. py `PF/bio.py:165-177,214-216`. Rust `RS/bio_enrollment.rs:28-43,129-134,186`. Android `AN/FingerprintBioEnrollment.java:42-47,63,262-268`. Swift `SW/BioEnrollment/BioEnrollment.swift:282-286,511-525`.
- **CT23**: .NET `FingerprintBioEnrollment.cs:88-93,265-267,278-290`. py `PF/base.py:556-561`. Rust `RS/bio_enrollment.rs:65-73,94,108-114`. Android `AN/Ctap2Session.java:166-177,474-490`; `AN/FingerprintBioEnrollment.java:271-278`. Swift `BioEnrollment.swift:75-79,175-178`.
- **CT24**: .NET `FingerprintBioEnrollment.cs:160-174`; `N/BioEnrollment/BioEnrollmentModels.cs:229`. py `PF/bio.py:132-144,263-295`. Rust `RS/types.rs:309-340`. Android `AN/FingerprintBioEnrollment.java:201-222`. Swift `BioEnrollment.swift:395-450`.
- **CT25**: .NET `FingerprintBioEnrollment.cs:205-213`. py `PF/bio.py:316-326`. Rust `RS/bio_enrollment.rs:240-262` (no catch). Android `AN/FingerprintBioEnrollment.java:427-431`. Swift `BioEnrollment.swift:226-234`.
- **CT26**: .NET `BioEnrollmentModels.cs:302,317-344`. py `PF/bio.py:318`. Rust `RS/types.rs:344-362`. Android `AN/FingerprintBioEnrollment.java:413-421`. Swift `SW/BioEnrollment/BioEnrollmentTypes+CBOR.swift:88-98`.
- **CT27**: .NET `BioEnrollmentModels.cs:94-102`. py `PF/bio.py:193`. Rust `RS/types.rs:313` (raw `u32`). Android `AN/FingerprintBioEnrollment.java:76-78`. Swift `SW/BioEnrollment/BioEnrollmentTypes.swift:94-112`.
- **CT28**: .NET `N/Config/AuthenticatorConfig.cs:128-143`. py `PF/config.py:104-109`. Rust `RS/config.rs:149-154`. Android `AN/Config.java:141-145`. Swift `SW/Config/Config.swift:93-97`.
- **CT29**: .NET `AuthenticatorConfig.cs:155-156,295-299`. py `PF/config.py:115,128`. Rust `RS/config.rs:171-173`. Android `AN/Config.java:170`. Swift `Config.swift:109,126-128`.
- **CT30**: .NET `AuthenticatorConfig.cs:151-154,283-292`. py `PF/config.py:131-132`. Rust `RS/config.rs:167-170`. Android `AN/Config.java:169`. Swift `Config.swift:123-125`.
- **CT31**: .NET `AuthenticatorConfig.cs:269-273,302,250-251`. py `PF/config.py:128`. Rust `RS/config.rs:174-178`. Android `AN/Config.java:172`. Swift `Config.swift:227-233`.
- **CT32**: .NET `AuthenticatorConfig.cs:192-206`. py `PF/config.py:111-139`. Rust `RS/config.rs:157-166`. Android `AN/Config.java:161-169`. Swift `Config.swift:106-122`.
- **CT33**: .NET `N/LargeBlobs/LargeBlobStorage.cs:86,172-205,382-391`. py `PF/blob.py:136-174`. Rust `RS/large_blobs.rs:144-186`. Android `ANX/LargeBlobs.java:117-148`. Swift `SW/LargeBlobs/CTAPSession+LargeBlobs.swift:159-197` (172-176).
- **CT34**: .NET `LargeBlobStorage.cs:87,358-391`. py `PF/blob.py:122-129`. Rust `RS/large_blobs.rs:91-121`. Android `ANX/LargeBlobs.java:91-104`. Swift `CTAPSession+LargeBlobs.swift:119-128`.
- **CT35**: .NET `N/LargeBlobs/LargeBlobData.cs:58,122-125,161`; `LargeBlobStorage.cs:259`. py `PF/blob.py:49-51,182-189`. Rust `RS/large_blobs.rs:358-368`. Android `ANX/LargeBlobs.java:167-179,344-349`. Swift `SW/LargeBlobs/Entry.swift:107-128`.
- **CT36**: .NET `LargeBlobStorage.cs:151-157`; `LargeBlobData.cs:396-406`. py `PF/blob.py:131-133`. Rust `RS/large_blobs.rs:124-135`. Android `ANX/LargeBlobs.java:105-112` (106). Swift `CTAPSession+LargeBlobs.swift:131-142`.
- **CT37**: .NET `LargeBlobData.cs:369-392`; `LargeBlobStorage.cs:142-144`. py `PF/blob.py:134`. Rust `RS/large_blobs.rs:266-273`. Android `ANX/LargeBlobs.java:243-262` (catch at 259). Swift `CTAPSession+LargeBlobs.swift:149-153`.
- **CT38**: .NET `N/Extensions/PreviewSign/PreviewSignGeneratedKey.cs:77-123,125-139,142-153`. py `PF/extensions.py:745-770` (748,758). Rust `RS/../webauthn/extensions/sign.rs:426-438` (434). Android `ANX/SignExtension.java:228-286`. Swift `SW/Extensions/PreviewSign.swift:132-159`.
- **CT39**: .NET `N/Extensions/Shared/ExtensionOutput.cs:235-245`; `N/Extensions/PreviewSign/PreviewSignAuthenticationOutput.cs:53-93`. py `PF/extensions.py:805-808`. Rust `sign.rs:462-478`. Android `ANX/SignExtension.java:349-373` (371). Swift `PreviewSign.swift:211-216`.
- **CT40**: .NET `NW/Extensions/Codec/PreviewSignCodec.cs:114-117,133-138`; `PreviewSignGeneratedKey.cs:125-139`. py `PF/extensions.py:745-751`. Rust `sign.rs:219-239,434`. Android `ANX/SignExtension.java:233-240,260-263`. Swift `PreviewSign.swift:136-158`.
- **CT41**: .NET `N/Cose/CoseArkgP256SeedKey.cs:62-119`; `N/Extensions/PreviewSign/ArkgP256GeneratedKey.cs:132-145`; `N/Cose/CoseKey.cs:127-129,196`. py `fido2/cose.py:394-440`; `fido2/arkg.py`. Rust `tests/device_tests/arkg_p256.rs` (test only; no `src/` match). Android: no ARKG match in `yubikit-android` (grep, negative result). Swift `YubiKit/IntegrationScenarios/Support/ARKG/ARKG.swift` (test support); `SW/Extensions/PreviewSign.swift:193-208`.
- **CT42**: .NET `PreviewSignGeneratedKey.cs:91-93,98-110` (algorithm from signed output). py `PF/extensions.py:765`. Rust `sign.rs:223-226`. Android `ANX/SignExtension.java:279`. Swift `PreviewSign.swift:145,174`.

## WebAuthn

| Row | Internal refs |
| --- | --- |
| WA1 | WA-IMP-011, AG-21; [#798][wa] |
| WA2 | WA-IMP-011, AG-21; [#798][wa] |
| WA3 | WA-IMP-011, AG-21; [#798][wa] |
| WA4 | WA-IMP-009/010, CTAP-IMP-003; [#798][wa-review] |
| WA5 | WA-IMP-009/010/011; [#798][wa] |
| WA6 | WA-IMP-009/010, CTAP-IMP-003; [#798][wa-review] |
| WA7 | WA-IMP-009/010; [#798][wa] |
| WA8 | WA-IMP-009/010, CTAP-IMP-003; [#798][wa-review] |
| WA9 | WA-IMP-010, CTAP-IMP-028, AG-19/31; [#798][wa] |
| WA10 | WA-IMP-010, CTAP-IMP-028, AG-19/31; [#798][wa] |
| WA11 | WA-IMP-010, CTAP-IMP-028, AG-19/31; [#798][wa] |
| WA12 | WA-IMP-014/017, AG-20/24/25; [#798][wa] |
| WA13 | WA-IMP-014/017, AG-20/24/25; [#798][wa] |
| WA14 | WA-IMP-014; [#798][wa] |
| WA15 | WA-IMP-014/015/017, AG-20/24/25; [#798][wa] |
| WA16 | WA-IMP-014/015/017; [#798][wa] |
| WA17 | WA-IMP-014/015/017, AG-20/24/25; [#798][wa] |
| WA18 | WA-IMP-002/015/016, AG-19/20; [#798][wa] |
| WA19 | WA-IMP-002/015/016, AG-19/20; [#798][wa] |
| WA20 | WA-IMP-015/016, AG-19/20; [#798][wa] |
| WA21 | WA-IMP-002/016, AG-19/20; [#798][wa] |
| WA22 | WA-IMP-003/005, AG-19/20; [#798][wa] |
| WA23 | WA-IMP-003/005; [#798][wa] |
| WA24 | WA-IMP-003/005, AG-19/20; [#798][wa] |
| WA25 | WA-IMP-003/005, AG-19/20; [#798][wa] |

### Source lines

Path legend: `net:` = `<.NET>/src/WebAuthn/src/`; `pf2:` = python-fido2 pin `fido2/`; `rs:` = Rust pin `crates/yubikit/src/webauthn/` (`rs-ctap:` = `crates/yubikit/src/ctap2/`); `an:` = Android pin `fido/src/main/java/com/yubico/yubikit/fido/`; `sw:` = Swift pin `YubiKit/YubiKit/FIDO/`. `net-ctap:` = `<.NET>/src/Ctap2/src/`.

WA1
- .NET: `net:Extensions/Processing/Processors/PrfProcessor.cs:37-48`; `net:Client/WebAuthnClient.Authentication.cs:190-199`; `net:Client/WebAuthnClient.Registration.cs:137-138`.
- python-fido2: `pf2:ctap2/extensions.py:51-66` (permissions default 0), `:328-373` (hmac processor adds none), `pf2:client/__init__.py:641-668`.
- Rust: `rs:client.rs:476-483` (permissions from processors), `rs:extensions/prf.rs:416-452` (no `permissions`), `rs:client.rs:1097-1150`.
- Android: `an:client/Ctap2Client.java:617-629`, `an:client/extensions/HmacSecretExtension.java:159-256`.
- Swift: `sw:WebAuthn/Client/Shared/Authorization+Operation.swift:24-76`; `sw:WebAuthn/Client/Backends/CTAP2Backend+GetAssertions.swift:69-74` (only largeBlobWrite adds permission).

WA2
- .NET: `net:Extensions/Processing/Processors/PrfProcessor.cs:256-258,269-271`.
- python-fido2: `pf2:ctap2/extensions.py:365-371`.
- Rust: `rs:extensions/prf.rs:437-451`.
- Android: `an:client/extensions/HmacSecretExtension.java:195-254`.
- Swift: `sw:CTAP/Extensions/HmacSecret.swift:265-279`; `sw:WebAuthn/Client/Shared/CTAP2Backend+Extensions.swift:330-337`.

WA3
- .NET: `net:Client/WebAuthnClient.Authentication.cs:176-186,290-310`.
- python-fido2: `pf2:client/__init__.py:565-616,980-988,1012-1017`.
- Rust: `rs:client.rs:487-512,921-1002`.
- Android: `an:client/Ctap2Client.java:631-652,860-938`.
- Swift: `sw:WebAuthn/Client/Backends/CTAP2Backend+GetAssertions.swift:102-125`; `sw:WebAuthn/Client/Shared/CTAP2Backend+CredentialMatching.swift:25-89`.

WA4
- .NET: `net:Client/WebAuthnClient.Authentication.cs:170-175,211-260`; `net:Client/WebAuthnClient.Ceremony.cs:224-248`.
- python-fido2: `pf2:client/__init__.py:576-598`.
- Rust: `rs:client.rs:942-974`.
- Android: `an:client/Ctap2Client.java:883-907`.
- Swift: `sw:WebAuthn/Client/Shared/CTAP2Backend+CredentialMatching.swift:52-62`; `sw:WebAuthn/Client/Shared/CTAP2Backend+UserVerification.swift:119-122` (internal UV returns no token).

WA5
- .NET: `net:Client/WebAuthnClient.Authentication.cs:225-249` (`needsSecond`, resend for same credential).
- Siblings: one final assertion after the probe: `pf2:client/__init__.py:1020-1029`; `rs:client.rs:540-550`; `an:client/Ctap2Client.java:666-677`; `sw:WebAuthn/Client/Backends/CTAP2Backend+GetAssertions.swift:145-149`.

WA6
- .NET: `net:Client/WebAuthnClient.Registration.cs:188-196,222-251`.
- python-fido2: `pf2:client/__init__.py:808-816,863`.
- Rust: `rs:client.rs:321-348`.
- Android: `an:client/Ctap2Client.java:520-529,562-564`.
- Swift: `sw:WebAuthn/Client/Backends/CTAP2Backend+MakeCredential.swift:106-111,125`.

WA7
- .NET: `net:Client/WebAuthnClient.Registration.cs:229-241,253-272`; `net:Client/CredentialFilter.cs:157-197`.
- python-fido2: `pf2:client/__init__.py:584-613`.
- Rust: `rs:client.rs:952-999`.
- Android: `an:client/Ctap2Client.java:880-934`.
- Swift: `sw:WebAuthn/Client/Shared/CTAP2Backend+CredentialMatching.swift:43-86`.

WA8
- .NET: `net:Client/CredentialFilter.cs:122-154`; `net:Client/WebAuthnClient.Authentication.cs:262-279`; `net:Client/WebAuthnBackend.cs:247-262`.
- python-fido2: `pf2:client/__init__.py:604-613`.
- Rust: `rs:client.rs:989-997`.
- Android: `an:client/Ctap2Client.java:918-933`.
- Swift: `sw:WebAuthn/Client/Shared/CTAP2Backend+CredentialMatching.swift:71-84`.

WA9
- .NET: `net:Client/Authentication/CredentialMatcher.cs:89-102`; `net:Client/CredentialFilter.cs:202-233` (`:217-219` singleton only).
- python-fido2: `pf2:client/__init__.py:193-203`; `pf2:ctap2/base.py:181`; `pf2:utils.py:295-307` (missing required field -> `cls(**kwargs)` fails).
- Rust: `rs:client.rs:577-581,632-636`.
- Android: `an:client/Ctap2Client.java:295-302`; `an:webauthn/PublicKeyCredential.java:184-201`; `an:ctap/Ctap2Session.java:1550-1564` (RuntimeException unless list size is 1).
- Swift: `sw:WebAuthn/Client/Backends/CTAP2Backend+GetAssertions.swift:173`.

WA10
- .NET: `net:Client/Authentication/CredentialMatcher.cs:114-120`; `net:Client/CredentialFilter.cs:212-215`.
- python-fido2: `pf2:ctap2/base.py:482-492`; `pf2:client/__init__.py:1020-1029`.
- Rust: `rs:client.rs:572,630-656`.
- Android: `an:ctap/Ctap2Session.java:354-362`; `an:client/Ctap2Client.java:297-305`.
- Swift: `sw:WebAuthn/Client/Backends/CTAP2Backend+GetAssertions.swift:151-156`.

WA11
- .NET: `net:Client/Authentication/CredentialMatcher.cs:30,54,104-112`.
- python-fido2: `pf2:ctap2/base.py:487-492`.
- Rust: `rs:client.rs:572,615,630`; `rs-ctap:types.rs:164` (`Option<u32>`).
- Android: `an:ctap/Ctap2Session.java:356-361`.
- Swift: `sw:WebAuthn/Client/Backends/CTAP2Backend+GetAssertions.swift:152-155`; `sw:CTAP/GetAssertion/GetAssertionResponse.swift:40` (`Int?`).

WA12
- .NET: `net:Client/WebAuthnClient.Registration.cs:79-84`; `net:Extensions/Processing/Processors/LargeBlobProcessor.cs:59-73`.
- python-fido2: `pf2:ctap2/extensions.py:408-430`.
- Rust: `rs:extensions/large_blob.rs:128-149`; `rs:client.rs:285-288,335-339`.
- Android: `an:client/extensions/LargeBlobExtension.java:73-95`; `an:client/Ctap2Client.java:485-513`.
- Swift: `sw:WebAuthn/Client/Shared/CTAP2Backend+Extensions.swift:70-82`.

WA13
- .NET: `net:Extensions/Processing/Processors/LargeBlobProcessor.cs:74-81,126-138`.
- python-fido2: `pf2:ctap2/extensions.py:413-428`.
- Rust: `rs:extensions/large_blob.rs:141-148`.
- Android: `an:client/extensions/LargeBlobExtension.java:78-93`.
- Swift: `sw:WebAuthn/Client/Shared/CTAP2Backend+Extensions.swift:70-82`; `sw:WebAuthn/Client/Shared/CTAP2Backend+Extensions.swift:296-299`.

WA14
- .NET: `net:Extensions/Processing/Processors/LargeBlobProcessor.cs:49-51,74-79`.
- python-fido2: `pf2:ctap2/extensions.py:403-406,416-417`.
- Rust: `rs:extensions/large_blob.rs:141-143`.
- Android: `an:client/extensions/LargeBlobExtension.java:66-69,82-84`.
- Swift: `sw:CTAP/Extensions/LargeBlobKey.swift:49-52`; `sw:WebAuthn/Client/Shared/CTAP2Backend+Extensions.swift:71-74`.

WA15
- .NET: `net:Client/WebAuthnClient.Validation.cs:128-134`; `net:Extensions/Processing/Processors/LargeBlobProcessor.cs:84-90`.
- python-fido2: `pf2:ctap2/extensions.py:432-472` (no allow-list check).
- Rust: `rs:extensions/large_blob.rs:151-171`; `rs:client.rs:589-607`.
- Android: `an:client/extensions/LargeBlobExtension.java:99-125`.
- Swift: `sw:WebAuthn/Client/Backends/CTAP2Backend+GetAssertions.swift:59-67`.

WA16
- .NET: `net:Extensions/Processing/Processors/LargeBlobProcessor.cs:154-166`.
- python-fido2: `pf2:ctap2/extensions.py:446,456-458`.
- Rust: `rs:client.rs:593-598` (`first.large_blob_key`).
- Android: `an:client/extensions/LargeBlobExtension.java:153-167`.
- Swift: `sw:WebAuthn/Client/Shared/CTAP2Backend+Extensions.swift:372-385`; `sw:WebAuthn/Client/Backends/CTAP2Backend+GetAssertions.swift:184-188`.

WA17
- .NET: `net:Extensions/Processing/Processors/LargeBlobProcessor.cs:107-113,157-171`; `net:Client/WebAuthnBackend.cs:86-92`; `net-ctap:LargeBlobs/LargeBlobStorage.cs:175-185` (no token -> InvalidOperationException).
- python-fido2: `pf2:ctap2/extensions.py:465-470`; `pf2:ctap2/blob.py:96-114,152-169`.
- Rust: `rs:client.rs:868-879`; `rs-ctap:large_blobs.rs:56-75,166-175`.
- Android: `an:client/extensions/LargeBlobs.java:61-81`; `an:client/extensions/LargeBlobExtension.java:112-122`.
- Swift: `sw:WebAuthn/Client/Shared/CTAP2Backend+Extensions.swift:380-383`.

WA18
- .NET: `net:Extensions/Processing/Processors/LargeBlobProcessor.cs:147-151,175-190`; `net:Extensions/Processing/AuthenticationExtensionSession.cs:123-130`.
- python-fido2: `pf2:ctap2/extensions.py:440-441,446-455`; `pf2:ctap2/blob.py:117-134,176-190`.
- Rust: `rs:client.rs:864-866,881-892`.
- Android: `an:client/extensions/LargeBlobExtension.java:127-151`.
- Swift: `sw:WebAuthn/Client/Shared/CTAP2Backend+Extensions.swift:373-379`.

WA19
- .NET: `net:Extensions/Processing/Processors/LargeBlobProcessor.cs:157-172`.
- python-fido2: `pf2:ctap2/extensions.py:456-463`; `pf2:ctap2/blob.py:192-214`.
- Rust: `rs:client.rs:864-866,893-903`.
- Android: `an:client/extensions/LargeBlobExtension.java:153-177`.
- Swift: `sw:WebAuthn/Client/Shared/CTAP2Backend+Extensions.swift:373,380-389`.

WA20
- .NET: `net:Extensions/Processing/Processors/LargeBlobProcessor.cs:91-103,157-172`.
- python-fido2: `pf2:ctap2/extensions.py:440-441`.
- Rust: `rs:extensions/large_blob.rs:164-166`; `rs:client.rs:864-866`.
- Android: `an:client/extensions/LargeBlobExtension.java:99-125,130-133,160-163`.
- Swift: `sw:WebAuthn/Client/Shared/CTAP2Backend+Extensions.swift:197-208`; `sw:CTAP/Extensions/LargeBlobKey.swift:38-40`.

WA21
- .NET: `net:Extensions/Processing/RegistrationExtensionSession.cs:122-159` (`:147-150`).
- python-fido2: `pf2:client/__init__.py:905-913`.
- Rust: `rs:client.rs:751-786`; `rs:extensions/prf.rs:403-412` (`Err(_) => {}`).
- Android: not checked.
- Swift: `sw:WebAuthn/Client/Shared/CTAP2Backend+Extensions.swift:253-282`; `sw:WebAuthn/Client/Backends/CTAP2Backend+MakeCredential.swift:184-191`.

WA22
- .NET: `net:Client/WebAuthnClientData.cs:76-81,149-170`.
- python-fido2: `pf2:webauthn.py:392-416` (`json.dumps`, default `ensure_ascii`).
- Rust: `rs:types.rs:519-533`.
- Android: `an:client/clientdata/ClientDataProvider.java:54-67`; `an:client/clientdata/JsonClientData.java:35-48`.
- Swift: `sw:WebAuthn/Client/ClientData.swift:87-115`. Run on this host: `JSONSerialization` of `https://a.b/` printed `"https:\/\/a.b\/"`.

WA23
- .NET: `net:Client/WebAuthnClientData.cs:127-140`; `net:Client/WebAuthnClient.Validation.cs:102-109`.
- python-fido2: `pf2:client/__init__.py:341-355`; `pf2:webauthn.py:392-416`.
- Rust: `rs:client.rs:163-181`; `rs:types.rs:519-533`.
- Android: `an:client/clientdata/ClientDataProvider.java:54-67`.
- Swift: `sw:WebAuthn/Client/ClientData.swift:55,98` (doc comment says omitted when nil, code always writes it).

WA24
- .NET: `net:Client/CeremonyDeadline.cs:24,30,35-49`; `net:Client/WebAuthnClient.Validation.cs:94-100,145-152`.
- python-fido2: `pf2:client/__init__.py:1119-1124,1157-1162`.
- Rust: `rs:client.rs:267-271,446-450` (only `cancel` callback).
- Android: `an:client/Ctap2Client.java:80`.
- Swift: `sw:WebAuthn/WebAuthn.swift:139-142`; `sw:WebAuthn/Client/Authentication/AuthenticationOptions.swift:49-51`; `sw:Utilities/StatusStream.swift:68-103`.

WA25
- .NET: `net:Client/CeremonyDeadline.cs:20-27`; `net:Client/WebAuthnClient.Validation.cs:155-163`; `net:Client/WebAuthnClient.Authentication.cs:95-103`.
- python-fido2: `pf2:client/__init__.py:1119-1142`.
- Rust: `rs:client.rs:446-450,540-550`.
- Android: `an:client/Ctap2Client.java:80`.
- Swift: `sw:Utilities/StatusStream.swift:71-99`.

## Management

| Row | Internal refs |
| --- | --- |
| MG1 | MGMT-IMP-001, AG-19/22; [#791][mgmt] |
| MG2 | MGMT-IMP-002 (T1), MGMT-IMP-001; [#791][mgmt] |
| MG3 | MGMT-IMP-008; [#791][mgmt] |
| MG4 | MGMT-IMP-008 (A6 probe); [#791][mgmt] |
| MG5 | MGMT-IMP-003, AG-19; [#791][mgmt] |
| MG6 | MGMT-IMP-003; [#791][mgmt] |
| MG7 | none; [#791][mgmt] |
| MG8 | MGMT-XREF-001, AG-19; [#791][mgmt] |
| MG9 | MGMT-XREF-001; [#791][mgmt] |
| MG10 | MGMT-XREF-002, AG-19; [#791][mgmt] |
| MG11 | MGMT-XREF-002; [#791][mgmt] |
| MG12 | MGMT-IMP-010, AG-14/15/22; [#791][mgmt] |
| MG13 | MGMT-IMP-010, AG-22; [#791][mgmt] |
| MG14 | X2, MGMT-IMP-010, AG-22; [#791][mgmt] |
| MG15 | MGMT-IMP-012, AG-14/15; [#791][mgmt] |
| MG16 | MGMT-IMP-010/012, AG-14/15/22; [#791][mgmt] |

### Source lines

Prefixes: `.NET` paths start at `src/` on the branch worktree; `py` = `yubikey-manager/yubikit/`; `ykman` = `yubikey-manager/ykman/`; `rust` = `yubikey-manager-rust-auto/crates/yubikit/src/`; `and` = `yubikit-android/management/src/main/java/com/yubico/yubikit/management/`; `sw` = `yubikit-swift/YubiKit/YubiKit/Management/`.

| Row | Cell | Evidence |
| --- | --- | --- |
| MG1 | .NET | `src/Management/src/ManagementSession.cs:45-46` (feature 5.7), `:189-190` |
| MG1 | Python | `py/management.py:679`; CLI `ykman/_cli/config.py:502-503`, `:516-517` |
| MG1 | Rust | `rust/management.rs:972-975` |
| MG1 | Android | `and/ManagementSession.java:76-78`, `:411` |
| MG1 | Swift | `sw/ManagementSession.swift:35-36`, `:138-140` |
| MG2 | .NET | `src/Management/src/DeviceConfig.cs:213-214` |
| MG2 | Python | `py/management.py:272-273` |
| MG2 | Rust | `rust/management.rs:611-612` |
| MG2 | Android | `and/DeviceConfig.java:133-135` |
| MG2 | Swift | `sw/DeviceConfig.swift:182-184` |
| MG3 | .NET | `src/Management/src/ManagementSession.cs:39-40`, `:171` |
| MG3 | Python | `py/management.py:644` |
| MG3 | Rust | `rust/management.rs:1054-1058` |
| MG3 | Android | `and/ManagementSession.java:72-73`, `:362` |
| MG3 | Swift | `sw/ManagementSession.swift:33-34`, `:73-75` |
| MG4 | .NET | `src/Management/src/ManagementSession.cs:148-149`, `:277-290` |
| MG4 | Python | `py/management.py:617-619` |
| MG4 | Rust | `rust/management.rs:921-932` |
| MG4 | Android | `and/ManagementSession.java:207`, `:534-541` |
| MG4 | Swift | `sw/ManagementSession.swift:216-221` |
| MG5 | .NET | `src/Management/src/DeviceConfig.cs:169-173`, `:196`, `:199`, `:208` |
| MG5 | Python | `py/management.py:260-269` (`int2bytes`) |
| MG5 | Rust | `rust/management.rs:112`, `:559-561`, `:584-595` |
| MG5 | Android | `and/DeviceConfig.java:111-117`, `:122`, `:128` |
| MG5 | Swift | `sw/DeviceConfig.swift:167`, `:170`, `:173`, `:176` |
| MG6 | .NET | `src/Management/src/DeviceConfig.cs:169-173` (width only) |
| MG6 | Python | `py/management.py:260-263` |
| MG6 | Rust | `rust/management.rs:584-595` |
| MG6 | Android | `and/DeviceConfig.java:111-117` |
| MG6 | Swift | `sw/DeviceConfig.swift:167-171` |
| MG7 | .NET | `src/Management/src/DeviceConfig.cs:61-62`, `:95-121` |
| MG7 | Python | `py/management.py:265`, `:267` |
| MG7 | Rust | `rust/management.rs:559-561` |
| MG7 | Android | `and/DeviceConfig.java:46-47`, `:122`, `:125` |
| MG7 | Swift | `sw/DeviceConfig.swift:173`, `:176` |
| MG8 | .NET | `src/Core/src/Devices/DeviceInfo.cs:207-208`, `:297-304`, `:401-408` |
| MG8 | Python | `py/management.py:375-380` |
| MG8 | Rust | `rust/management.rs:745-750`; `rust/core.rs:90-96` |
| MG8 | Android | `and/DeviceInfo.java:203-204`, `:438-448` |
| MG8 | Swift | `sw/DeviceInfo.swift:176-177`, `:240-248` |
| MG9 | .NET | `src/Core/src/Devices/DeviceInfo.cs:392-399` |
| MG9 | Python | `py/management.py:82-94` |
| MG9 | Rust | `rust/management.rs:135-152` |
| MG9 | Android | `and/DeviceInfo.java:416-436` |
| MG9 | Swift | `sw/Capability.swift:41-59` |
| MG10 | .NET | `src/Core/src/Devices/DeviceInfo.cs:200` |
| MG10 | Python | `py/management.py:184` |
| MG10 | Rust | `rust/management.rs:274-275` |
| MG10 | Android | `and/FormFactor.java:49` |
| MG10 | Swift | `sw/DeviceInfo.swift:165` |
| MG11 | .NET | `src/Core/src/Devices/DeviceInfo.cs:56-59`, `:200`, `:234`; `src/Core/src/Devices/FormFactor.cs:19-20` |
| MG11 | Python | `py/management.py:185` |
| MG11 | Rust | `rust/management.rs:283` |
| MG11 | Android | `and/FormFactor.java:50-53` |
| MG11 | Swift | `sw/DeviceInfo.swift:165-168` |
| MG12 | .NET | `src/Management/src/ManagementSession.cs:226-228` |
| MG12 | Python | `py/management.py:763-764` |
| MG12 | Rust | `rust/management.rs:1015-1019` (default NotSupported), `:1305-1309` (CCID impl) |
| MG12 | Android | `and/ManagementSession.java:80-81`, `:487`, `:256-258`, `:303-305` |
| MG12 | Swift | `sw/ManagementSession.swift:37-38`, `:156-158`, `:343-348` |
| MG13 | .NET | `src/Management/src/ManagementSession.cs:223-230` |
| MG13 | Python | `py/management.py:756-766` (docstring says Bio only; no check) |
| MG13 | Rust | `rust/management.rs:1133-1137`, `:1305-1309` |
| MG13 | Android | `and/ManagementSession.java:486-489` |
| MG13 | Swift | `sw/ManagementSession.swift:155-161` |
| MG14 | .NET | `src/Management/src/ManagementSession.cs:232-255` |
| MG14 | Python | `py/management.py:756-766` |
| MG14 | Rust | `rust/management.rs:1133-1137` |
| MG14 | Android | `and/ManagementSession.java:486-489` |
| MG14 | Swift | `sw/ManagementSession.swift:155-161` |
| MG15 | .NET | `src/Management/src/Backend/SmartCardBackend.cs:68` |
| MG15 | Python | `py/management.py:752` (`<BBH`) |
| MG15 | Rust | `rust/management.rs:1283-1290` |
| MG15 | Android | `and/ManagementSession.java:466-473` (`putShort`, big-endian) |
| MG15 | Swift | no SET_MODE: grep of `sw/` for `setMode`/`0x16` finds only the PIN-complexity tag (`sw/DeviceInfo.swift:120`) |
| MG16 | .NET | `src/Management/src/Backend/SmartCardBackend.cs:59-66`; no non-test caller of `SetModeAsync` in `src/Management/src/ManagementSession.cs` |
| MG16 | Python | `py/management.py:695-754` (`:713` branch) |
| MG16 | Rust | `rust/management.rs:1087-1098` |
| MG16 | Android | `and/ManagementSession.java:63-70`, `:436-475` |
| MG16 | Swift | as MG15 |

## Security Domain

| Row | Internal refs |
| --- | --- |
| SD1 | SD-IMP-001, AG-20/22/23; [#792][sd] |
| SD2 | SD-IMP-001, AG-22/23; [#792][sd] |
| SD3 | SD-IMP-005, X2, AG-22; [#792][sd] |
| SD4 | SD-IMP-004, AG-10/19/20; [#792][sd] |
| SD5 | SD-IMP-004, AG-10/19/20; [#792][sd] |
| SD6 | SD-IMP-006, AG-19; [#792][sd] |
| SD7 | SD-IMP-008; [#792][sd] |
| SD8 | SD-IMP-002, AG-20; [#792][sd] |
| SD9 | SD-IMP-008, AG-20; [#792][sd] |
| SD10 | SD-DEP-005, AG-10/19/20; [#792][sd] |

### Source lines

Prefixes: `.NET` paths start at `src/SecurityDomain/src/` on the branch worktree; `py` = `yubikey-manager/yubikit/securitydomain.py`; `rust` = `yubikey-manager-rust-auto/crates/yubikit/src/securitydomain.rs`; `and` = `yubikit-android/core/src/main/java/com/yubico/yubikit/core/smartcard/scp/SecurityDomainSession.java`; `sw` = `yubikit-swift/YubiKit/YubiKit/SCP/SecurityDomainSession.swift`.

| Row | Cell | Evidence |
| --- | --- | --- |
| SD1 | .NET | `SecurityDomainSession.cs:80`, `:947-966` (`BlockKeyAsync`, throw at `:966`) |
| SD1 | Python | `py:209-221` (loop ends without error) |
| SD1 | Rust | `rust:619-638` |
| SD1 | Android | `and:547-562` |
| SD1 | Swift | `sw:583-606` |
| SD2 | .NET | `SecurityDomainSession.cs:865-893` (`:886-892` aggregate) |
| SD2 | Python | `py:212-220` (`raise` at `:220`) |
| SD2 | Rust | `rust:635` (`Err(e) => return Err(...)`) |
| SD2 | Android | `and:558-559` (`throw e`) |
| SD2 | Swift | `sw:583-598` (`throw error`) |
| SD3 | .NET | `SecurityDomainSession.cs:831-862` (`:853-854` default SCP03, `:859-861` end session) |
| SD3 | Python | `py:185-221` (nothing after the loop) |
| SD3 | Rust | `rust:599-643` |
| SD3 | Android | `and:519-565` |
| SD3 | Swift | `sw:558-609` |
| SD4 | .NET | `SecurityDomainSession.cs:269-300` (`:285` throw) |
| SD4 | Python | `py:122-129` (`Tlv.unpack(0xC0, d)`, `dict(zip(...))`) |
| SD4 | Rust | `rust:477-507` (`:486-496` rejects; `:500` `as_chunks::<2>().0`) |
| SD4 | Android | `and:141-154` (`Tlvs.unpackValue(0xC0, ...)`, `data.get()` loop) |
| SD4 | Swift | `sw:121-146` (`:128` tag filter, `:135` `while data.count >= 2`) |
| SD5 | .NET | `SecurityDomainSession.cs:402-424` (`:406`, `:416`) |
| SD5 | Python | `py:164` |
| SD5 | Rust | `rust:551-557` |
| SD5 | Android | `and:179-211` (`:206-209`) |
| SD5 | Swift | `sw:218-229` (`:223` `tlvs[i + 1]`) |
| SD6 | .NET | `SecurityDomainSession.cs:576-579` |
| SD6 | Python | `py:306-326` (no KID check) |
| SD6 | Rust | `rust:771-791` |
| SD6 | Android | `and:355-370` |
| SD6 | Swift | `sw:362-390` |
| SD7 | .NET | `SecurityDomainSession.cs:593`, `:640-641`, `:660-661`, `:701` |
| SD7 | Python | `py:61-82` (`Curve`), `:319`, `:376` |
| SD7 | Rust | `rust:774`, `:848`, `:888` (curve argument) |
| SD7 | Android | `and:363` (curve byte 0), `:370`, `:440-444`, `:488-492` |
| SD7 | Swift | `sw:371`, `:478-480`, `:521-523` |
| SD8 | .NET | `SecurityDomainTlvEncoding.cs:25-38`; `SecurityDomainSession.cs:552` |
| SD8 | Python | `py:280-302` (`:289-296`) |
| SD8 | Rust | `rust:727-754` |
| SD8 | Android | `and:316-333` |
| SD8 | Swift | `sw:317-340` |
| SD9 | .NET | `SecurityDomainKeyMaterial.cs:63-90`; `SecurityDomainSession.cs:522` |
| SD9 | Python | `py:327-380` (`:379`) |
| SD9 | Rust | `rust:794-835` (`:831`) |
| SD9 | Android | `and:386-430` |
| SD9 | Swift | `sw:409-452` (`:450`) |
| SD10 | .NET | `SecurityDomainSession.cs:203-208`; `SecureChannelException.cs:25-76` |
| SD10 | Python | `py:110-116` |
| SD10 | Rust | `rust:426-437` |
| SD10 | Android | `and:103-108` (`new IllegalStateException(e)`) |
| SD10 | Swift | `sw:34-45` |

## YubiOTP

| Row | Internal refs |
| --- | --- |
| OT1 | OTP-IMP-002, AG-20, [#793][otp] |
| OT2 | OTP-IMP-002, AG-20, [#793][otp] |
| OT3 | OTP-IMP-005, AG-20, [#793][otp] |
| OT4 | OTP-IMP-005, AG-14, [#793][otp] |
| OT5 | OTP-IMP-005, [#793][otp] |
| OT6 | OTP-IMP-005, AG-19, [#793][otp] |
| OT7 | OTP-IMP-005, AG-19, [#793][otp] |
| OT8 | OTP-IMP-005, [#793][otp] |
| OT9 | OTP-IMP-006, AG-14, [#793][otp] |
| OT10 | OTP-IMP-006, AG-14, [#793][otp] |
| OT11 | OTP-IMP-006, AG-12, [#793][otp] |
| OT12 | OTP-IMP-006, AG-12, [#793][otp] |
| OT13 | OTP-IMP-006, AG-12, [#793][otp] |
| OT14 | OTP-IMP-006, AG-14, [#793][otp] |
| OT15 | OTP-IMP-007, AG-19, AG-20, [review follow-up][otp-codes] |
| OT16 | OTP-IMP-007, AG-12, [review follow-up][otp-codes] |
| OT17 | OTP-IMP-008, AG-21, [#793][otp] |
| OT18 | OTP-IMP-008, AG-21, [#793][otp] |
| OT19 | OTP-IMP-008, AG-21, AG-33, [#793][otp] |
| OT20 | none found |

### Source lines

Paths: .NET = `src/YubiOtp/src/...` in the `.NET` worktree. Python = `yubikey-manager/yubikit/yubiotp.py`. Rust = `yubikey-manager-rust-auto/crates/yubikit/src/yubiotp.rs`. Android = `yubikit-android/yubiotp/src/main/java/com/yubico/yubikit/yubiotp/`. Swift = `yubikit-swift/YubiKit/YubiKit/YubiOTP/`.

- OT1
  - .NET: `YubiOtpSession.cs:42` (feature 3.0.0), `:340`, `:342-347` (45-byte check), `:43`.
  - Python: `yubiotp.py:870-877`. Rust: `yubiotp.rs:1273-1278`.
  - Android: `YubiOtpSession.java:112` (constant only; no other use).
  - Swift: `YubiOTP.swift:186` (command constant), `YubiOTPSession.swift:57-64` and `:235` (used only for the NEO refresh with an invalid 51-byte map); no public scan-map method.
- OT2
  - .NET: `YubiOtpSession.cs:353-360` (zeros at `:359`).
  - Python/Rust: no reset method (`yubiotp.py:870-877`, `yubiotp.rs:1273-1278` are the only scan-map entry points).
  - Android/Swift: as row 1.
- OT3
  - .NET: `Backend/SmartCardBackend.cs:220-239` (`:230` window, `:231-232` reset rule).
  - Python: `yubiotp.py:693-698`. Rust: `yubiotp.rs:1414-1419`.
  - Android: `YubiOtpSession.java:226-231` (parses state; no check).
  - Swift: `YubiOTPSession+Interface.swift:142-149`.
- OT4
  - .NET: `YubiOtpSession.cs:187-203`, `:182`, `Backend/SmartCardBackend.cs:42-51` (firmware passed in), `:230`.
  - Python: `yubiotp.py:694`. Rust: `yubiotp.rs:1415`.
  - Swift: `YubiOTPSession+Interface.swift:146` (prefix of status, `resolvingDevelopment`).
  - Android: no sequence check (row 3).
- OT5
  - .NET: `Backend/SmartCardBackend.cs:229` (`& 0xFF`), `:234`.
  - Python: `yubiotp.py:691-698`. Rust: `yubiotp.rs:1411` (`wrapping_add`).
  - Swift: `YubiOTPSession+Interface.swift:144` (`&+`).
  - Android: no sequence check.
- OT6
  - .NET: `Backend/SmartCardBackend.cs:117-125`, `:222-225`; HID `Backend/HidBackend.cs:67-71`.
  - Python: `yubiotp.py:687-688` (re-read if empty), `:690`, `:695` (index).
  - Rust: `yubiotp.rs:1403` (empty re-read), `:1408` (`unwrap_or(&0)`), `:1416` (`is_none_or`).
  - Android: `YubiOtpSession.java:475-478` (`ByteBuffer.wrap(status, 4, 2)`), used at `:229` and `:265`.
  - Swift: `YubiOTPSession+Interface.swift:160-167`.
- OT7
  - .NET: `Backend/SmartCardBackend.cs:241` (set after checks); session assigns `_status` from the returned value at `YubiOtpSession.cs:304`, `:324`, `:369`, `:413`, `:630`.
  - Python: `yubiotp.py:690`, `:786`. Rust: `yubiotp.rs:1408-1409`.
  - Swift: `YubiOTPSession+Interface.swift:78-81`; NFC dummy-status path `:72-75`, `:57`.
  - Android: `YubiOtpSession.java:226-231`.
- OT8
  - .NET: `Backend/SmartCardBackend.cs:163-167`, `:177`; HMAC suffix zeroed `:171-174`.
  - Python: `yubiotp.py:701-705`. Rust: `yubiotp.rs:1451-1460`. Android: `YubiOtpSession.java:238`.
  - Swift: `YubiOTPSession+Interface.swift:111-117`.
- OT9
  - .NET: `ConfigState.cs:44-47`, `:68`; `YubiOtpSession.cs:230-234`.
  - Python: `yubiotp.py:779-781`. Rust: `yubiotp.rs:1192-1198`.
  - Android: `YubiOtpSession.java:197`, `:211`, `:475-478`.
  - Swift: `YubiOTPSession.swift:215-216`, `YubiOTPSession+Interface.swift:53-60`.
- OT10
  - .NET: `Backend/SmartCardBackend.cs:58-60`, `:82-96`.
  - Python: `yubiotp.py:725-741`. Rust: `yubiotp.rs:1354-1356`, `:1383` (no Management select).
  - Android: `YubiOtpSession.java:180-195`.
  - Swift: `YubiOTPSession.swift:180-195` (`:181`); USB contactless counted as NFC at `:87-89`.
- OT11
  - .NET: `HotpSlotConfiguration.cs:63`, `SlotConfiguration.cs:60-67`.
  - Python: `yubiotp.py:433-434`. Rust: `yubiotp.rs:867-873`.
  - Android: `SlotConfiguration.java:85` (OATH_HOTP flag 2.1); `BaseSlotConfiguration.java:83`.
  - Swift: `SlotConfiguration.swift:367`, `:376-378`.
- OT12
  - .NET: `StaticPasswordSlotConfiguration.cs:38`.
  - Python: `yubiotp.py:478-479`. Rust: `yubiotp.rs:867-873`.
  - Android: `SlotConfiguration.java:69-70` (SHORT_TICKET flag 2.0); the other default flags are `NonFailingFlag` (`:141`).
  - Swift: `SlotConfiguration.swift:259`.
- OT13
  - .NET: `UpdateConfiguration.cs:36`, `YubiOtpSession.cs:39`, `:268-275`.
  - Python: `yubiotp.py:564-565`, `:834`. Rust: `yubiotp.rs:867-873`, `:1230`.
  - Android: `YubiOtpSession.java:87-88`, `:396`; `UpdateConfiguration.java:53-54`.
  - Swift: `YubiOTP.swift:101-102`, `SlotConfiguration.swift:453-455`.
- OT14
  - .NET: `SlotConfiguration.cs:66-67`, `YubiOtpSession.cs:95`, `:200-202`, `:247`, `:270`, `:278`, `:678`; `Core/Devices/FirmwareVersion.cs:63`, `:111-118`.
  - Python: `yubiotp.py:246-247`, `:331-332`. Rust: `core.rs:63-72`.
  - Android: `BaseSlotConfiguration.java:78-79`.
  - Swift: `Version.swift:28`, `:86-89`.
- OT15
  - .NET: `YubiOtpSession.cs:44-45`, `:278-283`, `:288-296`.
  - Python: `yubiotp.py:838-841`. Rust: `yubiotp.rs:1235-1237`.
  - Android: `YubiOtpSession.java:400-402` (`Arrays.equals`).
  - Swift: `YubiOTP.swift:41-43` (all-zero rejected), `YubiOTPSession+Configuration.swift:70`.
- OT16
  - .NET: `YubiOtpSession.cs:647-663` (`:651-654`); HID pad `Core/Protocols/Otp/Hid/OtpHidProtocol.cs:185-186`.
  - Python: `yubiotp.py:783-788`. Rust: `yubiotp.rs:1443-1445`. Android: `YubiOtpSession.java:462-471` (`:470`).
  - Swift: `YubiOTPSession+Configuration.swift:137-140`.
- OT17
  - .NET: `YubiOtpSession.cs:387`.
  - Python: `yubiotp.py:275-277`, `:285-286`. Rust: `yubiotp.rs:646`, `:651`.
  - Android: `YubiOtpSession.java:424-431` (`:430`).
  - Swift: `YubiOTPSession+Configuration.swift:118-127`; `NDEFConfiguration.swift:19-20`.
- OT18
  - .NET: `YubiOtpSession.cs:395-404`.
  - Python: no disable path in `yubiotp.py` (`:879-899` is the only NDEF writer). Rust: `yubiotp.rs:1281-1291`.
  - Android: `YubiOtpSession.java:424-431`. Swift: `YubiOTPSession+Configuration.swift:118-127`.
- OT19
  - .NET: `YubiOtpSession.cs:548-565` (`:557`).
  - Python: `yubiotp.py:278-282`, list `:211-246` (`:230` vs `:241-246`).
  - Rust: `yubiotp.rs:647-650`, list `:140-175` (`:159` vs `:170-175`).
  - Android: `YubiOtpSession.java:519-526`, list `:481-516` (`:500` vs `:511-516`).
  - Swift: `NDEFConfiguration.swift:29`, list `:51-58` (`:54` vs `:56-57`).
- OT20
  - .NET: `YubiOtpSession.cs:431-436`.
  - Python: `yubiotp.py:919-921`; HID `yubikit/core/otp.py:175-177`.
  - Rust: `yubiotp.rs:1488-1489`, `:1585-1586`.
  - Android: `YubiOtpSession.java:453-455`.
  - Swift: `YubiOTPSession.swift:136-138`.

## YubiHSM Auth

| Row | Internal refs |
| --- | --- |
| HS1 | HSM-IMP-003, AG-19, [#794][hsm] |
| HS2 | HSM-IMP-003, AG-19, [#794][hsm] |
| HS3 | HSM-IMP-003, AG-19, [#794][hsm] |
| HS4 | HSM-IMP-008, AG-21, [#794][hsm] |
| HS5 | HSM-IMP-008, AG-21, [#794][hsm] |
| HS6 | HSM-IMP-008, CORE-HSM-X002, AG-21, [#794][hsm] |
| HS7 | HSM-IMP-008, AG-21, [#794][hsm] |
| HS8 | HSM-IMP-001, AG-20, [#794][hsm] |
| HS9 | HSM-IMP-007, AG-12, [#794][hsm] |
| HS10 | HSM-IMP-007, AG-12, [#794][hsm] |
| HS11 | CORE-HSM-X001, AG-22, [#794][hsm] |
| HS12 | HSM-IMP-001, AG-20, [#794][hsm] |

### Source lines

Paths: .NET = `src/YubiHsm/src/...`. Python = `yubikey-manager/yubikit/hsmauth.py`. Rust = `yubikey-manager-rust-auto/crates/yubikit/src/hsmauth.rs`.

- HS1
  - .NET: `HsmAuthSession.cs:265` (cast keeps unknown value).
  - Python: `hsmauth.py:256` (`ALGORITHM(data[0])`; `IntEnum` at `:104-109`).
  - Rust: `hsmauth.rs:487-489`, `:212-218`.
- HS2
  - .NET: `HsmAuthSession.cs:266-272`.
  - Python: `hsmauth.py:257`. Rust: `hsmauth.rs:490`.
- HS3
  - .NET: `HsmAuthSession.cs:262-263`, `:96-98`.
  - Python: `hsmauth.py:258-259` (decode by slice), input-only bound at `:138-149`.
  - Rust: `hsmauth.rs:482-486`, `:492`; input-only bound `:338-346`.
- HS4
  - .NET: `HsmAuthSession.cs:961-963`.
  - Python: `hsmauth.py:211-220`. Rust: `hsmauth.rs:283-287`.
- HS5
  - .NET: `HsmAuthSession.cs:965-968`, `SessionKeys.cs:37`.
  - Python: `hsmauth.py:212-214`. Rust: `hsmauth.rs:288-292`.
- HS6
  - .NET: `HsmAuthSession.cs:981-984` (`response.Clear()`), `:956-957`.
  - Python: `hsmauth.py:628`, `:211-220` (no clearing).
  - Rust: `hsmauth.rs:857`, `:876` (reply `Vec` returned and dropped), `:263-266` (key zeroize).
- HS7
  - .NET: `SessionKeys.cs:95-100`.
  - Python: `hsmauth.py:211-220`. Rust: `hsmauth.rs:282-287`.
- HS8
  - .NET: `HsmAuthSession.cs:743-769` (`:761-766`), `:771-780`, `:91` (65-byte constant); `Core/Cryptography/AsnUtilities.cs:84-93` (uncompressed points only).
  - Python: `hsmauth.py:452`. Rust: `hsmauth.rs:673-681`, `:936-954`.
- HS9
  - .NET: `HsmAuthSession.cs:566`, `:592-597`.
  - Python: `hsmauth.py:661`, `:685-692`, `:609-610` (truthiness test).
  - Rust: `hsmauth.rs:888`, `:905`, `:843-845`.
- HS10
  - .NET: `HsmAuthSession.cs:414`, `:435-436`.
  - Python: `hsmauth.py:635`, `:609-610`.
  - Rust: `hsmauth.rs:866`, `:843-845`.
- HS11
  - .NET: `HsmAuthSession.cs:505-532` (`:513-524`).
  - Python: `hsmauth.py:245-248`. Rust: `hsmauth.rs:464-469`.
- HS12
  - .NET: `HsmAuthSession.cs:647-652` (`_backend.SendAsync`, no retry check; contrast `:949-954`).
  - Python: `hsmauth.py:718`. Rust: `hsmauth.rs:931`.
- Android/Swift cells: no HSM Auth code in the pinned checkouts. Swift: `YubiKit/YubiKit/Management/Capability.swift:29-30`; grep of `YubiKit/YubiKit` finds no session. Android: no `hsm` module; only management/capability constants.

## PIV

| Row | Internal refs |
| --- | --- |
| PV1 | PIVIMP-001, AG-20; [#795][piv] |
| PV2 | PIVIMP-001, AG-20 |
| PV3 | PIVIMP-001, AG-20 |
| PV4 | PIVIMP-007a, AG-19 |
| PV5 | PIVIMP-007a, AG-19 |
| PV6 | PIVIMP-004, AG-12; [#795][piv] |
| PV7 | PIVIMP-010, AG-25 |
| PV8 | PIVIMP-009, AG-20/21 |
| PV9 | PIVIMP-007b, AG-21 |
| PV10 | PIVIMP-007b, AG-19/21 |
| PV11 | PIVIMP-007b, AG-21 |
| PV12 | PIVIMP-002, AG-21/22/31 |
| PV13 | PIVIMP-002, AG-21 |
| PV14 | PIVIMP-002, AG-21/31 |
| PV15 | PIVIMP-002, AG-21/31 |
| PV16 | PIVIMP-002, AG-31 |
| PV17 | PIVIMP-002, AG-31 |
| PV18 | PIVIMP-002, AG-22 |
| PV19 | PIVIMP-002, AG-21/22 |
| PV20 | PIVIMP-002, AG-22 |

### Source lines

.NET paths are relative to this repository; sibling paths relative to the pinned checkout named in the column header note. All paths are from the repo roots (`yubikey-manager/`, `yubikey-manager-rust-auto/`, `yubikit-android/`, `yubikit-swift/`).

PV1
- .NET: `src/Piv/src/PivSession.cs:196-198`; `src/Piv/src/Bio/BioProtocol.cs:43-44`
- Python: `yubikey-manager/yubikit/piv.py:736-746`
- Rust: `yubikey-manager-rust-auto/crates/yubikit/src/piv.rs:1265-1273`
- Android: `yubikit-android/piv/src/main/java/com/yubico/yubikit/piv/PivSession.java:290-301`
- Swift: `yubikit-swift/YubiKit/YubiKit/PIV/PIVSession.swift:814-824` (blockPin/blockPuk at 816-817, no bio read)

PV2
- .NET: `src/Piv/src/Bio/BioProtocol.cs:52-53` (`forReset` excludes `6A82`)
- Python: `yubikit/piv.py:1123-1128`; `yubikit/core/smartcard/__init__.py:124,127`
- Rust: `crates/yubikit/src/piv.rs:1266-1272` (`_ => {}`)
- Android: `piv/.../PivSession.java:566-571`
- Swift: `YubiKit/PIV/PIVSession.swift:1015-1029` (no status mapping; no reset use)

PV3
- .NET: `Bio/BioProtocol.cs:66-91` (duplicate at 79-80, flag >1 at 87), `:93-99` (tag continuation), `:101-111` (field length)
- Python: `yubikit/piv.py:1118-1133` (`dict` last-wins via `core/__init__.py:364-365`)
- Rust: `crates/yubikit/src/piv.rs:1266-1272` (reset ignores any `Err`); `:1756-1800`; `crates/yubikit/src/__internal/tlv.rs:141-144` (last wins)
- Android: `piv/.../PivSession.java:557-564`; `core/.../util/Tlvs.java:55-63` (`LinkedHashMap.put`, last wins)
- Swift: `YubiKit/PIV/PIVSession.swift:1018-1027`

PV4
- .NET: `src/Piv/src/Cryptography/PrivateKeyOperations.cs:427-447`
- Python: `yubikit/piv.py:1496-1502`; `yubikit/core/__init__.py:341-345,368-372`
- Rust: `crates/yubikit/src/piv.rs:2181-2182`; `crates/yubikit/src/__internal/tlv.rs:147-161` (no end-of-buffer check)
- Android: `piv/.../PivSession.java:456-466`; `core/.../util/Tlvs.java:107-114`; `core/.../util/Tlv.java:97-104`
- Swift: `YubiKit/PIV/PIVSession.swift:1172-1182` — parser is Apple `TKBERTLVRecord(from:)`; trailing-byte behavior is not in the pinned source (`not checked`)

PV5
- .NET: `PrivateKeyOperations.cs:141-142`, `:358-360`, `:451-463`
- Python: `yubikit/piv.py:1160,1212`
- Rust: `crates/yubikit/src/piv.rs:1809-1816,1839-1855`
- Android: `piv/.../PivSession.java:395-420`
- Swift: `YubiKit/PIV/PIVSession.swift:1157-1183`

PV6
- .NET: `src/Piv/src/DataObjects/KeyHistory.cs:71-81,146-173`; `src/Piv/src/DataObjects/CardholderUniqueId.cs:77,102`; `src/Piv/src/DataObjects/TypedDataObjectProtocol.cs:110,125`; raw access `src/Piv/src/PivSession.cs:767-780`
- Python: `yubikit/piv.py:487-546` (Chuid); no KeyHistory/CCC parser (only `KEY_HISTORY` constant at :238)
- Rust: `crates/yubikit/src/piv.rs:456-479`; `crates/ykman-cli/src/piv.rs:831,1639`
- Android: `piv/.../ObjectId.java:21,22,32`
- Swift: `YubiKit/PIV/PIVDataTypes.swift:23-39`

PV7
- .NET: `src/Piv/src/DataObjects/DataObjectProtocol.cs:123-138`
- Python: `yubikit/piv.py:1235,1254`; `yubikit/core/__init__.py:264-266`
- Rust: `crates/yubikit/src/piv.rs:1873-1881,1891-1895,952-954`; `crates/yubikit/src/core.rs:125-131`
- Android: `piv/.../ObjectId.java:61-69`; `piv/.../PivSession.java:1269-1292`
- Swift: `YubiKit/PIV/PIVSession.swift:535-538,551-554`

PV8
- .NET: `src/Piv/src/DataObjects/AdminData.cs:35-38,130,224,246-263`; `src/Piv/src/Authentication/PinOnlyMetadata.cs:169`
- Python: `ykman/piv.py:214,259-260`
- Rust: `crates/ykman/src/piv.rs:8-12,20-29,39-53` (tags 81/82 modeled, others opaque)
- Android: `piv/.../ObjectId.java:56` (constant only)
- Swift: `YubiKit/PIV/PIVDataTypes.swift:30-31` (constant only)

PV9
- .NET: `src/Piv/src/Certificates/CertificateProtocol.cs:95-127`
- Python: `yubikit/piv.py:673-688`
- Rust: `crates/yubikit/src/piv.rs:1035-1048`
- Android: `piv/.../CompressionUtils.java` (0x01,0x00 branch); `piv/.../ZlibUtils.java:94-120`
- Swift: `YubiKit/Compression/Data+Gids.swift:38-76`; `Data+Compression.swift:41-45`

PV10
- .NET: `CertificateProtocol.cs:75-79`
- Python: `yubikit/piv.py:1268-1276`
- Rust: `crates/yubikit/src/piv.rs:1916-1929`
- Android: `piv/.../PivSession.java:888-898` (`certInfo[0] != 0` → decompress)
- Swift: `YubiKit/PIV/PIVSession.swift:616-629` (only `== 1` decompresses)

PV11
- .NET: `CertificateProtocol.cs:37,111-115`
- Python: `yubikit/piv.py:670,677`
- Rust: `crates/yubikit/src/piv.rs:1028-1032,1038-1042`
- Android: `piv/.../GzipUtils.java:59-75`; `piv/.../ZlibUtils.java:105-111`
- Swift: `YubiKit/Compression/Data+Gzip.swift:209-257`

PV12
- .NET: `src/Piv/src/IPivSession.cs:185,243,758`; `src/Piv/src/PivSession.cs:405,459,943`; raw CLI calls `src/Cli.Commands/src/Piv/PivCommands.cs:369,474`
- Python: `ykman/piv.py:314-414`
- Rust: `crates/ykman/src/piv.rs:95-144`; `crates/ykman-cli/src/piv.rs:1085-1087,1171-1173,1231`
- Android: `piv/.../ObjectId.java:56` (constant only)
- Swift: `YubiKit/PIV/PIVSession.swift:653,898,952` (raw calls); `PIVDataTypes.swift:30-35`

PV13
- .NET: `src/Piv/src/Authentication/PinOnlyMetadata.cs:40,121-140,198-201`
- Python: `ykman/piv.py:209-214,253-261,264-273`
- Rust: `crates/ykman/src/piv.rs:39-53,88-93`
- Android/Swift: no PIN-only logic (see PV12)

PV14
- .NET: `src/Piv/src/PivSession.cs:1261-1269`
- Python: `ykman/piv.py:345-348`
- Rust: `crates/ykman/src/piv.rs:115-133` (only flags changed; salt entry retained)
- Android/Swift: see PV12

PV15
- .NET: `PivSession.cs:405-431,1162-1210`
- Python: `ykman/piv.py:378-398`
- Rust: `crates/ykman-cli/src/piv.rs:1063-1090`
- Android/Swift: see PV12

PV16
- .NET: `PivSession.cs:425-426`
- Python: `ykman/piv.py:385-398` (no stored-flag check)
- Rust: `crates/ykman-cli/src/piv.rs:1085-1087`
- Android/Swift: see PV12

PV17
- .NET: `PivSession.cs:470-471`
- Python: `ykman/piv.py:401-414`
- Rust: `crates/ykman-cli/src/piv.rs:1171-1173`
- Android/Swift: see PV12

PV18
- .NET: `src/Piv/src/ManagementKeyStorage.cs:7-14`; `PivSession.cs:943-966`
- Python: `ykman/piv.py:314-320`
- Rust: `crates/ykman/src/piv.rs:96-102`
- Android/Swift: see PV12

PV19
- .NET: `PinOnlyMetadata.cs:30-43,58-89,165-172`; `PivSession.cs:962-966,1219-1230`
- Python: `ykman/piv.py:276-311,333-340`
- Rust: `crates/ykman/src/piv.rs:20-29,59-70,103-110`
- Android/Swift: see PV12

PV20
- .NET: `PivSession.cs:1298-1322`
- Python: `ykman/piv.py:329-375`
- Rust: `crates/ykman/src/piv.rs:103-142`
- Android/Swift: see PV12

## OpenPGP

| Row | Internal refs |
| --- | --- |
| PG1 | PGP-IMP-002, AG-16; [#796][pgp] |
| PG2 | PGP-CORE-001, AG-12 |
| PG3 | PGP-IMP-002, AG-16 |
| PG4 | PGP-IMP-003, AG-16 |
| PG5 | PGP-IMP-019, AG-20 |
| PG6 | PGP-IMP-005, AG-16/20/22 |
| PG7 | PGP-IMP-005, AG-20 |
| PG8 | PGP-IMP-005, AG-20/22 |
| PG9 | PGP-CORE-001/003, AG-12/14; [NEO review][pgp-neo] |
| PG10 | PGP-IMP-014, AG-25 |
| PG11 | PGP-IMP-018, AG-19 |
| PG12 | PGP-IMP-018, AG-19 |
| PG13 | PGP-IMP-018, AG-19 |
| PG14 | PGP-IMP-018, AG-19 |
| PG15 | PGP-IMP-018, AG-19 |
| PG16 | PGP-IMP-018, AG-19 |
| PG17 | PGP-IMP-007, AG-25 |
| PG18 | PGP-IMP-013, AG-25 |

### Source lines

.NET paths relative to `src/OpenPgp/src`. Sibling paths: Python `yubikey-manager/yubikit/openpgp.py`; Rust `yubikey-manager-rust-auto/crates/yubikit/src/openpgp.rs`; Android `yubikit-android/openpgp/src/main/java/com/yubico/yubikit/openpgp/` (abbreviated `…/`).

PG1
- .NET: `OpenPgpSession.Config.cs:200-218`; `IOpenPgpSession.cs:565-584` (docs); `OpenPgpSession.cs:239-258` (`PutDataAsync`, no capability test)
- Python: `openpgp.py:1174-1192`
- Rust: `openpgp.rs:2120-2133`
- Android: `…/OpenPgpSession.java:329-338`

PG2
- .NET: `PwStatus.cs:32-33,117-121`
- Python: `openpgp.py:344-357`
- Rust: `openpgp.rs:929-942`
- Android: `…/PwStatus.java:88-97`

PG3
- .NET: `OpenPgpSession.Pin.cs:366-371`
- Python: `openpgp.py:1194-1203,1205-1208` (no block-2 branch)
- Rust: `openpgp.rs:1912-1936`
- Android: `…/OpenPgpSession.java:340-344,528-543`

PG4
- .NET: `OpenPgpSession.Pin.cs:373-381`
- Python: `openpgp.py:1194-1203`
- Rust: `openpgp.rs:1918-1927`
- Android: `…/OpenPgpSession.java:342,536-537` (calls `process` only)

PG5
- .NET: `OpenPgpSession.Pin.cs:282-307`, `:310-324`
- Python: `openpgp.py:1209-1215`
- Rust: `openpgp.rs:1934-1944`
- Android: `…/OpenPgpSession.java:345-352`

PG6
- .NET: `OpenPgpSession.Reset.cs:77-99` (`:90-93`)
- Python: `openpgp.py:1120-1126`
- Rust: `openpgp.rs:2144-2151`
- Android: `…/OpenPgpSession.java:481-489`

PG7
- .NET: `OpenPgpSession.Reset.cs:46-50`; `OpenPgpSession.cs:336-343` (`TransmitAsync` throws)
- Python: `openpgp.py:1129-1131`
- Rust: `openpgp.rs:2153-2155`
- Android: `…/OpenPgpSession.java:493-495`

PG8
- .NET: `OpenPgpSession.Reset.cs:52-74`
- Python: `openpgp.py:1110-1133` (returns after ACTIVATE)
- Rust: `openpgp.rs:2138-2158`
- Android: `…/OpenPgpSession.java:475-497`

PG9
- .NET: `OpenPgpSession.cs:45,182-198`; `OpenPgpSession.Reset.cs:29`
- Python: `openpgp.py:1010,1019-1028,1036-1041,1115`
- Rust: `openpgp.rs:1767-1779,2140`
- Android: `…/OpenPgpSession.java:71-72,191-197,476`

PG10
- .NET: `OpenPgpSession.Keys.cs:123-124`
- Python: `openpgp.py:1615-1619`
- Rust: `openpgp.rs:2421-2429`
- Android: `…/OpenPgpSession.java:1181-1192`

PG11
- .NET: `PwStatus.cs:116`; `OpenPgpSession.Pin.cs:237`; `PinPolicy.cs:20-31`
- Python: `openpgp.py:345-348`
- Rust: `openpgp.rs:216-224`
- Android: `…/PwStatus.java:88-91`

PG12
- .NET: `AlgorithmAttributes.cs:55-62,65-76`
- Python: `openpgp.py:428-433,1016`
- Rust: `openpgp.rs:641-650,1794-1797`
- Android: `…/AlgorithmAttributes.java:36-49`; `…/OpenPgpSession.java:202`

PG13
- .NET: `AlgorithmAttributes.cs:123`
- Python: `openpgp.py:452-457,477-479`
- Rust: `openpgp.rs:699-701`
- Android: `…/AlgorithmAttributes.java:63-70,102-108`

PG14
- .NET: `AlgorithmAttributes.cs:199-219,229-243`
- Python: `openpgp.py:487-498,556-565`
- Rust: `openpgp.rs:811-825`
- Android: `…/OpenPgpCurve.java:61-70`; `…/AlgorithmAttributes.java:191-203`

PG15
- .NET: `AlgorithmAttributes.cs:115-122`
- Python: `openpgp.py:476-479`
- Rust: `openpgp.rs:693-701`
- Android: `…/AlgorithmAttributes.java:102-108`

PG16
- .NET: `DiscretionaryDataObjects.cs:159-171`; `GenerationTimes.cs:26-34`
- Python: `openpgp.py:588-593,1482-1492`
- Rust: `openpgp.rs:1025-1040,2301-2307`
- Android: `…/DiscretionaryDataObjects.java:41,165`; `…/OpenPgpSession.java:857-861`

PG17
- .NET: `OpenPgpSession.Crypto.cs:259-292`
- Python: `openpgp.py:1750-1766`
- Rust: `openpgp.rs:2466-2483`
- Android: `…/OpenPgpSession.java:1282-1303`

PG18
- .NET: `Crt.cs:42-46,54-59`
- Python: `openpgp.py:367`
- Rust: `openpgp.rs:416-425`
- Android: `…/Crt.java:25-26`

## Shared SDK policy

| Row | Internal refs |
| --- | --- |
| SP1 | X1/X2, AG-22/23/29/31 |
| SP2 | AG-31, X2, [#789][oath] |
| SP3 | X2, AG-22/23, [#792][sd] |
| SP4 | X8, AG-14, CTAP-IMP-002, MGMT-IMP-008, OTP-IMP-006, PGP-CORE-003, [#790][ctap], [#791][mgmt], [#793][otp], [#794][hsm], [#796][pgp] |
| SP5 | X8, AG-14, Feature |
| SP6 | X8, AG-14 |
| SP7 | X8, AG-14, MGMT-IMP-008/012, OTP-IMP-006, CORE-HSM-X004, [#791][mgmt], [#793][otp], [#794][hsm] |
| SP8 | MGMT-IMP-012, AG-15, [#791][mgmt] |
| SP9 | PGP-CORE-003, AG-14 Q6, [#796][pgp] |
| SP10 | X13, AG-20/31, PIVIMP-003, [#795][piv] |
| SP11 | X13, AG-20/31, PGP-IMP-011, [#796][pgp] |
| SP12 | R1, AG-24–27, [#789][oath] |
| SP13 | R1, AG-24–27, [#793][otp] |
| SP14 | R1, AG-24–27, [#796][pgp] |
| SP15 | CTAP-IMP-027, WA-IMP-013, X12/AG-23, [#790][ctap], [#798][wa] |
| SP16 | CTAP-IMP-027, WA-IMP-013, [#798][wa] |
| SP17 | X12/AG-23, [#794][hsm] |
| SP18 | X12, AG-23, [#794][hsm] |
| SP19 | SD-IMP-006, AG-23/30, [#792][sd] |
| SP20 | SD-IMP-006, AG-30, [#792][sd] |
| SP21 | X11, AG-11/32, [#790][ctap], [#798][wa] |
| SP22 | CTAP-IMP-040, WA-IMP-019, AG-32, [#790][ctap], [#798][wa] |
| SP23 | CTAP-IMP-040, WA-IMP-019, AG-11, [#790][ctap], [#798][wa] |
| SP24 | CTAP-IMP-040, WA-IMP-019, AG-11, [#790][ctap], [#798][wa] |

### Source lines

Format: row → cell → path:line. `.NET` = this repository; sibling paths start at each repository root (for example `yubikey-manager/`).

- **SP1** .NET: `docs/architecture/connection-ownership-and-contention.md:171-190`; `src/Core/src/Utilities/ExchangeGuard.cs:17-45`. Python: `yubikey-manager/yubikit/` grep finds `threading` only for `Event`/`Timer` (`core/fido.py:30`, `core/otp.py:31`, `core/__init__.py:35`, `yubiotp.py:34`). Rust: `yubikey-manager-rust-auto/crates/yubikit/src/oath.rs:824-828` (`&mut self`). Android: `yubikit-android/core/src/main/java/com/yubico/yubikit/core/application/CommandState.java:50,55` is the only `synchronized` in `core/src/main`. Swift: `yubikit-swift/YubiKit/YubiKit/OATH/OATHSession.swift:48`, `PIV/PIVSession.swift:25`, `Session/SmartCard/SmartCardInterface.swift:21` (`actor`).
- **SP2** .NET: `src/Oath/src/OathSession.cs:668-702`. Python: `yubikey-manager/yubikit/oath.py:316-324`. Rust: `yubikey-manager-rust-auto/crates/yubikit/src/oath.rs:679-690` (SCP at `:597-607` only in `new_with_scp`). Android: `yubikit-android/oath/src/main/java/com/yubico/yubikit/oath/OathSession.java:199-213`. Swift: `yubikit-swift/YubiKit/YubiKit/OATH/OATHSession.swift:151-156`; device id computed at init `:114`.
- **SP3** .NET: `src/SecurityDomain/src/SecurityDomainSession.cs:831-863`. Python: `yubikey-manager/yubikit/securitydomain.py:185-221`. Rust: `yubikey-manager-rust-auto/crates/yubikit/src/securitydomain.rs:599-643`. Android: `yubikit-android/core/src/main/java/com/yubico/yubikit/core/smartcard/scp/SecurityDomainSession.java:519-565`. Swift: `yubikit-swift/YubiKit/YubiKit/SCP/SecurityDomainSession.swift:558-603`.
- **SP4** .NET: `src/Ctap2/src/Ctap2Session.cs:179`; `src/Management/src/ManagementSession.cs:151,298-302`; `src/YubiHsm/src/HsmAuthSession.cs:190-199`; `src/YubiOtp/src/YubiOtpSession.cs:187-203`; `src/OpenPgp/src/OpenPgpSession.cs:182-204`; PIV reads applet only `src/Piv/src/PivSession.cs:143-146`. Python: `yubikit/piv.py:706-715`, `yubikit/openpgp.py:1010,1019-1022`, `yubikit/hsmauth.py:232`. Rust: `crates/yubikit/src/piv.rs:1208-1216`. Android: `piv/.../PivSession.java:239-240`. Swift: `YubiKit/YubiKit/PIV/PIVSession.swift:53-64`.
- **SP5** .NET: `src/Core/src/Devices/FirmwareVersion.cs:63,182,185`; `src/Core/src/Devices/Feature.cs:53-58`. Python: `yubikit/core/__init__.py:254-261`. Rust: `crates/yubikit/src/core.rs:77-85`. Android: `yubikit-android/core/src/main/java/com/yubico/yubikit/core/Version.java:61-79`, `core/application/Feature.java:76` (`overrideOf(version).compareTo`). Swift: `YubiKit/YubiKit/Version.swift:52-60`.
- **SP6** .NET: no `0.0.1` handling (grep `(0, 0, 1)`/`DevelopmentVersion` in `src/*/src` empty). Python: `yubikit/core/__init__.py:238-251`; `yubikit/management.py:617-619`. Rust: `crates/yubikit/src/core.rs:48-70`. Android: `yubikit-android/core/.../application/SessionVersionOverride.java:27-60`; `management/.../ManagementSession.java:525-545`. Swift: `YubiKit/YubiKit/Version.swift:28,80-91`; `Management/ManagementSession.swift:113-118`.
- **SP7** .NET: `src/Core/src/Devices/DeviceInfo.cs:348-352`; `src/Management/src/ManagementSession.cs:298-302`; `src/YubiHsm/src/HsmAuthSession.cs:198,208-209`; `src/YubiOtp/src/YubiOtpSession.cs:200-202`; `src/OpenPgp/src/OpenPgpSession.cs:195-199`. Python: `yubikit/management.py:386-397`. Rust: `crates/yubikit/src/management.rs:755-772`. Android: `yubikit-android/management/.../DeviceInfo.java:214-224`. Swift: `YubiKit/YubiKit/Management/DeviceInfo.swift:191-194`.
- **SP8** .NET: `src/Management/src/Backend/SmartCardBackend.cs:59-77` (`IsAtLeast` true for major-zero: `FirmwareVersion.cs:182`). Python: `yubikit/management.py:695-751`. Rust: `crates/yubikit/src/management.rs:1087-1099`. Android: `ManagementSession.java:63-69` (`FEATURE_MODE` needs [3.0.0, 5.0.0), so unresolved `0.x` is refused), `:443-473`, `:525-545`. Swift: grep `setMode|SET_MODE` in `Management/*.swift` empty.
- **SP9** .NET: `src/OpenPgp/src/Backend/OpenPgpBackend.cs:64-90`; `src/OpenPgp/src/OpenPgpSession.cs:204`. Python: `yubikit/openpgp.py:1019-1027`. Rust: `crates/yubikit/src/openpgp.rs:1770-1777`. Android: `yubikit-android/openpgp/.../OpenPgpSession.java:192` (`sendAndReceive`, no 6985 mapping).
- **SP10** .NET: `src/Piv/src/Features.cs:55-63`; `src/Piv/src/PivSession.cs:1132-1133`. Python: `yubikit/piv.py:619-622`. Rust: `crates/yubikit/src/piv.rs:1077-1085`. Android: `yubikit-android/piv/.../PivSession.java:109-115,1056-1060`. Swift: `YubiKit/YubiKit/PIV/PIVSessionFeature.swift:94-95`; `PIV/PIVSession.swift:1236-1240`.
- **SP11** .NET: `src/OpenPgp/src/OpenPgpSession.Keys.cs:38-44`. Python: `yubikit/openpgp.py:1535-1536`. Rust: `crates/yubikit/src/openpgp.rs:2327-2331`. Android: `yubikit-android/openpgp/.../OpenPgpSession.java:111-116,1039`. Swift: no OpenPGP (`YubiKit/YubiKit/` has no OpenPGP dir).
- **SP12** .NET: `src/Oath/src/IOathSession.cs:172`; `src/Oath/src/OathSession.cs:395`. Python: `yubikit/oath.py:463`. Rust: `crates/yubikit/src/oath.rs:824-828`. Android: `oath/.../OathSession.java:467`. Swift: `YubiKit/YubiKit/OATH/OATHSession.swift:380-383`.
- **SP13** .NET: `src/YubiOtp/src/IYubiOtpSession.cs:326`; `YubiOtpSession.cs:423`. Python: `yubikit/yubiotp.py:901-907`. Rust: `crates/yubikit/src/yubiotp.rs:1165-1169`. Android: `yubiotp/.../YubiOtpSession.java:447`. Swift: `YubiKit/YubiKit/YubiOTP/YubiOTPSession.swift:129-132`.
- **SP14** .NET: `src/OpenPgp/src/IOpenPgpSession.cs:627`; `OpenPgpSession.Crypto.cs:66`. Python: `yubikit/openpgp.py:1736`. Rust: `crates/yubikit/src/openpgp.rs:2466`. Android: `openpgp/.../OpenPgpSession.java:1258,1282`. Swift: no OpenPGP.
- **SP15** .NET: `src/WebAuthn/src/Extensions/Outputs/PrfOutput.cs:17-27`. python-fido2: `fido2/ctap2/extensions.py:173-178,189-194`. Python (ykman): n/a. Rust: `crates/yubikit/src/webauthn/extensions/prf.rs:96-99`. Android: `fido/.../extensions/HmacSecretExtension.java:210-232`. Swift: `YubiKit/YubiKit/FIDO/WebAuthn/Extensions/WebAuthnPRF.swift:371-376`.
- **SP16** .NET: `src/WebAuthn/src/Extensions/Outputs/LargeBlobOutput.cs:47-49`. python-fido2: `fido2/ctap2/extensions.py:384-391`. Rust: `crates/yubikit/src/webauthn/extensions/large_blob.rs:92-99`. Android: `fido/.../extensions/LargeBlobExtension.java:137`. Swift: `YubiKit/YubiKit/FIDO/WebAuthn/Extensions/WebAuthnLargeBlob.swift:146`.
- **SP17** .NET: `src/YubiHsm/src/SessionKeys.cs:32`. Python: `yubikit/hsmauth.py:203-208`. Rust: `crates/yubikit/src/hsmauth.rs:251-260`. Android/Swift: no HSM Auth (`yubikit-android` has no `hsmauth` module; `YubiKit/YubiKit/` has no HSM dir).
- **SP18** .NET: `src/YubiHsm/src/CredentialPassword.cs:25-58,72`. Python: `yubikit/hsmauth.py:125-135`. Rust: `crates/yubikit/src/hsmauth.rs:161-188`. Android/Swift: as row 17.
- **SP19** .NET: `src/SecurityDomain/src/ISecurityDomainSession.cs:164-229`; `SecurityDomainSession.cs:488,572,634,654`. Python: `yubikit/securitydomain.py:306-321,327-378`. Rust: `crates/yubikit/src/securitydomain.rs:771-783,794-829,844-868,884-899`. Android: `yubikit-android/core/.../scp/SecurityDomainSession.java:355-368,386-416,436-464,484-506`. Swift: `YubiKit/YubiKit/SCP/SecurityDomainSession.swift:362,409,464,509`.
- **SP20** .NET: `src/SecurityDomain/src/KeyReplacement.cs:18-37`. Siblings: same lines as row 19; none validate (`replace_kvn`/`replaceKvn`/`kvn` passed to P1 unchecked: Python `securitydomain.py:321,378`; Rust `securitydomain.rs:783,829`; Android `SecurityDomainSession.java:368,416`; Swift docs `SecurityDomainSession.swift:358,362` "non-zero to replace").
- **SP21** .NET: `src/Ctap2/src/Extensions/PreviewSign/PreviewSignSigningParams.cs:46`, `CoseSignArgs.cs:41`, `ArkgP256SignArgs.cs:44`, `ArkgP256GeneratedKey.cs:44`, `Shared/ExtensionBuilder.cs:312,333`; `src/WebAuthn/src/Extensions/PreviewSign/PreviewSignSigningParams.cs:45`. python-fido2/Python: `fido2/ctap2/extensions.py:702-710`. Rust: `crates/yubikit/src/webauthn/extensions/sign.rs:1-20` (no marker; grep `experimental|draft` empty in `sign.rs`, `mod.rs`). Android: `fido/.../extensions/SignExtension.java` (grep `experimental|draft|deprecat` empty). Swift: `YubiKit/YubiKit/FIDO/CTAP/Extensions/PreviewSign.swift:26-27`; `FIDO/WebAuthn/Extensions/WebAuthnPreviewSign.swift:27-28`.
- **SP22** .NET: `src/Ctap2/src/Extensions/PreviewSign/PreviewSignSigningParams.cs:54-58,72`; `src/WebAuthn/src/Extensions/PreviewSign/PreviewSignSigningParams.cs:73-86` (no handle check). python-fido2: `fido2/ctap2/extensions.py:677,796`. Rust: `crates/yubikit/src/webauthn/extensions/sign.rs:178-183`. Android: `fido/.../extensions/SignExtension.java:348`. Swift: `YubiKit/YubiKit/FIDO/CTAP/Extensions/PreviewSign.swift:194-200`.
- **SP23** .NET: `src/Ctap2/.../PreviewSignSigningParams.cs:77-81,115-116`; `src/WebAuthn/.../PreviewSignSigningParams.cs:78-83`. python-fido2: `fido2/ctap2/extensions.py:678,797`. Rust: `sign.rs:184`. Android: `SignExtension.java:349`. Swift: `PreviewSign.swift:201`; `WebAuthnPreviewSign.swift:47-50`.
- **SP24** .NET: `src/Ctap2/.../PreviewSignSigningParams.cs:62-65,88-98,118-136`; `src/WebAuthn/src/Extensions/Codec/PreviewSignCodec.cs:81-82`; `.../Processors/PreviewSignProcessor.cs:91`. python-fido2: `fido2/ctap2/extensions.py:679,799-800`. Rust: `sign.rs:186-188`. Android: `SignExtension.java:350-352`. Swift: `PreviewSign.swift:202-204`.

## Tools and examples

| Row | Internal refs |
| --- | --- |
| TL1 | HSM-IMP-005, S1, AG-21/22, [#794][hsm] |
| TL2 | HSM-IMP-005, S1, [#794][hsm] |
| TL3 | HSM-IMP-005, AG-16/21/22, [#794][hsm] |
| TL4 | PIVIMP-005, AG-10, [#795][piv] |
| TL5 | PIVIMP-005, AG-10, [#795][piv] |
| TL6 | MGMT-IMP-013, [#791][mgmt] |
| TL7 | MGMT-IMP-015, AG-21, [#791][mgmt] |
| TL8 | OTP-IMP-007, AG-20, [#793][otp] |
| TL9 | OTP-IMP-010, [#793][otp] |
| TL10 | OTP-IMP-010, [#793][otp] |
| TL11 | PGP-IMP-015, [#796][pgp] |
| TL12 | PGP-IMP-015, [#796][pgp] |
| TL13 | CTAP-IMP-046–048, AG-31, [#790][ctap] |
| TL14 | CTAP-IMP-046–048, AG-31, [#790][ctap] |

### Source lines

Format: row → cell → path:line. `.NET` = this repository; sibling paths start at each repository root (for example `yubikey-manager/`).

- **TL1** .NET: `src/YubiHsm/examples/HsmAuthTool/Cli/Menus/SessionKeyMenu.cs:16-26`; `.../HsmAuthExamples/CalculateSessionKeys.cs:82-91`. Python: `yubikey-manager/ykman/_cli/hsmauth.py` has no `calculate` command (grep). Rust: `yubikey-manager-rust-auto/crates/ykman-cli/src/hsmauth.rs` has none (grep). Android: no `hsmauth` module in `yubikit-android/`. Swift: no HSM source under `YubiKit/YubiKit/`.
- **TL2** .NET: `.../Cli/Commands/CredentialsCommand.cs:163-176`. Python: `ykman/_cli/hsmauth.py:541-545`. Rust: `crates/ykman-cli/src/hsmauth.rs:465-470,486-488`.
- **TL3** .NET: `.../Cli/Commands/CredentialsCommand.cs:74-86,118,132,160-161`; `.../Cli/Output/OutputHelpers.cs:20-60`. Python: `ykman/_cli/hsmauth.py:165-187` (`hide_input=True`), `:190-195` (`_prompt_symmetric_key` uses `click_prompt` with no `hide_input`), `:507-508` (`-E/-M`), `:204,212` (flags). Rust: `crates/ykman-cli/src/hsmauth.rs:314,325-326` (`prompt_secret`), `:472-477` (`--enc-key/--mac-key` required unless `--generate`), `crates/ykman-cli/src/util.rs:69-72`.
- **TL4** .NET: `src/Piv/examples/PivTool/PivExamples/Signing.cs:33-34,69-96`. Python: `ykman/_cli/piv.py` command list has no sign (`@keys.command` at `:655,719,778,807,839,912,943`; `@cert.command` at `:1003,1103,1134,1225,1289`). Rust: `crates/ykman-cli/src/piv.rs:299,325` (self-signed cert and CSR only). Swift: `Samples/yubikit-piv-tool/Sources/yubikit-piv-tool/Commands/KeyOperations.swift:56-57,82-84`.
- **TL5** .NET: `Signing.cs:33-34`; `docs/research/documentation-audit/pass-2-review-classification/piv.md` (PIVIMP-005). Python: `ykman/piv.py:474,481,717,768` (`padding.PKCS1v15()`); library `yubikit/piv.py:1141-1159`. Rust: `crates/yubikit/src/piv.rs:1807-1817`. Swift: `Commands/KeyOperations.swift:61,70-71`; library enum `YubiKit/YubiKit/PIV/PIVDataTypes.swift:363-370` (PKCS#1 v1.5, PSS, raw).
- **TL6** .NET: `src/Management/examples/ManagementTool/Cli/Prompts/DeviceSelector.cs:10-16`. Python: `ykman/_cli/config.py:66`. Rust: `crates/ykman-cli/src/config.rs:208-215`.
- **TL7** .NET: `src/Management/examples/ManagementTool/Cli/Prompts/LockCodePrompt.cs:69,86,90`. Python: `ykman/_cli/config.py:62-63,203-213,575-584`; classification note `pass-2-review-classification/management.md:93`. Rust: `crates/ykman-cli/src/config.rs:13,306-312` (`prompt_bytes`; hiding not read).
- **TL8** .NET: `src/YubiOtp/examples/OtpTool/Commands/SettingsCommand.cs:69-70`, `ChalRespCommand.cs:73-74`, `HotpCommand.cs:75`, `StaticCommand.cs:83`, `YubiOtpCommand.cs:134`. Python: `ykman/_cli/otp.py:582-587,668-674`. Rust: `crates/ykman-cli/src/otp.rs:1416-1426` (settings), `:914` and `crates/yubikit/src/yubiotp.rs:1202-1208` (programming: new code only).
- **TL9** .NET: `src/YubiOtp/examples/OtpTool/DeviceHelper.cs:11-30`; `Commands/CalculateCommand.cs:20-38`. Python: `ykman/_cli/otp.py:706-714`. Rust: not checked.
- **TL10** .NET: `src/YubiOtp/examples/OtpTool/CliOptions.cs` has no `--totp` (grep). Python: `ykman/_cli/otp.py:605-608,619-653`. Rust: `crates/ykman-cli/src/otp.rs:196-202` (`chalresp`), `:222-225` (`calculate`).
- **TL11** .NET: `src/OpenPgp/examples/OpenPgpTool/Cli/Commands/KeysAttestCommand.cs:15-18,45-55`; `Program.cs:53-54`. Python: `ykman/_cli/openpgp.py:546-554`. Rust: `crates/ykman-cli/src/openpgp.rs:757-778`.
- **TL12** .NET: `KeysAttestCommand.cs:61-80`. Python: `ykman/_cli/openpgp.py:528,561-567`. Rust: `crates/ykman-cli/src/openpgp.rs:762-776`.
- **TL13** .NET: `src/Ctap2/examples/FidoTool/Cli/Prompts/DeviceSelector.cs:26-34`; `README.md:222-223`. Python: `ykman/_cli/__main__.py:182-193,237-238`. Rust: `crates/ykman-cli/src/main.rs:50`.
- **TL14** .NET: `src/Ctap2/examples/FidoTool/FidoExamples/ResetAuthenticator.cs:31,75-135`; `README.md:76-79`. Python: `ykman/_cli/fido.py:283-294,309-314`. Rust: `crates/ykman-cli/src/fido.rs:684-702`.


## Corrections from cross-vendor review

These source references supersede or extend the rows above where they differ.

| Row | Cell | Evidence |
| --- | --- | --- |
| CT3, CT6 | python-fido2, Rust | `python-fido2/fido2/ctap2/pin.py:51-60`; `yubikey-manager-rust-auto/crates/yubikit/src/ctap2/client_pin.rs:47-58,162-175` (255 limit applied after padding to 16, so 240 is the largest accepted block) |
| CT33, CT34 | .NET | `src/Ctap2/src/LargeBlobs/LargeBlobStorage.cs:195-204,349-389` |
| CT38, CT40 | Swift | `yubikit-swift/YubiKit/YubiKit/FIDO/CTAP/Extensions/PreviewSign.swift:132-158` |
| WA17, WA19 | .NET | `src/WebAuthn/src/Extensions/Processing/Processors/LargeBlobProcessor.cs:91-120,154-172`; `src/WebAuthn/src/Extensions/Processing/AuthenticationExtensionSession.cs:145-165`; `src/Ctap2/src/LargeBlobs/LargeBlobStorage.cs:147-159,179-185,249-281` |
| WA12, WA13 | .NET | `src/WebAuthn/src/Extensions/Processing/Processors/LargeBlobProcessor.cs:53-81,126-137` |
| MG5 | Swift | `yubikit-swift/YubiKit/YubiKit/Management/DeviceConfig.swift:83,166-180` |
| MG16, SP8 | Android | `yubikit-android/management/src/main/java/com/yubico/yubikit/management/ManagementSession.java:63-69,443-473` |
| OT3 | .NET | `src/YubiOtp/src/Backend/SmartCardBackend.cs:216-234` |
| PV5 | Python, Swift | `yubikey-manager/yubikit/piv.py:570-576,1162-1183`; `yubikit-swift/YubiKit/YubiKit/PIV/PIVSession.swift:210-244`; `yubikit-swift/YubiKit/YubiKit/PIV/PIVDataFormatter.swift:99-115`; raw mode `PIV/PIVDataTypes.swift:372-379`, `Crypto/SecKey+Crypto.swift:185-200` |
| PV5 | .NET | `src/Piv/src/Cryptography/PrivateKeyOperations.cs:358-360,451-473` |
| PV7 | Swift | `yubikit-swift/YubiKit/YubiKit/PIV/PIVSession.swift:532-554` |
| SP1 | Swift | `yubikit-swift/YubiKit/YubiKit/Session/SmartCard/SmartCardInterface.swift:28,154-166` |
| SP4 | .NET | `src/Piv/src/PivSession.cs:135-155` |
| SP12, SP13 | Swift | `yubikit-swift/YubiKit/YubiKit/Utilities/Data+Extensions.swift:115-118` (`resetBytes` in `secureClear()`) |
| SP17 | Rust | `yubikey-manager-rust-auto/crates/yubikit/src/hsmauth.rs:251-267` |
| TL10 | Rust | `yubikey-manager-rust-auto/crates/ykman-cli/src/otp.rs:1052-1057,1074-1083` |
| TL14 | .NET | `src/Ctap2/examples/FidoTool/FidoExamples/ResetAuthenticator.cs:80-103,116-136` (rediscovery on the same transport: `:123-136`) |
| CT39 | Android | `yubikit-android/fido/src/main/java/com/yubico/yubikit/fido/client/extensions/SignExtension.java:356-372` |
| TL8 | Rust | `yubikey-manager-rust-auto/crates/ykman-cli/src/otp.rs:1420-1426` |

[base]: https://github.com/Yubico/Yubico.NET.SDK/pull/788
[oath]: https://github.com/Yubico/Yubico.NET.SDK/pull/789
[ctap]: https://github.com/Yubico/Yubico.NET.SDK/pull/790
[mgmt]: https://github.com/Yubico/Yubico.NET.SDK/pull/791
[sd]: https://github.com/Yubico/Yubico.NET.SDK/pull/792
[otp]: https://github.com/Yubico/Yubico.NET.SDK/pull/793
[hsm]: https://github.com/Yubico/Yubico.NET.SDK/pull/794
[piv]: https://github.com/Yubico/Yubico.NET.SDK/pull/795
[pgp]: https://github.com/Yubico/Yubico.NET.SDK/pull/796
[wa]: https://github.com/Yubico/Yubico.NET.SDK/pull/798
[otp-codes]: https://github.com/Yubico/Yubico.NET.SDK/pull/793#discussion_r4649563220
[pgp-neo]: https://github.com/Yubico/Yubico.NET.SDK/pull/796#discussion_r4652106464
[wa-review]: https://github.com/Yubico/Yubico.NET.SDK/pull/798#issuecomment-7066886361
[ledger]: pass-2-review-ledger.md
[decisions]: pass-2-review-decisions.md
[ag33]: pass-2-review-decisions.md#ag-33-review-adjudication-and-compatibility
[v1-admin]: https://github.com/Yubico/Yubico.NET.SDK/blob/731225e0f1747f9d54e621409e24017d14503ba5/Yubico.YubiKey/src/Yubico/YubiKey/Piv/Objects/AdminData.cs
[v1-ndef]: https://github.com/Yubico/Yubico.NET.SDK/blob/731225e0f1747f9d54e621409e24017d14503ba5/Yubico.YubiKey/src/Yubico/YubiKey/Otp/NdefConfig.cs
