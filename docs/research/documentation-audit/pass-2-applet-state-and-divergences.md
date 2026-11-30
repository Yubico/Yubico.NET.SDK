# YubiKit .NET: differences from the sibling SDKs

This page is for developers of the sibling YubiKey SDKs. It shows, applet by applet, where the .NET
YubiKit SDK behaves like your SDK and where it deliberately does not. Each difference has a short reason.
Near the top there is a list per SDK of sibling behavior we think is worth a second look.

Each filled table cell cites source code at the commits below; `not checked` marks the few cells we could
not confirm. The line-level references are in the
[evidence file](pass-2-applet-state-and-divergences-evidence.md), keyed by row ID (for example `OA4`).

## Compared versions

| SDK | Repository | Commit | Notes |
| --- | --- | --- | --- |
| .NET | `Yubico.NET.SDK`, branch `yubikit` | `0cf033db0` | After the Pass 2 merge ([#788][base]) |
| Python | `yubikey-manager` (`yubikit` library and `ykman`) | `4ca60f70` | Non-FIDO applets |
| python-fido2 | `python-fido2` | `5bc9d3a1c` | CTAP2 and WebAuthn columns |
| Rust | `yubikey-manager-rust-auto` | `90940e9bb` | |
| Android | `yubikit-android` | `f46268563` | |
| Swift | `yubikit-swift`, branch `main` | `03fe66d15b6` | Newest pin (2026-11-20); no HSM Auth or OpenPGP |

These are source comparisons, not claims about your latest release. If your SDK has changed since the pin,
a cell may be out of date.

## How to read the tables

The **Kind** column says what sort of difference a row is:

| Kind | Meaning |
| --- | --- |
| Wire | Different bytes are sent, or different bytes are accepted from the device |
| Stricter | .NET rejects something that at least one sibling accepts |
| Lenient | .NET keeps or accepts something that at least one sibling rejects or drops |
| Lifecycle | Reset, refresh or session state behaves differently |
| API only | Same bytes on the wire, different API shape |
| Aligned | .NET matches the main precedent (usually Python and Rust); any outlier shows in its cell |

In the cells, `n/a` means the SDK has no such feature, and `not checked` means we could not confirm the
behavior from the pinned source. Limits that .NET imposes, such as size caps, are .NET policy unless a row
says otherwise. They are not claims about CTAP, the applet specs or device maximums.

## Worth checking in your SDK

These came up while comparing. Each is a candidate for a closer look, not a verdict. The row ID points to
the table and to the evidence file.

### Python (`yubikit` and `ykman`)

- **PIV pivman timestamp ([PV8](#piv)).** `PivmanData` stores `struct.unpack(">I", …)`, which is a
  one-element tuple, in `pin_timestamp`. `get_bytes()` then calls `struct.pack(">I", tuple)`, which raises
  `struct.error`. A card with ADMIN DATA tag `83` can therefore fail in `pivman_set_mgm_key` before any
  write. Tag `83` written by the .NET V1 SDK is trimmed little-endian and can be shorter than 4 bytes,
  which already fails the `unpack`.
- **OATH ([OA1](#oath), [OA4](#oath), [OA6](#oath)).** SET CODE sends an access key of any length,
  although YKOATH defines 16 bytes. A negative HOTP counter is silently left out of the PUT. The IMF
  counter is written for TOTP credentials when the counter is above zero; only the CLI blocks that.
- **YubiOTP ([OT5](#yubiotp)–[OT7](#yubiotp), [OT20](#yubiotp)).** On SmartCard writes, a 255→0 sequence wrap with slot bits
  set raises "Not updated" on firmware 5.4.3 and later. A non-empty status shorter than 4 bytes raises
  `IndexError`. The sequence is stored before the write is validated. A challenge over 64 bytes is sent
  unchanged over SmartCard but rejected over HID.
- **HSM Auth ([HS2](#yubihsm-auth), [HS4](#yubihsm-auth)).** `SessionKeys.parse` has no length check, so a
  short CALCULATE reply yields short keys silently. A touch byte other than 0 or 1 reads as "required".
- **Security Domain ([SD1](#security-domain), [SD5](#security-domain)).** Reset ends its 65-attempt loop
  without an error when no blocking status appears. An odd CA-listing count raises `IndexError`.
- **OpenPGP ([PG2](#openpgp), [PG6](#openpgp), [PG12](#openpgp), [PG13](#openpgp)).** The C4 max-length bytes are used raw,
  so a card that sets the PIN-block-2 flag (bit 7) reports a max length of 128 or more. VERIFY APDU errors
  while blocking are ignored, so TERMINATE can follow an unconfirmed block. An unknown algorithm ID or RSA
  import format fails session start.
- **Management ([MG16](#management)).** `set_mode` sends legacy SET_MODE for any version below 5.0.0,
  including unresolved development `0.x` versions.
- **CLI ([TL3](#tools-and-examples)).** `credentials symmetric` prompts for the ENC and MAC keys without
  hiding input, while the password prompts do hide it.

### python-fido2

- **PIN length ([CT3](#ctap2)).** The length check runs after padding to a multiple of 16, so padded PINs
  up to 240 bytes are accepted. CTAP 2.1 §6.5.1 fixes the padded PIN at 64 bytes, so `newPinEnc` can be
  longer than a conforming authenticator expects.
- **Large-blob key without `rk` ([WA12](#webauthn)).** `largeBlob: required` with resident key discouraged
  sends `largeBlobKey` without `rk`. A conforming CTAP 2.3 authenticator rejects that.
- **Unbounded loops and inflation ([CT34](#ctap2), [CT35](#ctap2), [WA11](#webauthn)).** If
  `maxMsgSize - 64` is zero or negative, the large-blob read loop does not end while replies keep
  succeeding. Large-blob inflation has no local cap. `get_assertions` loops on whatever count the device
  reports.
- **Bio feedback ([CT24](#ctap2)).** `FEEDBACK(...)` raises `ValueError` for an unlisted status, so
  low-level capture fails on newer feedback codes.
- **previewSign ([CT38](#ctap2), [SP24](#shared-sdk-policy)).** A missing inner credential is checked with
  `assert`; under `python -O` it fails later with an attribute error instead. An empty `additionalArgs` is dropped, while Rust, Android and Swift
  send an empty byte string.

### Rust (`yubikey-manager-rust-auto`)

- **OATH after reset ([OA9](#oath)).** `reset` reselects through `protocol.select`, which clears
  `scp_state`, and the session keeps no SCP parameters. Later commands on a session opened with
  `new_with_scp` may go out without the secure channel.
- **Device-reported counts ([CT20](#ctap2), [WA11](#webauthn)).** The credential-management total is an
  `i64` cast `as usize` into `Vec::with_capacity`. The assertion count also feeds `with_capacity` with no
  bound.
- **Large blobs ([CT35](#ctap2), [CT36](#ctap2), [WA14](#webauthn), [WA17](#webauthn)).**
  `Nonce::from_slice` panics on a stored nonce that is not 12 bytes. A hash-corrupt array is an error,
  where CTAP §6.10.2 says to treat it as empty. A write without a token still signs `pinUvAuthParam` with
  an empty key. A device that returns `largeBlobKey` but lacks the `largeBlobs` option reaches
  `unreachable!()`.
- **Omitted credential ID ([WA9](#webauthn)).** It becomes an empty ID through `unwrap_or_default` and is
  returned as a valid response.
- **YubiOTP ([OT6](#yubiotp), [OT20](#yubiotp)).** A write status missing byte 3 or 4 is read as 0 or
  accepted. A challenge over 64 bytes is truncated silently, which changes the HMAC input.
- **HSM Auth ([HS3](#yubihsm-auth), [HS6](#yubihsm-auth), [SP18](#shared-sdk-policy)).** LIST accepts a
  3-byte record with an empty label and has no 64-byte ceiling. The CALCULATE reply `Vec` is dropped
  without zeroing. `CredentialPassword::from_password` truncates input over 16 bytes silently, possibly in
  the middle of a UTF-8 sequence.
- **PIV pivman ([PV14](#piv), [PV19](#piv)).** Any ADMIN or PRINTED read error becomes an empty list.
  `pivman_set_mgm_key` then changes the key and rewrites ADMIN before PRINTED. When storage is requested,
  an unreadable PRINTED object can be overwritten with only the new key. Rotation also keeps the legacy salt.
- **OpenPGP ([PG4](#openpgp), [PG11](#openpgp)).** PIN width is checked only when no KDF is set. An unknown
  PIN-policy byte maps to Always, where Python and Android map it to Once.
- **CLI ([TL3](#tools-and-examples), [TL8](#tools-and-examples)).** HSM Auth ENC and MAC keys can only be
  supplied as command-line hex (or generated), which can expose key material in process listings and
  shell history. OTP programming commands pass `--access-code` as the new code only, while `settings`
  uses it as both the current and the new code by default.

### Android (`yubikit-android`)

- **SET_MODE timeout byte order ([MG15](#management)).** Android writes the auto-eject timeout big-endian. Python and
  Rust write it little-endian.
- **ROCA range ([SP10](#shared-sdk-policy), [SP11](#shared-sdk-policy)).** The RSA generation guard covers
  [4.2.6, 4.3.5). Python, Rust and .NET cover [4.2.0, 4.3.5).
- **OATH issuer ([OA2](#oath)).** The label issuer wins over the query issuer, so the credential ID differs
  from Python, Rust and .NET for the same URI.
- **PIV ([PV7](#piv), [PV10](#piv), [PV11](#piv)).** `ObjectId.getBytes` masks object IDs to 24 bits, so two
  IDs can reach the same wire ID. Any nonzero CertInfo is treated as compressed. `ZlibUtils.decompress`
  may loop forever on truncated input.
- **Large blobs ([CT36](#ctap2), [CT37](#ctap2)).** An array shorter than 16 bytes throws
  `NegativeArraySizeException` instead of acting as empty. A valid hash over malformed CBOR reads as empty.
- **CBOR integers ([CT18](#ctap2)).** The decoder maps every integer to `int32` and throws on larger
  values, such as a vendor command ID. A large-blob `origSize` of 2³¹ or more makes the array read as
  empty.
- **WebAuthn and previewSign ([WA9](#webauthn), [CT39](#ctap2)).** When the response omits the credential,
  it is filled in only if the *original* allow list had one entry, even when the probe already narrowed the
  request to one; otherwise a `RuntimeException` is thrown. Serializing assertion output throws an NPE
  when there is an extensions map without a previewSign entry.
- **Management ([MG5](#management), [MG7](#management)).** Mask, flag and auto-eject values that do
  not fit are narrowed silently.
- **YubiOTP ([OT20](#yubiotp); access-code lines are under OT16 in the evidence file).** A short access code is zero-padded and a long one
  overflows. An empty HMAC challenge indexes `challenge[-1]`.
- **OpenPGP ([PG4](#openpgp), [PG5](#openpgp), [PG14](#openpgp)).** There is no PIN width check and no
  pre-4.0 `63xx` handling. An unknown curve OID fails session start.

### Swift (`yubikit-swift`)

- **OATH HOTP counter byte order ([OA7](#oath)).** The IMF counter is built with
  `Data(bytes: &int, count: 4)`, which copies host byte order. On Apple CPUs a counter of 1 goes out as
  `01 00 00 00`. Python, Rust, Android and .NET write big-endian. The IMF tag is also sent for a counter
  of 0 ([OA6](#oath)).
- **OATH reset ([OA9](#oath)).** RESET is sent without reselecting, so cached salt and device ID are stale
  afterwards. The API documents that the session must be discarded. See OA9 for what the other SDKs do.
- **ROCA range ([SP10](#shared-sdk-policy)).** The PIV RSA generation guard covers [4.2.6, 4.3.5), like
  Android.
- **PIV ([PV1](#piv), [PV10](#piv), [PV11](#piv)).** Reset blocks PIN and PUK with no Bio check. CertInfo
  other than 1 is read as plain DER. Inflation has no output cap; the Net iD length is checked afterwards.
- **clientDataJSON ([WA22](#webauthn), [WA23](#webauthn)).** `JSONSerialization` escapes `/`
  (`https:\/\/…`), which L3 CCDToString does not, so relying parties that rebuild and byte-compare the
  JSON see a difference. The
  doc comment says `crossOrigin` is omitted when nil, but the code always writes it.
- **Large-blob writes ([WA15](#webauthn), [WA17](#webauthn), [WA19](#webauthn)).** Writes require an
  allow list of exactly one entry. Once a key is returned, a missing token or a storage error throws after
  the assertion succeeded, so the caller gets no `written: false`. L3 §10.1.5 says to set it to false on
  failure.
- **Current PIN normalization ([CT5](#ctap2)).** The current PIN is NFC-normalized before hashing. A PIN
  whose bytes change under NFC, set by a non-normalizing client, would hash differently.
- **Traps on device or caller input ([MG5](#management), [SD5](#security-domain), [WA11](#webauthn),
  [CT24](#ctap2), [CT35](#ctap2)).** Integer conversions trap rather than throw: `UInt16(...)` on
  `DeviceConfig` capability masks, `UInt8(statusRaw)` in bio enrollment, and `UInt64(originalSize)` on a
  negative large-blob size. Indexing and ranges trap too: `tlvs[i + 1]` on an odd CA listing and
  `1..<total` on an assertion count below 1.

### Several SDKs

- **Security Domain reset ([SD1](#security-domain), [SD3](#security-domain)).** All four siblings end the
  blocking loop without an error when attempts run out (other errors still abort), and none refreshes the
  session after reset.
- **NDEF prefixes ([OT19](#yubiotp)).** First-match search puts `urn:` before `urn:epc:*` and `urn:nfc:`, so
  those longer prefixes are never used.
- **PIV private-operation output ([PV5](#piv)).** No sibling checks raw sign or ECDH results against the
  requested key (RSA width, ECDSA DER structure, ECDH width) before returning them. Python and Swift do
  check RSA decrypt results: both unpad when a padding mode is selected, and Swift also checks for a
  supported RSA width.
- **OATH and Management after reset ([OA9](#oath), [MG14](#management)).** Only Python and Android
  re-establish SCP after an OATH reset, and no sibling refreshes after a Management combined reset.

## Applet tables

Column headers name the SDKs. In the FIDO tables (CTAP2 and WebAuthn), the Python column is python-fido2.

### OATH

Delivered in [#789][oath].

| ID | Behavior | .NET | Python | Rust | Android | Swift | Kind | Why .NET differs |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| OA1 | Access-key width (SET CODE, VALIDATE) | Rejects non-16-byte key before I/O | No width check | `OathAccessKey` rejects non-16 bytes | `setAccessKey` rejects; `unlock(AccessKey)` unchecked | No width check | Stricter | YKOATH key is 16-byte PBKDF2 output |
| OA2 | `otpauth` issuer when label and query both carry one | Query issuer wins | Query issuer wins | CLI: query issuer wins | Label issuer wins | Label issuer wins | Wire | Kept existing contract |
| OA3 | HOTP counter missing from URI | Zero | Zero | CLI: zero | Zero | Zero | Aligned | Key URI format says required; all default it |
| OA4 | HOTP counter range | 0 to `Int32.MaxValue`; negative or overflow rejected | Unsigned 32-bit; value ≤ 0 silently not sent | `u32` | Signed int; value ≤ 0 silently not sent | `UInt32` | Stricter | `Int32` carrier kept; widening deferred |
| OA5 | Digits | 6–8, checked at URI parse and PUT | No library check (CLI: 6/7/8) | No library check; CLI `--digits` 6/7/8, URI parse unchecked | 6–8, URI parse only | 6–8, URI parse only | Stricter | Existing URI contract |
| OA6 | When the IMF (counter) TLV is sent in PUT | HOTP and counter > 0 | Any type, counter > 0 | Any type, counter > 0 | HOTP and counter > 0 | HOTP always, including 0 | Wire | Counter only applies to HOTP |
| OA7 | IMF counter byte order | Big-endian | Big-endian | Big-endian | Big-endian | Host order (little-endian on Apple CPUs) | Aligned | Swift is the outlier |
| OA8 | Device HMAC mismatch in VALIDATE | Throws; session stays locked | Raises; stays locked | Error; stays locked | Returns `false`; stays locked | Throws; stays locked | Aligned | Retry is not guaranteed to work |
| OA9 | After confirmed RESET | Reselects and re-establishes SCP on the same session | Reselects and re-inits SCP | Reselects; SCP not re-initialized | Reselects and re-inits SCP | No reselect; discard the session | Lifecycle | Keep the session usable after reset |
| OA10 | Refresh fails after confirmed RESET | Ends session; error says reset succeeded | Propagates error; session kept | Propagates error; session kept | Throws; session kept | n/a (no refresh) | Lifecycle | Never reuse a session that did not refresh |

Rust has no library-level `otpauth` parser, so the Rust cells in OA2 and OA3 describe `ykman-cli`.

### CTAP2

Delivered in [#790][ctap]; 64-bit vendor command IDs and the large-blob size fields followed in [#798][wa].

| ID | Behavior | .NET | python-fido2 | Rust | Android | Swift | Kind | Why .NET differs |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| CT1 | New-PIN Unicode normalization | NFC; needs .NET globalization support for non-ASCII | None | None | None | NFC | Wire | CTAP 2.1 §6.5.1 requires NFC |
| CT2 | New-PIN minimum length unit | ≥ 4 code points after NFC | ≥ 4 code points | ≥ 4 bytes | ≥ 4 UTF-16 units | ≥ 4 Unicode scalars after NFC | Stricter | Spec counts code points |
| CT3 | New-PIN maximum length | ≤ 63 UTF-8 bytes | ≤ 240 padded bytes | ≤ 240 padded bytes | ≤ 63 UTF-8 bytes | ≤ 63 UTF-8 bytes | Stricter | Spec uses a 64-byte padded block |
| CT4 | New-PIN trailing NUL | Rejected | No check | No check | No check | No check | Stricter | NUL is the padding byte |
| CT5 | Current-PIN normalization before hashing | None; hashed as supplied | None | None | None | NFC | Wire | Existing PINs must hash as originally set |
| CT6 | Current-PIN length and policy checks | None beyond UTF-8 validity | None | ≥ 4 bytes, ≤ 240 padded | ≥ 4 chars, ≤ 63 bytes | None | Lenient | Existing PINs may predate new-PIN policy; deliberately departs from a literal §6.5.1 reading |
| CT7 | Choosing `getPinUvAuthTokenUsingPinWithPermissions` (0x09) | GetInfo `pinUvAuthToken` option | Option set and permissions given | Option set and permissions given | Option set | Option set | Aligned | Not chosen by PIN protocol version |
| CT8 | Legacy `getPinToken` (0x05) permissions and RP ID | Not sent | Not sent | Not sent | Not sent | Not sent | Aligned | Legacy command cannot carry them |
| CT9 | Peer COSE key labels | Requires kty 2, alg −25, crv 1 | Reads only −2/−3 | Reads only −2/−3 | Reads only −2/−3 | Requires EC2 and crv 1; alg present | Stricter | §6.5.4: peer key must match the expected shape |
| CT10 | Peer key coordinate width | Each exactly 32 bytes | No check | Each exactly 32 bytes | No check | No per-coordinate check | Stricter | Reject malformed keys before ECDH |
| CT11 | Retry-count range | 0 to `Int32.MaxValue`, else error | Signed, unbounded | `i64` narrowed `as u32` | Signed `int32` | Signed `Int` | Stricter | Malformed replies must not become usable state |
| CT12 | Absent power-cycle state | `null` (unknown) | `None` | `None` | `null` | `false` | API only | Absence is not "no power cycle needed" |
| CT13 | Decrypted PIN-token width | V1 16 or 32, V2 32; else error | Same | Same | No check | Same | Aligned | Android gap not adopted |
| CT14 | Missing or empty `versions` | Error | Key required; empty accepted | Missing → empty list | No check | Key required; empty accepted | Stricter | No identity defaults for malformed GetInfo |
| CT15 | Missing or wrong-width AAGUID | Error unless exactly 16 bytes | Missing → zeros; wrong width → error | Missing or wrong width → zeros | Absent allowed; width unchecked | Error unless 16 bytes | Stricter | No identity defaults for malformed GetInfo |
| CT16 | Unknown GetInfo keys | Kept in raw data | Dropped | Dropped | Dropped | Dropped | Lenient | Forward compatibility |
| CT17 | Encrypted GetInfo fields that hold only an IV | `null` unless field is 32 bytes and token 16/32 | Accepted (empty plaintext) | Accepted if ≥ 16 bytes | Accepted; no length check | Rejected if ≤ 16 bytes | Stricter | Modeled widths only; decryption is not authentication |
| CT18 | Vendor prototype command ID width | `ulong` | Unbounded int | `u32` via `as u32`; non-ints dropped | `int32`; larger values throw | `UInt` (64-bit) | Wire | CTAP and Python's admissible width |
| CT19 | Credential-inventory continuation | Subcommand only | Same | Same | Same | Same | Aligned | |
| CT20 | Inventory begin total | Must be 1–65,535, else error | Missing → error or 1; 0 → empty; no cap | Missing or 0 → empty; no cap | Missing or 0 → empty, or NPE; no cap | Missing or 0 → empty; no cap | Stricter | No guessing from malformed data |
| CT21 | RP ID hash width for credential enumeration | Exactly 32 bytes, else error before I/O | No check | No check | No check | No check | Stricter | Reject malformed input before I/O |
| CT22 | Standard bio enrollment wire | Standard §6.7 format | Same | Same | Same | Same | Aligned | |
| CT23 | Prototype bio command (0x40) | Explicit opt-in; prototype request layout (subcommand + 1, timeout key 6) | Chosen automatically; standard layout | Chosen automatically; standard layout | Chosen automatically; standard layout | Chosen automatically; standard layout | Wire | Keeps the earlier prototype wire; not a fallback |
| CT24 | Non-Good capture feedback (low level) | Returned as status | Returned; high-level `capture()` raises | Raw `u32` returned | Returned; high-level `capture()` throws | Status in sample stream | API only | Caller interprets feedback |
| CT25 | Enrollment list when device returns InvalidOption | Empty list | Empty | Error | Empty | Empty | Aligned | InvalidOption means no enrollments |
| CT26 | Enrollment template name | Optional | Required | Optional | Optional | Optional | Lenient | §6.7: name is optional |
| CT27 | Sample status `0x0C` | `DatabaseFull` | `FP_DATABASE_FULL` | Unnamed `u32` | Unnamed | `.other(0x0C)` | Aligned | Matches python-fido2 |
| CT28 | alwaysUv setter | `SetAlwaysUvAsync(bool)` reads GetInfo, toggles only if needed | `toggle_always_uv()` | `toggle_always_uv()` | `toggleAlwaysUv()` | `toggleAlwaysUV()` | API only | A retry states the desired value |
| CT29 | `forceChangePin = false` on SetMinPinLength | Sent when set; omitted when null | Always sent | Omitted; only true sent | Sent when non-null | Omitted; only true sent | Wire | Omission differs from explicit false |
| CT30 | Empty `rpIds` list | Sent as empty array; null omits | Same | Same | Same | Same | Aligned | Omission differs from empty |
| CT31 | SetMinPinLength with every parameter omitted | Sends an empty map | n/a (always sends `forceChangePin`) | Map omitted | Map omitted | Map omitted | Wire | Side effect of the optional-field builder |
| CT32 | `newMinPinLength` local range | Rejects < 4 or > 63 before I/O | None | None | None | None | Stricter | Fail fast |
| CT33 | Large-blob write size cap | Advertised size (when present), fragment-derived capacity and 16 MiB | None | None | None | Advertised size only | Stricter | Bounded work; never write more than the reader accepts |
| CT34 | Large-blob read bound | 32,768 fragments including terminator; advertised size; 16 MiB | Unbounded | Unbounded | Unbounded | Unbounded | Stricter | Bounded work against a misbehaving device |
| CT35 | Large-blob entry plaintext cap | 1 MiB; 64-bit original size | None | None | None | None | Stricter | Not a CTAP or device maximum |
| CT36 | Short or hash-corrupt array | Treated as empty | Empty | Error | Hash mismatch → empty; < 16 bytes → exception | Error | Lenient | CTAP 2.1 §6.10.2: act as the initial array |
| CT37 | Valid hash, malformed CBOR | Error | Error | Error | Empty | Error | Stricter | Only a hash failure means "initial array" |
| CT38 | Malformed previewSign registration output | Warns and omits | Throws | Warns and omits | Throws | Nil if not a map; throws on unusable fields | Lenient | Experimental draft; a `Try` method must not throw |
| CT39 | Malformed previewSign assertion output (`ExtensionOutput.TryGetPreviewSign`) | Throws | Throws | Warns and omits | NPE during serialization when an extensions map lacks the entry | Returns nil if the signature is missing | Stricter | Only the registration path warns and omits |
| CT40 | Signed registration output without its unsigned counterpart | Rejected; unsigned-only ignored | Throws; unsigned-only ignored | Warns and omits | Throws | Throws on unusable fields; unsigned-only → nil | Stricter | Key handle and key come only from the inner attestation |
| CT41 | ARKG-P256 support | Experimental seed key and derivation helpers | `arkg.py` with placeholder alg −65700 | Derivation in device tests only | n/a (no ARKG) | Test support only | API only | The seed carrier is an SDK profile, not a standard wire shape |
| CT42 | previewSign signing algorithm at registration | Taken from the signed output | Same | Same | Same | Same | Aligned | |

A previewSign registration output with both halves absent is not malformed in .NET.

### WebAuthn

Delivered in [#798][wa]; see also the [UV review disposition][wa-review].

| ID | Behavior | .NET | python-fido2 | Rust | Android | Swift | Kind | Why .NET differs |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| WA1 | PRF forces UV when evaluation applies | UV preference raised to Required | No override | No override | No override | No override | Stricter | L3 §10.1.4 requires verified PRF |
| WA2 | PRF output when authData UV flag is clear | Not published | Decrypted | Decrypted | Decrypted | Decrypted | Stricter | No unverified PRF output |
| WA3 | Re-probe with a configured PIN after a silent PRF miss | Only if every eligible candidate has PRF input | Miss is final | Miss is final | Miss is final | Miss is final | Wire | Finds a UV-protected credential the silent probe cannot see |
| WA4 | Silent miss when built-in UV is already needed and there is no token | Rechecks with real UV+UP assertions over the eligible list | Silent `up: false` probe; miss is final | Same | Same | Same | Wire | An unverified miss can hide credProtect level 3 credentials |
| WA5 | Reuse of the verified selection assertion | Reused; resent for the same credential only if a deferred input applies | n/a | n/a | n/a | n/a | Wire | Per-credential PRF or previewSign input needs the selected ID |
| WA6 | Exclude list under tokenless built-in UV | Whole fitting list in the one MakeCredential | Probes; sends only the matched ID | Same | Same | Same | Wire | Keeps existing verification and exclusions |
| WA7 | Oversized exclude list, tokenless UV | Reuses a positive probe, else checks with verified assertions first | Silent probe chunks shrink on REQUEST_TOO_LARGE | Same | Same | Same | Wire | Same reason as WA4 |
| WA8 | Which statuses advance or shrink a chunk | Only statuses from the current device exchange | Any thrown matching status | Any returned matching status | Any thrown matching status | Any thrown matching status | Stricter | A callback or custom-session exception must not steer a verified retry |
| WA9 | Assertion with an omitted credential ID | Filled only from the final on-wire singleton | Response fails to parse | Empty ID substituted | Filled only if the original allow list had one entry | Probed or dummy descriptor ID used | Stricter | Never attribute an assertion to an arbitrary credential |
| WA10 | Several assertions for a nonempty allow list | Rejected | All read | All read | All read; flags more available | All read | Stricter | CTAP selects one credential for a nonempty list |
| WA11 | Reported assertion count ceiling | Above 1,024 fails before GetNext | No bound | No bound | No bound | No bound; traps if count < 1 | Stricter | .NET resource limit, not a CTAP rule |
| WA12 | `largeBlob: required` with resident key discouraged | NotSupported before any device traffic | Sends `largeBlobKey` without `rk` | Same | Same | Same | Stricter | The key is only valid for discoverable credentials |
| WA13 | `largeBlob: preferred` when the credential ends up nondiscoverable | Key not requested; `supported: false` | Sends `largeBlobKey` anyway | Sends it if the extension is advertised | Sends it anyway | Sends it if supported | Wire | Does not upgrade resident-key intent |
| WA14 | Support test for `largeBlob: required` | Extension and `largeBlobs` option | Same | Extension only | Same | Same | Aligned | Rust is the outlier |
| WA15 | Allow list for a large-blob write | Nonempty; several entries accepted | Any, including empty | Any, including empty | Any, including empty | Exactly one entry | Stricter | Deliberately departs from L3 §10.1.5's exactly-one rule, as Python, Rust and Android do |
| WA16 | Key used for a large-blob write | Selected final assertion | Final assertion | First assertion | Each assertion | Each response | Aligned | Never the first candidate in the list |
| WA17 | Large-blob write without a PIN/UV token | No storage write; `written: false` if the token check is reached (the array is read first; see WA19) | Attempts a tokenless write | Signs with an empty token | Attempts a tokenless write | Throws; ceremony fails | Stricter | CTAP 2.2+ direct route and pinless exception not added |
| WA18 | Large-blob read unavailable | Result present without a blob | Fails or propagates | Present on storage error; omitted without key | Empty result, or omitted on I/O error | Present on failure; omitted without key | Lenient | "No blob" differs from an empty blob |
| WA19 | Large-blob write failure | `written: false` on `CtapException` or `InvalidOperationException`; output omitted on `CborContentException`; other failures propagate. Short or hash-corrupt arrays count as empty | Error propagates; omitted without key | `written: false`; omitted without key | Omitted; never false | Ceremony fails; omitted without key | Lenient | `false` does not prove storage was unchanged |
| WA20 | Large-blob write on an unsupported route | `written: false`; no key request or storage attempt | Raises at setup | Output omitted | Key requested; output omitted | Throws | Lenient | L3 §10.1.5 initializes the result |
| WA21 | Optional registration output fails to decode | That output omitted; ceremony succeeds | Whole ceremony fails | Output omitted | not checked | Ceremony fails after creation | Lenient | The credential already exists |
| WA22 | clientDataJSON string escaping | L3 CCDToString (`"`, `\` and control characters only) | `json.dumps` defaults (non-ASCII escaped) | Unescaped `format!` | App supplies JSON or hash | `JSONSerialization` (also escapes `/`) | Wire | Byte-exact L3 §5.8.1.1 |
| WA23 | `crossOrigin` and `topOrigin` | `crossOrigin` always; `topOrigin` when set | `crossOrigin` false; no `topOrigin` | Same as python-fido2 | App supplies JSON or hash | `crossOrigin` always; no `topOrigin` | Wire | L3 §5.8.1 key set and order |
| WA24 | Ceremony timeout | Explicit value above 600 s shortened; none means no timer | Timer; no cap | No client timeout | Ignored | Hard timeout error; no cap | Stricter | L3 §15.1 range |
| WA25 | Cancellation racing a completing success | Cooperative; success may win | Same | Caller cancel callback only | `CommandState.cancel` only | First to finish wins | Aligned | |

- WA1–WA4: "no override" describes ordinary sibling UV policy, not UV a sibling already selects.
- WA3: a mixed candidate list keeps ordinary UV policy, so a hidden credential can still be missed.
- WA5: the extra assertion can cost another gesture and a counter increment. The silent response is
  never published.
- WA12, WA13: actual YubiKey behavior for `largeBlobKey` without `rk` has not been qualified. For
  required storage, when discoverability depends on the device, .NET may read GetInfo but still rejects
  before MakeCredential. Preferred storage proceeds without the key request (WA13).
- WA17: a pinless flow that a device accepts through Python or Android cannot write through .NET.

### Management

Delivered in [#791][mgmt].

| ID | Behavior | .NET | Python | Rust | Android | Swift | Kind | Why .NET differs |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| MG1 | Firmware gate for `NfcRestricted = true` | 5.7 before sending | Library: 5.0 write gate; CLI adds 5.7 and an NFC check | 5.0 write gate | 5.0 config gate | 5.0 config gate | Stricter | Cheap, deterministic check; NFC hardware left to the device |
| MG2 | `NfcRestricted = false` on the wire | Sent as `17 00` | Omitted | Omitted | Sent as `17 00` | Omitted | Wire | Caller can state the request; recovery route not qualified |
| MG3 | Public device-info read floor | 4.1 | 4.1 | 4.1 | 4.1 | 4.1 | Aligned | |
| MG4 | DeviceInfo read during session creation | Always tried; falls back to transport version | Only for development firmware 0.0.1 | Same as Python | Only for development version | Only for development version | Lifecycle | Best-effort probe feeds feature gates and SCP eligibility |
| MG5 | Mask or flag value wider than its wire field | Throws before encoding | Widens the TLV | Not expressible (`u16`/`u8`) | Narrows silently | Capability masks trap on conversion; flags are already `UInt8` | Stricter | No silent narrowing or wider TLV |
| MG6 | Unknown bits inside the wire width | Preserved | Preserved | Preserved | Preserved | Preserved | Aligned | Forward compatibility |
| MG7 | Auto-eject and challenge-response timeouts | Rejects > 3,600 s and > 60 s | No limit | Type limit only | Type limit only | Traps out of range | Stricter | .NET limit, not a firmware maximum |
| MG8 | FIPS capable/approved tag width | 1 or 2 bytes, else error | Any width | Any width, truncated to `u16` | Any width into `int` | Up to 8 bytes; longer reads as 0 | Stricter | Fail-closed decoding |
| MG9 | FIPS bit to capability mapping | FIDO2, PIV, OpenPGP, OATH, HSM Auth | Same | Same | Same | Same | Aligned | |
| MG10 | Form-factor base value | Low nibble | Low nibble | Low nibble | Low nibble | Low nibble | Aligned | |
| MG11 | Unnamed form-factor value | Kept; full raw byte exposed | `UNKNOWN` | `Unknown` | `UNKNOWN` | `.unknown` | Lenient | Keep what the device reports |
| MG12 | Combined reset preflight | SmartCard and firmware 5.6 | SmartCard only | SmartCard only | Firmware 5.6; non-CCID throws | Firmware 5.6; non-SmartCard throws | Stricter | Python and Rust have no firmware check |
| MG13 | Combined reset product-family check | None; device decides | None | None | None | None | Aligned | |
| MG14 | Session after confirmed combined reset | Reselects, rereads DeviceInfo, re-establishes SCP; ends if that fails | No refresh | No refresh | No refresh | No refresh | Lifecycle | Keep the session usable after reset |
| MG15 | Legacy SET_MODE timeout byte order | Little-endian | Little-endian | Little-endian | Big-endian | n/a (no SET_MODE) | Wire | Follows Python and Rust |
| MG16 | Legacy SET_MODE exposure | No public API; internal encoder only | Public; any version below 5.0.0 (including `0.x`) uses it | Public raw `set_mode`; no version routing | Public; [3.0.0, 5.0.0) only | n/a (no SET_MODE) | API only | Any future routing must exclude prerelease and unknown firmware |

- MG2: Rust documents the restriction as needing "physical touch to enable"; .NET and the Python CLI say
  USB power.
- MG12–MG14: the combined reset removes FIDO, PIV and the shared PIN and keeps F9 attestation material. It
  is not a general erase. The FIPS fields do not prove approved operation or reset eligibility.

### Security Domain

Delivered in [#792][sd].

| ID | Behavior | .NET | Python | Rust | Android | Swift | Kind | Why .NET differs |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| SD1 | Reset when 65 attempts never reach a blocking status | Throws | Returns normally | Returns normally | Returns normally | Returns normally | Stricter | Silent success would claim a reset that may not have happened |
| SD2 | Reset when one key reference fails | Tries the remaining references, then throws with every outcome | Stops at first unexpected status | Same | Same | Same | Lifecycle | Report partial outcomes |
| SD3 | Session after confirmed reset | Reselects and opens default SCP03 on the same session; ends if that fails | No reinitialization | Same | Same | Same | Lifecycle | Keep the session usable on the restored default keys |
| SD4 | Malformed key-information listing | Rejects wrong tag, short entry or odd length | Wrong tag raises; odd tail dropped | Wrong tag or short entry rejected; odd tail dropped | Wrong tag raises; odd tail throws | Non-`C0` skipped; odd tail dropped; short entry rejected | Stricter | Fail closed instead of dropping data |
| SD5 | Malformed CA-identifier listing | Rejects incomplete pair, wrong tag, key reference not 2 bytes | By position; odd count raises `IndexError` | By position; incomplete or bad entries dropped | By position; odd count throws | By position; odd count traps | Stricter | Tag and length checks |
| SD6 | GENERATE key identifier | Only SCP11 KIDs `0x11`, `0x13`, `0x15` | Any KID | Any KID | Any KID | Any KID | Stricter | Reject unsupported KIDs before sending |
| SD7 | EC curve for GENERATE and key import | P-256 only | Six curves | Caller-selected curve | P-256 only | P-256 only | Stricter | Same as Android and Swift |
| SD8 | DELETE filter | KID 1–3 maps to 0; KVN required; both zero rejected | Same | Same | Same | Same | Aligned | |
| SD9 | SCP03 PUT KEY check values | Response must be KVN plus 3 KCVs | Same | Same | Same | Same | Aligned | |
| SD10 | SCP handshake failure at session creation | Fixed outer message; inner exception and status word kept | Raw `ApduError` | Raw error | `IllegalStateException(cause)` copying the cause text | Typed `SCPError` | API only | Diagnostics stay in the inner exception |

- SD1–SD3: the restored defaults allow reprovisioning. They do not prove device identity or complete
  factory contents.
- SD10: formatting or logging the exception can still print inner details. This is not log redaction.

### YubiOTP

Delivered in [#793][otp].

| ID | Behavior | .NET | Python | Rust | Android | Swift | Kind | Why .NET differs |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| OT1 | Scan-map write | Exactly 45 bytes; firmware 3.0 or later | Raw bytes; no gate | Raw bytes; no gate | n/a (no scan-map method) | n/a (no scan-map method) | Stricter | 45-entry map; fail before sending |
| OT2 | Default scan-map reset | Separate method sends 45 zero bytes | n/a | n/a | n/a | n/a | API only | Reset is a separate intent; not an applet factory reset |
| OT3 | SmartCard sequence reset to zero | From a positive sequence: accepted if no slot bits are set, or on firmware [5.0.0, 5.4.3) | Same | Same | No sequence check | Same | Aligned | 5.4.3 boundary awaits hardware qualification |
| OT4 | Firmware used for that window | Effective session firmware | Version bytes of the returned status | Same as Python | n/a | Same as Python | Lifecycle | Single firmware source per session |
| OT5 | Sequence wraparound (255 → 0) | Accepted as an increment | Rejected unless the reset rule applies | Accepted | No sequence check | Accepted | Lenient | |
| OT6 | Short or missing write status | Re-reads; rejects < 6 bytes | Re-reads only if empty; then indexes unchecked | Missing bytes read as 0 or accepted | Throws if < 6 bytes | Re-reads only if empty; rejects < 6 | Stricter | Reject before publishing state |
| OT7 | State after a rejected write | Not advanced | Sequence overwritten before the check | Stored before the check | n/a | Status stored before the check | Lifecycle | Publish state only after validation |
| OT8 | SmartCard serial and challenge-response length | At least the expected length; prefix kept | Exact | Exact | Exact | Exact | Lenient | |
| OT9 | Firmware reported in `ConfigState` | Raw OTP status firmware | Session version | Session version | Effective session version | Session version | API only | Documented as raw status firmware |
| OT10 | Management version probe | Every SmartCard connection without cached device info | NFC only | None | NFC only | NFC only | Wire | Covers USB CCID too; skipped with cached info |
| OT11 | HOTP firmware floor | 2.2 | 2.2 | 2.2 | 2.1 | 2.1 | Aligned | Python/Rust floors; the older .NET 2.1 path was dropped |
| OT12 | Static-password firmware floor | 2.2 | 2.2 | 2.2 | 2.0 | 2.0 | Aligned | Python/Rust floors; the older .NET 2.0 path was dropped |
| OT13 | Update-config firmware floor | 2.2 | 2.2 | 2.2 | 2.3 | 2.3 | Aligned | Python/Rust floors |
| OT14 | Alpha or beta (`0.x`) firmware | Admits every gate | Numeric compare; only 0.0.1 patched | Same as Python | Slot configs admit major 0 | Same as Python | Lenient | See [SP5](#shared-sdk-policy) |
| OT15 | Protection change on firmware 4.3.2–4.3.5 | Omitted and all-zero codes compare equal | Compared as supplied | Same | Same | All-zero code not representable | Lenient | Restriction kept; equivalence only for this comparison ([review][otp-codes]) |
| OT16 | SmartCard payload when the current code is omitted | Unextended | Six zero bytes appended (on every transport) | Six zero bytes appended | Same | Same | Wire | HID pads to 64 bytes separately, so HID bytes match |
| OT17 | NDEF with null content | Rejected | Default URI | Default URI | Default URI | Default URL argument | Stricter | V1 behavior |
| OT18 | Disabling NDEF | Separate `DisableNdefAsync` | n/a | n/a | n/a | n/a | API only | Explicit instead of null-as-disable |
| OT19 | NDEF URI prefix match | Longest, case-insensitive | First, case-sensitive | Same | Same | Same | Wire | V1 behavior; both decode to the same URI |
| OT20 | HMAC challenge over 64 bytes | Rejected before sending | Sent over SmartCard; rejected over HID | Truncated to 64 | Array overflow | Rejected before sending | Stricter | |

### YubiHSM Auth

Delivered in [#794][hsm]. Android and Swift have no HSM Auth session, so those columns are omitted.

| ID | Behavior | .NET | Python | Rust | Kind | Why .NET differs |
| --- | --- | --- | --- | --- | --- | --- |
| HS1 | LIST: unknown algorithm ID | Kept as a raw value | Rejected | Rejected | Lenient | Unknown IDs stay visible |
| HS2 | LIST: touch policy byte | `bool?`: 0 false, 1 true, other null | Coerced to `bool` | Coerced to `bool` | Lenient | Keeps unknown values |
| HS3 | LIST: label and record length | Record 4–67 bytes (label 1–64), else error | No bound on decoded label | ≥ 3 bytes; no upper bound | Stricter | Fail instead of slicing |
| HS4 | CALCULATE reply shorter than 48 bytes | Rejected | Short keys returned | Rejected | Stricter | Same as Rust |
| HS5 | CALCULATE reply longer than 48 bytes | First 48 bytes used | Same | Same | Aligned | Suffix not interpreted |
| HS6 | CALCULATE reply buffer after parsing | Whole reply cleared | Immutable `bytes` | Not cleared; keys zeroized on drop | Lifecycle | Clear everything the SDK owns |
| HS7 | `SessionKeys.Parse` width | Exactly 48 bytes | No check | ≥ 48 bytes | Stricter | Parses the trimmed 48-byte region |
| HS8 | GET PUBLIC KEY result | Raw bytes after a P-256 point check | Typed key | Typed key; also accepts 64-byte raw | API only | A valid point is not provenance |
| HS9 | Asymmetric CALCULATE: empty card cryptogram | Required; sent even if empty | Empty omitted | Required; sent even if empty | Wire | Send every supplied input |
| HS10 | Symmetric CALCULATE: optional card cryptogram | Null omitted; empty sent | Null and empty omitted | `None` omitted; empty sent | Wire | Absent and empty stay distinct, like Rust |
| HS11 | Reset | RESET, then reselect and re-authenticate | RESET only | RESET only | Lifecycle | Keep the session usable after reset |
| HS12 | GET CHALLENGE errors | General APDU error | Same | Same | Aligned | No inferred retry policy |

### PIV

Delivered in [#795][piv].

| ID | Behavior | .NET | Python | Rust | Android | Swift | Kind | Why .NET differs |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| PV1 | Bio check before reset blocks PIN and PUK | Refuses if Bio is configured | Same | Same | Same | No check | Lifecycle | Avoid spending retries on a Bio-configured key |
| PV2 | Statuses read as "no Bio" at reset | `6A88`, `6D00` | `6A88`, `6D00` | Any error | `6A88`, `6D00` | n/a | Aligned | Not Rust's broad suppression |
| PV3 | Malformed or duplicate Bio metadata at reset | Stops reset | Last duplicate wins | Ignored | Last duplicate wins | n/a (not read at reset) | Stricter | A malformed answer must not hide a configured Bio key |
| PV4 | Trailing bytes in a private-operation response | Rejected | Rejected | Ignored | Rejected | not checked | Stricter | A different shape is not success |
| PV5 | Sign, decrypt and ECDH result shape | Checked against the requested key: RSA width, Ed25519 64 bytes, ECDSA DER, ECDH width | Sign and ECDH raw; RSA decrypt unpadded | Raw | Raw | Sign and ECDH raw; RSA decrypt checks a supported width, unpads unless raw | Stricter | Do not report malformed success |
| PV6 | CHUID, CCC and Key History objects | Fixed SP 800-73-4 models plus raw access | General CHUID parser; no CCC or Key History | Constants; CLI builds CHUID | Constants only | Constants only | API only | Fixed provisioning models, not a general parser |
| PV7 | Raw object ID width | Up to 3 bytes; else rejected before I/O | Any width | Any `u32` | 3 bytes (1 for discovery); high bits masked | Writes need 3 bytes; 1-byte discovery read allowed | Stricter | No aliasing on the wire |
| PV8 | ADMIN DATA timestamp (tag `83`) | Trimmed little-endian Unix seconds | Fixed 4-byte big-endian | Not interpreted | n/a | n/a | Wire | Compatible with the .NET V1 codec; no byte-order detection |
| PV9 | Net iD zlib certificates | Accepted | Accepted | Accepted | Accepted | Accepted | Aligned | |
| PV10 | CertInfo other than 0 or 1 | Rejected | Rejected | Rejected | Any nonzero is compressed | Anything but 1 is plain DER | Stricter | Do not guess at an unknown mode |
| PV11 | Decompressed certificate size | Capped at 64 KiB | Unbounded | Unbounded | Unbounded | Unbounded | Stricter | .NET policy, not a card limit |
| PV12 | PIN-only (pivman) metadata | Opt-in `*WithMetadataAsync`; raw methods stay raw | `ykman` `pivman_*` helpers | `pivman_set_mgm_key` only | n/a | n/a | API only | Coordination is explicit |
| PV13 | Unrelated ADMIN and PRINTED fields on rewrite | Kept byte for byte | Dropped | Kept | n/a | n/a | Lenient | Keep fields the SDK does not model |
| PV14 | Legacy salt on management-key rotation | Cleared | Cleared | Kept | n/a | n/a | Wire | The derived key is invalid after rotation |
| PV15 | PIN change with a legacy derived key | Re-derives with a fresh salt | Same | Raw `change_pin` | n/a | n/a | Wire | Follows Python's pivman workflow |
| PV16 | Stored and derived key both present on PIN change | Refused before any change | Proceeds | No coordination | n/a | n/a | Stricter | Ambiguous recovery state |
| PV17 | Retry-limit change with a legacy salt | Refused before any change | Allowed | Raw call | n/a | n/a | Stricter | Resetting PIN/PUK would orphan the derived key |
| PV18 | Storage choice when rotating the management key | Explicit `ManagementKeyStorage`; no default | `store_on_device=False` | `bool` argument | n/a | n/a | API only | Require stated intent |
| PV19 | ADMIN or PRINTED read errors before writing | Stops before any write | Missing → blank; some errors tolerated | Any error → empty; continues | n/a | n/a | Stricter | Never rewrite what could not be read |
| PV20 | Partial-write reporting | Names the failed phase and confirmed writes; no rollback or retry | No report | No report | n/a | n/a | API only | No atomic card transaction exists |

In PV12–PV20 the Python column is `ykman/piv.py`, not the `yubikit` library.

### OpenPGP

Delivered in [#796][pgp]. Swift has no OpenPGP, so that column is omitted.

| ID | Behavior | .NET | Python | Rust | Android | Kind | Why .NET differs |
| --- | --- | --- | --- | --- | --- | --- | --- |
| PG1 | Writing KDF data (F9) | Raw write; no capability check; caller reads back | Capability check, then raw write | Same as Python | Same as Python | Lenient | No helper that realigns PINs with the KDF |
| PG2 | C4 length-byte format bit (bit 7) | Masked off; exposed as block-2 flags | Used as length | Used as length | Used as length | Wire | Bit 7 is a format flag |
| PG3 | PIN block format 2 | Credential commands refused | Sent anyway | Sent anyway | Sent anyway | Stricter | SDK encodes only UTF-8 and KDF output |
| PG4 | PIN and Reset Code width | Checks processed (post-KDF) bytes | Same | Raw input, only without KDF | No check | Stricter | Width applies to what the card receives |
| PG5 | Wrong PIN on pre-4.0 VERIFY | Retries from the `63Cx` nibble; original status kept | Any `63xx` → C4 lookup | Same as Python | No handling | Wire | Do not substitute a failed lookup |
| PG6 | Errors while blocking PINs at reset | Stops on unrelated errors; confirms the block via C4 | APDU errors ignored | Ignored | Ignored | Stricter | Do not TERMINATE an unconfirmed block |
| PG7 | TERMINATE and ACTIVATE status | Checked | Checked | Checked | Checked | Aligned | |
| PG8 | Session after reset | Reselects, refreshes state and SCP; ends if that fails | No reinitialization | Same | Same | Lifecycle | Cached state and SCP would be stale |
| PG9 | Reset version gate | Applet 1.0.6; NEO uses the applet version when known | 1.0.6 on applet version | Same | Same | Aligned | [NEO review][pgp-neo] |
| PG10 | Key deletion on NEO | Refused | Imports a generated RSA-2048 key over it | Refused | Imports over it | Stricter | No hidden key import |
| PG11 | Unknown signature PIN-policy byte | Kept as an unnamed value | Once | Always | Once (any nonzero) | Lenient | Keep what the card reports |
| PG12 | Unknown algorithm ID | Kept | Session start fails | Session start fails | Session start fails | Lenient | New algorithms must not break session start |
| PG13 | Unknown RSA import format | Kept | Session start fails | Session start fails | Session start fails | Lenient | Same |
| PG14 | Unknown EC curve OID | Kept (OID shape checked) | Kept | Kept | Session start fails | Lenient | Same |
| PG15 | Malformed known RSA attributes | Fails unless exactly 5 bytes | Fails | Fails if short; extra ignored | Fails if short; extra ignored | Stricter | Only unknowns are tolerated |
| PG16 | Generation time | Unsigned 32-bit | Unsigned | `u32` | Signed `int` | Aligned | Same wire bytes |
| PG17 | X25519 DECIPHER input | `A6 { 7F49 { 86 point } }` | Same | Same | Same | Aligned | |
| PG18 | ATT control reference template | `B6 03 84 01 81` | Same | Same | Same | Aligned | |

Typed writes do not forward unknown values from PG11–PG14.

## Shared SDK policy

**Sessions.** Await each operation or ceremony before starting another on the same session, or disposing
it. .NET guards one logical exchange at a time. It does not lock the session, the workflow or the device.
A failed SCP handshake ends the session. After a confirmed reset, a session continues only if its refresh
succeeds (see OA10, MG14, SD3, PG8, HS11). The full contract is in
[connection ownership](../../architecture/connection-ownership-and-contention.md#protocol-exchange-overlap).

| ID | Behavior | .NET | Python | python-fido2 | Rust | Android | Swift | Kind | Why .NET differs |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| SP1 | Overlapping calls on one session | Overlapping exchange throws | No lock | n/a | Compiler prevents overlap (`&mut self`) | No lock | Actors plus a SmartCard command mutex | Lifecycle | Only a per-exchange guard |
| SP2 | OATH session after reset | See OA9 and OA10 | | | | | | | |
| SP3 | Security Domain session after reset | See SD3 | | | | | | | |
| SP4 | Firmware source for version gates | Where wired, cached device info first, then applet read (PIV uses its applet version) | Applet read | n/a | Applet read | Applet read | Applet read | Lifecycle | One device version beats per-applet reads |
| SP5 | Major-zero (`0.x`) firmware | Treated as newest: gates pass | Compares as old | n/a | Compares as old | Compares as old (except 0.0.1) | Compares as old (except 0.0.1) | Lenient | Alpha and beta firmware must not be locked out |
| SP6 | Development placeholder 0.0.1 | No special case | Patched to the qualifier version when overridden | n/a | Same as Python | Same as Python | Same as Python | Lenient | The optimistic rule replaces version patching |
| SP7 | Non-final version qualifier | Session gates admit | Device info uses the qualifier version | n/a | Same | Same | Same | Lenient | Prerelease firmware does not prove support |
| SP8 | Legacy SET_MODE on unresolved `0.x` firmware | Refused | Uses legacy SET_MODE | n/a | No version gate | Refused (legacy route needs [3.0.0, 5.0.0)) | n/a | Lenient | `0.x` counts as newest; legacy path is dormant |
| SP9 | OpenPGP GET VERSION returns `6985` | Version unknown; command still reaches the card | Maps to 1.0.0 | n/a | Maps to 1.0.0 | Error | n/a | Lenient | A missing version does not gate |
| SP10 | ROCA: PIV RSA generation refused | [4.2.0, 4.3.5) | [4.2.0, 4.3.5) | n/a | [4.2.0, 4.3.5) | [4.2.6, 4.3.5) | [4.2.6, 4.3.5) | Aligned | Matches Python and Rust; imports unaffected |
| SP11 | ROCA: OpenPGP RSA generation refused | [4.2.0, 4.3.5), when the version is known | [4.2.0, 4.3.5) | n/a | [4.2.0, 4.3.5) | [4.2.6, 4.3.5) | n/a | Aligned | Same interval as PIV |
| SP12 | OATH Calculate result | Writable caller-owned memory | Immutable `bytes` | n/a | `Vec<u8>` | `byte[]` | `Data` | API only | Caller can clear it |
| SP13 | OTP HMAC-SHA1 result | Writable caller-owned memory | Immutable `bytes` | n/a | `Vec<u8>` | `byte[]` | `Data` | API only | Caller can clear it |
| SP14 | OpenPGP decipher result | Writable caller-owned memory | Immutable `bytes` | n/a | `Vec<u8>` | `byte[]` | n/a | API only | Caller can clear it |
| SP15 | WebAuthn PRF result fields | Writable memory; record not disposable | n/a | Frozen `bytes` | `Vec<u8>` | `byte[]` | `Data` | API only | Caller clears what it receives |
| SP16 | WebAuthn large-blob read result | Writable memory; record not disposable | n/a | Frozen `bytes` | `Vec<u8>` | `byte[]` | `Data` | API only | Same as SP15 |
| SP17 | HSM `SessionKeys` | Disposable; zeroed on dispose | Plain `bytes` | n/a | Arrays zeroized on drop | n/a | n/a | API only | The holder owns the key bytes |
| SP18 | HSM credential password input | UTF-8 padded to 16, longer rejected; raw exactly 16 | Text padded, bytes exactly 16; wrong length raises | n/a | Raw exactly 16; text padded or truncated silently | n/a | n/a | API only | Same credential bytes; clearable input |
| SP19 | Security Domain add vs replace | Required `KeyReplacement` on PUT KEY and GENERATE | Optional `replace_kvn=0` | n/a | Required `u8` | Required int | Required `UInt8` | API only | Caller states intent |
| SP20 | Replaceable KVN range | `New` or `0x01`–`0xFE` | No check | n/a | No check | No check | No check | Stricter | Reserved versions cannot be selected |
| SP21 | Marking of experimental previewSign and ARKG | Compiler opt-in `YKEXP001` | n/a | Draft warning in docstring | None | None | Draft warning in doc comment | API only | The draft format must be an explicit choice |
| SP22 | previewSign empty key handle | Sent as an empty byte string | n/a | Sent as given | Sent as given | Sent as given | Sent as given | Aligned | |
| SP23 | previewSign empty data to sign | Rejected | n/a | Sent | Sent | Sent | Sent | Stricter | .NET restriction, not a draft rule |
| SP24 | previewSign empty or invalid `additionalArgs` | Must be one complete CBOR map | n/a | Empty omitted | Empty sent as a byte string | Same as Rust | Same as Rust | Stricter | Wrong-shape arguments fail early |

- SP4–SP9: required exchanges such as CTAP GetInfo or HSM Auth SELECT must still succeed. Numeric transport
  framing and legacy format choices are separate from feature gates.
- SP12–SP17: Rust `Vec<u8>` and Android `byte[]` can be cleared too. Python `bytes` cannot be cleared in
  place. Swift `Data` can be reset, but copy-on-write copies are not cleared with it. .NET clears sensitive
  storage it still owns.

## Tools and examples

The .NET tools under `src/*/examples/` are demos. They are labelled as not suitable for production and are
not ports of `ykman`. They do not change what the SDK does on the wire. The comparison is with the Python
and Rust CLIs and the Swift samples. Android has no comparable CLI.

| ID | Behavior | .NET | Python (`ykman`) | Rust (`ykman-cli`) | Swift samples | Kind | Why .NET differs |
| --- | --- | --- | --- | --- | --- | --- | --- |
| TL1 | HsmAuthTool CALCULATE | Prints session keys, labelled demo | No command | No command | n/a | API only | Readable demo of the SDK call |
| TL2 | HsmAuthTool generated symmetric keys | Printed as hex, labelled demo | Printed with `--generate` | Printed with `--generate` | n/a | Aligned | |
| TL3 | HsmAuthTool key and password input | Masked prompts only; no key flags | Hidden password prompt; ENC/MAC by visible prompt or flag | Hidden password prompt; ENC/MAC only by flag | n/a | Stricter | Secrets stay off the command line |
| TL4 | PivTool sign command | Signs the message | No sign command | No sign command | ML-DSA only | API only | The sample signs the message, not a caller-made digest |
| TL5 | PivTool RSA padding | PKCS#1 v1.5 | PKCS#1 v1.5 (library offers more) | Library takes pre-padded bytes | RSA signing not exposed | Stricter | Other paddings left to the library |
| TL6 | ManagementTool transport | SmartCard only | SmartCard, OTP or FIDO | Tries all three | n/a | Stricter | Factory-reset menu needs SmartCard |
| TL7 | ManagementTool lock code | Masked hex into a clearable buffer | Hidden hex prompt into `str` | Hidden prompt | n/a | API only | Same lock code; clearable input |
| TL8 | OtpTool access code on settings and programming | Kept as the new code by default | Passed as current and new | Settings: both; programming: new only | n/a | Aligned | Keeps the library's two-code shape |
| TL9 | OtpTool challenge-response transport | OTP HID when available | OTP over USB, SmartCard over NFC | not checked | n/a | Aligned | Calculation needs OTP HID over USB |
| TL10 | OtpTool base32 TOTP enrollment | Not offered; hex only | `chalresp --totp` | `--totp` takes base32 | n/a | Lenient | Small demo, not a ykman clone |
| TL11 | OpenPGP attest over an existing certificate | Replaces; help text says so | Confirm prompt first | No prompt | n/a | Lenient | States the effect instead of asking |
| TL12 | OpenPGP attest output | Prints fields and PEM | Writes to a file or stdout | Writes to a file or stdout | n/a | API only | No file handling in the demo |
| TL13 | FidoTool unattended device choice | Requires `--serial` | Fails with several keys unless a serial is given | `--device` serial | n/a | Aligned | Target must be explicit |
| TL14 | FidoTool device at reset | Keeps the chosen device. Checks the live serial on the reset connection when known; otherwise a GetInfo fingerprint, with no retargeting. macOS HID rediscovery only for a missing entry, on the same transport, by unique serial | Asks to reinsert; reopens; fingerprint check without a serial | Asks to reinsert; reopens | n/a | Lifecycle | A GetInfo fingerprint is not unique identity |

## Status and open scope

The nine applet PRs ([#789][oath]–[#796][pgp], [#798][wa]) were merged into `yubikit` through [#788][base]
at `0cf033db0`. This is not a release or a claim of full parity with any sibling.

[AG-33][ag33] sets sibling quality, correctness and UX as the floor: stay compatible by default and give a
concrete reason for a deliberate departure. NEO, other pre-5 keys and experimental paths can need explicit
human decisions. An upgrade from .NET V1 should keep existing data formats and provisioning where
possible ([ADMIN timestamp codec][v1-admin], [NDEF null and case handling][v1-ndef], the reviewed PIV
certificate formats). This is not a V1 binary or source compatibility promise.

`CTAP-IMP-030` (unsigned assertion output) and `PGP-IMP-009` (partial key mutation) are deferred.
`HSM-IMP-002` was dropped. Nineteen hardware qualification items remain open or partial; the
[packet README](README.md) lists the bounded hardware witnesses. In particular, the Selection witness did not
exercise built-in user verification. The SCP03 protected-empty path keeps
Python's padding until it is qualified against the relevant SCP03 edition; do not infer an SCP11 rule from
it. The [ledger][ledger] and [decision log][decisions] hold card-level attribution. The
[evidence file](pass-2-applet-state-and-divergences-evidence.md) maps each row to source lines and to its
internal decision IDs.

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
