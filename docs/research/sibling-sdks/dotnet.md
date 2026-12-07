# The .NET SDK: where it differs from yours

**Status:** research record. It summarizes [the full comparison](../sibling-sdk-differences.md), checked at
the .NET SDK `yubikit` branch, commit `831e5fc22` (2026-12-01).

This page lists selected differences where the .NET SDK behaves differently from one or more of the
sibling SDKs: Python (yubikey-manager 5.9.2 and python-fido2), Rust (yubikey-manager 6), Android and Swift.
Read it when something works in your SDK and not in .NET, or the other way round, or when the same device
shows different bytes or results in the two. Each row links to the relevant table or worked example in the
full comparison. Swift has no OpenPGP, and Android and Swift have no YubiHSM Auth, so rows for those applets
name only the SDKs that have them.

## Different wire bytes or interpretations

| What | .NET | Other SDKs | Details |
| --- | --- | --- | --- |
| New FIDO PIN with non-ASCII characters | NFC-normalized, as CTAP 2.1 §6.5.1 asks; Swift does the same. Needs .NET globalization support, and rejects a non-ASCII new PIN in invariant mode | Python, Rust and Android send the bytes as supplied. When NFC changes the PIN's bytes, a PIN set in one SDK can be refused in another | [CT1](../sibling-sdk-differences.md#ct1-and-ct5-a-pin-with-a-decomposed-character-reaches-the-device-as-different-bytes-per-sdk) |
| clientDataJSON escaping | WebAuthn Level 3 CCDToString: escapes only `"`, `\` and U+0000 to U+001F | Python escapes non-ASCII, Rust escapes nothing, Swift also escapes `/`; Android takes the JSON, or its hash, from the app | [WA22](../sibling-sdk-differences.md#wa22-and-wa23-swift-writes-https-in-clientdatajson) |
| clientDataJSON `crossOrigin` and `topOrigin` | `crossOrigin` always; `topOrigin` when set | Python writes its `cross_origin` value and Rust writes `crossOrigin: false`; neither writes `topOrigin`. Swift writes `crossOrigin` always and no `topOrigin`; Android takes the JSON, or its hash, from the app | [WA23](../sibling-sdk-differences.md#wa22-and-wa23-swift-writes-https-in-clientdatajson) |
| Silent credential probe misses when built-in UV is already needed and there is no token | Rechecks with real UV+UP assertions over the eligible list | A silent `up: false` probe; a miss is final | [WA4](../sibling-sdk-differences.md#webauthn) |
| Exclude list under tokenless built-in UV | Sends the whole list in the one MakeCredential, when the list fits | Probe, and send only the matched ID | [WA6](../sibling-sdk-differences.md#webauthn) |
| PRF input after a silent probe miss | Re-probes with a configured PIN, only if every eligible candidate has PRF input | The miss is final | [WA3](../sibling-sdk-differences.md#webauthn) |
| `largeBlob: preferred` for a credential that ends up non-discoverable | Does not request the key; reports `supported: false` | Python and Android request `largeBlobKey` anyway; Rust when the extension is advertised; Swift when the extension and the option are | [WA13](../sibling-sdk-differences.md#wa12-and-wa13-the-siblings-request-largeblobkey-for-a-non-discoverable-credential) |
| setMinPINLength with every parameter omitted | Sends an empty parameter map | Rust, Android and Swift leave the map out; Python always sends `forceChangePin` | [CT31](../sibling-sdk-differences.md#ct29-and-ct31-setminpinlength-sends-different-maps-for-the-same-call) |
| Prototype bio enrollment command (`0x40`) | Only on explicit opt-in, with the prototype request layout | Chosen automatically, with the standard layout | [CT23](../sibling-sdk-differences.md#ctap2) |
| NFC restriction set to false | Sent as `17 01 00`; Android does the same | Rust, Python and Swift leave tag `17` out | [MG2](../sibling-sdk-differences.md#mg2-net-and-android-send-an-nfc-restriction-of-false-rust-python-and-swift-leave-it-out) |
| OTP slot write over SmartCard without a current access code | No access-code bytes | Six zero bytes appended; HID bytes match | [OT16](../sibling-sdk-differences.md#ot16-net-sends-no-access-code-bytes-when-the-current-code-is-omitted) |
| Management version probe in a YubiOTP session | Every SmartCard connection without cached device info, USB included | Python, Android and Swift probe over NFC only; Rust never | [OT10](../sibling-sdk-differences.md#yubiotp) |
| NDEF URI prefix | Longest match, case-insensitive | First match, case-sensitive. For `urn:nfc:sn:123`, the bytes differ but both decode to the same URI | [OT19](../sibling-sdk-differences.md#ot19-the-siblings-never-use-the-urnepc-and-urnnfc-ndef-prefixes) |
| PIV ADMIN DATA timestamp (tag `83`) | Trimmed little-endian Unix seconds, as the v1 .NET SDK wrote it | Python parses 4-byte big-endian and cannot write it back; Rust does not interpret it | [PV8](../sibling-sdk-differences.md#piv) |
| OpenPGP C4 User and Admin maximum-length bytes | Bit 7 masked off and reported as the PIN-block-format-2 flag | Python, Rust and Android read bit 7 as part of the length, so when the card sets it the maximum reads as 128 or more | [PG2](../sibling-sdk-differences.md#pg2-bit-7-of-the-c4-max-length-bytes-is-read-as-part-of-the-length) |
| OpenPGP VERIFY with a wrong PIN on known firmware below 4.0 (not alpha or beta) | Retries taken from `63Cx`; no extra command | Python and Rust read C4 for the count; Android does not handle it | [PG5](../sibling-sdk-differences.md#pg5-a-wrong-pin-on-pre-40-firmware-answers-63cx) |

## Requests and results .NET handles more strictly

| What | .NET | Other SDKs | Details |
| --- | --- | --- | --- |
| PRF | Raises the UV preference to Required when evaluation applies; returns no PRF output when the authData UV flag is clear | Ordinary UV policy; PRF output decrypted even when the UV flag is clear | [WA1, WA2](../sibling-sdk-differences.md#webauthn) |
| Several assertions for a nonempty allow list | Rejected, because CTAP selects one credential for a nonempty list | All read | [WA10](../sibling-sdk-differences.md#webauthn) |
| `largeBlob: required` with `residentKey: discouraged` | NotSupported before any device traffic | When their support check passes, request `largeBlobKey` without `rk: true` (see note) | [WA12](../sibling-sdk-differences.md#wa12-and-wa13-the-siblings-request-largeblobkey-for-a-non-discoverable-credential) |
| New FIDO PIN ending in NUL | Rejected; NUL is the padding byte | No trailing-NUL check | [CT4](../sibling-sdk-differences.md#ctap2) |
| Credential enumeration with an RP ID hash that is not 32 bytes | Rejected before I/O | No RP ID hash width check | [CT21](../sibling-sdk-differences.md#ctap2) |
| `newMinPinLength` below 4 or above 63 | Rejected before I/O | No local range check | [CT32](../sibling-sdk-differences.md#ctap2) |
| Firmware gate for enabling NFC restriction | 5.7 or later, checked before sending; alpha and beta (`0.x`) firmware passes | The libraries gate at 5.0; the Python CLI adds its own 5.7 and NFC checks | [MG1](../sibling-sdk-differences.md#management) |
| Security Domain GENERATE key ID | Only SCP11 key IDs `0x11`, `0x13`, `0x15` | Any key ID | [SD6](../sibling-sdk-differences.md#security-domain) |
| Security Domain key version to replace | `New`, or `0x01` to `0xFE` | No check | [SP20](../sibling-sdk-differences.md#shared-sdk-policy) |
| OTP scan-map write | Exactly 45 bytes, firmware 3.0 or later | Python and Rust send raw bytes with no gate | [OT1](../sibling-sdk-differences.md#yubiotp) |
| Null NDEF content | Rejected | Python, Rust and Android use a default URI; Swift has a default URL argument | [OT17](../sibling-sdk-differences.md#yubiotp) |
| OATH digits on a direct PUT | 6 to 8, checked at PUT as well as at URI parsing | Checked at URI parsing only, or not at all | [OA5](../sibling-sdk-differences.md#oath) |
| PIV pivman states that are ambiguous | The metadata-aware helpers refuse before any change: a PIN change when a stored and a derived key are both present, and a retry-limit change when a legacy salt is present | Python's ykman helpers proceed; Rust makes raw calls without coordinating the metadata | [PV16, PV17](../sibling-sdk-differences.md#piv) |
| OpenPGP PIN block format 2 | Credential commands refused | Python, Rust and Android send them anyway | [PG3](../sibling-sdk-differences.md#openpgp) |
| previewSign with empty data to sign | Rejected (a .NET restriction, not a draft rule) | Sent | [SP23](../sibling-sdk-differences.md#shared-sdk-policy) |

WA12: Rust's support check looks only at the `largeBlobKey` extension. Python, Android and Swift also
require the `largeBlobs` option.

## Local .NET limits

These limits are set by .NET; none comes from CTAP or the applet specifications. Depending on the row,
they apply to a device-reported count or size, or to a caller's input. Values above them fail or are
skipped in .NET, as each row says, and may work in your SDK. .NET also respects the large-blob array size
that the device advertises; that bound comes from the device, not from .NET.

| What | .NET limit | Details |
| --- | --- | --- |
| Assertion count reported by the device | Fails above 1,024 | [WA11](../sibling-sdk-differences.md#wa11-the-device-reported-assertion-count-is-not-bounded-and-swift-traps-below-1) |
| Total in the first credential-management inventory reply | Must be 1 to 65,535 | [CT20](../sibling-sdk-differences.md#ct20-rust-reserves-memory-for-whatever-total-the-device-reports) |
| Large-blob array read | 16 MiB and 32,768 fragments including the terminator | [CT34](../sibling-sdk-differences.md#ct34-and-ct35-large-blob-reads-and-inflation-have-no-local-bound) |
| Large-blob array write | 16 MiB and the capacity derived from the fragment size | [CT33](../sibling-sdk-differences.md#ctap2) |
| Large-blob entry after decompression | An entry whose declared original size is over 1 MiB is skipped; other entries inflate to at most one byte past their declared size | [CT35](../sibling-sdk-differences.md#ct34-and-ct35-large-blob-reads-and-inflation-have-no-local-bound) |
| Decompressed PIV certificate | 64 KiB. Android also caps it: gzip output at 65,535 bytes, and Net iD output at the length in its header | [PV11](../sibling-sdk-differences.md#pv10-and-pv11-certinfo-values-other-than-0-and-1-and-the-size-of-a-decompressed-certificate) |
| Auto-eject and challenge-response timeouts | 3,600 s and 60 s | [MG7](../sibling-sdk-differences.md#management) |

## Malformed device replies

For the replies below, .NET rejects the response or withholds the affected value. Depending on the field
and the SDK, the other SDKs may accept it, substitute a default, drop or truncate data, or reject it too.
If a device works in your SDK and .NET reports a bad response, check these rows: GetInfo fields (CT14,
CT15, CT17), the credential-management total (CT20), FIPS tag widths (MG8), Security Domain listings (SD4,
SD5), OTP write status (OT6), YubiHSM Auth LIST records (HS3), and PIV sign, decrypt and ECDH results
(PV5). See the [CTAP2](../sibling-sdk-differences.md#ctap2),
[Management](../sibling-sdk-differences.md#management),
[Security Domain](../sibling-sdk-differences.md#security-domain),
[YubiOTP](../sibling-sdk-differences.md#yubiotp),
[YubiHSM Auth](../sibling-sdk-differences.md#yubihsm-auth) and [PIV](../sibling-sdk-differences.md#piv)
tables.

## Unknown values and extra reply bytes

| What | .NET | Other SDKs | Details |
| --- | --- | --- | --- |
| Unknown GetInfo keys | Kept in the raw data | Dropped | [CT16](../sibling-sdk-differences.md#ctap2) |
| Unnamed form-factor value | Kept, with the full raw byte | Reported as unknown | [MG11](../sibling-sdk-differences.md#management) |
| OpenPGP unknown algorithm ID or RSA import format | Kept; the session starts | Python, Rust and Android fail at session start | [PG12, PG13](../sibling-sdk-differences.md#pg12-pg13-and-pg14-an-unknown-algorithm-attribute-value-stops-session-start) |
| OpenPGP unknown signature PIN-policy byte | Kept as an unnamed value | Python and Android map it to Once; Rust maps it to Always | [PG11](../sibling-sdk-differences.md#pg4-and-pg11-pin-width-checks-and-an-unknown-signature-pin-policy-byte) |
| YubiHSM Auth unknown algorithm ID in LIST | Kept as a raw value | Python and Rust reject it | [HS1](../sibling-sdk-differences.md#yubihsm-auth) |
| YubiHSM Auth LIST touch-policy byte other than 0 or 1 | Reported as `null` | Python and Rust read it as "touch required" | [HS2](../sibling-sdk-differences.md#hs2-an-unknown-touch-policy-byte-reads-as-touch-required-in-rust-and-python) |
| OTP serial or challenge-response reply longer than expected over SmartCard | Accepted; the expected prefix is kept | Must be the exact length | [OT8](../sibling-sdk-differences.md#yubiotp) |

## Firmware version gates

For feature gates, .NET treats alpha and beta firmware (`0.x`) as the newest version, so the gates pass;
required device exchanges must still succeed. The other SDKs generally compare `0.x` as old, but Android's
OTP slot configurations accept major zero. .NET does not special-case the development placeholder 0.0.1.
Python and Rust Management read the qualifier version instead; Rust refuses to open the session if it still
reports 0.0.1. Outside Management, yubikey-manager 5.9.2 and 6 use a global override version when one is set.
Android and Swift patch 0.0.1 to the qualifier version when overridden.
[Details: SP5 and SP6](../sibling-sdk-differences.md#shared-sdk-policy),
[Android OTP: OT14](../sibling-sdk-differences.md#yubiotp) and
[override and Rust refusal: SP6](../sibling-sdk-differences.md#not-documented-and-not-clearly-a-fix)

## Large-blob and extension failures

- **Large-blob read failure.** .NET returns a result without a blob. When the storage read fails, Python
  propagates the error; when no key is returned, it omits the output.
  [Details: WA18](../sibling-sdk-differences.md#webauthn) and
  [Python with no key](../sibling-sdk-differences.md#fixes-a-problem-in-the-predecessor)
- **Large-blob write failure.** .NET attempts the write only when it requested a key and the device
  returned a 32-byte key. It then reports `written: false` when the write fails with a `CtapException` or
  an `InvalidOperationException`, omits the output on a `CborContentException`, and lets other failures
  propagate. `false` does not prove that storage is unchanged. Rust also reports `written: false`, except
  that a tokenless write panics under PIN protocol 2; Python propagates the error; Android omits the
  output; Swift fails the ceremony. When no key is returned, Python, Rust and Swift leave the output out.
  Details: [WA19 table and notes](../sibling-sdk-differences.md#webauthn) and
  [worked example](../sibling-sdk-differences.md#wa15-wa17-and-wa19-swift-fails-the-whole-ceremony-when-a-large-blob-write-fails)
- **Optional registration output fails to decode.** .NET omits that output and the ceremony succeeds, as
  Rust does. Python and Swift fail the ceremony after the credential was created.
  [Details: WA21](../sibling-sdk-differences.md#webauthn)

## Where .NET departs from a specification

**Large-blob write allow list.** .NET requires a nonempty allow list but accepts several entries, and
writes with the selected assertion's key. Android and Swift require exactly one entry, as WebAuthn Level 3
§10.1.5 specifies. Python and Rust accept several entries, and an empty list too.
[Details: WA15 in the WebAuthn table](../sibling-sdk-differences.md#webauthn) and
[worked example](../sibling-sdk-differences.md#wa15-wa17-and-wa19-swift-fails-the-whole-ceremony-when-a-large-blob-write-fails)

## Not implemented in .NET

**Tokenless large-blob write.** .NET does not implement the CTAP 2.2 tokenless route, so a pinless flow
that a device accepts through Python or Android cannot write through .NET. .NET reads the large-blob array
before it checks for a token, but only when it requested a key and the device returned a 32-byte key.
Without a token it then does not write and reports `written: false`. A failed read follows the write-error
rules above, so it does not always give `written: false`.
Details: [WA17 and WA19 table and notes](../sibling-sdk-differences.md#webauthn) and
[WA17 worked example](../sibling-sdk-differences.md#wa14-and-wa17-rust-checks-large-blob-support-from-the-extension-alone-and-panics-on-a-tokenless-write)

## After a reset

After a reset that the device confirms, the .NET session reselects the applet and restores its state, so
the same session keeps working. This applies to OATH, Management (the combined reset), Security Domain,
OpenPGP and YubiHSM Auth. If any step fails, the session ends. For OATH, Python and Android also keep the
session working, Rust ends it and Swift requires the caller to discard it. For the other resets, none of
the other SDKs that support the applet refreshes its session. See
[After a reset](../sibling-sdk-differences.md#after-a-reset).

Security Domain reset also differs in two ways. When a key reference fails, .NET tries the remaining
references and then throws with every outcome; the others stop at the first unexpected status
([SD2](../sibling-sdk-differences.md#security-domain)). When a key answers all 65 attempts without a
blocking status, .NET throws. The others return normally if every answer was a status they retry on, such
as `6A80` or `9000`; an unexpected status still aborts
([SD1 and SD3](../sibling-sdk-differences.md#sd1-and-sd3-security-domain-reset-can-return-without-a-key-having-blocked)).
