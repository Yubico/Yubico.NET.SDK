# How the .NET SDK differs from the other YubiKey SDKs

**Status:** research record, checked in December 2026. It compares the `yubikit` branch of this
repository at [`831e5fc22`][net-pin] with the latest main branch of each other Yubico SDK, listed under
[Compared versions](#compared-versions). Behavior on later commits may differ. For current .NET behavior,
read the API reference and the module READMEs.

This page is for developers of the other YubiKey SDKs. For each applet it shows where the .NET SDK behaves
like yours, where it does not, and why. The differences most likely to affect users have a worked example
with the bytes or the outcome in each SDK, and the code that causes it in each SDK's own language. Near the
top is a list, per SDK, of behavior we noticed in your SDK while comparing that may be worth a closer look.

Every filled table cell was checked against the source at the compared commits; `not checked` marks the
few that we could not confirm. The comparison covers the behavior reviewed when these applets were
delivered; it is not a full list of every difference between the SDKs. The [evidence file](sibling-sdk-differences-evidence.md) links each cell,
by row ID (for example `OA4`), to the source lines behind it.

## Compared versions

| SDK | Repository and path | Commit | Notes |
| --- | --- | --- | --- |
| .NET | [Yubico.NET.SDK][net-repo], branch `yubikit` | [`831e5fc22`][net-pin] (2026-12-01) | |
| Rust | [yubikey-manager][ykman-repo] `main`: `crates/yubikit/` (library) and `crates/ykman-cli/` (the `ykman` CLI) | [`09fc4b72d`][ykman-pin] (2026-11-25) | yubikey-manager 6, in beta |
| Python | [yubikey-manager][ykman-repo] `main`: `packages/yubikit/` | [`09fc4b72d`][ykman-pin] (2026-11-25) | Python bindings over the Rust crate; non-FIDO applets |
| python-fido2 | [python-fido2][fido2-repo] `main`: `fido2/` | [`9d5991d67`][fido2-pin] (2026-10-20) | The Python column in the CTAP2 and WebAuthn tables |
| Android | [yubikit-android][android-repo] `main` | [`606a9b0e3`][android-pin] (2026-11-27) | |
| Swift | [yubikit-swift][swift-repo] `main` | [`03fe66d15b6`][swift-pin] (2026-11-20) | No YubiHSM Auth or OpenPGP |

yubikey-manager 6 is a rewrite in Rust. Its Python `yubikit` package is a set of bindings whose
sessions call the Rust crate, so most Python cells match the Rust cell; a Python cell differs only where
Python code still decides the behavior. The Python `ykman` CLI is gone; `ykman` is now the Rust CLI.

These are source comparisons, not statements about your latest release. If your SDK has changed since the
compared commit, a cell may be out of date.

## How to read this page

Each applet has a table, then notes, then worked examples. The **Kind** column says what sort of
difference a row is, and each table lists its rows in this order:

| Kind | Meaning |
| --- | --- |
| Wire | Different bytes are sent, or different bytes are accepted from the device |
| Stricter | .NET rejects something that at least one other SDK accepts |
| Lenient | .NET keeps or accepts something that at least one other SDK rejects or drops |
| Lifecycle | Reset, refresh or session state behaves differently |
| API only | Same bytes on the wire, different API shape |
| Aligned | .NET matches the main precedent (usually Python and Rust); any outlier shows in its cell |

In the cells:

| Cell | Meaning |
| --- | --- |
| ✓ same | Behaves as .NET does in this row |
| ← same | Behaves as the SDK in the column to the left |
| → same | Behaves as the SDK in the column to the right (for example, Python bindings that call the Rust crate) |
| n/a | The SDK has no such feature |
| not checked | We could not confirm the behavior from the compared source |

A row ID that is a link has a worked example below its table. Limits that .NET imposes, such as size caps,
are .NET choices unless the row says otherwise; they are not claims about CTAP, the applet specifications
or device maximums.

Terms used on this page:

| Term | Meaning |
| --- | --- |
| C4, F9 | OpenPGP data objects: C4 holds the PIN status bytes (maximum lengths and retry counters); F9 holds the KDF settings |
| CCDToString | The WebAuthn Level 3 (§5.8.1.1) algorithm that serializes `clientDataJSON` byte for byte |
| IMF | The YKOATH tag (`7A`) that carries the initial HOTP counter in a PUT command |
| KDF | OpenPGP key derivation for PINs: the card receives a hash instead of the PIN |
| KVN, KCV | Security Domain key version number, and key check value |
| L3 | WebAuthn Level 3 |
| pivman | The `ykman` convention for storing PIV PIN metadata and a PIN-derived management key in the ADMIN DATA and PRINTED objects |
| ROCA | CVE-2017-15361, a weakness in on-device RSA key generation on some firmware |
| SCP | Secure Channel Protocol (SCP03 or SCP11), which encrypts and authenticates APDUs |

## At a glance

How many rows of each kind each applet has:

| Applet | Wire | Stricter | Lenient | Lifecycle | API only | Aligned | Rows |
| --- | --- | --- | --- | --- | --- | --- | --- |
| [OATH](#oath) | 2 | 3 | – | 2 | – | 3 | 10 |
| [CTAP2](#ctap2) | 6 | 17 | 6 | – | 4 | 9 | 42 |
| [WebAuthn](#webauthn) | 8 | 10 | 4 | – | – | 3 | 25 |
| [Management](#management) | 2 | 5 | 1 | 2 | 1 | 5 | 16 |
| [Security Domain](#security-domain) | – | 4 | – | 2 | 1 | 3 | 10 |
| [YubiOTP](#yubiotp) | 3 | 4 | 3 | 2 | 3 | 5 | 20 |
| [YubiHSM Auth](#yubihsm-auth) | – | 2 | 2 | 2 | 1 | 5 | 12 |
| [PIV](#piv) | 3 | 10 | – | 1 | 4 | 2 | 20 |
| [OpenPGP](#openpgp) | 2 | 5 | 5 | 1 | – | 5 | 18 |
| [Shared SDK policy](#shared-sdk-policy) | – | 3 | 5 | 2 | 8 | 4 | 22 |
| [Tools and examples](#tools-and-examples) | 1 | 3 | 1 | 1 | 4 | 4 | 14 |
| All | 27 | 66 | 27 | 15 | 26 | 48 | 209 |

### After a reset

The most visible Lifecycle difference: after an applet reset that the device confirms, the .NET session
reselects the applet and restores its state, so the same session keeps working.

```mermaid
flowchart LR
    A[Device confirms the reset] --> B[Reselect the applet]
    B --> C[Re-establish SCP<br/>if the session used it]
    C --> D[Reread cached state]
    D --> E[Same session<br/>keeps working]
    B -. fails .-> F[Session ends]
    C -. fails .-> F
    D -. fails .-> F
```

| Applet | .NET | Python | Rust | Android | Swift |
| --- | --- | --- | --- | --- | --- |
| OATH ([OA9](#oa9-after-reset-python-and-rust-end-the-session-and-swift-keeps-stale-state)) | Reselects; re-establishes SCP | Ends the session; the caller opens a new one | ← same | ✓ same | No reselect; the session must be discarded |
| Management ([MG14](#management)) | Reselects; rereads DeviceInfo; re-establishes SCP | No refresh | No refresh | No refresh | No refresh |
| Security Domain ([SD3](#sd1-and-sd3-security-domain-reset-can-return-without-a-key-having-blocked)) | Reselects; opens SCP03 with the default keys | No refresh | No refresh | No refresh | No refresh |
| OpenPGP ([PG8](#openpgp)) | Reselects; refreshes state and SCP | No refresh | No refresh | No refresh | n/a |
| YubiHSM Auth ([HS11](#yubihsm-auth)) | Reselects; re-authenticates | No refresh | No refresh | n/a | n/a |

If any step fails, the .NET session ends. For OATH, the error says that the reset itself succeeded
([OA10](#oath)). Python and Rust end an OATH session on reset by design: the caller gets the connection
back and opens a new session.

## Worth checking in your SDK

These came up while we compared. Each is a candidate for a closer look, not a verdict. The row ID links to
the worked example, or to the table when there is none.

### Python (`yubikit` bindings)

The Python `yubikit` package calls the Rust crate, so the Rust items below apply to it too. These come
from Python code:

- **Management ([MG16](#mg16-python-sends-legacy-set_mode-to-development-firmware)).** `set_mode` sends the legacy SET_MODE command for any version below
  5.0.0. Only the exact development version 0.0.1 is resolved from DeviceInfo, so any other `0.x` version
  takes the legacy path.
- **OpenPGP ([PG2](#pg2-bit-7-of-the-c4-max-length-bytes-is-read-as-part-of-the-length), [PG11](#pg4-and-pg11-pin-width-checks-and-an-unknown-signature-pin-policy-byte), [PG12](#pg12-pg13-and-pg14-an-unknown-algorithm-attribute-value-stops-session-start), [PG13](#pg12-pg13-and-pg14-an-unknown-algorithm-attribute-value-stops-session-start), [PG15](#openpgp)).**
  `OpenPgpSession` still parses the raw application data in Python at session start. That parser reads the
  C4 maximum-length bytes as is (bit 7 included), raises on an unknown algorithm ID or RSA import format,
  and needs RSA attributes of exactly 5 bytes, which Rust does not. It maps an unknown signature
  PIN-policy byte to Once, while `get_pin_status()`, which takes the Rust value, reports Always.

### python-fido2

- **PIN length ([CT3](#ct3-python-fido2-and-rust-accept-a-new-pin-up-to-240-padded-bytes)).** The length check runs after padding to a multiple of 16, so padded PINs
  up to 240 bytes are accepted. CTAP 2.1 §6.5.1 fixes the padded PIN at 64 bytes, so `newPinEnc` can be
  longer than a conforming authenticator expects.
- **Large-blob key without `rk` ([WA12](#wa12-and-wa13-the-siblings-request-largeblobkey-for-a-non-discoverable-credential)).** `largeBlob: required` with resident key discouraged
  sends `largeBlobKey` without `rk`, which a conforming CTAP 2.3 authenticator rejects.
- **Unbounded inflation and counts ([CT35](#ct34-and-ct35-large-blob-reads-and-inflation-have-no-local-bound), [WA11](#wa11-the-device-reported-assertion-count-is-not-bounded-and-swift-traps-below-1)).** Large-blob inflation has no
  local cap. `get_assertions` loops on whatever count the device reports. The large-blob read loop is
  under [Several SDKs](#several-sdks).
- **Bio feedback ([CT24](#ct24-python-fido2-raises-and-swift-traps-on-an-unlisted-fingerprint-feedback-code)).** `FEEDBACK(...)` raises `ValueError` for an unlisted status, so
  low-level capture fails on newer feedback codes.
- **previewSign ([CT38](#ct38-ct39-and-sp24-python-fido2-raises-on-malformed-previewsign-output), [CT39](#ct38-ct39-and-sp24-python-fido2-raises-on-malformed-previewsign-output), [SP24](#ct38-ct39-and-sp24-python-fido2-raises-on-malformed-previewsign-output)).** A missing inner credential is
  checked with `assert`; under `python -O` it fails later with an attribute error instead. A previewSign
  assertion output without a signature raises `KeyError`, where .NET, Rust and Android omit it. An empty
  `additionalArgs` is dropped, where Rust, Android and Swift send an empty byte string.

### Rust (yubikey-manager `crates/yubikit` and `ykman-cli`)

- **OATH IMF for TOTP ([OA6](#oa4-and-oa6-android-drops-a-negative-counter-python-and-rust-send-a-counter-for-totp)).** `build_put_data` writes the IMF counter whenever it is above
  zero, for TOTP credentials too, although the IMF is the HOTP starting counter. Neither
  `ykman oath accounts add` nor `oath accounts uri` rejects a counter for TOTP.
- **Device-reported counts ([CT20](#ct20-rust-reserves-memory-for-whatever-total-the-device-reports), [WA11](#wa11-the-device-reported-assertion-count-is-not-bounded-and-swift-traps-below-1)).** The credential-management total is an
  `i64` cast `as usize` into `Vec::with_capacity`, so a negative total panics. The assertion count also
  feeds `with_capacity`, with no bound.
- **Large blobs ([CT35](#ct34-and-ct35-large-blob-reads-and-inflation-have-no-local-bound), [CT36](#ct36-and-ct37-a-short-or-corrupt-large-blob-array-is-handled-three-ways), [WA14](#wa14-and-wa17-rust-checks-large-blob-support-from-the-extension-alone-and-panics-on-a-tokenless-write), [WA17](#wa14-and-wa17-rust-checks-large-blob-support-from-the-extension-alone-and-panics-on-a-tokenless-write)).**
  `Nonce::from_slice` panics on a stored nonce that is not 12 bytes. A hash-corrupt array is an error,
  where CTAP 2.1 §6.10.2 says to treat it as empty. A write without a token uses an empty token: under PIN
  protocol 2, the default, that panics; under protocol 1 it signs `pinUvAuthParam` with an empty key. A
  device that returns `largeBlobKey` but lacks the `largeBlobs` option reaches
  `unreachable!()`.
- **Omitted credential ID ([WA9](#wa9-an-assertion-that-omits-its-credential-id-gets-a-different-id-in-each-sdk)).** It becomes an empty ID through `unwrap_or_default` and is
  returned as a valid response.
- **YubiOTP ([OT6](#ot6-and-ot7-rust-accepts-a-short-write-status-and-stores-it-before-the-check), [OT7](#ot6-and-ot7-rust-accepts-a-short-write-status-and-stores-it-before-the-check), [OT20](#ot20-a-challenge-over-64-bytes-is-truncated-in-python-rust-and-android-and-rejected-in-net-and-swift)).** A write status missing byte 3 or 4 is
  read as 0 or accepted, and one shorter than 3 bytes can panic. The sequence and status are stored before
  the check. A challenge over 64 bytes is silently truncated, which changes the HMAC input.
- **YubiHSM Auth ([HS2](#hs2-an-unknown-touch-policy-byte-reads-as-touch-required-in-python-and-rust), [HS3](#hs3-and-hs6-rust-accepts-an-empty-list-label-and-keeps-the-calculate-reply-unzeroed), [HS6](#hs3-and-hs6-rust-accepts-an-empty-list-label-and-keeps-the-calculate-reply-unzeroed)).** LIST accepts a 3-byte record with an
  empty label and has no 64-byte ceiling, and a touch byte other than 0 or 1 reads as "required". The
  CALCULATE reply `Vec` is dropped without zeroing.
- **PIV pivman ([PV14](#pv14-and-pv19-rusts-pivman_set_mgm_key-keeps-the-legacy-salt-and-continues-past-an-unreadable-printed), [PV19](#pv14-and-pv19-rusts-pivman_set_mgm_key-keeps-the-legacy-salt-and-continues-past-an-unreadable-printed)).** `pivman_set_mgm_key` keeps the legacy salt (tag
  `82`) when it rotates the key. When it moves away from a stored key and PRINTED cannot be read, it logs
  the error, changes the key and clears the stored-key flag, and PRINTED keeps the old key.
- **OpenPGP ([PG4](#pg4-and-pg11-pin-width-checks-and-an-unknown-signature-pin-policy-byte), [PG6](#pg6-errors-while-blocking-pins-at-reset-are-ignored-so-terminate-follows-an-unconfirmed-block), [PG11](#pg4-and-pg11-pin-width-checks-and-an-unknown-signature-pin-policy-byte)).** PIN width is checked only when no KDF is
  set. Reset ignores every error while blocking PINs, including transport errors, so TERMINATE can follow
  an unconfirmed block. An unknown PIN-policy byte maps to Always, where Android (and Python's own
  application-data parser) map it to Once.
- **CLI ([TL3](#tl3-rust-ykman-takes-hsm-auth-enc-and-mac-keys-only-on-the-command-line), [TL8](#tl8-rusts-otp-programming-commands-send---access-code-only-as-the-new-code)).** YubiHSM Auth ENC and MAC keys can only be given as
  command-line hex (or generated), which can expose key material in process listings and shell history.
  OTP programming commands use `--access-code` as the new code only, while `settings` uses it as both the
  current and the new code by default.

### Android (`yubikit-android`)

- **SET_MODE timeout byte order ([MG15](#mg15-android-writes-the-legacy-set_mode-auto-eject-timeout-big-endian)).** Android writes the auto-eject timeout big-endian;
  Python and Rust write it little-endian.
- **ROCA range ([SP10](#sp10-and-sp11-the-roca-guard-starts-at-426-in-android-and-swift-at-420-elsewhere), [SP11](#sp10-and-sp11-the-roca-guard-starts-at-426-in-android-and-swift-at-420-elsewhere)).** The RSA generation guard covers [4.2.6, 4.3.5).
  Python, Rust and .NET cover [4.2.0, 4.3.5).
- **OATH issuer ([OA2](#oa2-android-and-swift-take-the-issuer-from-the-label-not-the-query)).** The label issuer wins over the query issuer, so the same URI gives a
  different credential ID than in Python, Rust and .NET.
- **PIV ([PV7](#pv7-android-masks-piv-object-ids-to-24-bits-so-two-ids-reach-the-same-object), [PV10](#pv10-and-pv11-certinfo-values-other-than-0-and-1-and-the-size-of-a-decompressed-certificate)).** `ObjectId.getBytes` masks object IDs to 24 bits, so two IDs
  can reach the same wire ID. Any nonzero CertInfo is treated as compressed.
- **Large blobs ([CT37](#ct36-and-ct37-a-short-or-corrupt-large-blob-array-is-handled-three-ways)).** A valid hash over malformed CBOR reads as empty, and so does an array
  with an entry whose `origSize` is 2³¹ or more. The next `putBlob` then writes an array with only its own
  entry, and the other credentials' blobs are lost.
- **Omitted credential ID ([WA9](#wa9-an-assertion-that-omits-its-credential-id-gets-a-different-id-in-each-sdk)).** When the response omits the credential, it is filled in only
  if the *original* allow list had one entry, even when the probe already narrowed the request to one;
  otherwise a `RuntimeException` is thrown.
- **Management ([MG5](#mg5-and-mg7-a-capability-mask-wider-than-16-bits)).** Capability mask and device flag values that do not fit their wire
  field are narrowed without an error.
- **YubiOTP ([OT16](#ot16-net-sends-no-access-code-bytes-when-the-current-code-is-omitted)).** A short current access code is zero-padded and a long one overflows.
- **OpenPGP ([PG4](#pg4-and-pg11-pin-width-checks-and-an-unknown-signature-pin-policy-byte), [PG5](#pg5-a-wrong-pin-on-pre-40-firmware-answers-63cx), [PG14](#pg12-pg13-and-pg14-an-unknown-algorithm-attribute-value-stops-session-start)).** There is no PIN width check and no
  handling of `63xx` before OpenPGP 4.0. An unknown curve OID makes session start fail.

### Swift (`yubikit-swift`)

- **OATH HOTP counter byte order ([OA7](#oa7-swift-writes-the-hotp-counter-in-host-byte-order)).** The IMF counter is built with
  `Data(bytes: &int, count: MemoryLayout<UInt32>.size)`, which copies host byte order. On Apple CPUs a counter of 1 goes out as
  `01 00 00 00`; Python, Rust, Android and .NET write big-endian. The IMF tag is also sent for a counter of
  0 ([OA6](#oa4-and-oa6-android-drops-a-negative-counter-python-and-rust-send-a-counter-for-totp)).
- **OATH reset ([OA9](#oa9-after-reset-python-and-rust-end-the-session-and-swift-keeps-stale-state)).** RESET is sent without reselecting, so the cached salt and device ID are
  stale afterwards. The API documents that the session must be discarded.
- **ROCA range ([SP10](#sp10-and-sp11-the-roca-guard-starts-at-426-in-android-and-swift-at-420-elsewhere)).** The PIV RSA generation guard covers [4.2.6, 4.3.5), as in Android.
- **PIV ([PV1](#pv1-swifts-piv-reset-blocks-pin-and-puk-without-checking-bio), [PV10](#pv10-and-pv11-certinfo-values-other-than-0-and-1-and-the-size-of-a-decompressed-certificate), [PV11](#pv10-and-pv11-certinfo-values-other-than-0-and-1-and-the-size-of-a-decompressed-certificate)).** Reset blocks the PIN and PUK without
  checking for a Bio configuration. A CertInfo other than 1 is read as plain DER. Inflation has no output
  cap; the Net iD length is checked afterwards.
- **clientDataJSON ([WA22](#wa22-and-wa23-swift-writes-https-in-clientdatajson), [WA23](#wa22-and-wa23-swift-writes-https-in-clientdatajson)).** `JSONSerialization` escapes `/`
  (`https:\/\/…`), which CCDToString does not, so a relying party that rebuilds the JSON and compares bytes
  sees a difference. The doc comment says `crossOrigin` is omitted when nil, but the code always writes
  it.
- **Large-blob writes ([WA15](#wa15-wa17-and-wa19-swift-fails-the-whole-ceremony-when-a-large-blob-write-fails), [WA17](#wa14-and-wa17-rust-checks-large-blob-support-from-the-extension-alone-and-panics-on-a-tokenless-write), [WA19](#wa15-wa17-and-wa19-swift-fails-the-whole-ceremony-when-a-large-blob-write-fails)).** Writes require an allow
  list of exactly one entry. Once a key is returned, a missing token or a storage error throws after the
  assertion succeeded, so the caller gets no `written: false`; L3 §10.1.5 says to set it to false on
  failure.
- **Current PIN normalization ([CT5](#ct1-and-ct5-a-pin-with-a-decomposed-character-reaches-the-device-as-different-bytes-per-sdk)).** The current PIN is NFC-normalized before hashing, so a
  PIN whose bytes change under NFC, set by a client that does not normalize, hashes differently.
- **Traps on device or caller input ([MG5](#mg5-and-mg7-a-capability-mask-wider-than-16-bits), [SD5](#sd5-an-odd-number-of-tlvs-in-the-ca-identifier-listing), [WA11](#wa11-the-device-reported-assertion-count-is-not-bounded-and-swift-traps-below-1), [CT24](#ct24-python-fido2-raises-and-swift-traps-on-an-unlisted-fingerprint-feedback-code),
  [CT35](#ct34-and-ct35-large-blob-reads-and-inflation-have-no-local-bound)).** Integer conversions trap instead of throwing: `UInt16(...)` on `DeviceConfig`
  capability masks, `UInt8(statusRaw)` in bio enrollment, and `UInt64(originalSize)` on a negative
  large-blob size. Indexing and ranges trap too: `tlvs[i + 1]` on an odd CA listing, and `1..<total` on an
  assertion count below 1.

### Several SDKs

- **Security Domain reset ([SD1](#sd1-and-sd3-security-domain-reset-can-return-without-a-key-having-blocked), [SD3](#sd1-and-sd3-security-domain-reset-can-return-without-a-key-having-blocked)).** All four end the blocking loop without an
  error when the attempts run out (other errors still abort), and none refreshes the session after the
  reset.
- **Large-blob read loop ([CT34](#ct34-and-ct35-large-blob-reads-and-inflation-have-no-local-bound)).** python-fido2, Rust, Android and Swift read fragments of
  `maxMsgSize - 64` bytes and stop on a shorter one. If GetInfo reports a `maxMsgSize` of 64, the fragment
  length is 0 and the loop does not end while the device keeps answering. Android stops at the advertised
  array size, so only empty replies keep its loop going. In Swift a smaller `maxMsgSize` traps instead.
- **NDEF prefixes ([OT19](#ot19-the-siblings-never-use-the-urnepc-and-urnnfc-ndef-prefixes)).** A first-match search puts `urn:` before `urn:epc:*` and `urn:nfc:`,
  so those longer prefixes are never used.
- **PIV private-operation output ([PV5](#piv)).** No other SDK checks raw sign or ECDH results against
  the requested key (RSA width, ECDSA DER structure, ECDH width) before returning them. Python and Swift do
  check RSA decrypt results: both unpad when a padding mode is selected, and Swift also checks for a
  supported RSA width.
- **OATH and Management after reset ([OA9](#oa9-after-reset-python-and-rust-end-the-session-and-swift-keeps-stale-state), [MG14](#management)).** Only Android re-establishes SCP
  on the same session after an OATH reset; Python and Rust end the session and return the connection, and
  Swift asks the caller to discard it. No other SDK refreshes after a Management combined reset. See
  [After a reset](#after-a-reset).

## Applet tables

In the CTAP2 and WebAuthn tables, the Python column is python-fido2.

### OATH

Delivered in [#789][oath].

| ID | Kind | Behavior | .NET | Python | Rust | Android | Swift | Reason |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [OA2](#oa2-android-and-swift-take-the-issuer-from-the-label-not-the-query) | Wire | `otpauth` issuer when label and query both carry one | Query issuer wins | ✓ same | ✓ same (CLI) | Label issuer wins | Label issuer wins | Same as Python and Rust |
| [OA6](#oa4-and-oa6-android-drops-a-negative-counter-python-and-rust-send-a-counter-for-totp) | Wire | When the IMF (counter) TLV is sent in PUT | HOTP and counter > 0 | Any type, counter > 0 | Any type, counter > 0 | ✓ same | HOTP always, including 0 | Counter only applies to HOTP |
| [OA1](#oa1-swift-accepts-an-access-key-of-any-length) | Stricter | Access-key width (SET CODE, VALIDATE) | Rejects non-16-byte key before I/O | → same | `OathAccessKey` rejects non-16 bytes | `setAccessKey` rejects; `unlock(AccessKey)` unchecked | No width check | YKOATH key is 16-byte PBKDF2 output |
| [OA4](#oa4-and-oa6-android-drops-a-negative-counter-python-and-rust-send-a-counter-for-totp) | Stricter | HOTP counter range | 0 to `Int32.MaxValue`; negative or overflow rejected | Unsigned 32-bit; negative or larger raises `OverflowError` before I/O | `u32` | Signed int; value ≤ 0 silently not sent | `UInt32` | The API uses `Int32`; wider counters are not supported yet |
| OA5 | Stricter | Digits | 6–8, checked at URI parse and PUT | No library check; `parse_uri` unchecked | No library check; CLI `--digits` 6/7/8, URI parse unchecked | 6–8, URI parse only | 6–8, URI parse only | Same rule for URIs and direct PUT |
| [OA9](#oa9-after-reset-python-and-rust-end-the-session-and-swift-keeps-stale-state) | Lifecycle | After confirmed RESET | Reselects and re-establishes SCP on the same session | → same | Consumes the session, even if RESET fails; no reselect; returns the connection | ✓ same | No reselect; discard the session | Keep the session usable after reset |
| OA10 | Lifecycle | Refresh fails after confirmed RESET | Ends session; error says reset succeeded | → same | n/a (session consumed; no refresh) | Throws; session kept | n/a (no refresh) | Never reuse a session that did not refresh |
| OA3 | Aligned | HOTP counter missing from URI | Zero | ✓ same | ✓ same (CLI) | ✓ same | ✓ same | Key URI format says required; all default it |
| [OA7](#oa7-swift-writes-the-hotp-counter-in-host-byte-order) | Aligned | IMF counter byte order | Big-endian | ✓ same | ✓ same | ✓ same | Host order (little-endian on Apple CPUs) | Swift is the outlier |
| OA8 | Aligned | Device HMAC mismatch in VALIDATE | Throws; session stays locked | ✓ same | ✓ same | Returns `false`; stays locked | ✓ same | Android is the outlier; a retry is not guaranteed to work |

Rust has no library-level `otpauth` parser, so the Rust cells in OA2 and OA3 describe `ykman-cli`.

#### OA7: Swift writes the HOTP counter in host byte order

YKOATH carries the starting HOTP counter (the IMF, or initial moving factor) as a 4-byte big-endian integer
in tag `7A` of the PUT command. Swift copies the integer's in-memory bytes, so on Apple CPUs a counter of 1
reaches the device byte-reversed, as 16,777,216, and the device generates codes from that counter. Swift
also sends the tag for a counter of 0, which the other SDKs leave out.

```text
PUT, HOTP credential, counter = 1
.NET, Python, Rust, Android   7A 04 00 00 00 01
Swift on Apple CPUs           7A 04 01 00 00 00

PUT, HOTP credential, counter = 0
.NET, Python, Rust, Android   (no 7A tag)
Swift                         7A 04 00 00 00 00
```

```swift
// yubikit-swift: YubiKit/YubiKit/OATH/OATHSession.swift
if case let .hotp(counter) = template.type { // sent for counter 0 too
    data.append(TKBERTLVRecord(tag: 0x7a, value: counter.data).data)
}
// YubiKit/YubiKit/Utilities/Data+Extensions.swift, extension UInt32
var int = self
return Data(bytes: &int, count: MemoryLayout<UInt32>.size) // host byte order
```

```csharp
// Yubico.NET.SDK: src/Oath/src/OathSession.cs
if (hotpCounter > 0)
{
    Span<byte> imfBytes = stackalloc byte[4];
    BinaryPrimitives.WriteInt32BigEndian(imfBytes, hotpCounter);
    imfTlv = new Tlv(OathConstants.TagImf, imfBytes);
}
```

Source: [yubikit-swift PUT](https://github.com/Yubico/yubikit-swift/blob/03fe66d15b6e863e87a44c7a263b7bffedda9d79/YubiKit/YubiKit/OATH/OATHSession.swift#L212-L214), [yubikit-swift `UInt32.data`](https://github.com/Yubico/yubikit-swift/blob/03fe66d15b6e863e87a44c7a263b7bffedda9d79/YubiKit/YubiKit/Utilities/Data+Extensions.swift#L161-L165), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/Oath/src/OathSession.cs#L306-L311).

#### OA2: Android and Swift take the issuer from the label, not the query

When an `otpauth` URI has an issuer in both the label (`issuer:account`) and the `issuer=` query
parameter, Android and Swift keep the label issuer, while Python, the Rust CLI and .NET use the query
issuer. The credential ID, which is the name the device stores and looks credentials up by, then differs, so
the same QR code produces two different credentials depending on the SDK that added it.

```text
otpauth://totp/ACME:alice?secret=JBSWY3DPEHPK3PXP&issuer=Acme
.NET, Python, Rust CLI   name TLV  71 0A "Acme:alice"
Android, Swift           name TLV  71 0A "ACME:alice"
```

```java
// yubikit-android: oath/src/main/java/com/yubico/yubikit/oath/CredentialData.java
if (string.contains(":")) {
  String[] parts = string.split(":", 2);
  string = parts[1];
  issuer = parts[0];
} else {
  issuer = defaultIssuer; // the query issuer is used only without a label issuer
}
```

```swift
// yubikit-swift: YubiKit/YubiKit/OATH/OATHSession+Extensions.swift
if name.contains(":") {
    let components = name.components(separatedBy: ":")
    name = components[1]
    issuer = components[0]
} else {
    issuer = url.queryValueFor(key: "issuer")
}
```

```csharp
// Yubico.NET.SDK: src/Oath/src/CredentialData.cs
// Query parameter issuer takes precedence
string? queryIssuer = queryParams["issuer"];
if (queryIssuer is not null)
{
    issuer = queryIssuer;
}
```

Source: [yubikit-android](https://github.com/Yubico/yubikit-android/blob/606a9b0e3d6b0e684053c5502f5deb3d32622b4d/oath/src/main/java/com/yubico/yubikit/oath/CredentialData.java#L306-L312), [yubikit-swift](https://github.com/Yubico/yubikit-swift/blob/03fe66d15b6e863e87a44c7a263b7bffedda9d79/YubiKit/YubiKit/OATH/OATHSession+Extensions.swift#L314-L320), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/Oath/src/CredentialData.cs#L182-L187).

#### OA1: Swift accepts an access key of any length

YKOATH defines the access key as 16 bytes, the PBKDF2 output every SDK derives from a password. Swift puts
a raw key of any length into SET CODE and uses it as the HMAC key in VALIDATE. Android checks the width in
`setAccessKey`, but `unlock(AccessKey)` takes a callback and does not check what key it uses. .NET, Rust
and Python reject any other width before sending: Python's `set_key` and `validate` convert the key to the
Rust crate's `OathAccessKey`, which accepts only 16 bytes.

```text
Raw access key of 20 bytes
                      SET CODE                         VALIDATE
Swift                 sent as 73 15 21 <20-byte key>   HMAC computed with the 20-byte key
Android               rejected before I/O              unlock(AccessKey): no width check
.NET, Python, Rust    rejected before I/O              rejected before I/O
```

```rust
// yubikey-manager: crates/yubikit/src/oath.rs (Python's set_key and validate convert to this type)
pub fn new(key: &[u8]) -> Result<Self, OathError> {
    let arr: [u8; ACCESS_KEY_LEN] = key.try_into().map_err(|_| {
        OathError::InvalidData(format!("Access key must be {ACCESS_KEY_LEN} bytes"))
    })?;
```

```swift
// yubikit-swift: YubiKit/YubiKit/OATH/OATHSession.swift
public func setAccessKey(_ accessKey: Data) async throws(OATHSessionError) {
    logger.debug("Setting access code")
    let header = CredentialType.totp().code | HashAlgorithm.sha1.rawValue
    var data = Data([header])
    data.append(accessKey) // no length check
```

```csharp
// Yubico.NET.SDK: src/Oath/src/OathSession.cs
if (key.Length != OathConstants.AccessKeyLength)
    throw new ArgumentException("Access key must be 16 bytes.", nameof(key));
```

Source: [yubikit-swift](https://github.com/Yubico/yubikit-swift/blob/03fe66d15b6e863e87a44c7a263b7bffedda9d79/YubiKit/YubiKit/OATH/OATHSession.swift#L493-L497), [yubikey-manager `OathAccessKey::new`](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/oath.rs#L128-L131), [yubikey-manager Python binding](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit-pyo3/src/py_oath.rs#L167-L175), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/Oath/src/OathSession.cs#L806-L807).

#### OA4 and OA6: Android drops a negative counter; Python and Rust send a counter for TOTP

Android sends the IMF (initial counter) only when the counter is above zero, so a negative counter, for
example from an `otpauth` URI with `counter=-5`, quietly becomes 0 with no error. Python's `parse_uri` also
accepts `counter=-5`, but `put_credential` passes the counter to the Rust crate as a `u32`, and that
conversion raises `OverflowError` before anything is sent. Python and Rust send the IMF for a TOTP
credential whose counter is above zero, although the IMF is the HOTP starting counter. We found no check
that blocks this in the library or in the `ykman` CLI, which is now the Rust CLI.

```text
PUT, HOTP, counter = -5
Android                no 7A tag (same as counter 0), no error
Python                 OverflowError before I/O
.NET                   ArgumentOutOfRangeException before I/O
Rust, Swift            not expressible (u32, UInt32)

PUT, TOTP, counter = 5
Python, Rust           7A 04 00 00 00 05
.NET, Android, Swift   no 7A tag
```

```rust
// yubikey-manager: crates/yubikit/src/oath.rs, build_put_data (any OATH type; Python calls it too)
if counter > 0 {
    data.extend_from_slice(&tlv_encode(TAG_IMF, &counter.to_be_bytes()));
}
// crates/yubikit-pyo3/src/py_oath.rs, put_credential: a negative Python int fails this conversion
counter: u32,
```

```java
// yubikit-android: oath/src/main/java/com/yubico/yubikit/oath/OathSession.java
if (credentialData.getOathType() == OathType.HOTP && credentialData.getCounter() > 0) {
  output.write(TAG_IMF);
  output.write(4);
  output.write(ByteBuffer.allocate(4).putInt(credentialData.getCounter()).array());
}
```

```csharp
// Yubico.NET.SDK: src/Oath/src/CredentialData.cs (URI parse and PutCredentialAsync)
if (oathType == OathType.Hotp && counter < 0)
{
    throw new ArgumentOutOfRangeException(nameof(counter), "HOTP counter must be a nonnegative Int32 value.");
}
// src/Oath/src/OathSession.cs, PutCredentialAsync: TOTP always passes 0
credentialData.OathType == OathType.Hotp ? credentialData.Counter : 0);
```

Source: [yubikey-manager `build_put_data`](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/oath.rs#L419-L421), [yubikey-manager Python binding](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit-pyo3/src/py_oath.rs#L184-L194), [yubikey-manager CLI `oath accounts add`](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/ykman-cli/src/oath.rs#L960-L969), [yubikit-android](https://github.com/Yubico/yubikit-android/blob/606a9b0e3d6b0e684053c5502f5deb3d32622b4d/oath/src/main/java/com/yubico/yubikit/oath/OathSession.java#L603-L607), [.NET CredentialData](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/Oath/src/CredentialData.cs#L287-L290), [.NET OathSession](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/Oath/src/OathSession.cs#L269).

#### OA9: after RESET, Python and Rust end the session and Swift keeps stale state

OATH RESET generates a new salt and device ID. .NET and Android reselect the applet and set up SCP again on
the same session. Rust's `reset` consumes the session and returns the connection without sending SELECT;
Python's `reset` closes the session, even when RESET fails, and hands the connection back. With both, the
caller opens a new session and passes the SCP parameters again. Swift sends RESET and nothing else: the
session stays open with the old salt and device ID cached, and its documentation says to discard it.

```text
OATH session opened with SCP, then reset(), then another command
.NET      reselects and re-establishes SCP; the command uses the secure channel
Android   reselects and re-runs SCP setup; the command uses the secure channel
Python    session closed; the command raises "Session is closed"
Rust      session consumed; the command does not compile
Swift     no reselect; cached salt and device ID are stale; documented as "should be discarded"
```

```rust
// yubikey-manager: crates/yubikit/src/oath.rs
pub fn reset(mut self) -> Result<C, (OathError, C)> {
    log::debug!("Resetting OATH application");
    let result = self.protocol.send_apdu(0, INS_RESET, 0xDE, 0xAD, &[]);
    let connection = self.into_connection(); // no SELECT; the session is gone
```

```python
# yubikey-manager: packages/yubikit/yubikit/oath.py
def reset(self) -> None:
    # ...
    try:
        self._native.reset()  # the Rust reset above
    finally:
        self.close()
```

```swift
// yubikit-swift: YubiKit/YubiKit/OATH/OATHSession.swift
/// > After reset, the `OATHSession` should be discarded and a new session should be established.
// ...
public func reset() async throws(OATHSessionError) {
    logger.debug("Resetting OATH application data")
    let apdu = APDU(cla: 0, ins: 0x04, p1: 0xde, p2: 0xad)
    try await process(apdu: apdu) // no reselect
```

```csharp
// Yubico.NET.SDK: src/Oath/src/OathSession.cs (ResetAsync, after RESET succeeds)
Protocol = null;
await InitializeSessionAsync(InitializeAsync, CancellationToken.None).ConfigureAwait(false);
// InitializeAsync reselects with the session's stored SCP parameters:
var protocol = (ISmartCardProtocol)await PrepareProtocolAsync(_scpKeyParameters, cancellationToken)
```

Source: [yubikey-manager oath.rs](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/oath.rs#L678-L703), [yubikey-manager oath.py](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/packages/yubikit/yubikit/oath.py#L177-L187), [yubikey-manager Python binding](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit-pyo3/src/py_oath.rs#L139-L157), [yubikit-android](https://github.com/Yubico/yubikit-android/blob/606a9b0e3d6b0e684053c5502f5deb3d32622b4d/oath/src/main/java/com/yubico/yubikit/oath/OathSession.java#L209-L229), [yubikit-swift](https://github.com/Yubico/yubikit-swift/blob/03fe66d15b6e863e87a44c7a263b7bffedda9d79/YubiKit/YubiKit/OATH/OATHSession.swift#L147-L155), [.NET ResetAsync](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/Oath/src/OathSession.cs#L694-L695), [.NET InitializeAsync](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/Oath/src/OathSession.cs#L111).

### CTAP2

Delivered in [#790][ctap]; 64-bit vendor command IDs and the large-blob size fields followed in [#798][wa].

| ID | Kind | Behavior | .NET | python-fido2 | Rust | Android | Swift | Reason |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [CT1](#ct1-and-ct5-a-pin-with-a-decomposed-character-reaches-the-device-as-different-bytes-per-sdk) | Wire | New-PIN Unicode normalization | NFC; needs .NET globalization support for non-ASCII | None | None | None | NFC | CTAP 2.1 §6.5.1 requires NFC |
| [CT5](#ct1-and-ct5-a-pin-with-a-decomposed-character-reaches-the-device-as-different-bytes-per-sdk) | Wire | Current-PIN normalization before hashing | None; hashed as supplied | ✓ same | ✓ same | ✓ same | NFC | Existing PINs must hash as originally set |
| [CT18](#ct18-rust-narrows-a-64-bit-vendor-command-id) | Wire | Vendor prototype command ID width | `ulong` | Unbounded int | `u32` via `as u32`; non-ints dropped | ✓ same | `UInt` (64-bit) | Holds any ID that python-fido2 accepts |
| CT23 | Wire | Prototype bio command (0x40) | Explicit opt-in; prototype request layout (subcommand + 1, timeout key 6) | Chosen automatically; standard layout | ← same | ← same | ← same | Keeps the earlier .NET prototype layout; it is not a fallback |
| [CT29](#ct29-and-ct31-setminpinlength-sends-different-maps-for-the-same-call) | Wire | `forceChangePin = false` on SetMinPinLength | Sent when set; omitted when null | Always sent | Omitted; only true sent | ✓ same | Omitted; only true sent | Omission differs from explicit false |
| [CT31](#ct29-and-ct31-setminpinlength-sends-different-maps-for-the-same-call) | Wire | SetMinPinLength with every parameter omitted | Sends an empty map | n/a (always sends `forceChangePin`) | Map omitted | Map omitted | Map omitted | Side effect of the optional-field builder |
| CT2 | Stricter | New-PIN minimum length unit | ≥ 4 code points after NFC | ≥ 4 code points | ≥ 4 bytes | ≥ 4 UTF-16 units | ≥ 4 Unicode scalars after NFC | Spec counts code points |
| [CT3](#ct3-python-fido2-and-rust-accept-a-new-pin-up-to-240-padded-bytes) | Stricter | New-PIN maximum length | ≤ 63 UTF-8 bytes | ≤ 240 padded bytes | ≤ 240 padded bytes | ✓ same | ✓ same | Spec uses a 64-byte padded block |
| CT4 | Stricter | New-PIN trailing NUL | Rejected | No check | No check | No check | No check | NUL is the padding byte |
| CT9 | Stricter | Peer COSE key labels | Requires kty 2, alg −25, crv 1 | Reads only −2/−3 | ✓ same | Reads only −2/−3 | Requires EC2 and crv 1; alg present | §6.5.4: peer key must match the expected shape |
| CT10 | Stricter | Peer key coordinate width | Each exactly 32 bytes | No check | ✓ same | No check | No per-coordinate check | Reject malformed keys before ECDH |
| CT11 | Stricter | Retry-count range | 0 to `Int32.MaxValue`, else error | Signed, unbounded | `i64` narrowed `as u32` | Signed `int32` | Signed `Int` | Malformed replies must not become usable state |
| CT14 | Stricter | Missing or empty `versions` | Error | Key required; empty accepted | Missing → empty list | No check | Key required; empty accepted | No identity defaults for malformed GetInfo |
| CT15 | Stricter | Missing or wrong-width AAGUID | Error unless exactly 16 bytes | Missing → zeros; wrong width → error | Missing or wrong width → zeros | Absent allowed; width unchecked | Error unless 16 bytes | No identity defaults for malformed GetInfo |
| CT17 | Stricter | Encrypted GetInfo fields that hold only an IV | `null` unless field is 32 bytes and token 16/32 | Accepted (empty plaintext) | Accepted if ≥ 16 bytes | Accepted; no length check | Rejected if ≤ 16 bytes | Modeled widths only; decryption is not authentication |
| [CT20](#ct20-rust-reserves-memory-for-whatever-total-the-device-reports) | Stricter | Inventory begin total | Must be 1–65,535, else error | Missing → error or 1; 0 → empty; no cap | Missing or 0 → empty; negative panics; no cap | Missing or 0 → empty, or NPE; no cap | Missing, 0 or negative → empty; no cap | No guessing from malformed data |
| CT21 | Stricter | RP ID hash width for credential enumeration | Exactly 32 bytes, else error before I/O | No check | No check | No check | No check | Reject malformed input before I/O |
| CT32 | Stricter | `newMinPinLength` local range | Rejects < 4 or > 63 before I/O | None | None | None | None | Fail fast |
| CT33 | Stricter | Large-blob write size cap | Advertised size (when present), fragment-derived capacity and 16 MiB | None | None | None | Advertised size only | Bounded work; never write more than the reader accepts |
| [CT34](#ct34-and-ct35-large-blob-reads-and-inflation-have-no-local-bound) | Stricter | Large-blob read bound | 32,768 fragments including terminator; advertised size; 16 MiB | Unbounded | Unbounded | Advertised array size, at least 1,024 bytes; a fragment length of 0 still loops on empty replies | Unbounded | Bounded work against a misbehaving device |
| [CT35](#ct34-and-ct35-large-blob-reads-and-inflation-have-no-local-bound) | Stricter | Large-blob entry plaintext cap | 1 MiB; 64-bit original size | None | None | None | None | Not a CTAP or device maximum |
| [CT37](#ct36-and-ct37-a-short-or-corrupt-large-blob-array-is-handled-three-ways) | Stricter | Valid hash, malformed CBOR | Error | ✓ same | ✓ same | Empty | ✓ same | Only a hash failure means "initial array" |
| CT40 | Stricter | Signed registration output without its unsigned counterpart | Rejected; unsigned-only ignored | Throws; unsigned-only ignored | Warns and omits | Omitted silently; unsigned-only omitted | Throws on unusable fields; unsigned-only → nil | Key handle and key come only from the inner attestation |
| CT6 | Lenient | Current-PIN length and policy checks | None beyond UTF-8 validity | ✓ same | ≥ 4 bytes, ≤ 240 padded | ≥ 4 chars, ≤ 63 bytes | ✓ same | Existing PINs may predate the new-PIN rules, so .NET does not apply §6.5.1 to them |
| CT16 | Lenient | Unknown GetInfo keys | Kept in raw data | Dropped | Dropped | Dropped | Dropped | Forward compatibility |
| CT26 | Lenient | Enrollment template name | Optional | Required | ✓ same | ✓ same | ✓ same | §6.7: name is optional |
| [CT36](#ct36-and-ct37-a-short-or-corrupt-large-blob-array-is-handled-three-ways) | Lenient | Short or hash-corrupt array | Treated as empty | Empty | Error | ✓ same | Error | CTAP 2.1 §6.10.2: act as the initial array |
| [CT38](#ct38-ct39-and-sp24-python-fido2-raises-on-malformed-previewsign-output) | Lenient | Malformed previewSign registration output | Warns and omits | Throws | ✓ same | Omits; logs at debug level | Nil if not a map; throws on unusable fields | Experimental draft; a `Try` method must not throw |
| [CT39](#ct38-ct39-and-sp24-python-fido2-raises-on-malformed-previewsign-output) | Lenient | Malformed previewSign assertion output (`ExtensionOutput.TryGetPreviewSign`) | Warns and omits | Throws | ✓ same | Omits; logs at debug level | Returns nil if the signature is missing | Experimental draft; a `Try` method must not throw |
| CT12 | API only | Absent power-cycle state | `null` (unknown) | `None` | `None` | `null` | `false` | Absence is not "no power cycle needed" |
| [CT24](#ct24-python-fido2-raises-and-swift-traps-on-an-unlisted-fingerprint-feedback-code) | API only | Non-Good capture feedback (low level) | Returned as status | Returned; high-level `capture()` raises | Raw `u32` returned | Returned; high-level `capture()` throws | Status in sample stream | Caller interprets feedback |
| CT28 | API only | alwaysUv setter | `SetAlwaysUvAsync(bool)` reads GetInfo, toggles only if needed | `toggle_always_uv()` | `toggle_always_uv()` | `toggleAlwaysUv()` | `toggleAlwaysUV()` | A retry states the desired value |
| CT41 | API only | ARKG-P256 support | Experimental seed key and derivation helpers | `arkg.py` with placeholder alg −65700 | Derivation in device tests only | n/a (no ARKG) | Test support only | The seed carrier is an SDK profile, not a standard wire shape |
| CT7 | Aligned | Choosing `getPinUvAuthTokenUsingPinWithPermissions` (0x09) | GetInfo `pinUvAuthToken` option | Option set and permissions given | ← same | ✓ same | ✓ same | Not chosen by PIN protocol version |
| CT8 | Aligned | Legacy `getPinToken` (0x05) permissions and RP ID | Not sent | ✓ same | ✓ same | ✓ same | ✓ same | Legacy command cannot carry them |
| CT13 | Aligned | Decrypted PIN-token width | V1 16 or 32, V2 32; else error | ✓ same | ✓ same | No check | ✓ same | Android is the outlier |
| CT19 | Aligned | Credential-inventory continuation | Subcommand only | ✓ same | ✓ same | ✓ same | ✓ same |  |
| CT22 | Aligned | Standard bio enrollment wire | Standard §6.7 format | ✓ same | ✓ same | ✓ same | ✓ same |  |
| CT25 | Aligned | Enrollment list when device returns InvalidOption | Empty list | ✓ same | Error | ✓ same | ✓ same | InvalidOption means no enrollments |
| CT27 | Aligned | Sample status `0x0C` | `DatabaseFull` | `FP_DATABASE_FULL` | Unnamed `u32` | Unnamed | `.other(0x0C)` | Same name as python-fido2 |
| CT30 | Aligned | Empty `rpIds` list | Sent as empty array; null omits | ✓ same | ✓ same | ✓ same | ✓ same | Omission differs from empty |
| CT42 | Aligned | previewSign signing algorithm at registration | Taken from the signed output | ✓ same | ✓ same | ✓ same | ✓ same |  |

- CT38: a previewSign registration output with both halves absent is not malformed in .NET.

#### CT1 and CT5: a PIN with a decomposed character reaches the device as different bytes per SDK

A user who sets a PIN through one SDK and types it into another can get `PIN_INVALID`, which also uses up a
PIN retry. CTAP 2.1 §6.5.1 asks the platform to NFC-normalize (compose) a new PIN. .NET and Swift do this;
python-fido2, Rust and Android send the bytes as supplied. Only Swift also normalizes the current PIN before
hashing, so a PIN that another client set without normalizing hashes differently in Swift. (.NET needs
globalization support for this and rejects a non-ASCII new PIN in invariant mode.)

```text
PIN "cafe\u0301" (é typed as e + U+0301)   bytes sent or hashed
New PIN       .NET, Swift                         63 61 66 C3 A9 00 …  (padded to 64)
              python-fido2, Rust, Android         63 61 66 65 CC 81 00 …  (padded to 64)
Current PIN   Swift                               LEFT(SHA-256(63 61 66 C3 A9), 16)    = 85 0F 7D C4 …
              .NET, python-fido2, Rust, Android   LEFT(SHA-256(63 61 66 65 CC 81), 16) = 81 EF 06 0B …
```

```swift
// yubikit-swift: YubiKit/YubiKit/FIDO/Session/CTAPSession+ClientPIN.swift
let paddedNewPin = try pinProtocol.padPin(newPin) // padPin applies NFC
let newPinEnc = try pinProtocol.encrypt(key: sharedSecret, plaintext: paddedNewPin)

// Hash and encrypt current PIN
let normalizedCurrentPin = currentPin.precomposedStringWithCanonicalMapping
let pinHash = Data(Data(normalizedCurrentPin.utf8).sha256().prefix(16))
```

```python
# python-fido2: fido2/ctap2/pin.py
pin_hash = sha256(old_pin.encode())[:16]
pin_hash_enc = self.protocol.encrypt(shared_secret, pin_hash)
new_pin_enc = self.protocol.encrypt(shared_secret, _pad_pin(new_pin))  # no NFC for either PIN
```

```csharp
// Yubico.NET.SDK: src/Ctap2/src/Pin/ClientPin.cs
ValidateExistingPin(currentPin.Span, nameof(currentPin));
byte[] newPinBytes = NormalizeAndPadNewPin(newPin.Span, nameof(newPin)); // NFC for non-ASCII
// ...
currentPinHash = ComputePinHash(currentPin.Span); // current PIN hashed as supplied
```

Source: [yubikit-swift](https://github.com/Yubico/yubikit-swift/blob/03fe66d15b6e863e87a44c7a263b7bffedda9d79/YubiKit/YubiKit/FIDO/Session/CTAPSession+ClientPIN.swift#L329-L334), [python-fido2](https://github.com/Yubico/python-fido2/blob/9d5991d6785e20bd487c8b6c996df6ce2226642a/fido2/ctap2/pin.py#L429-L431), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/Ctap2/src/Pin/ClientPin.cs#L241-L255).

#### CT3: python-fido2 and Rust accept a new PIN up to 240 padded bytes

CTAP 2.1 §6.5.1 limits a PIN to 63 UTF-8 bytes and fixes the padded PIN block at 64 bytes. python-fido2 and
Rust check the length only after padding to a multiple of 16, so a long PIN goes out as a longer block and
`newPinEnc` is longer than a conforming authenticator expects.

```text
New PIN of 100 ASCII characters, PIN/UV protocol 2
python-fido2, Rust      padded to 112 bytes; newPinEnc = 16-byte IV + 112 = 128 bytes
.NET, Android, Swift    rejected before any command is sent (more than 63 UTF-8 bytes)
63-character PIN, all   padded to 64 bytes; newPinEnc = 16 + 64 = 80 bytes
```

```python
# python-fido2: fido2/ctap2/pin.py
pin_padded = pin.encode().ljust(64, b"\0")
pin_padded += b"\0" * (-(len(pin_padded) - 16) % 16)
if len(pin_padded) > 255:  # largest accepted block is 240 bytes
    raise ValueError("PIN must be <= 255 bytes")
```

```rust
// yubikey-manager: crates/yubikit/src/ctap2/client_pin.rs
let padded_len = pin.len().max(64).next_multiple_of(16);
if padded_len > 255 {
    return Err("PIN must be at most 255 bytes when padded".into());
}
```

```csharp
// Yubico.NET.SDK: src/Ctap2/src/Pin/ClientPin.cs
if (codePoints < PinMinLength || bytes > PinMaxLength || endsInNull) // PinMaxLength = 63
```

Source: [python-fido2](https://github.com/Yubico/python-fido2/blob/9d5991d6785e20bd487c8b6c996df6ce2226642a/fido2/ctap2/pin.py#L56-L59), [Rust](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/ctap2/client_pin.rs#L52-L55), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/Ctap2/src/Pin/ClientPin.cs#L645).

#### CT18: Rust narrows a 64-bit vendor command ID

GetInfo key `0x15` lists vendor prototype config command IDs, which CTAP allows to be any unsigned integer.
Rust narrows each ID with `as u32` and drops non-integers, so a large ID turns into a different, small one.
Android now keeps the full 64 bits in a `long` (an ID above 2⁶³ − 1 reads as negative there), and only its
deprecated `int` getter throws for an ID above 2³¹ − 1.

```text
GetInfo 0x15 = [4294967301]   (2^32 + 5)
.NET, python-fido2, Android, Swift   [4294967301]
Rust                                 [5]
```

Android still reads a large-blob entry whose `origSize` (key 3) is 2³¹ or more as an error: the CBOR decoder
now returns a `Long`, the entry parser casts it to `Integer`, and the whole array then reads as empty (see
CT36 and CT37 below).

```rust
// yubikey-manager: crates/yubikit/src/ctap2/mod.rs
arr.iter()
    .filter_map(|v| v.as_int().map(|n| n as u32))
    .collect()
```

```java
// yubikit-android: fido/src/main/java/com/yubico/yubikit/fido/ctap/Ctap2Session.java
private static Long toLong(@Nullable Object value) {
  return value == null ? null : ((Number) value).longValue();
}

// yubikit-android: fido/src/main/java/com/yubico/yubikit/fido/client/extensions/LargeBlobs.java
Integer origSize = (Integer) map.get(ORIG_SIZE); // ClassCastException for a Long
```

```csharp
// Yubico.NET.SDK: src/Ctap2/src/AuthenticatorInfo.cs
public IReadOnlyList<ulong> VendorPrototypeConfigCommands { get; init; } = [];
```

Source: [Rust](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/ctap2/mod.rs#L507-L509), [yubikit-android GetInfo](https://github.com/Yubico/yubikit-android/blob/606a9b0e3d6b0e684053c5502f5deb3d32622b4d/fido/src/main/java/com/yubico/yubikit/fido/ctap/Ctap2Session.java#L835-L853), [yubikit-android origSize](https://github.com/Yubico/yubikit-android/blob/606a9b0e3d6b0e684053c5502f5deb3d32622b4d/fido/src/main/java/com/yubico/yubikit/fido/client/extensions/LargeBlobs.java#L338-L349), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/Ctap2/src/AuthenticatorInfo.cs#L207).

#### CT20: Rust reserves memory for whatever total the device reports

The reply to a credential-management "begin" command (`enumerateRPsBegin`, `enumerateCredentialsBegin`)
carries the total number of entries. Rust converts the `i64` with `as usize` and passes it straight to
`Vec::with_capacity`, so a negative or very large total panics or allocates before the next request. The
other siblings have no cap but only loop on the device's replies; .NET accepts 1 to 65,535.

```text
enumerateCredentialsBegin reply, totalCredentials (key 9) = -1
Rust                     -1 as usize = 18446744073709551615; Vec::with_capacity panics (capacity overflow)
python-fido2, Android    return the first credential only
Swift                    returns no credentials (a negative value reads as missing)
.NET                     InvalidOperationException; no further commands are sent
```

```rust
// yubikey-manager: crates/yubikit/src/ctap2/credential_management.rs
let total = first
    .map_get_int(cred_mgmt_result_key::TOTAL_CREDENTIALS)
    .and_then(|v| v.as_int())
    .unwrap_or(0) as usize;
// ...
let mut values = Vec::with_capacity(total);
```

```csharp
// Yubico.NET.SDK: src/Ctap2/src/CredentialManagement/CredentialManagement.cs
private static int ValidateBeginTotal(int? reportedTotal) =>
    reportedTotal is > 0 and <= ushort.MaxValue
        ? reportedTotal.Value
        : throw new InvalidOperationException("Invalid enumeration begin response: expected an entry count between 1 and 65535 (SDK limit).");
```

Source: [Rust](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/ctap2/credential_management.rs#L223-L232), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/Ctap2/src/CredentialManagement/CredentialManagement.cs#L227-L230).

#### CT24: python-fido2 raises and Swift traps on an unlisted fingerprint feedback code

During fingerprint enrollment the device reports a sample status (`lastEnrollSampleStatus`, for example
"too fast" or "poor quality"). python-fido2 converts it with `FEEDBACK(...)`, which raises `ValueError`
for a code the enum does not list, so the low-level capture call fails and the caller does not get the
remaining-sample count (or, on the first sample, the template ID). Swift converts with `UInt8(statusRaw)`,
which stops the process for a value above 255. .NET returns the status as received.

```text
Capture reply, lastEnrollSampleStatus (key 5)
0x0F    python-fido2: ValueError    Swift: .other(0x0F)     .NET, Rust, Android: 0x0F returned
0x100   python-fido2: ValueError    Swift: trap (UInt8)     .NET, Rust, Android: 0x100 returned
```

```python
# python-fido2: fido2/ctap2/bio.py
return (
    FPBioEnrollment.FEEDBACK(result[BioEnrollment.RESULT.LAST_SAMPLE_STATUS]),
    result[BioEnrollment.RESULT.REMAINING_SAMPLES],
)
```

```swift
// yubikit-swift: YubiKit/YubiKit/FIDO/CTAP/BioEnrollment/BioEnrollmentTypes+CBOR.swift
let statusRaw = map[.int(Key.lastEnrollSampleStatus.rawValue)]?.uint64Value,
let remaining = map[.int(Key.remainingSamples.rawValue)]?.uint64Value
else { return nil }
let sampleStatus = CTAP2.BioEnrollment.SampleStatus.from(UInt8(statusRaw)) // traps above 255
```

```csharp
// Yubico.NET.SDK: src/Ctap2/src/BioEnrollment/BioEnrollmentModels.cs
else if (key == 5) status = reader.ReadInt32();
// ...
if (reader.BytesRemaining != 0 || status is null or < 0 || remaining is null or < 0)
    throw new CborContentException("Incomplete or invalid fingerprint capture response.");
```

Source: [python-fido2](https://github.com/Yubico/python-fido2/blob/9d5991d6785e20bd487c8b6c996df6ce2226642a/fido2/ctap2/bio.py#L292-L295), [yubikit-swift](https://github.com/Yubico/yubikit-swift/blob/03fe66d15b6e863e87a44c7a263b7bffedda9d79/YubiKit/YubiKit/FIDO/CTAP/BioEnrollment/BioEnrollmentTypes+CBOR.swift#L78-L81), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/Ctap2/src/BioEnrollment/BioEnrollmentModels.cs#L250-L256).

#### CT29 and CT31: SetMinPinLength sends different maps for the same call

The `subCommandParams` map (key `0x02` of `authenticatorConfig`) differs for the same call, so traces and
the `pinUvAuthParam` input differ even where the device ends in the same state (`forceChangePin = false`
does not clear a flag that is already set). python-fido2 always sends `forceChangePin`; Android sends it
when non-null; Rust and Swift send it only when true. .NET sends it when set, and with every parameter
omitted it still sends an empty map, where Rust, Android and Swift leave key `0x02` out.

```text
Call                                 .NET              python-fido2      Android           Rust, Swift
minPinLength 6, forceChangePin=false A2 01 06 03 F4    A2 01 06 03 F4    A2 01 06 03 F4    A1 01 06
minPinLength 6, force not given      A1 01 06          A2 01 06 03 F4    A1 01 06          A1 01 06
nothing given                        A0                A1 03 F4          (key 2 absent)    (key 2 absent)
```

```python
# python-fido2: fido2/ctap2/config.py
params: dict[int, Any] = {Config.PARAM.FORCE_CHANGE_PIN: force_change_pin}  # default False
```

```rust
// yubikey-manager: crates/yubikit/src/ctap2/config.rs
if force_change_pin {
    sub_params.push((Value::Int(0x03), Value::Bool(true)));
}
let params = if sub_params.is_empty() {
    None
} else {
    Some(Value::Map(sub_params))
};
```

```csharp
// Yubico.NET.SDK: src/Ctap2/src/Config/AuthenticatorConfig.cs
var paramsCount = newMinPinLength.HasValue ? 1 : 0;
if (rpIds is not null) paramsCount++;
if (forceChangePin.HasValue) paramsCount++;

paramsWriter.WriteStartMap(paramsCount); // 0 entries still encodes A0
```

Source: [python-fido2](https://github.com/Yubico/python-fido2/blob/9d5991d6785e20bd487c8b6c996df6ce2226642a/fido2/ctap2/config.py#L128), [Rust](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/ctap2/config.rs#L171-L178), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/Ctap2/src/Config/AuthenticatorConfig.cs#L269-L273).

#### CT34 and CT35: large-blob reads and inflation have no local bound

The large-blob read loop asks for `maxMsgSize - 64` bytes at a time and stops on a shorter fragment. When
GetInfo reports `maxMsgSize` of 64, that length is 0, no fragment is ever shorter, and the loop repeats while
the device keeps answering. python-fido2 has this, and the Rust, Android and Swift loops have the same
condition. Android now rejects a fragment longer than it asked for and stops at the advertised array size
(at least 1,024 bytes), so only a run of empty replies keeps its loop going. A stored entry is also
inflated in full before its size is compared with `origSize`. .NET bounds reads by fragment count, the
advertised array size and 16 MiB, skips entries whose `origSize` is over 1 MiB, and stops inflating one
byte past `origSize`.

```text
GetInfo maxMsgSize = 64
python-fido2, Rust, Android, Swift   largeBlobs(get=0, offset=0), repeated after every empty reply
.NET                                 InvalidOperationException before the first largeBlobs command
Entry that inflates to 1 GiB
python-fido2, Rust, Android, Swift   inflate all of it, then compare with origSize
.NET                                 skipped when origSize > 1 MiB; otherwise stops at origSize + 1 bytes
```

```python
# python-fido2: fido2/ctap2/blob.py
self.max_fragment_length = self.ctap.info.max_msg_size - 64
# ...
while True:
    fragment = self.ctap.large_blobs(offset, get=self.max_fragment_length)[1]
    buf += fragment
    if len(fragment) < self.max_fragment_length:  # never true when the length is 0
        break
    offset += self.max_fragment_length
```

```python
# python-fido2: fido2/ctap2/blob.py
def _decompress(data):
    o = zlib.decompressobj(wbits=-zlib.MAX_WBITS)
    return o.decompress(data) + o.flush()  # no max_length
```

```csharp
// Yubico.NET.SDK: src/Ctap2/src/LargeBlobs/LargeBlobStorage.cs
if (maxFragmentLength <= 0 || _maxSerializedLargeBlobArray is < 0)
    throw new InvalidOperationException("Invalid large-blob limits in GetInfo.");
// ...
long fragmentCapacity = (long)maxFragmentLength * MaxReadFragments - 1;
int byteCapacity = Math.Min(_maxSerializedLargeBlobArray ?? MaxSerializedSize, MaxSerializedSize);
return (int)Math.Min(byteCapacity, fragmentCapacity);
```

Source: [python-fido2 read](https://github.com/Yubico/python-fido2/blob/9d5991d6785e20bd487c8b6c996df6ce2226642a/fido2/ctap2/blob.py#L110-L129), [python-fido2 inflate](https://github.com/Yubico/python-fido2/blob/9d5991d6785e20bd487c8b6c996df6ce2226642a/fido2/ctap2/blob.py#L49-L51), [yubikit-android read](https://github.com/Yubico/yubikit-android/blob/606a9b0e3d6b0e684053c5502f5deb3d32622b4d/fido/src/main/java/com/yubico/yubikit/fido/client/extensions/LargeBlobs.java#L94-L120), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/Ctap2/src/LargeBlobs/LargeBlobStorage.cs#L383-L389).

#### CT36 and CT37: a short or corrupt large-blob array is handled three ways

CTAP 2.1 §6.10.2 says a platform that reads an array whose trailing 16-byte hash does not match must treat
it as the initial (empty) array. Rust and Swift return an error instead, so neither can read or store any
large blob until another client rewrites the array. Android treats a short or hash-corrupt array as empty,
as .NET and python-fido2 do, but it also reads a valid hash over malformed CBOR as empty, so its next
`putBlob` writes an array holding only its own entry. Rust also panics in `Nonce::from_slice` when a stored
entry's nonce is not 12 bytes ([line](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/ctap2/large_blobs.rs#L346)),
which `get_blob` and `put_blob` reach for every entry they try.

```text
Stored array                 .NET, python-fido2   Android       Rust, Swift
10 bytes                     empty array          empty array   error
hash does not match          empty array          empty array   error
valid hash, malformed CBOR   error                empty array   error
```

```java
// yubikit-android: fido/src/main/java/com/yubico/yubikit/fido/client/extensions/LargeBlobs.java
if (buffer.length < TRAILER_LEN) {
  // Too short to hold the digest, which makes it an invalid array
  return LargeBlobArray.empty();
}
// ... a hash mismatch also returns LargeBlobArray.empty()
return LargeBlobArray.fromBytes(data);

static LargeBlobArray fromBytes(byte[] cbor) {
  try {
    // ...
  } catch (Exception e) {
    return empty(); // malformed CBOR behind a valid hash
  }
}
```

```rust
// yubikey-manager: crates/yubikit/src/ctap2/large_blobs.rs
let (blob_data, hash_suffix) = data.split_at(data.len() - 16);
let digest = Sha256::digest(blob_data);
if &digest[..16] != hash_suffix {
    return Err(Ctap2Error::InvalidResponse(
        "Large blob integrity check failed".into(),
    ));
}
```

```csharp
// Yubico.NET.SDK: src/Ctap2/src/LargeBlobs/LargeBlobStorage.cs
if (!LargeBlobArray.HasValidHash(data)) // false for fewer than 17 bytes
{
    return LargeBlobArray.CreateEmpty();
}

return LargeBlobArray.Deserialize(data); // malformed CBOR behind a valid hash throws
```

Source: [yubikit-android read](https://github.com/Yubico/yubikit-android/blob/606a9b0e3d6b0e684053c5502f5deb3d32622b4d/fido/src/main/java/com/yubico/yubikit/fido/client/extensions/LargeBlobs.java#L121-L134), [yubikit-android decode](https://github.com/Yubico/yubikit-android/blob/606a9b0e3d6b0e684053c5502f5deb3d32622b4d/fido/src/main/java/com/yubico/yubikit/fido/client/extensions/LargeBlobs.java#L263-L282), [Rust](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/ctap2/large_blobs.rs#L129-L135), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/Ctap2/src/LargeBlobs/LargeBlobStorage.cs#L154-L159).

#### CT38, CT39 and SP24: python-fido2 raises on malformed previewSign output

previewSign is the experimental signing extension: registration returns a generated key inside an inner
attestation object, and an assertion returns a signature. python-fido2 checks for the inner credential data
with `assert`, so under `python -O` the check disappears and the code fails later with `AttributeError`. It
also reads the assertion signature with `data[6]`, which raises `KeyError` when the previewSign output is
a non-empty map without it (an empty or absent output is skipped). .NET, Rust and Android omit malformed
output in both places instead; .NET and Rust log a warning, and Android logs at debug level. An empty `additionalArgs` is dropped by python-fido2 ([code](https://github.com/Yubico/python-fido2/blob/9d5991d6785e20bd487c8b6c996df6ce2226642a/fido2/ctap2/extensions.py#L800-L801))
but sent as an empty byte string by Rust, Android and Swift; .NET requires one complete CBOR map
([code](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/Ctap2/src/Extensions/PreviewSign/PreviewSignSigningParams.cs#L118-L135)).

```text
Registration output without inner credential data
  python-fido2: AssertionError (python -O: AttributeError)   .NET, Rust, Android: output omitted
Assertion output "previewSign": {2: h'01'} (a map without the signature, key 6)
  python-fido2: KeyError    .NET: TryGetPreviewSign returns false    Rust, Android: output omitted
additionalArgs = empty byte string
  python-fido2: key 7 omitted   Rust, Android, Swift: 07 40   .NET: ArgumentException before I/O
```

```python
# python-fido2: fido2/ctap2/extensions.py
cred_data = att_obj.auth_data.credential_data
assert cred_data is not None  # noqa: S101
# ...
        key_handle=cred_data.credential_id,  # AttributeError under python -O
# ...
data = extensions.get(PreviewSignExtension.NAME)
if data:
    return {PreviewSignExtension.NAME: _SignOutputs(signature=data[6])}  # KeyError without key 6
```

```csharp
// Yubico.NET.SDK: src/Ctap2/src/Extensions/Shared/ExtensionOutput.cs
try
{
    output = PreviewSignAuthenticationOutput.Decode(data);
    return true;
}
catch (Exception ex) when (ex is CborContentException or InvalidOperationException or ArgumentException or OverflowException)
{
    LogMalformedPreviewSign();
    return false;
}
```

Source: [python-fido2 registration](https://github.com/Yubico/python-fido2/blob/9d5991d6785e20bd487c8b6c996df6ce2226642a/fido2/ctap2/extensions.py#L758-L764), [python-fido2 assertion](https://github.com/Yubico/python-fido2/blob/9d5991d6785e20bd487c8b6c996df6ce2226642a/fido2/ctap2/extensions.py#L805-L809), [Rust](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/webauthn/extensions/sign.rs#L462-L478), [yubikit-android](https://github.com/Yubico/yubikit-android/blob/606a9b0e3d6b0e684053c5502f5deb3d32622b4d/fido/src/main/java/com/yubico/yubikit/fido/client/extensions/SignExtension.java#L400-L429), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/Ctap2/src/Extensions/Shared/ExtensionOutput.cs#L238-L256).

### WebAuthn

Delivered in [#798][wa]; see also the [UV review disposition][wa-review].

| ID | Kind | Behavior | .NET | python-fido2 | Rust | Android | Swift | Reason |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| WA3 | Wire | Re-probe with a configured PIN after a silent PRF miss | Only if every eligible candidate has PRF input | Miss is final | Miss is final | Miss is final | Miss is final | Finds a UV-protected credential the silent probe cannot see |
| WA4 | Wire | Silent miss when built-in UV is already needed and there is no token | Rechecks with real UV+UP assertions over the eligible list | Silent `up: false` probe; miss is final | ← same | ← same | ← same | An unverified miss can hide credProtect level 3 credentials |
| WA5 | Wire | Reuse of the verified selection assertion | Reused; resent for the same credential only if a deferred input applies | n/a | n/a | n/a | n/a | Per-credential PRF or previewSign input needs the selected ID |
| WA6 | Wire | Exclude list under tokenless built-in UV | Whole fitting list in the one MakeCredential | Probes; sends only the matched ID | ← same | ← same | ← same | Keeps existing verification and exclusions |
| WA7 | Wire | Oversized exclude list, tokenless UV | Reuses a positive probe, else checks with verified assertions first | Silent probe chunks shrink on REQUEST_TOO_LARGE | ← same | ← same | ← same | Same reason as WA4 |
| [WA13](#wa12-and-wa13-the-siblings-request-largeblobkey-for-a-non-discoverable-credential) | Wire | `largeBlob: preferred` when the credential ends up nondiscoverable | Key not requested; `supported: false` | Sends `largeBlobKey` anyway | Sends it if the extension is advertised | Sends it anyway | Sends it if supported | Does not upgrade resident-key intent |
| [WA22](#wa22-and-wa23-swift-writes-https-in-clientdatajson) | Wire | clientDataJSON string escaping | L3 CCDToString (`"`, `\` and control characters only) | `json.dumps` defaults (non-ASCII escaped) | Unescaped `format!` | App supplies JSON or hash | `JSONSerialization` (also escapes `/`) | Byte-exact L3 §5.8.1.1 |
| [WA23](#wa22-and-wa23-swift-writes-https-in-clientdatajson) | Wire | `crossOrigin` and `topOrigin` | `crossOrigin` always; `topOrigin` when set | `crossOrigin` false; no `topOrigin` | ← same | App supplies JSON or hash | `crossOrigin` always; no `topOrigin` | L3 §5.8.1 key set and order |
| WA1 | Stricter | PRF forces UV when evaluation applies | UV preference raised to Required | No override | No override | No override | No override | L3 §10.1.4 requires verified PRF |
| WA2 | Stricter | PRF output when authData UV flag is clear | Not published | Decrypted | Decrypted | Decrypted | Decrypted | No unverified PRF output |
| WA8 | Stricter | Which statuses advance or shrink a chunk | Only statuses from the current device exchange | Any thrown matching status | Any returned matching status | Any thrown matching status | ← same | A callback or custom-session exception must not steer a verified retry |
| [WA9](#wa9-an-assertion-that-omits-its-credential-id-gets-a-different-id-in-each-sdk) | Stricter | Assertion with an omitted credential ID | Filled only from the final on-wire singleton | Response fails to parse | Empty ID substituted | Filled only if the original allow list had one entry | Probed or dummy descriptor ID used | Never attribute an assertion to an arbitrary credential |
| WA10 | Stricter | Several assertions for a nonempty allow list | Rejected | All read | All read | All read; flags more available | All read | CTAP selects one credential for a nonempty list |
| [WA11](#wa11-the-device-reported-assertion-count-is-not-bounded-and-swift-traps-below-1) | Stricter | Reported assertion count ceiling | Above 1,024 fails before GetNext | No bound | No bound | No bound | No bound; traps if count < 1 | .NET resource limit, not a CTAP rule |
| [WA12](#wa12-and-wa13-the-siblings-request-largeblobkey-for-a-non-discoverable-credential) | Stricter | `largeBlob: required` with resident key discouraged | NotSupported before any device traffic | Sends `largeBlobKey` without `rk` | ← same | ← same | ← same | The key is only valid for discoverable credentials |
| [WA15](#wa15-wa17-and-wa19-swift-fails-the-whole-ceremony-when-a-large-blob-write-fails) | Stricter | Allow list for a large-blob write | Nonempty; several entries accepted | Any, including empty | Any, including empty | Exactly one entry | Exactly one entry | Departs from L3 §10.1.5's exactly-one rule, as python-fido2 and Rust do |
| [WA17](#wa14-and-wa17-rust-checks-large-blob-support-from-the-extension-alone-and-panics-on-a-tokenless-write) | Stricter | Large-blob write without a PIN/UV token | No storage write; `written: false` (see note) | Attempts a tokenless write | Empty token: panics under PIN protocol 2, the default; signs with an empty key under protocol 1 | Attempts a tokenless write | Throws; ceremony fails | The CTAP 2.2 tokenless route is not implemented |
| WA24 | Stricter | Ceremony timeout | Explicit value above 600 s shortened; none means no timer | Timer; no cap | No client timeout | Ignored | Hard timeout error; no cap | L3 §15.1 range |
| WA18 | Lenient | Large-blob read unavailable | Result present without a blob | Fails or propagates | Present on storage error; omitted without key | Empty result when no entry matches; omitted without key, on a device error, or without the `largeBlobs` option | Present on failure; omitted without key | "No blob" differs from an empty blob |
| [WA19](#wa15-wa17-and-wa19-swift-fails-the-whole-ceremony-when-a-large-blob-write-fails) | Lenient | Large-blob write failure | `written: false` on CTAP or state errors (see note) | Error propagates; omitted without key | `written: false`, except the WA17 panic; omitted without key | Omitted; never false | Ceremony fails; omitted without key | `false` does not prove storage was unchanged |
| WA20 | Lenient | Large-blob write on an unsupported route | `written: false`; no key request or storage attempt | Raises at setup | Output omitted | Key requested; output omitted | Throws | L3 §10.1.5 initializes the result |
| WA21 | Lenient | Optional registration output fails to decode | That output omitted; ceremony succeeds | Whole ceremony fails | Output omitted | not checked | Ceremony fails after creation | The credential already exists |
| [WA14](#wa14-and-wa17-rust-checks-large-blob-support-from-the-extension-alone-and-panics-on-a-tokenless-write) | Aligned | Support test for `largeBlob: required` | Extension and `largeBlobs` option | ✓ same | Extension only | ✓ same | ✓ same | Rust is the outlier |
| WA16 | Aligned | Key used for a large-blob write | Selected final assertion | ✓ same | First assertion | Each assertion | Each response | Never the first candidate in the list |
| WA25 | Aligned | Cancellation racing a completing success | Cooperative; success may win | ✓ same | Caller cancel callback only | `CommandState.cancel` only | First to finish wins |  |

- WA1–WA4: "no override" describes the other SDKs' ordinary UV policy, not UV that an SDK already selects.
- WA3: a mixed candidate list keeps ordinary UV policy, so a hidden credential can still be missed.
- WA5: the extra assertion can cost another touch and a signature-counter increment. The silent response is
  never published.
- WA12, WA13: how a YubiKey answers `largeBlobKey` without `rk` has not been tested on hardware. For
  required storage, when discoverability depends on the device, .NET may read GetInfo but still rejects
  before MakeCredential. Preferred storage proceeds without the key request.
- WA17: .NET reads the large-blob array before it checks for a token, so a failed read is reported as in
  WA19 instead. A pinless flow that a device accepts through Python or Android cannot write through
  .NET.
- WA19: .NET reports `written: false` when the write fails with a `CtapException` or an
  `InvalidOperationException`, omits the output on a `CborContentException`, and lets other failures
  propagate. A short or hash-corrupt array counts as empty. `false` does not prove that storage is
  unchanged.

#### WA22 and WA23: Swift writes `https:\/\/` in clientDataJSON

The authenticator signs a hash of clientDataJSON, so a relying party that rebuilds the JSON from its own
values and byte-compares it (instead of parsing the JSON the client returned) rejects anything that is not
byte-identical. Swift builds each string with `JSONSerialization`, which also escapes `/`. WebAuthn L3
§5.8.1.1 CCDToString, which .NET follows, escapes only `"`, `\` and U+0000 to U+001F. The Swift doc
comment says `crossOrigin` is omitted when nil, but the code always writes it.

```text
type webauthn.get, challenge 01 02 03 04, origin https://example.com, not cross-origin
.NET, python-fido2, Rust  {"type":"webauthn.get","challenge":"AQIDBA","origin":"https://example.com","crossOrigin":false}
Swift                     {"type":"webauthn.get","challenge":"AQIDBA","origin":"https:\/\/example.com","crossOrigin":false}
Android                   the JSON (or only the hash) that the app passes in
```

python-fido2 and Rust match .NET for this input but diverge on other strings: python-fido2 keeps the
`json.dumps` default `ensure_ascii`, so `ü` becomes `\u00fc`, and Rust inserts strings into a
[`format!` template](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/webauthn/types.rs#L522-L525)
without escaping `"` or `\`. .NET appends `topOrigin` after `crossOrigin` for cross-origin calls; no
sibling writes `topOrigin`.

```swift
// yubikit-swift: YubiKit/YubiKit/FIDO/WebAuthn/Client/ClientData.swift
///   - crossOrigin: Whether this is a cross-origin request. If `nil`, the field is omitted.
// ...
json += #","crossOrigin":"# + (crossOrigin == true ? "true" : "false") // always written
// ...
let data = try! JSONSerialization.data(withJSONObject: self, options: .fragmentsAllowed) // escapes "/"
```

```python
# python-fido2: fido2/webauthn.py
json.dumps(
    {
        "type": type,
        "challenge": encoded_challenge,
        "origin": origin,
        "crossOrigin": cross_origin,
        **kwargs,
    },
    separators=(",", ":"),  # ensure_ascii stays True
).encode()
```

```csharp
// Yubico.NET.SDK: src/WebAuthn/src/Client/WebAuthnClientData.cs
sb.Append(",\"crossOrigin\":");
sb.Append(crossOrigin == true ? "true" : "false");
// ... ",\"topOrigin\":" appended only when topOrigin is not null
if (c is '"' or '\\')
// ...
else if (c <= '\u001f')
```

Source: [yubikit-swift](https://github.com/Yubico/yubikit-swift/blob/03fe66d15b6e863e87a44c7a263b7bffedda9d79/YubiKit/YubiKit/FIDO/WebAuthn/Client/ClientData.swift#L55-L113), [python-fido2](https://github.com/Yubico/python-fido2/blob/9d5991d6785e20bd487c8b6c996df6ce2226642a/fido2/webauthn.py#L406-L415), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/WebAuthn/src/Client/WebAuthnClientData.cs#L132-L166).

#### WA9: an assertion that omits its credential ID gets a different ID in each SDK

CTAP lets an authenticator leave out the credential (response key `0x01`) when the allow list it received
had exactly one entry. All SDKs first probe the allow list silently and then send only the matched
descriptor, so the question is which list they fill the ID from. Rust returns an assertion with an empty ID
as if it were valid, so the relying party cannot look up the credential.

```text
allow list [A, B]; the probe matches A; GetAssertion is sent with [A]; the reply omits the credential
.NET, Swift    credential ID A
Android        RuntimeException (the original list has two entries)
python-fido2   TypeError while parsing the reply (credential is a required field)
Rust           credential ID empty (0 bytes), returned as a valid assertion
```

When the probe matches nothing, every SDK sends a dummy ID instead. Swift would then report its dummy `00`
as the
[credential ID](https://github.com/Yubico/yubikit-swift/blob/03fe66d15b6e863e87a44c7a263b7bffedda9d79/YubiKit/YubiKit/FIDO/WebAuthn/Client/Backends/CTAP2Backend+GetAssertions.swift#L173),
and .NET throws because it never fills the ID from its dummy. python-fido2 declares `credential` without a
[default](https://github.com/Yubico/python-fido2/blob/9d5991d6785e20bd487c8b6c996df6ce2226642a/fido2/ctap2/base.py#L181).

```rust
// yubikey-manager: crates/yubikit/src/webauthn/client.rs
let first_cred_id = first
    .credential
    .as_ref()
    .map(|c| c.id.clone())
    .unwrap_or_default(); // empty Vec when the reply omits it
```

```java
// yubikit-android: fido/src/main/java/com/yubico/yubikit/fido/ctap/Ctap2Session.java
// Credential is optional if allowList contains exactly one credential.
if (allowCredentials == null || allowCredentials.size() != 1) { // caller's original list
  throw new RuntimeException("Expecting exactly one valid credential in allowCredentials");
}
credentialId = allowCredentials.get(0).getId();
```

```csharp
// Yubico.NET.SDK: src/WebAuthn/src/Client/Authentication/CredentialMatcher.cs
if (response.Credential is null && allowOmission && selected is not null)
    return selected.Id.ToArray(); // selected = the probed descriptor sent as the one-entry list
```

Source: [Rust](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/webauthn/client.rs#L577-L581), [yubikit-android](https://github.com/Yubico/yubikit-android/blob/606a9b0e3d6b0e684053c5502f5deb3d32622b4d/fido/src/main/java/com/yubico/yubikit/fido/ctap/Ctap2Session.java#L1721-L1725), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/WebAuthn/src/Client/Authentication/CredentialMatcher.cs#L92-L93).

#### WA11: the device-reported assertion count is not bounded, and Swift traps below 1

The first GetAssertion reply carries `numberOfCredentials`, and the client then calls GetNextAssertion for
the rest. No sibling bounds that count: python-fido2
[loops on it](https://github.com/Yubico/python-fido2/blob/9d5991d6785e20bd487c8b6c996df6ce2226642a/fido2/ctap2/base.py#L487-L492),
Rust also sizes a `Vec` from it, and Swift crashes the app when it is below 1. .NET stops above 1,024, a
resource limit of its own, not a CTAP rule.

```text
numberOfCredentials = 100000
.NET                          error before the first GetNextAssertion
python-fido2, Android, Swift  GetNextAssertion until 99,999 replies or the first device error
Rust                          Vec::with_capacity(100000), then the same loop
numberOfCredentials = 0
.NET, python-fido2, Rust, Android  one assertion
Swift                         trap on 1..<0
```

```swift
// yubikit-swift: YubiKit/YubiKit/FIDO/WebAuthn/Client/Backends/CTAP2Backend+GetAssertions.swift
let total = firstResponse.numberOfCredentials ?? 1
for _ in 1..<total { // traps when total < 1
    allResponses.append(try await getNextAssertion().value)
}
```

```rust
// yubikey-manager: crates/yubikit/src/webauthn/client.rs
let total = first.number_of_credentials.unwrap_or(1) as usize;
// ...
let mut responses = Vec::with_capacity(total);
// ...
for _ in 1..total {
```

```csharp
// Yubico.NET.SDK: src/WebAuthn/src/Client/Authentication/CredentialMatcher.cs
uint? count = response.NumberOfCredentials;
if (count is > MaxAssertionsPerCeremony) // 1024
{
    ClearUnreturnedAssertion(response);
    throw new WebAuthnClientError(WebAuthnClientErrorCode.Constraint,
```

Source: [yubikit-swift](https://github.com/Yubico/yubikit-swift/blob/03fe66d15b6e863e87a44c7a263b7bffedda9d79/YubiKit/YubiKit/FIDO/WebAuthn/Client/Backends/CTAP2Backend+GetAssertions.swift#L152-L155), [Rust](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/webauthn/client.rs#L572-L630), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/WebAuthn/src/Client/Authentication/CredentialMatcher.cs#L106-L110).

#### WA12 and WA13: the siblings request `largeBlobKey` for a non-discoverable credential

A large-blob key is only defined for a discoverable (resident) credential, and a conforming CTAP 2.3
authenticator rejects a MakeCredential that asks for `largeBlobKey` without `rk: true`. With
`residentKey: discouraged`, the siblings ask for the key anyway, for `required` and for `preferred`, so
the registration can fail on such a device. .NET rejects `required` before any device traffic and, for
`preferred`, registers without the key and reports `supported: false`.

```text
MakeCredential, residentKey: discouraged, device has the largeBlobKey extension and largeBlobs option
                                largeBlob: required            largeBlob: preferred
.NET                            NotSupported; nothing sent     no largeBlobKey; supported: false
python-fido2, Rust, Android,    largeBlobKey: true, rk not     largeBlobKey: true, rk not true
Swift                           true
```

For `preferred`, python-fido2 and Android send the key even when the device does not advertise support;
Rust sends it when the extension is advertised, and Swift when the extension and the option are.

```python
# python-fido2: fido2/ctap2/extensions.py
if data.support == "required" and not self.is_supported(ctap):
    raise ValueError("Authenticator does not support large blob storage")

class Processor(RegistrationExtensionProcessor):
    def prepare_inputs(self, pin_token):
        return {LargeBlobExtension.NAME: True}  # no residentKey check
```

```csharp
// Yubico.NET.SDK: src/WebAuthn/src/Client/WebAuthnClient.Registration.cs
if (options.ResidentKey == Preferences.ResidentKeyPreference.Discouraged
    && options.Extensions?.LargeBlob?.Support == Extensions.Inputs.LargeBlobSupport.Required)
{
    throw new WebAuthnClientError(WebAuthnClientErrorCode.NotSupported,
        "Required largeBlob storage needs a discoverable credential.");
}
```

```csharp
// Yubico.NET.SDK: src/WebAuthn/src/Extensions/Processing/Processors/LargeBlobProcessor.cs
return new LargeBlobProcessor(input, context, requestKey: supported && requireResidentKey);
// ...
outputs.LargeBlob = new LargeBlobRegistrationOutput(Supported: _requestKey && response.LargeBlobKey is not null);
```

Source: [python-fido2](https://github.com/Yubico/python-fido2/blob/9d5991d6785e20bd487c8b6c996df6ce2226642a/fido2/ctap2/extensions.py#L417-L422), [.NET registration](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/WebAuthn/src/Client/WebAuthnClient.Registration.cs#L79-L84), [.NET processor](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/WebAuthn/src/Extensions/Processing/Processors/LargeBlobProcessor.cs#L81-L136).

#### WA14 and WA17: Rust checks large-blob support from the extension alone and panics on a tokenless write

Large-blob support needs both the `largeBlobKey` extension and the `largeBlobs` GetInfo option. Rust
[checks only the extension](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/webauthn/extensions/large_blob.rs#L141-L143),
so on a device without the option it accepts `largeBlob: required` and requests the key at authentication.
When the reply then carries `largeBlobKey`, `LargeBlobs::new` fails its own option check and the client
reaches `unreachable!()`, which panics. A write without a PIN/UV token uses an empty token: under PIN
protocol 2, which is also the default when no protocol was chosen, the empty slice panics in
`authenticate`; under protocol 1 the client signs `pinUvAuthParam` with an empty HMAC key. .NET does not
attempt a write without a token and reports `written: false`.

```text
device has the largeBlobKey extension, no largeBlobs option
  MakeCredential, largeBlob: required    .NET, python-fido2, Android, Swift: error before MakeCredential
                                         Rust: sent with largeBlobKey: true
  GetAssertion, largeBlob: {read: true}  .NET: key not requested; no blob
                                         Rust: panic when the reply carries largeBlobKey
GetAssertion, largeBlob: {write}, UV discouraged, no PIN set (so no token)
  .NET   reads the array, writes nothing; written: false
  Rust   reads the array, then panics in PinProtocol::V2.authenticate
```

```rust
// yubikey-manager: crates/yubikit/src/webauthn/client.rs
let proto = protocol.unwrap_or(PinProtocol::V2);
let token_bytes = token.unwrap_or(&[]); // empty token when none was obtained

let mut large_blobs = match LargeBlobs::new(session, proto, token_bytes.to_vec()) {
    Ok(lb) => lb,
    Err(_) => {
        unreachable!("LargeBlobs::new failed after support check"); // largeBlobs option missing
```

```rust
// yubikey-manager: crates/yubikit/src/ctap2/pin_protocol.rs
Self::V2 => {
    let hmac_key = &shared_secret[..32]; // panics on the empty token
```

```csharp
// Yubico.NET.SDK: src/WebAuthn/src/Extensions/Processing/Processors/LargeBlobProcessor.cs
bool written = false;
if (_requestKey && response.LargeBlobKey is { Length: 32 } largeBlobKey)
{
    try
    {
        var storage = _context.Backend.CreateLargeBlobStorage(token); // no token: the write throws InvalidOperationException
        // ...
    catch (Exception ex) when (ex is CtapException or InvalidOperationException)
```

Source: [Rust client](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/webauthn/client.rs#L875-L881), [Rust PIN protocol](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/ctap2/pin_protocol.rs#L177-L178), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/WebAuthn/src/Extensions/Processing/Processors/LargeBlobProcessor.cs#L158-L167).

#### WA15, WA17 and WA19: Swift fails the whole ceremony when a large-blob write fails

Once the authenticator has returned the assertion, Swift throws if it has no PIN/UV token or the storage
write fails, so the caller loses an assertion the authenticator already signed (and counted). WebAuthn L3
§10.1.5 says to report `written: false` instead, which is what .NET does. Swift follows the L3 rule that a
write needs an allow list of exactly one entry, and Android now does too
([check](https://github.com/Yubico/yubikit-android/blob/606a9b0e3d6b0e684053c5502f5deb3d32622b4d/fido/src/main/java/com/yubico/yubikit/fido/client/extensions/LargeBlobExtension.java#L111-L114));
.NET accepts several and writes with the key of the credential the probe selected.

```text
GetAssertion, largeBlob: {write}         .NET                         Swift
allow list [A, B]                        probe picks A; writes for A  notSupported; nothing sent
key returned, no PIN/UV token            assertion; written: false    throws internalError
key returned, storage write fails        assertion; written: false    throws
```

```swift
// yubikit-swift: YubiKit/YubiKit/FIDO/WebAuthn/Client/Backends/CTAP2Backend+GetAssertions.swift
if case .write = options.extensions?.largeBlob, options.allowCredentials.count != 1 {
    throw .notSupported(
        "largeBlob.write requires allowCredentials to contain exactly one entry",
```

```swift
// yubikit-swift: YubiKit/YubiKit/FIDO/WebAuthn/Client/Shared/CTAP2Backend+Extensions.swift
guard let token else {
    throw .internalError("largeBlob.write requires PIN/UV token", source: .here())
}
do {
    try await putBlob(key: key, data: data, token: token)
    return .init(written: true)
} catch {
    throw WebAuthn.ClientError(error) // no written: false path
```

```csharp
// Yubico.NET.SDK: src/WebAuthn/src/Extensions/Processing/Processors/LargeBlobProcessor.cs
catch (Exception ex) when (ex is CtapException or InvalidOperationException)
{
    written = false;
}
// ...
outputs.LargeBlob = new LargeBlobAuthenticationOutput(Written: written);
```

Source: [yubikit-swift allow list](https://github.com/Yubico/yubikit-swift/blob/03fe66d15b6e863e87a44c7a263b7bffedda9d79/YubiKit/YubiKit/FIDO/WebAuthn/Client/Backends/CTAP2Backend+GetAssertions.swift#L62-L64), [yubikit-swift write](https://github.com/Yubico/yubikit-swift/blob/03fe66d15b6e863e87a44c7a263b7bffedda9d79/YubiKit/YubiKit/FIDO/WebAuthn/Client/Shared/CTAP2Backend+Extensions.swift#L381-L388), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/WebAuthn/src/Extensions/Processing/Processors/LargeBlobProcessor.cs#L167-L172).

### Management

Delivered in [#791][mgmt].

| ID | Kind | Behavior | .NET | Python | Rust | Android | Swift | Reason |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [MG2](#mg2-net-and-android-send-an-nfc-restriction-of-false-python-rust-and-swift-leave-it-out) | Wire | `NfcRestricted = false` on the wire | Sent as `17 01 00` | Omitted | Omitted | ✓ same | Omitted | Sends what the caller set; restoring NFC this way is not yet tested on hardware |
| [MG15](#mg15-android-writes-the-legacy-set_mode-auto-eject-timeout-big-endian) | Wire | Legacy SET_MODE timeout byte order | Little-endian | ✓ same | ✓ same | Big-endian | n/a (no SET_MODE) | Follows Python and Rust |
| MG1 | Stricter | Firmware gate for `NfcRestricted = true` | 5.7 before sending | 5.0 write gate | 5.0 write gate | 5.0 config gate | 5.0 config gate | Cheap, deterministic check; NFC hardware left to the device |
| [MG5](#mg5-and-mg7-a-capability-mask-wider-than-16-bits) | Stricter | Mask or flag value wider than its wire field | Throws before encoding | ✓ same | Not expressible (`u16`/`u8`) | Narrows silently | Capability masks trap on conversion; flags are already `UInt8` | No silent narrowing |
| [MG7](#mg5-and-mg7-a-capability-mask-wider-than-16-bits) | Stricter | Auto-eject and challenge-response timeouts | Rejects > 3,600 s and > 60 s | Type limit only | Type limit only | Type limit only | Traps out of range | .NET limit, not a firmware maximum |
| MG8 | Stricter | FIPS capable/approved tag width | 1 or 2 bytes, else error | → same | Any width, truncated to `u16` | Any width into `int` | Up to 8 bytes; longer reads as 0 | Fail-closed decoding |
| MG12 | Stricter | Combined reset preflight | SmartCard and firmware 5.6 | SmartCard only | SmartCard only | Firmware 5.6; non-CCID throws | Firmware 5.6; non-SmartCard throws | Python and Rust have no firmware check |
| MG11 | Lenient | Unnamed form-factor value | Kept; full raw byte exposed | `UNKNOWN` | `Unknown` | `UNKNOWN` | `.unknown` | Keep what the device reports |
| MG4 | Lifecycle | DeviceInfo read during session creation | Always tried; falls back to transport version | Only for development firmware 0.0.1 | ← same | Only for development version | ← same | Best-effort probe feeds feature gates and SCP eligibility |
| MG14 | Lifecycle | Session after confirmed combined reset | Reselects, rereads DeviceInfo, re-establishes SCP; ends if that fails | No refresh | No refresh | No refresh | No refresh | Keep the session usable after reset |
| [MG16](#mg16-python-sends-legacy-set_mode-to-development-firmware) | API only | Legacy SET_MODE exposure | No public API; internal encoder only | Public; any version below 5.0.0 (including `0.x`) uses it | Public raw `set_mode`; no version routing | Public; [3.0.0, 5.0.0) only | n/a (no SET_MODE) | Any future routing must exclude prerelease and unknown firmware |
| MG3 | Aligned | Public device-info read floor | 4.1 | ✓ same | ✓ same | ✓ same | ✓ same |  |
| MG6 | Aligned | Unknown bits inside the wire width | Preserved | ✓ same | ✓ same | ✓ same | ✓ same | Forward compatibility |
| MG9 | Aligned | FIPS bit to capability mapping | FIDO2, PIV, OpenPGP, OATH, HSM Auth | ✓ same | ✓ same | ✓ same | ✓ same |  |
| MG10 | Aligned | Form-factor base value | Low nibble | ✓ same | ✓ same | ✓ same | ✓ same |  |
| MG13 | Aligned | Combined reset product-family check | None; device decides | ✓ same | ✓ same | ✓ same | ✓ same |  |

- MG2: Rust documents the restriction as needing "physical touch to enable"; .NET says USB power.
- MG12–MG14: the combined reset removes FIDO, PIV and the shared PIN and keeps the F9 attestation material.
  It is not a general erase. The FIPS fields do not prove approved operation or reset eligibility.

#### MG15: Android writes the legacy SET_MODE auto-eject timeout big-endian

SET_MODE is the pre-5.0 command that sets the USB mode and its timeouts in 4 bytes. Android writes the
2-byte auto-eject timeout big-endian; Rust, Python (which calls the Rust crate) and the internal .NET encoder
write it little-endian, low byte first. Read little-endian, Android's 300 arrives as 11,265. Swift has no
SET_MODE.

```text
SET_MODE data, challenge-response timeout = 15, auto-eject timeout = 300 (0x012C)
Python, Rust, .NET   <mode> 0F 2C 01
Android              <mode> 0F 01 2C
```

```java
// yubikit-android: management/src/main/java/com/yubico/yubikit/management/ManagementSession.java
byte[] data =
    ByteBuffer.allocate(4)
        .put(mode.value)
        .put(chalrespTimeout)
        .putShort(autoejectTimeout) // ByteBuffer default: big-endian
        .array();
```

```rust
// yubikey-manager: crates/yubikit/src/management.rs, CcidManagement::set_mode (Python's set_mode calls it)
let data = [
    mode_code,
    chalresp_timeout,
    (auto_eject_timeout & 0xFF) as u8,
    (auto_eject_timeout >> 8) as u8,
];
```

```csharp
// Yubico.NET.SDK: src/Management/src/Backend/SmartCardBackend.cs
byte[] data = [mode, challengeResponseTimeout, 0, 0];
BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(2), autoEjectTimeout);
```

Source: [yubikit-android](https://github.com/Yubico/yubikit-android/blob/606a9b0e3d6b0e684053c5502f5deb3d32622b4d/management/src/main/java/com/yubico/yubikit/management/ManagementSession.java#L519-L524), [yubikey-manager Rust](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/management.rs#L1376-L1381), [yubikey-manager Python](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/packages/yubikit/yubikit/management.py#L555-L562), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/Management/src/Backend/SmartCardBackend.cs#L67-L68).

#### MG2: .NET and Android send an NFC restriction of false; Python, Rust and Swift leave it out

When the caller sets the NFC restriction to false in a device configuration write, .NET and Android encode
it as tag `17` with value `00`. Rust, Python (which calls the Rust crate) and Swift encode the tag only for
true, so the device receives no NFC-restriction field at all.

```text
WRITE CONFIG, NFC restricted = false
.NET, Android         ... 17 01 00
Python, Rust, Swift   (no tag 17)
```

```rust
// yubikey-manager: crates/yubikit/src/management.rs, DeviceConfig::get_bytes (Python's write_device_config calls it)
if self.nfc_restricted == Some(true) {
    buf.extend_from_slice(&tlv_encode(TAG_NFC_RESTRICTED, &[0x01]));
}
```

```java
// yubikit-android: management/src/main/java/com/yubico/yubikit/management/DeviceConfig.java
if (nfcRestricted != null) {
  values.put(TAG_NFC_RESTRICTED, new byte[] {nfcRestricted ? 0x01 : (byte) 0x00});
}
```

```csharp
// Yubico.NET.SDK: src/Management/src/DeviceConfig.cs
if (NfcRestricted is { } nfcRestricted)
    tlvs.Add(new Tlv(TagNfcRestricted, [nfcRestricted ? (byte)0x01 : (byte)0x00]));
```

Source: [yubikey-manager](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/management.rs#L612-L614), [yubikit-android](https://github.com/Yubico/yubikit-android/blob/606a9b0e3d6b0e684053c5502f5deb3d32622b4d/management/src/main/java/com/yubico/yubikit/management/DeviceConfig.java#L133-L135), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/Management/src/DeviceConfig.cs#L213-L214).

#### MG5 and MG7: a capability mask wider than 16 bits

The enabled-applications mask has a 2-byte wire field. For a value with bit 16 set, Android drops the high
bits without an error, so the device receives a different mask than the caller asked for. Swift traps on the
`UInt16` conversion (the app terminates). Python passes the mask to the Rust crate as a `u16`, and that
conversion raises `OverflowError`; .NET throws before encoding. Timeouts (MG7) follow the same pattern in
Python (`u16` and `u8`, `OverflowError` above that) and Swift (trap); Android types them as `Short` and
`Byte`, and .NET caps them at 3,600 s and 60 s.

```text
USB enabled mask = 0x10201, WRITE CONFIG tag 03
Android   03 02 02 01         bit 16 dropped, no error
Swift     trap in UInt16(_:)
Python    OverflowError, nothing sent
Rust      not expressible (Capability is u16)
.NET      ArgumentOutOfRangeException, nothing sent
```

```java
// yubikit-android: management/src/main/java/com/yubico/yubikit/management/DeviceConfig.java
if (usbEnabled != null) {
  values.put(TAG_USB_ENABLED, new byte[] {(byte) (usbEnabled >> 8), usbEnabled.byteValue()});
}
```

```swift
// yubikit-swift: YubiKit/YubiKit/Management/DeviceConfig.swift
if let usbEnabled = enabledCapabilities[.usb] { // enabledCapabilities is [DeviceTransport: UInt]
    data.append(TKBERTLVRecord(tag: tagUSBEnabled, value: UInt16(usbEnabled).bigEndian.data).data)
}
```

```rust
// yubikey-manager: crates/yubikit-pyo3/src/py_management.rs, write_device_config (called by Python)
let cap_val: u16 = value.extract()?; // 0x10201 raises OverflowError
```

```csharp
// Yubico.NET.SDK: src/Management/src/DeviceConfig.cs (Validate, called by GetBytes)
if (UsbEnabled is { } usb)
    ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)usb, ushort.MaxValue, nameof(UsbEnabled));
```

Source: [yubikit-android](https://github.com/Yubico/yubikit-android/blob/606a9b0e3d6b0e684053c5502f5deb3d32622b4d/management/src/main/java/com/yubico/yubikit/management/DeviceConfig.java#L112-L114), [yubikit-swift](https://github.com/Yubico/yubikit-swift/blob/03fe66d15b6e863e87a44c7a263b7bffedda9d79/YubiKit/YubiKit/Management/DeviceConfig.swift#L166-L168), [yubikey-manager Python binding](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit-pyo3/src/py_management.rs#L185-L197), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/Management/src/DeviceConfig.cs#L168-L169).

#### MG16: Python sends legacy SET_MODE to development firmware

Python's `set_mode` uses the DeviceConfig route only for version 5.0.0 and later and sends legacy SET_MODE
for anything lower, including development firmware that reports a 0.x version. Only the exact version 0.0.1
is replaced with the version from DeviceInfo; the Rust session that Python opens does this, and fails to
open if DeviceInfo also reports 0.0.1. Any other 0.x version, from SELECT or from DeviceInfo, stays below
5.0.0. A development key running 5.x firmware then receives the pre-5.0 command.

```text
set_mode on a key whose session version is 0.x
Python    sends legacy SET_MODE (0.x < 5.0.0)
Android   does not send SET_MODE (its gate is [3.0.0, 5.0.0))
Rust      raw set_mode, no version routing: sends SET_MODE on any version
.NET      no public API; the internal encoder treats 0.x as newest and refuses
Swift     no SET_MODE
```

```python
# yubikey-manager: packages/yubikit/yubikit/management.py, ManagementSession.set_mode
if self.version >= (5, 0, 0):
    # Translate into DeviceConfig
    # ...
else:  # every version below 5.0.0, including 0.x
    # ...
    self._native.set_mode(code, chalresp_timeout, auto_eject_timeout or 0)
```

```csharp
// Yubico.NET.SDK: src/Management/src/Backend/SmartCardBackend.cs
// No production caller. Firmware 5.0+ and development firmware use DeviceConfig instead.
// ...
if (firmwareVersion.IsAtLeast(5, 0, 0)) // true for 0.x: IsAlphaOrBeta counts as newest
    throw new NotSupportedException("Use DeviceConfig instead of SET_MODE on this firmware.");
```

Source: [yubikey-manager `set_mode`](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/packages/yubikit/yubikit/management.py#L507-L562), [yubikey-manager `resolve_dev_version`](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/management.rs#L990-L1007), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/Management/src/Backend/SmartCardBackend.cs#L59-L65).

### Security Domain

Delivered in [#792][sd].

| ID | Kind | Behavior | .NET | Python | Rust | Android | Swift | Reason |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [SD1](#sd1-and-sd3-security-domain-reset-can-return-without-a-key-having-blocked) | Stricter | Reset when 65 attempts never reach a blocking status | Throws | Returns normally | Returns normally | Returns normally | Returns normally | Silent success would claim a reset that may not have happened |
| SD4 | Stricter | Malformed key-information listing | Rejects wrong tag, short entry or odd length | → same | Wrong tag or short entry rejected; odd tail dropped | Wrong tag raises; odd tail throws | Non-`C0` skipped; odd tail dropped; short entry rejected | Fail closed instead of dropping data |
| [SD5](#sd5-an-odd-number-of-tlvs-in-the-ca-identifier-listing) | Stricter | Malformed CA-identifier listing | Rejects incomplete pair, wrong tag, key reference not 2 bytes | → same | By position; incomplete or bad entries dropped | By position; odd count throws | By position; odd count traps | Tag and length checks |
| SD6 | Stricter | GENERATE key identifier | Only SCP11 KIDs `0x11`, `0x13`, `0x15` | Any KID | Any KID | Any KID | Any KID | Reject unsupported KIDs before sending |
| SD2 | Lifecycle | Reset when one key reference fails | Tries the remaining references, then throws with every outcome | Stops at first unexpected status | ← same | ← same | ← same | Report partial outcomes |
| [SD3](#sd1-and-sd3-security-domain-reset-can-return-without-a-key-having-blocked) | Lifecycle | Session after confirmed reset | Reselects and opens default SCP03 on the same session; ends if that fails | No reinitialization | No reinitialization | No reinitialization | No reinitialization | Keep the session usable on the restored default keys |
| SD10 | API only | SCP handshake failure at session creation | Fixed outer message; inner exception and status word kept | `authenticate`: 6E00 → `NotSupportedError`, 6A88 or malformed → `ValueError`, receipt mismatch → `InvalidSignature`, other status raw `ApduError`; session reopened without SCP | Raw error | `IllegalStateException(cause)` copying the cause text | Typed `SCPError` | Diagnostics stay in the inner exception |
| SD7 | Aligned | EC curve for GENERATE and key import | P-256 only | ✓ same | ✓ same | ✓ same | ✓ same | All SDKs are P-256 only |
| SD8 | Aligned | DELETE filter | KID 1–3 maps to 0; KVN required; both zero rejected | ✓ same | ✓ same | ✓ same | ✓ same |  |
| SD9 | Aligned | SCP03 PUT KEY check values | Response must be KVN plus 3 KCVs | ✓ same | ✓ same | ✓ same | ✓ same |  |

- SD1–SD3: the restored default keys allow reprovisioning. They do not prove device identity or complete
  factory contents.
- SD10: formatting or logging the exception can still print the inner details. This is not log redaction.

#### SD1 and SD3: Security Domain reset can return without a key having blocked

Security Domain reset works by sending failing authentication attempts to each key until the device answers
with a blocking status (`6982` or `6983`), which removes the key. Python, Rust, Android and Swift stop after
65 attempts without an error even if no blocking status appeared, so a caller cannot tell a completed reset
from an incomplete one; Python's `reset` calls the Rust crate. None of them refreshes the session after
reset. .NET throws when no blocking status appears, and after a confirmed reset it reselects and opens
SCP03 with the default keys on the same session.

```text
reset(); one key answers all 65 attempts with 6A80 (or 9000)
Python, Rust, Android, Swift   return normally
.NET                           tries the other keys, throws AggregateException, ends the session

reset(); every key reaches 6982 or 6983
Python, Rust, Android, Swift   return normally; session not refreshed
.NET                           reselects and opens default SCP03 on the same session
```

```rust
// yubikey-manager: crates/yubikit/src/securitydomain.rs, SecurityDomainSession::reset (Python calls it)
for _ in 0..65 {
    match self.protocol.send_apdu(0x80, ins, key_ref.kvn, key_ref.kid, &data) {
        // ... break on 6982/6983, continue on 6A80 or 9000, return the error on anything else
    }
}
// ...
log::info!("Security domain reset"); // also reached when no attempt blocked
Ok(())
```

```csharp
// Yubico.NET.SDK: src/SecurityDomain/src/SecurityDomainSession.cs
for (var attempt = 1; attempt <= ResetAttemptLimit; attempt++)
{
    // ... return on 6982/6983, continue on 6A80 or 9000, throw on anything else
}
throw new InvalidOperationException($"No stopping status after {ResetAttemptLimit} reset attempts.");
// ResetAsync, after every key reached a blocking status:
using var defaultKeys = Scp03KeyParameters.Default;
```

Source: [yubikey-manager securitydomain.rs](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/securitydomain.rs#L630-L654), [yubikey-manager securitydomain.py](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/packages/yubikit/yubikit/securitydomain.py#L133-L139), [.NET BlockKeyAsync](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/SecurityDomain/src/SecurityDomainSession.cs#L952-L966), [.NET ResetAsync](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/SecurityDomain/src/SecurityDomainSession.cs#L852-L855).

#### SD5: an odd number of TLVs in the CA-identifier listing

The CA-identifier listing is a sequence of pairs: a subject key identifier (tag `42`) followed by its key
reference (tag `83`). Android, Swift, Rust and Python (which calls the Rust crate) read the pairs by
position. With an odd count, Android throws `IndexOutOfBoundsException`, Swift traps (the app terminates),
and Rust and Python return the complete pairs and drop the rest without an error. .NET rejects the listing.

```text
Listing: 42 14 <SKI-1>  83 02 10 03  42 14 <SKI-2>      (3 TLVs)
Android        IndexOutOfBoundsException
Swift          trap: index out of range
Python, Rust   { KID 10, KVN 03: SKI-1 }; SKI-2 dropped
.NET           BadResponseException: "CA identifier listing contains an incomplete pair."
```

```swift
// yubikit-swift: YubiKit/YubiKit/SCP/SecurityDomainSession.swift
for i in stride(from: 0, to: tlvs.count, by: 2) {
    var ref = tlvs[i + 1].value // out of range for the last TLV of an odd list
```

```rust
// yubikey-manager: crates/yubikit/src/securitydomain.rs (Python's get_supported_ca_identifiers calls it)
for pair in tlvs.chunks(2) {
    if pair.len() == 2 // a trailing single TLV is skipped
        && let Some(key_ref) = KeyRef::from_bytes(&pair[1].1)
    {
        result.insert(key_ref, pair[0].1.clone());
    }
}
```

```csharp
// Yubico.NET.SDK: src/SecurityDomain/src/SecurityDomainSession.cs
if (caTlvObjects.Length % 2 != 0)
    throw new BadResponseException("CA identifier listing contains an incomplete pair.");
```

Source: [yubikit-android](https://github.com/Yubico/yubikit-android/blob/606a9b0e3d6b0e684053c5502f5deb3d32622b4d/core/src/main/java/com/yubico/yubikit/core/smartcard/scp/SecurityDomainSession.java#L214-L217), [yubikit-swift](https://github.com/Yubico/yubikit-swift/blob/03fe66d15b6e863e87a44c7a263b7bffedda9d79/YubiKit/YubiKit/SCP/SecurityDomainSession.swift#L222-L223), [yubikey-manager securitydomain.rs](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/securitydomain.rs#L562-L568), [yubikey-manager securitydomain.py](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/packages/yubikit/yubikit/securitydomain.py#L109-L121), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/SecurityDomain/src/SecurityDomainSession.cs#L405-L406).

### YubiOTP

Delivered in [#793][otp].

| ID | Kind | Behavior | .NET | Python | Rust | Android | Swift | Reason |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| OT10 | Wire | Management version probe | Every SmartCard connection without cached device info | None | None | NFC only | NFC only | Covers USB CCID too; skipped with cached info |
| [OT16](#ot16-net-sends-no-access-code-bytes-when-the-current-code-is-omitted) | Wire | SmartCard payload when the current code is omitted | Unextended | Six zero bytes appended | Six zero bytes appended | Six zero bytes appended | Six zero bytes appended | HID pads to 64 bytes separately, so HID bytes match |
| [OT19](#ot19-the-siblings-never-use-the-urnepc-and-urnnfc-ndef-prefixes) | Wire | NDEF URI prefix match | Longest, case-insensitive | First, case-sensitive | First, case-sensitive | First, case-sensitive | First, case-sensitive | Same as the v1 .NET SDK; both decode to the same URI, with the prefix in lower case |
| OT1 | Stricter | Scan-map write | Exactly 45 bytes; firmware 3.0 or later | Raw bytes; no gate | Raw bytes; no gate | n/a (no scan-map method) | n/a (no scan-map method) | 45-entry map; fail before sending |
| [OT6](#ot6-and-ot7-rust-accepts-a-short-write-status-and-stores-it-before-the-check) | Stricter | Short or missing write status | Re-reads; rejects < 6 bytes | → same | Missing bytes read as 0 or accepted; under 3 bytes panics | Throws if < 6 bytes | Re-reads only if empty; rejects < 6 | Reject before publishing state |
| OT17 | Stricter | NDEF with null content | Rejected | Default URI | Default URI | Default URI | Default URL argument | Same as the v1 .NET SDK |
| [OT20](#ot20-a-challenge-over-64-bytes-is-truncated-in-python-rust-and-android-and-rejected-in-net-and-swift) | Stricter | HMAC challenge over 64 bytes | Rejected before sending | Truncated to 64 | Truncated to 64 | Truncated to 64 | ✓ same |  |
| OT8 | Lenient | SmartCard serial and challenge-response length | At least the expected length; prefix kept | Exact | Exact | Exact | Exact |  |
| OT14 | Lenient | Alpha or beta (`0.x`) firmware | Admits every gate | Numeric compare; only 0.0.1 patched | ← same | Slot configs admit major 0 | Same as Python | See [SP5](#shared-sdk-policy) |
| OT15 | Lenient | Protection change on firmware 4.3.2–4.3.5 | Omitted and all-zero codes compare equal | Compared as supplied | Compared as supplied | Compared as supplied | All-zero code not representable | Restriction kept; equivalence only for this comparison ([review][otp-codes]) |
| OT4 | Lifecycle | Firmware used for that window | Effective session firmware | Version bytes of the returned status | ← same | n/a | Same as Python | Single firmware source per session |
| [OT7](#ot6-and-ot7-rust-accepts-a-short-write-status-and-stores-it-before-the-check) | Lifecycle | State after a rejected write | Not advanced | Stored before the check | Stored before the check | n/a | Status stored before the sequence check; a status under 6 bytes throws first | Publish state only after validation |
| OT2 | API only | Default scan-map reset | Separate method sends 45 zero bytes | n/a | n/a | n/a | n/a | Reset is a separate intent; not an applet factory reset |
| OT9 | API only | Firmware reported in `ConfigState` | Raw OTP status firmware | Session version | Session version | Effective session version | Session version | Documented as raw status firmware |
| OT18 | API only | Disabling NDEF | Separate `DisableNdefAsync` | n/a | n/a | n/a | n/a | Explicit instead of null-as-disable |
| OT3 | Aligned | SmartCard sequence reset to zero | From a positive sequence: accepted if no slot bits are set, or on firmware [5.0.0, 5.4.3) | ✓ same | ✓ same | No sequence check | ✓ same | The 5.4.3 boundary is not yet tested on hardware |
| OT5 | Aligned | Sequence wraparound (255 → 0) | Accepted as an increment | ✓ same | ✓ same | No sequence check | Accepted | Same as Python, Rust and Swift |
| OT11 | Aligned | HOTP firmware floor | 2.2 | ✓ same | ✓ same | 2.1 | 2.1 | Python and Rust floors |
| OT12 | Aligned | Static-password firmware floor | 2.2 | ✓ same | ✓ same | 2.0 | 2.0 | Python and Rust floors |
| OT13 | Aligned | Update-config firmware floor | 2.2 | ✓ same | ✓ same | 2.3 | 2.3 | Python and Rust floors |

#### OT6 and OT7: Rust accepts a short write status and stores it before the check

After a SmartCard slot write, the YubiKey returns a 6-byte status: firmware version (bytes 0-2), the
programming sequence (byte 3) and the touch level, whose low bits mark configured slots (byte 4). The SDKs
confirm the write by checking that the sequence advanced. Rust reads a missing byte 3 as 0 and accepts a
missing byte 4, so a 3-byte status counts as a successful reset to zero and is kept as the session status.
It stores the new sequence and status before the check, so a rejected write still moves both. The Python
`yubikit` package now calls this Rust code for its YubiOTP session, so it behaves the same. .NET reads the
status again when the write reply is short, rejects a status under 6 bytes, and stores the sequence only
after the check passes.

```text
Previous sequence 5; write reply 05 07 04 (3 bytes)
Python, Rust   accepted as a reset to 0; the 3-byte status is stored
.NET           reads the status again; BadResponseException if it is still under 6 bytes
Previous sequence 5; write reply 05 07 (2 bytes)
Python, Rust   Rust panics slicing status[..3]; Python gets a PanicException
.NET           reads the status again; BadResponseException if it is still under 6 bytes
Previous sequence 5; status 05 07 04 09 03 00 (sequence 9)
Python, Rust   "Not updated" (ValueError in Python); stored sequence is now 9
.NET           InvalidOperationException; stored sequence stays 5
```

```python
# yubikey-manager (Python): packages/yubikit/yubikit/yubiotp.py
self._native.put_configuration(  # the Rust session writes and checks the status
    int(slot), configuration.get_config(acc_code), acc_code, cur_acc_code
)
```

```rust
// yubikey-manager (Rust): crates/yubikit/src/yubiotp.rs
let prev_prog_seq = self.prog_seq;
self.prog_seq = *status.get(3).unwrap_or(&0); // missing byte 3 reads as 0
self.status = status.clone(); // stored before the check
// ...
if self.prog_seq == 0 && prev_prog_seq > 0 {
    let version = Version::from_bytes(&status[..3]); // panics under 3 bytes
    if status.get(4).is_none_or(|&b| b & 0x1F == 0) { // missing byte 4 is accepted
```

```csharp
// Yubico.NET.SDK: src/YubiOtp/src/Backend/SmartCardBackend.cs
if (statusBytes.Length < YubiOtpConstants.StatusBytesLength)
{
    throw new BadResponseException("OTP write status is shorter than six bytes.");
}
var newProgSeq = statusBytes[3];
var expectedProgSeq = (byte)((_lastProgSeq + 1) & 0xFF);
// ...
_lastProgSeq = newProgSeq; // only after the checks pass
```

Source: [Python](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/packages/yubikit/yubikit/yubiotp.py#L700-L702), [Rust](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/yubiotp.rs#L1410-L1426), [.NET re-read](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/YubiOtp/src/Backend/SmartCardBackend.cs#L117-L125), [.NET check](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/YubiOtp/src/Backend/SmartCardBackend.cs#L220-L242).

#### OT20: a challenge over 64 bytes is truncated in Python, Rust and Android, and rejected in .NET and Swift

The HMAC-SHA1 challenge-response slot takes a challenge of up to 64 bytes, and the SDK pads a shorter
challenge to 64. Rust copies only the first 64 bytes of a longer challenge, so the caller gets an HMAC over
a different input with no error. The Python `yubikit` package calls the Rust code, over both SmartCard and
HID. Android now does the same; its comment says it uses at most 64 bytes, as the Rust crate does. .NET and
Swift reject the challenge before sending.

```text
65-byte challenge 00 01 02 … 40
Python, Rust, Android   send 00 01 … 3F; byte 40 is dropped
Swift, .NET             argument error before sending
Empty challenge: every SDK sends 64 × 00
```

```rust
// yubikey-manager (Rust): crates/yubikit/src/yubiotp.rs
let mut padded = [pad_byte; HMAC_CHALLENGE_SIZE];
let copy_len = challenge.len().min(HMAC_CHALLENGE_SIZE); // drops bytes past 64
padded[..copy_len].copy_from_slice(&challenge[..copy_len]);
```

```java
// yubikit-android: yubiotp/src/main/java/com/yubico/yubikit/yubiotp/YubiOtpSession.java
// Use at most 64 bytes, as yubikit (Rust) does, and pad with a byte different from the last.
int length = Math.min(challenge.length, HMAC_CHALLENGE_SIZE);
// ...
System.arraycopy(challenge, 0, padded, 0, length);
```

```csharp
// Yubico.NET.SDK: src/YubiOtp/src/YubiOtpSession.cs
if (challenge.Length > YubiOtpConstants.HmacChallengeSize)
{
    throw new ArgumentException(
        $"Challenge must be at most {YubiOtpConstants.HmacChallengeSize} bytes, got {challenge.Length}.",
```

Source: [Python](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/packages/yubikit/yubikit/yubiotp.py#L793-L799), [Rust SmartCard](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/yubiotp.rs#L1490-L1492), [Rust HID](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/yubiotp.rs#L1587-L1589), [Android](https://github.com/Yubico/yubikit-android/blob/606a9b0e3d6b0e684053c5502f5deb3d32622b4d/yubiotp/src/main/java/com/yubico/yubikit/yubiotp/YubiOtpSession.java#L460-L466), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/YubiOtp/src/YubiOtpSession.cs#L431-L436).

#### OT16: .NET sends no access-code bytes when the current code is omitted

When the caller gives no current access code, Python, Rust, Android and Swift append six zero bytes (an
all-zero code) to the configuration. .NET sends the configuration alone. A SmartCard trace or byte-level
test fixture from one side does not match the other. Over HID every SDK pads the payload to 64 bytes with
zeros, so the HID frames are identical.

```text
Slot 1 configuration (52 bytes) over SmartCard, no current access code
Python, Rust, Android, Swift   00 01 01 00 3A <52-byte config> 00 00 00 00 00 00
.NET                           00 01 01 00 34 <52-byte config>
```

```rust
// yubikey-manager (Rust, also used by Python): crates/yubikit/src/yubiotp.rs
let mut data = config.to_vec();
match cur_acc_code {
    Some(ac) => data.extend_from_slice(ac),
    None => data.extend_from_slice(&[0u8; ACC_CODE_SIZE]),
}
```

```csharp
// Yubico.NET.SDK: src/YubiOtp/src/YubiOtpSession.cs
if (currentAccessCode.IsEmpty)
{
    return data.ToArray(); // no access-code bytes
}
```

Source: [Rust](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/yubiotp.rs#L1445-L1449), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/YubiOtp/src/YubiOtpSession.cs#L651-L654).

#### OT16: Android zero-pads a short current access code and overflows on a long one

A slot protected by an access code needs the current 6-byte code appended to every write. Android checks the
length of a new access code, but not the current one: a short current code is padded with zeros, so the key
receives a different code than the caller passed. A long one fails with a buffer error. .NET requires
exactly 6 bytes, or none.

```text
Current access code 01 02 03 (3 bytes)
Android    appends 01 02 03 00 00 00
.NET       ArgumentException: must be exactly 6 bytes
Current access code 01 02 03 04 05 06 07 (7 bytes)
Android    BufferOverflowException
.NET       ArgumentException: must be exactly 6 bytes
```

```java
// yubikit-android: yubiotp/src/main/java/com/yubico/yubikit/yubiotp/YubiOtpSession.java
ByteBuffer.allocate(config.length + ACC_CODE_SIZE)
    .put(config)
    .put(curAccCode == null ? new byte[ACC_CODE_SIZE] : curAccCode) // length not checked
    .array());
```

```csharp
// Yubico.NET.SDK: src/YubiOtp/src/YubiOtpSession.cs
if (!currentAccessCode.IsEmpty && currentAccessCode.Length != YubiOtpConstants.AccessCodeSize)
{
    throw new ArgumentException(
        $"Access code must be exactly {YubiOtpConstants.AccessCodeSize} bytes, got {currentAccessCode.Length}.",
```

Source: [Android](https://github.com/Yubico/yubikit-android/blob/606a9b0e3d6b0e684053c5502f5deb3d32622b4d/yubiotp/src/main/java/com/yubico/yubikit/yubiotp/YubiOtpSession.java#L479-L482), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/YubiOtp/src/YubiOtpSession.cs#L667-L670).

#### OT19: the siblings never use the `urn:epc:` and `urn:nfc:` NDEF prefixes

An NDEF URI record replaces a known URI prefix with a one-byte code from the NFC Forum list. The siblings
take the first prefix in list order that matches, case-sensitively. `urn:` (code `13`) comes before the
longer `urn:epc:*` and `urn:nfc:` entries, so those codes are never chosen. .NET picks the longest prefix,
ignoring case. Both payloads decode to the same URI.

```text
NDEF URI urn:nfc:sn:123 (56-byte payload; zero padding not shown)
Python, Rust, Android, Swift   0B 55 13 6E 66 63 3A 73 6E 3A 31 32 33   (13 = "urn:", then "nfc:sn:123")
.NET                           07 55 23 73 6E 3A 31 32 33               (23 = "urn:nfc:", then "sn:123")
```

```rust
// yubikey-manager (Rust, also used by Python): crates/yubikit/src/yubiotp.rs
let (id_code, remainder) = NDEF_URL_PREFIXES
    .iter()
    .enumerate()
    .find_map(|(i, prefix)| uri.strip_prefix(prefix).map(|rest| ((i + 1) as u8, rest))) // first match wins
    .unwrap_or((0, uri));
```

```csharp
// Yubico.NET.SDK: src/YubiOtp/src/YubiOtpSession.cs
for (int i = 1; i < NdefUriPrefixes.Length; i++)
{
    var prefix = NdefUriPrefixes[i];
    if (uri.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && prefix.Length > bestPrefixLength)
```

Source: [Rust](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/yubiotp.rs#L650-L654), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/YubiOtp/src/YubiOtpSession.cs#L554-L557).

### YubiHSM Auth

Delivered in [#794][hsm]. Android and Swift have no YubiHSM Auth session, so those columns are omitted.

| ID | Kind | Behavior | .NET | Python | Rust | Reason |
| --- | --- | --- | --- | --- | --- | --- |
| [HS3](#hs3-and-hs6-rust-accepts-an-empty-list-label-and-keeps-the-calculate-reply-unzeroed) | Stricter | LIST: label and record length | Record 4–67 bytes (label 1–64), else error | → same | ≥ 3 bytes; no upper bound | Fail instead of slicing |
| HS7 | Stricter | `SessionKeys.Parse` width | Exactly 48 bytes | ≥ 48 bytes | ≥ 48 bytes | Parses the trimmed 48-byte region |
| HS1 | Lenient | LIST: unknown algorithm ID | Kept as a raw value | Rejected | Rejected | Unknown IDs stay visible |
| [HS2](#hs2-an-unknown-touch-policy-byte-reads-as-touch-required-in-python-and-rust) | Lenient | LIST: touch policy byte | `bool?`: 0 false, 1 true, other null | Coerced to `bool` | Coerced to `bool` | Keeps unknown values |
| [HS6](#hs3-and-hs6-rust-accepts-an-empty-list-label-and-keeps-the-calculate-reply-unzeroed) | Lifecycle | CALCULATE reply buffer after parsing | Whole reply cleared | Not cleared (Rust); keys returned as immutable `bytes` | Not cleared; keys zeroized on drop | Clear everything the SDK owns |
| HS11 | Lifecycle | Reset | RESET, then reselect and re-authenticate | RESET only | RESET only | Keep the session usable after reset |
| HS8 | API only | GET PUBLIC KEY result | Raw bytes after a P-256 point check | → same | Typed key; also accepts 64-byte raw | A valid point is not provenance |
| HS4 | Aligned | CALCULATE reply shorter than 48 bytes | Rejected | ✓ same | ✓ same | Same as Python and Rust |
| HS5 | Aligned | CALCULATE reply longer than 48 bytes | First 48 bytes used | ✓ same | ✓ same | Suffix not interpreted |
| HS9 | Aligned | Asymmetric CALCULATE: empty card cryptogram | Required; sent even if empty | ✓ same | ✓ same | Send every supplied input, as Python and Rust do |
| HS10 | Aligned | Symmetric CALCULATE: optional card cryptogram | Null omitted; empty sent | ✓ same | ✓ same | Absent and empty stay distinct, like Python and Rust |
| HS12 | Aligned | GET CHALLENGE errors | General APDU error | ✓ same | ✓ same | No inferred retry policy |

#### HS2: an unknown touch-policy byte reads as "touch required" in Python and Rust

Each LIST record carries a touch-policy byte, 0 (no touch) or 1 (touch required). Rust coerces any other
value to `true`, and the Python `yubikit` package receives that `bool` from the Rust session, so an
application shows "touch required" for a value the SDK does not know. .NET reports it as `null`.

```text
LIST record 72 07 26 02 6B 65 79 31 08 (AES-128, touch byte 02, label "key1", 8 retries)
Python, Rust   touch_required = true
.NET           TouchRequired = null
```

```rust
// yubikey-manager (Rust, also used by Python): crates/yubikit/src/hsmauth.rs
let touch_required = value[1] != 0;
```

```csharp
// Yubico.NET.SDK: src/YubiHsm/src/HsmAuthSession.cs
bool? touchRequired = touchByte switch
{
    0x00 => false,
    0x01 => true,
    _ => null
};
```

Source: [Rust](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/hsmauth.rs#L495), [Python binding](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit-pyo3/src/py_hsmauth.rs#L22-L25), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/YubiHsm/src/HsmAuthSession.cs#L266-L272).

#### HS3 and HS6: Rust accepts an empty LIST label and keeps the CALCULATE reply unzeroed

A LIST record is algorithm, touch byte, label and retry counter, and labels are 1 to 64 bytes. Rust accepts
any record of 3 bytes or more, so a record with no label becomes a credential with an empty label, and a
label over 64 bytes is accepted. Python calls this code, so it does the same. Separately, Rust zeroizes the
`SessionKeys` arrays on drop, but the CALCULATE reply `Vec` that held the same 48 key bytes is dropped
without zeroing. The Python bindings then copy the keys into immutable `bytes`.

```text
LIST record 72 03 26 00 08 (AES-128, no touch, no label, 8 retries)
Rust, Python   credential with label ""
.NET           BadResponseException (record must be 4-67 bytes)
```

```rust
// yubikey-manager (Rust): crates/yubikit/src/hsmauth.rs
if value.len() < 3 { // no upper bound; 3 bytes gives an empty label
// ...
let label_bytes = &value[2..value.len() - 1];
// ...
let response = self.calculate_session_keys_inner(/* ... */)?;
SessionKeys::parse(&response) // `response` is a plain Vec<u8>, dropped without zeroize
```

```csharp
// Yubico.NET.SDK: src/YubiHsm/src/HsmAuthSession.cs
if (value.Length is < (MinLabelLength + 3) or > (MaxLabelLength + 3))
    throw new BadResponseException("LIST returned a credential record with an invalid label length.");
// ...
response.Clear(); // in a finally block after SessionKeys.Parse
```

Source: [Rust LIST](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/hsmauth.rs#L487-L497), [Rust CALCULATE](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/hsmauth.rs#L874-L881), [Python binding](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit-pyo3/src/py_hsmauth.rs#L297-L314), [.NET LIST](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/YubiHsm/src/HsmAuthSession.cs#L262-L263), [.NET CALCULATE](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/YubiHsm/src/HsmAuthSession.cs#L981-L984).

### PIV

Delivered in [#795][piv].

| ID | Kind | Behavior | .NET | Python | Rust | Android | Swift | Reason |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| PV8 | Wire | ADMIN DATA timestamp (tag `83`) | Trimmed little-endian Unix seconds | Not interpreted | Not interpreted | n/a | n/a | Reads and writes what the v1 .NET SDK wrote; no byte-order detection |
| [PV14](#pv14-and-pv19-rusts-pivman_set_mgm_key-keeps-the-legacy-salt-and-continues-past-an-unreadable-printed) | Wire | Legacy salt on management-key rotation | Cleared | Kept | Kept | n/a | n/a | The derived key is invalid after rotation |
| PV15 | Wire | PIN change with a legacy derived key | Re-derives with a fresh salt | Raw `change_pin` | Raw `change_pin` | n/a | n/a | Follows the ykman 5 (Python) pivman workflow |
| PV2 | Stricter | Statuses read as "no Bio" at reset | `6A88`, `6D00` | Any error | Any error | ✓ same | n/a | Only a not-supported status means no Bio |
| PV3 | Stricter | Malformed or duplicate Bio metadata at reset | Stops reset | Ignored | Ignored | Last duplicate wins | n/a (not read at reset) | A malformed answer must not hide a configured Bio key |
| PV4 | Stricter | Trailing bytes in a private-operation response | Rejected | Ignored | Ignored | ✓ same | not checked | A different shape is not success |
| PV5 | Stricter | Sign, decrypt and ECDH result shape | Checked against the requested key: RSA width, Ed25519 64 bytes, ECDSA DER, ECDH width | Sign and ECDH raw; RSA decrypt unpadded | Raw | Raw | Sign and ECDH raw; RSA decrypt checks a supported width, unpads unless raw | Do not report malformed success |
| [PV7](#pv7-android-masks-piv-object-ids-to-24-bits-so-two-ids-reach-the-same-object) | Stricter | Raw object ID width | Up to 3 bytes; else rejected before I/O | Any `u32` | Any `u32` | 3 bytes (1 for discovery); high bits masked | Writes need 3 bytes; 1-byte discovery read allowed | No aliasing on the wire |
| [PV10](#pv10-and-pv11-certinfo-values-other-than-0-and-1-and-the-size-of-a-decompressed-certificate) | Stricter | CertInfo other than 0 or 1 | Rejected | ✓ same | ✓ same | Any nonzero is compressed | Anything but 1 is plain DER | Do not guess at an unknown mode |
| [PV11](#pv10-and-pv11-certinfo-values-other-than-0-and-1-and-the-size-of-a-decompressed-certificate) | Stricter | Decompressed certificate size | Capped at 64 KiB | Unbounded | Unbounded | Capped at 65,535 bytes (Net iD: at its header length) | Unbounded | .NET policy, not a card limit |
| PV16 | Stricter | Stored and derived key both present on PIN change | Refused before any change | No coordination | No coordination | n/a | n/a | Ambiguous recovery state |
| PV17 | Stricter | Retry-limit change with a legacy salt | Refused before any change | Raw call | Raw call | n/a | n/a | Resetting PIN/PUK would orphan the derived key |
| [PV19](#pv14-and-pv19-rusts-pivman_set_mgm_key-keeps-the-legacy-salt-and-continues-past-an-unreadable-printed) | Stricter | ADMIN or PRINTED read errors before writing | Stops before any write | → same | Missing → empty; other errors stop before any write, except unreadable PRINTED when un-storing (logged; continues) | n/a | n/a | Never rewrite what could not be read |
| [PV1](#pv1-swifts-piv-reset-blocks-pin-and-puk-without-checking-bio) | Lifecycle | Bio check before reset blocks PIN and PUK | Refuses if Bio is configured | ✓ same | ✓ same | ✓ same | No check | Avoid spending retries on a Bio-configured key |
| PV6 | API only | CHUID, CCC and Key History objects | Fixed SP 800-73-4 models plus raw access | General CHUID parser; CHUID and CCC generators; no Key History | General CHUID parser and generator; CLI builds CCC; Key History constant only | Constants only | Constants only | Fixed provisioning models, not a general parser |
| PV12 | API only | PIN-only (pivman) metadata | Opt-in `*WithMetadataAsync`; raw methods stay raw | → same | `piv_util`: pivman read helpers and `pivman_set_mgm_key` only | n/a | n/a | Coordination is explicit |
| PV18 | API only | Storage choice when rotating the management key | Explicit `ManagementKeyStorage`; no default | `store_on_device=False` | `bool` argument | n/a | n/a | Require stated intent |
| PV20 | API only | Partial-write reporting | Names the failed phase and confirmed writes; no rollback or retry | → same | No report; doc says metadata writes can fail after the key change | n/a | n/a | No atomic card transaction exists |
| PV9 | Aligned | Net iD zlib certificates | Accepted | ✓ same | ✓ same | ✓ same | ✓ same |  |
| PV13 | Aligned | Unrelated ADMIN and PRINTED fields on rewrite | Kept byte for byte | Kept | Kept | n/a | n/a | Keep fields the SDK does not model |

In PV12–PV20 the Python column is `yubikit/pivman.py`, which calls the Rust `piv_util` helpers.

#### PV7: Android masks PIV object IDs to 24 bits, so two IDs reach the same object

`ObjectId.getBytes` keeps only the low three bytes of the `int`. An application that passes a wider ID
reads or overwrites the object with the masked ID, without an error. .NET rejects IDs over 3 bytes before
any I/O. Swift requires a 3-byte `Data` ID. Rust sends every byte of its `u32` ID, and so does Python,
which now calls the Rust session.

```text
GET DATA / PUT DATA object-ID TLV       0x5FC105 (9A certificate)   0x015FC105
Android                                 5C 03 5F C1 05              5C 03 5F C1 05
Python, Rust                            5C 03 5F C1 05              5C 04 01 5F C1 05
.NET                                    5C 03 5F C1 05              ArgumentOutOfRangeException, nothing sent
```

```java
// yubikit-android: piv/src/main/java/com/yubico/yubikit/piv/ObjectId.java
return new byte[] {
  (byte) ((objectId >> 16) & 0xff), (byte) ((objectId >> 8) & 0xff), (byte) (objectId & 0xff)
}; // bits above 24 are dropped
```

```csharp
// Yubico.NET.SDK: src/Piv/src/DataObjects/DataObjectProtocol.cs
ArgumentOutOfRangeException.ThrowIfNegative(objectId);
ArgumentOutOfRangeException.ThrowIfGreaterThan(objectId, 0xFFFFFF);
```

Source: [yubikit-android](https://github.com/Yubico/yubikit-android/blob/606a9b0e3d6b0e684053c5502f5deb3d32622b4d/piv/src/main/java/com/yubico/yubikit/piv/ObjectId.java#L61-L69), [yubikey-manager (Rust)](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/piv.rs#L2241-L2256), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/Piv/src/DataObjects/DataObjectProtocol.cs#L123-L126).

#### PV10 and PV11: CertInfo values other than 0 and 1, and the size of a decompressed certificate

CertInfo (tag `71` in a PIV certificate object) says whether the certificate is compressed: `00` plain,
`01` compressed. For any other value, Android decompresses, Swift parses the bytes as plain DER, and
Python, Rust and .NET refuse. Python, Rust and Swift do not limit how large a decompressed certificate
can grow; Swift checks the Net iD length field only after inflating everything. Android stops gzip output
at 65,535 bytes and Net iD output at the length in its header. .NET stops at 64 KiB.

```text
Certificate object with CertInfo 71 01 02
Android                     decompresses the certificate
Swift                       parses the stored bytes as DER
Python, Rust, .NET          not-supported error, no certificate
Compressed certificate whose gzip stream inflates to 1 MiB
Python, Rust, Swift         inflated in full before any further check
Android                     IOException once the output passes 65,535 bytes
.NET                        InvalidDataException once the output passes 64 KiB
```

```java
// yubikit-android: piv/src/main/java/com/yubico/yubikit/piv/PivSession.java
boolean isCompressed = certInfo != null && certInfo.length > 0 && certInfo[0] != 0;
// piv/src/main/java/com/yubico/yubikit/piv/GzipUtils.java
if (byteArrayOutputStream.size() + bytesRead > CompressionUtils.MAX_DECOMPRESSED_LENGTH) { // 0xFFFF
  throw new IOException(
      "Decompressed data exceeds " + CompressionUtils.MAX_DECOMPRESSED_LENGTH + " bytes");
}
```

```rust
// yubikey-manager (Rust): crates/yubikit/src/piv.rs
let mut decoder = GzDecoder::new(cert_data);
let mut decompressed = Vec::new();
decoder
    .read_to_end(&mut decompressed) // no output limit
```

```swift
// yubikit-swift: YubiKit/YubiKit/PIV/PIVSession.swift
if let certificateInfo = subRecords.recordWithTag(tagCertificateInfo)?.value,
    !certificateInfo.isEmpty,
    certificateInfo.bytes[0] == 1
{
    // ... decompress
}
return X509Cert(der: certificateData) // any other value is used as DER
```

```csharp
// Yubico.NET.SDK: src/Piv/src/Certificates/CertificateProtocol.cs
if (mode is not (CompressedCertificate or UncompressedCertificate))
    throw new NotSupportedException($"Unsupported PIV certificate compression mode 0x{mode:X2}. ...");
// ... inflate loop
if (read > DecompressedCertificateLimit - output.Length) // 64 * 1024
    throw new InvalidDataException("The decompressed certificate exceeds the SDK's 64 KiB safety limit.");
```

Source: [yubikit-android](https://github.com/Yubico/yubikit-android/blob/606a9b0e3d6b0e684053c5502f5deb3d32622b4d/piv/src/main/java/com/yubico/yubikit/piv/PivSession.java#L1107-L1114), [yubikit-android](https://github.com/Yubico/yubikit-android/blob/606a9b0e3d6b0e684053c5502f5deb3d32622b4d/piv/src/main/java/com/yubico/yubikit/piv/GzipUtils.java#L69-L75), [yubikit-android](https://github.com/Yubico/yubikit-android/blob/606a9b0e3d6b0e684053c5502f5deb3d32622b4d/piv/src/main/java/com/yubico/yubikit/piv/ZlibUtils.java#L107-L120), [yubikey-manager (Rust)](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/piv.rs#L1328-L1361), [yubikey-manager (Rust)](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/piv.rs#L2274-L2298), [yubikit-swift](https://github.com/Yubico/yubikit-swift/blob/03fe66d15b6e863e87a44c7a263b7bffedda9d79/YubiKit/YubiKit/PIV/PIVSession.swift#L618-L629), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/Piv/src/Certificates/CertificateProtocol.cs#L78-L115).

#### PV14 and PV19: Rust's `pivman_set_mgm_key` keeps the legacy salt and continues past an unreadable PRINTED

The pivman helpers are now in the Rust crate (`piv_util`), and Python's `pivman_set_mgm_key` calls them.
A missing ADMIN DATA or PRINTED object counts as empty, and any other read error stops the call before
any write, with one exception: when the call moves away from a stored key and PRINTED (the PIN-protected
object that holds the stored key) cannot be read, Rust logs the error and continues. It changes the
management key and clears the stored-key flag in ADMIN DATA, and PRINTED keeps the old key. Rotation edits
only the flags, so the old PIN-derivation salt (tag `82`) stays, and a tool that sees the salt derives a
key that no longer matches. .NET clears the salt, and stops before any write when a read fails (other
than "not found").

```text
Key derived from the PIN: ADMIN = 80 { 81 01 00, 82 10 <salt> }; rotate, do not store
Python, Rust   SET MANAGEMENT KEY; ADMIN not written, so the salt stays
.NET           SET MANAGEMENT KEY; PUT ADMIN 80 { 81 01 00 }
Key stored: ADMIN = 80 { 81 01 02 }; reading PRINTED answers 6982; rotate, do not store
Python, Rust   SET MANAGEMENT KEY; PUT ADMIN with empty data; PRINTED still holds the old key
.NET           InvalidOperationException "PIV read PRINTED failed. Acknowledged persistent writes: none. ..."; nothing written
```

```rust
// yubikey-manager (Rust): crates/yubikit/src/piv_util.rs
let mut prot = if store_on_device || was_stored {
    match get_pivman_protected_data(session) {
        Ok(data) => Some(data),
        Err(e) if !store_on_device => {
            log::debug!("Cannot read old protected pivman data: {e}");
            None // continue without PRINTED
        }
        Err(e) => return Err(e),
    }
// ...
session.set_management_key(&management_key, touch)?;
// ... only TAG_PIVMAN_FLAGS is replaced; the salt entry stays
if pivman != original_pivman {
    put_pivman_data(session, &pivman)?;
}
```

```csharp
// Yubico.NET.SDK: src/Piv/src/PivSession.cs
using var admin = await ReadPinOnlyMetadataAsync(DataObject.AdminData, "read ADMIN DATA", cancellationToken)
    .ConfigureAwait(false); // throws; no write has happened yet
// ... PRINTED is read too, before SET MANAGEMENT KEY
// PrepareRotationAdminEdit:
if (hadSalt)
    admin.SetSalt(default);
```

Source: [yubikey-manager (Rust)](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/piv_util.rs#L76-L98), [yubikey-manager (Rust)](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/piv_util.rs#L167-L236), [yubikey-manager (Python)](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/packages/yubikit/yubikit/pivman.py#L119-L144), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/Piv/src/PivSession.cs#L962-L973), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/Piv/src/PivSession.cs#L1261-L1283).

#### PV1: Swift's PIV reset blocks PIN and PUK without checking Bio

To reset PIV, an SDK first uses up the PIN and PUK retries. Python, Rust, Android and .NET read the Bio
metadata first and refuse when biometrics are configured. Swift goes straight to blocking, so on a
Bio-configured key the PIN and PUK end up blocked whatever the device then does with RESET.

```text
PIV reset on a key whose Bio metadata reports "configured"
.NET, Python, Rust, Android   refuse before any VERIFY; PIN and PUK keep their retries
Swift                         blocks PIN, blocks PUK, sends RESET
```

```swift
// yubikit-swift: YubiKit/YubiKit/PIV/PIVSession.swift
public func reset() async throws(PIVSessionError) {
    logger.debug("Preparing PIV reset")
    try await blockPin() // no Bio metadata read before this
    try await blockPuk()
```

```csharp
// Yubico.NET.SDK: src/Piv/src/PivSession.cs
var bio = await BioProtocol.ReadResetPreflightAsync(_backend, cancellationToken).ConfigureAwait(false);
if (bio is { IsConfigured: true })
    throw new InvalidOperationException("PIV reset is unavailable while biometrics are configured. ...");
```

Source: [yubikit-swift](https://github.com/Yubico/yubikit-swift/blob/03fe66d15b6e863e87a44c7a263b7bffedda9d79/YubiKit/YubiKit/PIV/PIVSession.swift#L814-L817), [yubikey-manager (Rust)](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/piv.rs#L1574-L1584), [yubikit-android](https://github.com/Yubico/yubikit-android/blob/606a9b0e3d6b0e684053c5502f5deb3d32622b4d/piv/src/main/java/com/yubico/yubikit/piv/PivSession.java#L331-L342), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/Piv/src/PivSession.cs#L196-L198).

### OpenPGP

Delivered in [#796][pgp]. Swift has no OpenPGP, so that column is omitted.

| ID | Kind | Behavior | .NET | Python | Rust | Android | Reason |
| --- | --- | --- | --- | --- | --- | --- | --- |
| [PG2](#pg2-bit-7-of-the-c4-max-length-bytes-is-read-as-part-of-the-length) | Wire | C4 length-byte format bit (bit 7) | Masked off; exposed as block-2 flags | Used as length | Used as length | Used as length | Bit 7 is a format flag |
| [PG5](#pg5-a-wrong-pin-on-pre-40-firmware-answers-63cx) | Wire | Wrong PIN on pre-4.0 VERIFY | Retries from the `63Cx` nibble; original status kept | Any `63xx` → C4 lookup | Any `63xx` → C4 lookup | No handling | Do not substitute a failed lookup |
| PG3 | Stricter | PIN block format 2 | Credential commands refused | Sent anyway | Sent anyway | Sent anyway | SDK encodes only UTF-8 and KDF output |
| [PG4](#pg4-and-pg11-pin-width-checks-and-an-unknown-signature-pin-policy-byte) | Stricter | PIN and Reset Code width | Checks processed (post-KDF) bytes | → same | Raw input, only without KDF | No check | Width applies to what the card receives |
| [PG6](#pg6-errors-while-blocking-pins-at-reset-are-ignored-so-terminate-follows-an-unconfirmed-block) | Stricter | Errors while blocking PINs at reset | Stops on unrelated errors; confirms the block from the status or C4 | → same | Every error ignored, including transport errors | Ignored | Do not TERMINATE an unconfirmed block |
| PG10 | Stricter | Key deletion on NEO | Refused | ✓ same | ✓ same | Imports over it | No hidden key import |
| PG15 | Stricter | Malformed known RSA attributes | Fails unless exactly 5 bytes | Fails | Fails if short; extra ignored | ← same | Only unknowns are tolerated |
| PG1 | Lenient | Writing KDF data (F9) | Raw write; no capability check; caller reads back | Capability check, then raw write | ← same | ← same | No helper that realigns PINs with the KDF |
| [PG11](#pg4-and-pg11-pin-width-checks-and-an-unknown-signature-pin-policy-byte) | Lenient | Unknown signature PIN-policy byte | Kept as an unnamed value | Always via `get_pin_status()`; Once in the parsed application data | Always | Once (any nonzero) | Keep what the card reports |
| [PG12](#pg12-pg13-and-pg14-an-unknown-algorithm-attribute-value-stops-session-start) | Lenient | Unknown algorithm ID | Kept | Session start fails | Session start fails | Session start fails | New algorithms must not break session start |
| [PG13](#pg12-pg13-and-pg14-an-unknown-algorithm-attribute-value-stops-session-start) | Lenient | Unknown RSA import format | Kept | Session start fails | Session start fails | Session start fails | Same as PG12 |
| [PG14](#pg12-pg13-and-pg14-an-unknown-algorithm-attribute-value-stops-session-start) | Lenient | Unknown EC curve OID | Kept (OID shape checked) | ✓ same | ✓ same | Session start fails | Same as PG12 |
| PG8 | Lifecycle | Session after reset | Reselects, refreshes state and SCP; ends if that fails | No reinitialization | No reinitialization | No reinitialization | Cached state and SCP would be stale |
| PG7 | Aligned | TERMINATE and ACTIVATE status | Checked | ✓ same | ✓ same | ✓ same |  |
| PG9 | Aligned | Reset version gate | Applet 1.0.6; NEO uses the applet version when known | 1.0.6 on applet version | 1.0.6 on applet version | 1.0.6 on applet version | [NEO review][pgp-neo] |
| PG16 | Aligned | Generation time | Unsigned 32-bit | ✓ same | ✓ same | Signed `int` | Same wire bytes |
| PG17 | Aligned | X25519 DECIPHER input | `A6 { 7F49 { 86 point } }` | ✓ same | ✓ same | ✓ same |  |
| PG18 | Aligned | ATT control reference template | `B6 03 84 01 81` | ✓ same | ✓ same | ✓ same |  |

Typed writes do not forward the unknown values in PG11–PG14.

#### PG2: bit 7 of the C4 max-length bytes is read as part of the length

In the PW status bytes (DO `C4`), bit 7 of the User and Admin max-length bytes is the
PIN-block-format-2 flag; bits 0–6 are the length. Python, Rust and Android use the whole byte, so a card
that sets the flag reports a maximum of 128 or more. Python and Rust (without KDF) then accept PINs up to
that length locally. .NET masks the bit and reports it as a separate flag.

```text
C4 = 01 FF 7F FF 03 00 03 (format-2 flag set for User and Admin)
                          max User   max Reset   max Admin   format 2
Python, Rust, Android     255        127         255         not reported
.NET                      127        127         127         User and Admin
```

```rust
// yubikey-manager (Rust): crates/yubikit/src/openpgp.rs
// Python's get_pin_status() returns these values; its own PwStatus.parse does the same
pin_policy_user: PinPolicy::from_u8(encoded[0]),
max_len_user: encoded[1],  // flag bit included
max_len_reset: encoded[2],
max_len_admin: encoded[3], // flag bit included
```

```csharp
// Yubico.NET.SDK: src/OpenPgp/src/PwStatus.cs
MaxLenUser = encoded[1] & 0x7F,
MaxLenReset = encoded[2],
MaxLenAdmin = encoded[3] & 0x7F,
UserUsesPinBlock2 = (encoded[1] & 0x80) != 0,
AdminUsesPinBlock2 = (encoded[3] & 0x80) != 0,
```

Source: [yubikey-manager (Rust)](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/openpgp.rs#L913-L926), [yubikey-manager (Python)](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/packages/yubikit/yubikit/openpgp.py#L1004-L1007), [yubikit-android](https://github.com/Yubico/yubikit-android/blob/606a9b0e3d6b0e684053c5502f5deb3d32622b4d/openpgp/src/main/java/com/yubico/yubikit/openpgp/PwStatus.java#L88-L98), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/OpenPgp/src/PwStatus.cs#L117-L121).

#### PG6: errors while blocking PINs at reset are ignored, so TERMINATE follows an unconfirmed block

OpenPGP reset sends wrong PINs until the User and Admin PINs are blocked, then TERMINATE and ACTIVATE.
Android ignores every APDU error in that loop. Rust ignores every error, including transport errors, and
Python now calls the Rust reset. They send TERMINATE without checking that the PINs are blocked, so a
failure shows up as a TERMINATE error instead of the original one. .NET accepts only wrong-PIN or blocked
statuses, and otherwise reads C4 to confirm zero retries before it sends TERMINATE.

```text
Reset; User PIN has 3 retries; the second VERIFY answers 6A80
Android          error ignored, loop continues, TERMINATE sent
Python, Rust     same; a connection error is ignored too
.NET             ApduException 6A80; no TERMINATE
```

```java
// yubikit-android: openpgp/src/main/java/com/yubico/yubikit/openpgp/OpenPgpSession.java
try {
  protocol.sendAndReceive(new Apdu(0, INS_VERIFY, 0, pw.getValue(), INVALID_PIN));
} catch (ApduException e) {
  // Ignore
}
```

```rust
// yubikey-manager (Rust): crates/yubikit/src/openpgp.rs
for _ in 0..attempts {
    let _ = self
        .protocol
        .send_apdu(0, INS_VERIFY, 0, pw as u8, INVALID_PIN); // any error dropped
}
```

```csharp
// Yubico.NET.SDK: src/OpenPgp/src/OpenPgpSession.Reset.cs
if (response.SW is SWConstants.AuthenticationMethodBlocked or unchecked((short)0x63C0))
    return;
if (response.IsOK() || ((response.SW & 0xFFF0) != 0x63C0 && response.SW != SWConstants.SecurityStatusNotSatisfied))
    throw ApduException.FromResponse(response, command, "Blocking OpenPGP PIN for reset failed");
// ... after the loop: read C4, require 0 retries left
```

Source: [yubikit-android](https://github.com/Yubico/yubikit-android/blob/606a9b0e3d6b0e684053c5502f5deb3d32622b4d/openpgp/src/main/java/com/yubico/yubikit/openpgp/OpenPgpSession.java#L486-L502), [yubikey-manager (Rust)](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/openpgp.rs#L2121-L2141), [yubikey-manager (Python)](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/packages/yubikit/yubikit/openpgp.py#L1034-L1039), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/OpenPgp/src/OpenPgpSession.Reset.cs#L84-L98).

#### PG12, PG13 and PG14: an unknown algorithm attribute value stops session start

The session reads the algorithm attributes of every key slot (`C1`–`C3`, and `DA` when present) at
start. Python, Rust and Android raise on an algorithm ID or RSA import format they do not model, and
Android also raises on a curve OID it does not model. Python fails twice over: in the Rust session it
calls, and in its own parser of the same data. The session cannot be opened, even for operations that do
not touch that slot. .NET keeps unknown values as unnamed attributes.

```text
Attributes reported in C1                         .NET   Python   Rust   Android
1B ... (algorithm ID no SDK models)               kept   fails    fails  fails
01 08 00 00 11 04 (RSA 2048, import format 4)     kept   fails    fails  fails
16 2B 65 71 (EdDSA, Ed448 OID)                    kept   kept     kept   fails
```

```rust
// yubikey-manager (Rust): crates/yubikit/src/openpgp.rs
_ => Err(OpenPgpError::InvalidData(format!(
    "Unsupported algorithm ID: 0x{algorithm_id:02X}"
))),
// ... RsaAttributes::parse_data:
let import_format = RsaImportFormat::from_u8(data[4]).ok_or_else(|| {
    OpenPgpError::InvalidData(format!("Unknown RSA import format: {}", data[4]))
})?;
```

```java
// yubikit-android: openpgp/src/main/java/com/yubico/yubikit/openpgp/OpenPgpCurve.java
for (OpenPgpCurve params : OpenPgpCurve.values()) {
  // ...
}
throw new IllegalArgumentException("Not a supported curve OID");
```

```csharp
// Yubico.NET.SDK: src/OpenPgp/src/AlgorithmAttributes.cs
_ => new UnmodeledAttributes(algorithmId, encoded),
// RsaAttributes.ParseData:
var importFormat = (RsaImportFormat)data[4];
// EcAttributes.ParseData, unknown OID:
return new UnmodeledAttributes(algorithmId, [(byte)algorithmId, .. data]);
```

Source: [yubikey-manager (Rust)](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/openpgp.rs#L618-L691), [yubikey-manager (Rust)](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/openpgp.rs#L1766-L1780), [yubikey-manager (Python)](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/packages/yubikit/yubikit/openpgp.py#L421-L473), [yubikey-manager (Python)](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/packages/yubikit/yubikit/openpgp.py#L955-L960), [yubikit-android](https://github.com/Yubico/yubikit-android/blob/606a9b0e3d6b0e684053c5502f5deb3d32622b4d/openpgp/src/main/java/com/yubico/yubikit/openpgp/OpenPgpCurve.java#L61-L70), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/OpenPgp/src/AlgorithmAttributes.cs#L55-L218).

#### PG4 and PG11: PIN width checks, and an unknown signature PIN-policy byte

Rust checks the PIN width only when no KDF is set; with a KDF it sends whatever the KDF produces, where
.NET checks the KDF output. Python now calls the Rust check. Android has no width check, so a short PIN
goes to the card. For the signature PIN policy (C4 byte 0: `00` Always, `01` Once), an unknown value reads
as Always in Rust and as Once in Android, so the same card reports opposite policies. Python reports
both: `get_pin_status()` takes the Rust value, and its own parser of the application data reads Once.
.NET keeps the raw value.

```text
                  C4 byte 0 = 02                                     VERIFY User PIN "12345" (5 bytes, no KDF)
.NET              PinPolicy 0x02 (unnamed)                           rejected locally
Python            get_pin_status(): ALWAYS; application data: ONCE   rejected locally
Rust              Always                                             rejected locally
Android           ONCE                                               sent to the card
```

```rust
// yubikey-manager (Rust): crates/yubikit/src/openpgp.rs
0x01 => Self::Once,
_ => Self::Always,
// ... process_pin:
if matches!(kdf, Kdf::None) {
    let pin_len = pin.len(); // checked only without KDF
```

```python
# yubikey-manager (Python): packages/yubikit/yubikit/openpgp.py, PwStatus.parse
try:
    policy = PIN_POLICY(encoded[0])
except ValueError:
    policy = PIN_POLICY.ONCE
```

```java
// yubikit-android: openpgp/src/main/java/com/yubico/yubikit/openpgp/OpenPgpSession.java
byte[] pinEnc = getKdf().process(pw, pin); // no width check before VERIFY
// PwStatus.java
buf.get() == 0 ? PinPolicy.ALWAYS : PinPolicy.ONCE,
```

```csharp
// Yubico.NET.SDK: src/OpenPgp/src/OpenPgpSession.Pin.cs
int minimum = credential == Pw.User ? 6 : 8;
int maximum = status.GetMaxLen(credential);
var encoded = kdf.Process(credential, input.Span);
if (encoded.Length >= minimum && encoded.Length <= maximum) // checked after the KDF
// PwStatus.cs
SignaturePinPolicy = (PinPolicy)encoded[0],
```

Source: [yubikey-manager (Rust)](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/openpgp.rs#L219-L224), [yubikey-manager (Rust)](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/openpgp.rs#L1895-L1916), [yubikey-manager (Python)](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/packages/yubikit/yubikit/openpgp.py#L337-L351), [yubikey-manager (Python)](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/packages/yubikit/yubikit/openpgp.py#L1004-L1007), [yubikit-android](https://github.com/Yubico/yubikit-android/blob/606a9b0e3d6b0e684053c5502f5deb3d32622b4d/openpgp/src/main/java/com/yubico/yubikit/openpgp/OpenPgpSession.java#L347-L351), [yubikit-android](https://github.com/Yubico/yubikit-android/blob/606a9b0e3d6b0e684053c5502f5deb3d32622b4d/openpgp/src/main/java/com/yubico/yubikit/openpgp/PwStatus.java#L88-L91), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/OpenPgp/src/OpenPgpSession.Pin.cs#L373-L376), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/OpenPgp/src/PwStatus.cs#L116).

#### PG5: a wrong PIN on pre-4.0 firmware answers `63Cx`

Pre-4.0 firmware answers a wrong PIN with `63Cx`, where `x` is the retries left. Android does not
handle it, so the caller gets a generic APDU error instead of a wrong-PIN error. Rust treats any `63xx` as
a wrong PIN and reads C4 for the count, and Python now calls the Rust code; if that read fails, its error
replaces the wrong-PIN result. .NET takes the count from the nibble and keeps the original status word.

```text
VERIFY with a wrong User PIN, pre-4.0 firmware, card answers 63 C2
.NET           OpenPgpInvalidPinException, 2 retries left, SW 63C2; no extra command
Python, Rust   GET DATA C4, then InvalidPin with the C4 count (or the C4 read error)
Android        ApduException 63C2, not InvalidPinException
```

```rust
// yubikey-manager (Rust): crates/yubikit/src/openpgp.rs
Err(SmartCardError::Apdu { sw, .. })
    if sw == 0x6982 || (sw >> 8 == 0x63 && self.version < Version(4, 0, 0)) =>
{
    let attempts = self.get_pin_status()?.get_attempts(pw) as u32;
    Err(OpenPgpError::InvalidPin(attempts))
}
```

```java
// yubikit-android: openpgp/src/main/java/com/yubico/yubikit/openpgp/OpenPgpSession.java
if (e.getSw() == SW.SECURITY_CONDITION_NOT_SATISFIED) {
  // ...
} else if (e.getSw() == SW.AUTH_METHOD_BLOCKED) {
  // ...
}
throw e; // 63Cx ends up here
```

```csharp
// Yubico.NET.SDK: src/OpenPgp/src/OpenPgpSession.Pin.cs
bool legacy = _numericVersion is { IsAlphaOrBeta: false } version && version.IsLessThan(4, 0, 0);
// ...
(var sw, Ins.Verify) when legacy && SWConstants.ExtractRetryCount(sw) is { } count => count,
```

Source: [yubikey-manager (Rust)](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/openpgp.rs#L1914-L1931), [yubikit-android](https://github.com/Yubico/yubikit-android/blob/606a9b0e3d6b0e684053c5502f5deb3d32622b4d/openpgp/src/main/java/com/yubico/yubikit/openpgp/OpenPgpSession.java#L347-L363), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/OpenPgp/src/OpenPgpSession.Pin.cs#L283-L292).

## Shared SDK policy

**Sessions.** Await each operation or ceremony before starting another on the same session, or disposing
of it. .NET guards one exchange with the device at a time; it does not lock the session, the workflow or
the device. A failed SCP handshake ends the session. After a confirmed reset, a session continues only if
its refresh succeeds; see [After a reset](#after-a-reset). The full contract is in
[connection ownership](../architecture/connection-ownership-and-contention.md#protocol-exchange-overlap).

| ID | Kind | Behavior | .NET | Python | python-fido2 | Rust | Android | Swift | Reason |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| SP20 | Stricter | Replaceable KVN range | `New` or `0x01`–`0xFE` | No check | n/a | No check | No check | No check | Reserved versions cannot be selected |
| SP23 | Stricter | previewSign empty data to sign | Rejected | n/a | Sent | Sent | Sent | Sent | .NET restriction, not a draft rule |
| [SP24](#ct38-ct39-and-sp24-python-fido2-raises-on-malformed-previewsign-output) | Stricter | previewSign empty or invalid `additionalArgs` | Must be one complete CBOR map | n/a | Empty omitted | Empty sent as a byte string | ← same | ← same | Wrong-shape arguments fail early |
| SP5 | Lenient | Major-zero (`0.x`) firmware | Treated as newest: gates pass | Compares as old | n/a | Compares as old | Compares as old (except 0.0.1) | ← same | Alpha and beta firmware must not be locked out |
| SP6 | Lenient | Development placeholder 0.0.1 | No special case | Same as Rust | n/a | Patched to the qualifier version (Management) or to the override, if set | Patched to the qualifier version when overridden | ← same | SP5 covers development firmware |
| SP7 | Lenient | Non-final version qualifier | Session gates admit | Same as Rust | n/a | Device info uses the qualifier version | ← same | ← same | Prerelease firmware does not prove support |
| SP8 | Lenient | Legacy SET_MODE on unresolved `0.x` firmware | Refused | Uses legacy SET_MODE | n/a | No version gate | Refused (legacy route needs [3.0.0, 5.0.0)) | n/a | `0.x` counts as newest; legacy path is dormant |
| SP9 | Lenient | OpenPGP GET VERSION returns `6985` | Version unknown; command still reaches the card | Maps to 1.0.0 | n/a | Maps to 1.0.0 | Error | n/a | A missing version does not gate |
| SP1 | Lifecycle | Overlapping calls on one session | Overlapping exchange throws | Overlapping call raises `RuntimeError` (PyO3 borrow check) | n/a | Compiler prevents overlap (`&mut self`) | No lock | Actors plus a SmartCard command mutex | Only a per-exchange guard |
| SP4 | Lifecycle | Firmware source for version gates | Where wired, cached device info first, then applet read (PIV uses its applet version) | Applet read | n/a | Applet read | Applet read | Applet read | One device version for every applet |
| SP12 | API only | OATH Calculate result | Writable caller-owned memory | Immutable `bytes` | n/a | `Vec<u8>` | `byte[]` | `Data` | Caller can clear it |
| SP13 | API only | OTP HMAC-SHA1 result | Writable caller-owned memory | Immutable `bytes` | n/a | `Vec<u8>` | `byte[]` | `Data` | Caller can clear it |
| SP14 | API only | OpenPGP decipher result | Writable caller-owned memory | Immutable `bytes` | n/a | `Vec<u8>` | `byte[]` | n/a | Caller can clear it |
| SP15 | API only | WebAuthn PRF result fields | Writable memory; record not disposable | n/a | Frozen `bytes` | `Vec<u8>` | `byte[]` | `Data` | Caller clears what it receives |
| SP16 | API only | WebAuthn large-blob read result | Writable memory; record not disposable | n/a | Frozen `bytes` | `Vec<u8>` | `byte[]` | `Data` | Same as SP15 |
| SP17 | API only | HSM `SessionKeys` | Disposable; zeroed on dispose | Plain `bytes` | n/a | Arrays zeroized on drop | n/a | n/a | The holder owns the key bytes |
| SP19 | API only | Security Domain add vs replace | Required `KeyReplacement` on PUT KEY and GENERATE | Optional `replace_kvn=0` | n/a | Required `u8` | Required int | Required `UInt8` | Caller states intent |
| SP21 | API only | Marking of experimental previewSign and ARKG | Compiler opt-in `YKEXP001` | n/a | Draft warning in docstring | None | None | Draft warning in doc comment | The draft format must be an explicit choice |
| [SP10](#sp10-and-sp11-the-roca-guard-starts-at-426-in-android-and-swift-at-420-elsewhere) | Aligned | ROCA: PIV RSA generation refused | [4.2.0, 4.3.5) | ✓ same | n/a | ✓ same | [4.2.6, 4.3.5) | [4.2.6, 4.3.5) | Same as Python and Rust, wider than the advisory's 4.2.6–4.3.4; key imports are not affected |
| [SP11](#sp10-and-sp11-the-roca-guard-starts-at-426-in-android-and-swift-at-420-elsewhere) | Aligned | ROCA: OpenPGP RSA generation refused | [4.2.0, 4.3.5), when the version is known | ✓ same | n/a | ✓ same | [4.2.6, 4.3.5) | n/a | Same interval as PIV |
| SP18 | Aligned | HSM credential password input | UTF-8 padded to 16, longer rejected; raw exactly 16 | ✓ same; other input types raise `TypeError` | n/a | ✓ same | n/a | n/a | Same credential bytes |
| SP22 | Aligned | previewSign empty key handle | Sent as an empty byte string | n/a | Sent as given | Sent as given | Sent as given | Sent as given |  |

- SP4–SP9: required exchanges, such as CTAP GetInfo or the YubiHSM Auth SELECT, must still succeed.
  Version numbers used for transport framing and legacy format choices are separate from feature gates.
- SP12–SP17: Rust `Vec<u8>` and Android `byte[]` can be cleared too. Python `bytes` cannot be cleared in
  place. Swift `Data` can be reset, but copy-on-write copies are not cleared with it. .NET clears sensitive
  storage that it still owns.

#### SP10 and SP11: the ROCA guard starts at 4.2.6 in Android and Swift, at 4.2.0 elsewhere

ROCA is the RSA key-generation flaw in some YubiKey 4 firmware (advisory YSA-2017-01, which lists
4.2.6–4.3.4). All SDKs refuse on-device RSA generation in their range; imported keys are not affected.
Android (PIV and OpenPGP) and Swift (PIV) match the advisory, so they generate RSA keys on 4.2.0–4.2.5,
where Python, Rust and .NET refuse.

```text
Firmware        Android, Swift   Python, Rust, .NET
4.2.0 – 4.2.5   generates        refuses
4.2.6 – 4.3.4   refuses          refuses
4.3.5 and up    generates        generates
```

```java
// yubikit-android: piv/src/main/java/com/yubico/yubikit/piv/PivSession.java
return version.isLessThan(4, 2, 6) || version.isAtLeast(4, 3, 5); // same in OpenPgpSession.java
```

```swift
// yubikit-swift: YubiKit/YubiKit/PIV/PIVSessionFeature.swift
case .rsaGeneration:
    return version < Version("4.2.6")! || version >= Version("4.3.5")!
```

```rust
// yubikey-manager (Rust): crates/yubikit/src/piv.rs (openpgp.rs uses the same interval)
if version >= Version(4, 2, 0)
    && version < Version(4, 3, 5)
    && generate
    && key_type.algorithm() == Algorithm::Rsa
```

```csharp
// Yubico.NET.SDK: src/Piv/src/Features.cs
version < new FirmwareVersion(4, 2, 0) || version >= new FirmwareVersion(4, 3, 5);
// src/OpenPgp/src/OpenPgpSession.Keys.cs
// YSA-2017-01 lists 4.2.6–4.3.4; follow the conservative vendor SDK interval.
_numericVersion is { } numeric && numeric.IsAtLeast(4, 2, 0) && numeric.IsLessThan(4, 3, 5)
```

Source: [yubikit-android](https://github.com/Yubico/yubikit-android/blob/606a9b0e3d6b0e684053c5502f5deb3d32622b4d/piv/src/main/java/com/yubico/yubikit/piv/PivSession.java#L115-L121), [yubikit-android](https://github.com/Yubico/yubikit-android/blob/606a9b0e3d6b0e684053c5502f5deb3d32622b4d/openpgp/src/main/java/com/yubico/yubikit/openpgp/OpenPgpSession.java#L115-L120), [yubikit-swift](https://github.com/Yubico/yubikit-swift/blob/03fe66d15b6e863e87a44c7a263b7bffedda9d79/YubiKit/YubiKit/PIV/PIVSessionFeature.swift#L94-L95), [yubikey-manager (Rust)](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/piv.rs#L1382-L1391), [yubikey-manager (Rust)](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/yubikit/src/openpgp.rs#L2314), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/Piv/src/Features.cs#L60-L61), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/OpenPgp/src/OpenPgpSession.Keys.cs#L39-L41).

## Tools and examples

The .NET tools under `src/*/examples/` are demos. They are labelled as not suitable for production and are
not ports of `ykman`, and they do not change what the SDK sends to the device. The comparison is with the
`ykman` CLI, which is written in Rust in yubikey-manager 6, and the Swift samples; Android has no
comparable CLI.

| ID | Kind | Behavior | .NET | `ykman` (Rust) | Swift samples | Reason |
| --- | --- | --- | --- | --- | --- | --- |
| [TL8](#tl8-rusts-otp-programming-commands-send---access-code-only-as-the-new-code) | Wire | OtpTool access code on settings and programming | Passed as current and new | Settings: both; programming: new only | n/a | Matches ykman 5 (Python); a protected slot needs the current code |
| [TL3](#tl3-rust-ykman-takes-hsm-auth-enc-and-mac-keys-only-on-the-command-line) | Stricter | HsmAuthTool key and password input | Masked prompts only; no key flags | Hidden password prompt; ENC/MAC only by flag | n/a | Secrets stay off the command line |
| TL5 | Stricter | PivTool RSA padding | PKCS#1 v1.5 | PKCS#1 v1.5 by default; PSS with `--padding pss` | RSA signing not exposed | Other paddings left to the library |
| TL6 | Stricter | ManagementTool transport | SmartCard only | Tries all three | n/a | Factory-reset menu needs SmartCard |
| TL10 | Lenient | OtpTool base32 TOTP enrollment | Not offered; hex only | `--totp` takes base32 | n/a | Small demo, not a ykman clone |
| TL14 | Lifecycle | FidoTool device at reset | Keeps the chosen device and checks it is the same key (see note) | Asks to reinsert; reopens the key with the same serial and firmware version; another key fails | n/a | A GetInfo fingerprint is not unique identity |
| TL1 | API only | HsmAuthTool CALCULATE | Prints session keys, labelled demo | No command | n/a | Readable demo of the SDK call |
| TL4 | API only | PivTool sign command | Signs the message | `piv keys sign`: signs the message, or a digest with `--prehashed` | ML-DSA only | The sample signs the message, not a caller-made digest |
| TL7 | API only | ManagementTool lock code | Masked hex into a clearable buffer | Masked (`*`) hex prompt for the current code, hidden for a new one; plain `String`/`Vec<u8>` | n/a | Same lock code; clearable input |
| TL12 | API only | OpenPGP attest output | Prints fields and PEM | Writes to a file or stdout | n/a | No file handling in the demo |
| TL2 | Aligned | HsmAuthTool generated symmetric keys | Printed as hex, labelled demo | Printed with `--generate` | n/a |  |
| TL9 | Aligned | OtpTool challenge-response transport | OTP HID when available | OTP HID over USB; SmartCard over NFC, with SCP, or when OTP HID cannot open | n/a | Calculation needs OTP HID over USB |
| TL11 | Aligned | OpenPGP attest over an existing certificate | Replaces; help text says so | No prompt | n/a | Replaces without a prompt, as ykman-cli does; the help text states it |
| TL13 | Aligned | FidoTool unattended device choice | Requires `--serial` | Fails with several keys unless `--device` serial is given | n/a | Target must be explicit |

- TL14: the .NET tool keeps the device it chose. On the reset connection it checks the live serial number
  when it is known; otherwise it compares a GetInfo fingerprint and does not switch to another device. On
  macOS it rediscovers a HID device only when the entry is missing, on the same transport, and only by a
  unique serial number.

#### TL3: Rust ykman takes HSM Auth ENC and MAC keys only on the command line

When importing a symmetric YubiHSM Auth credential, ykman prompts for the credential and management
passwords with hidden input, but takes the ENC and MAC keys only as `--enc-key`/`--mac-key` hex (or
`--generate`), so key material lands in process listings and shell history. The .NET demo tool reads all
four secrets at masked prompts and rejects key flags.

```text
Import a symmetric credential with caller-supplied keys
ykman (Rust)       password prompts hidden; no key prompt: "--enc-key is required (or use --generate)."
.NET HsmAuthTool   --import-keys: masked prompts; --key-enc/--key-mac refused
```

```rust
// yubikey-manager (Rust): crates/ykman-cli/src/hsmauth.rs
let e = enc_key
    .ok_or_else(|| anyhow!("--enc-key is required (or use --generate)."))
    .and_then(|k| hex::decode(k).map_err(|_| anyhow!("ENC key must be hex-encoded.")))?;
// ... require_credential_password:
let p1 = crate::util::prompt_secret("Enter credential password")?;
```

```csharp
// Yubico.NET.SDK: src/YubiHsm/examples/HsmAuthTool/Cli/Commands/CredentialsCommand.cs
using var enc = OutputHelpers.ReadKey("Encryption key (16 bytes, hex)", 16, cancellationToken);
using var mac = OutputHelpers.ReadKey("MAC key (16 bytes, hex)", 16, cancellationToken);
```

Source: [yubikey-manager (Rust)](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/ykman-cli/src/hsmauth.rs#L531-L545), [yubikey-manager (Rust)](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/ykman-cli/src/hsmauth.rs#L348-L371), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/YubiHsm/examples/HsmAuthTool/Cli/Commands/CredentialsCommand.cs#L160-L161).

#### TL8: Rust's OTP programming commands send `--access-code` only as the new code

A YubiOTP slot can be write-protected with a 6-byte access code; a write carries the new code and the
current one. Rust ykman passes `--access-code` only as the new code in `static`, `chalresp`, `hotp` and
`yubiotp`, but as both in `settings`. So reprogramming a slot that is already protected sends no current
code. The .NET OtpTool passes it as both in every command.

```text
ykman otp --access-code 010203040506 chalresp 2 ...   (and the OtpTool equivalent)
.NET OtpTool   new = 010203040506, current = 010203040506
Rust           new = 010203040506, current = none
ykman otp --access-code 010203040506 settings 2 ...
Rust, .NET     new = 010203040506, current = 010203040506
```

```rust
// yubikey-manager (Rust): crates/ykman-cli/src/otp.rs
.put_configuration(self.slot, &self.config, acc.as_ref(), None) // programming: no current code
// ... settings:
} else {
    cur_acc // new code defaults to the current code
};
```

```csharp
// Yubico.NET.SDK: src/YubiOtp/examples/OtpTool/Commands/ChalRespCommand.cs
await session.PutConfigurationAsync(slot, config, options.DeleteAccessCode ? default : accessCode,
    accessCode, ct);
```

Source: [yubikey-manager (Rust)](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/ykman-cli/src/otp.rs#L1166-L1172), [yubikey-manager (Rust)](https://github.com/Yubico/yubikey-manager/blob/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78/crates/ykman-cli/src/otp.rs#L1472-L1487), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/YubiOtp/examples/OtpTool/Commands/ChalRespCommand.cs#L73-L74), [.NET](https://github.com/Yubico/Yubico.NET.SDK/blob/831e5fc222e52e58627f9d60d389eb130e53f092/src/YubiOtp/examples/OtpTool/Commands/SettingsCommand.cs#L69-L70).

## Status and open scope

The nine applet PRs ([#789][oath]–[#796][pgp] and [#798][wa]) were merged into `yubikit` through
[#788][base] at `0cf033db0`. The tables reflect `yubikit` at `831e5fc22`, which includes later changes such
as [#809][pr809]. This is not a release, and .NET does not claim full parity with any other SDK.

Our aim is to match the other SDKs' quality, correctness and usability by default, and to give a concrete
reason wherever .NET departs from them. The YubiKey NEO, other keys with firmware below 5.0, and
experimental features can need a case-by-case decision. Upgrading from the v1 .NET SDK should keep existing
data formats and provisioning where possible, such as the [PIV ADMIN timestamp][v1-admin], [NDEF null and
case handling][v1-ndef] and the reviewed PIV certificate formats. This is not a promise of v1 binary or
source compatibility.

Two pieces of work are deferred: access to unsigned CTAP extension outputs and the complete raw response,
and making a failed OpenPGP key change leave the existing key and cached state intact. One YubiHSM Auth
secret-handling change was dropped. Nineteen hardware checks are still open or partial; the
[audit README](documentation-audit/README.md) lists the hardware tests run so far, and none of them
exercised built-in user verification, such as a fingerprint. SCP03 commands with an empty protected data field keep
Python's padding until that is checked against the relevant SCP03 edition; do not infer an SCP11 rule from
it.

The [evidence file](sibling-sdk-differences-evidence.md) maps each row to its source lines and to the
internal decision IDs; the [review ledger][ledger] and [decision log][decisions] record each decision.

[net-pin]: https://github.com/Yubico/Yubico.NET.SDK/tree/831e5fc222e52e58627f9d60d389eb130e53f092
[net-repo]: https://github.com/Yubico/Yubico.NET.SDK
[ykman-repo]: https://github.com/Yubico/yubikey-manager
[ykman-pin]: https://github.com/Yubico/yubikey-manager/tree/09fc4b72d4d4d82f8a5d55c55fcd656d2c1b0a78
[fido2-repo]: https://github.com/Yubico/python-fido2
[fido2-pin]: https://github.com/Yubico/python-fido2/tree/9d5991d6785e20bd487c8b6c996df6ce2226642a
[android-repo]: https://github.com/Yubico/yubikit-android
[android-pin]: https://github.com/Yubico/yubikit-android/tree/606a9b0e3d6b0e684053c5502f5deb3d32622b4d
[swift-repo]: https://github.com/Yubico/yubikit-swift
[swift-pin]: https://github.com/Yubico/yubikit-swift/tree/03fe66d15b6e863e87a44c7a263b7bffedda9d79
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
[pr809]: https://github.com/Yubico/Yubico.NET.SDK/pull/809
[otp-codes]: https://github.com/Yubico/Yubico.NET.SDK/pull/793#discussion_r4649563220
[pgp-neo]: https://github.com/Yubico/Yubico.NET.SDK/pull/796#discussion_r4652106464
[wa-review]: https://github.com/Yubico/Yubico.NET.SDK/pull/798#issuecomment-7066886361
[ledger]: documentation-audit/pass-2-review-ledger.md
[decisions]: documentation-audit/pass-2-review-decisions.md
[v1-admin]: https://github.com/Yubico/Yubico.NET.SDK/blob/731225e0f1747f9d54e621409e24017d14503ba5/Yubico.YubiKey/src/Yubico/YubiKey/Piv/Objects/AdminData.cs
[v1-ndef]: https://github.com/Yubico/Yubico.NET.SDK/blob/731225e0f1747f9d54e621409e24017d14503ba5/Yubico.YubiKey/src/Yubico/YubiKey/Otp/NdefConfig.cs
