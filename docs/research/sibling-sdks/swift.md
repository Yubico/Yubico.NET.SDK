# yubikit-swift: what we found

**Status:** research record. It summarizes [the full comparison](../sibling-sdk-differences.md), checked at
yubikit-swift `03fe66d15b6` (2026-11-20). If this page and the full comparison disagree, the full comparison
is correct.

These came up while comparing yubikit-swift with the .NET SDK and the other YubiKey SDKs. Each is a
candidate for a closer look, not a verdict. They are ordered by how likely they are to affect users. Each
finding links to a worked example with the bytes and the Swift source lines.

For what the labels mean, see [Impact labels](README.md#impact-labels).

## HOTP credentials start at the wrong counter

**Impact:** wrong bytes

YKOATH carries the starting HOTP counter as a 4-byte big-endian integer in tag `7A` of the PUT command.
Swift copies the integer's in-memory bytes, which are in host byte order. On Apple CPUs a counter of 1
reaches the YubiKey as 16,777,216, and the device generates codes from that counter. Swift also sends the
tag for a counter of 0, which the other SDKs leave out.

```text
PUT, HOTP credential, counter = 1
.NET, Rust, Python, Android         7A 04 00 00 00 01
Swift on Apple CPUs                 7A 04 01 00 00 00
```

**Possible fix:** write the counter big-endian, and leave the tag out for a counter of 0.

[Details: OA7](../sibling-sdk-differences.md#oa7-swift-writes-the-hotp-counter-in-host-byte-order)

## PIV reset blocks the PIN and PUK on a YubiKey Bio

**Impact:** user locked out

To reset PIV, an SDK first uses up the PIN and PUK retries. Rust, Python, Android and .NET read the Bio
metadata first and refuse when biometrics are configured. Swift goes straight to blocking, so on a
Bio-configured key the PIN and PUK end up blocked whatever the device then does with RESET.

**Possible fix:** read the Bio metadata before blocking, and refuse when biometrics are configured, as the
other SDKs do.

[Details: PV1](../sibling-sdk-differences.md#pv1-swifts-piv-reset-blocks-pin-and-puk-without-checking-bio)

## The same otpauth URI gives a different credential name

**Impact:** wrong bytes

When an `otpauth` URI has an issuer in both the label (`issuer:account`) and the `issuer=` query parameter,
Swift and Android keep the label issuer. .NET, Python and the Rust CLI use the query issuer. The name is
what the device stores and looks credentials up by, so the same QR code creates two different credentials
depending on the SDK that added it.

```text
otpauth://totp/ACME:alice?secret=JBSWY3DPEHPK3PXP&issuer=Acme
.NET, Rust CLI, Python         name TLV  71 0A "Acme:alice"
Android, Swift                 name TLV  71 0A "ACME:alice"
```

**Possible fix:** use the query issuer when both are present, as the other SDKs do.

[Details: OA2](../sibling-sdk-differences.md#oa2-android-and-swift-take-the-issuer-from-the-label-not-the-query)

## clientDataJSON escapes `/`

**Impact:** spec difference

The authenticator signs a hash of clientDataJSON. A relying party that rebuilds the JSON from its own values
and compares bytes, instead of parsing the JSON the client returned, rejects anything that is not
identical. Swift builds each string with `JSONSerialization`, which escapes `/`. The WebAuthn Level 3
serialization (CCDToString, §5.8.1.1) escapes only `"`, `\` and U+0000 to U+001F.

```text
.NET, Python, Rust   {"type":"webauthn.get","challenge":"AQIDBA","origin":"https://example.com","crossOrigin":false}
Swift                {"type":"webauthn.get","challenge":"AQIDBA","origin":"https:\/\/example.com","crossOrigin":false}
```

The doc comment also says `crossOrigin` is left out when nil, but the code always writes it.

**Possible fix:** serialize the strings as CCDToString does.

[Details: WA22 and WA23](../sibling-sdk-differences.md#wa22-and-wa23-swift-writes-https-in-clientdatajson)

## A failed large-blob write loses the assertion

**Impact:** spec difference

After an assertion returns a large-blob key, Swift throws if it has no PIN/UV token or the storage write
fails. The caller loses an assertion the authenticator already signed and counted. WebAuthn Level 3
§10.1.5 says to report `written: false` instead.

**Possible fix:** return the assertion with `written: false`.

Swift also follows the WebAuthn Level 3 rule that a write needs an allow list of exactly one entry; that is
not a finding.

[Details: WA15, WA17 and WA19](../sibling-sdk-differences.md#wa15-wa17-and-wa19-swift-fails-the-whole-ceremony-when-a-large-blob-write-fails)

## Unexpected device or caller input traps

**Impact:** crash

Several integer conversions and index operations trap instead of throwing:

- `UInt16(...)` on `DeviceConfig` capability masks wider than 16 bits
  ([MG5](../sibling-sdk-differences.md#mg5-and-mg7-a-capability-mask-wider-than-16-bits))
- `UInt8(statusRaw)` on a fingerprint feedback code above 255 in bio enrollment (an unlisted code within
  range becomes `.other`)
  ([CT24](../sibling-sdk-differences.md#ct24-python-raises-and-swift-traps-on-an-unlisted-fingerprint-feedback-code))
- `UInt64(originalSize)` on a negative large-blob size
  ([CT35](../sibling-sdk-differences.md#ct34-and-ct35-large-blob-reads-and-inflation-have-no-local-bound))
- `tlvs[i + 1]` on an odd number of TLVs in the Security Domain CA-identifier listing
  ([SD5](../sibling-sdk-differences.md#sd5-an-odd-number-of-tlvs-in-the-ca-identifier-listing))
- `1..<total` on a device-reported assertion count below 1
  ([WA11](../sibling-sdk-differences.md#wa11-the-device-reported-assertion-count-is-not-bounded-and-swift-traps-below-1))

**Possible fix:** check the value first and throw an error.

## The current PIN is normalized before hashing

**Impact:** wrong bytes

Swift NFC-normalizes the current PIN before hashing it. .NET, Python, Rust and Android hash it as supplied.
A PIN that a non-normalizing client set, and whose bytes change under NFC, then hashes differently from the
PIN on the key.

[Details: CT5](../sibling-sdk-differences.md#ct1-and-ct5-a-pin-with-a-decomposed-character-reaches-the-device-as-different-bytes-per-sdk)

## The ROCA guard starts at firmware 4.2.6

**Impact:** policy

All SDKs refuse on-device RSA key generation on firmware affected by ROCA (advisory YSA-2017-01). Swift
(PIV) and Android (PIV and OpenPGP) follow the advisory's range, 4.2.6 to 4.3.4. For PIV, Rust, Python
and .NET refuse on 4.2.0 to 4.3.4, so on 4.2.0 to 4.2.5 Swift generates keys that the others refuse to generate.
Imported keys are not affected.

[Details: SP10](../sibling-sdk-differences.md#sp10-and-sp11-the-roca-guard-starts-at-426-in-android-and-swift-at-420-elsewhere)

## Smaller items

- **OATH reset.** RESET is sent without reselecting, so the cached salt and device ID are out of date
  afterwards. The API documents that the session must be discarded.
  [Details: OA9](../sibling-sdk-differences.md#oa9-after-reset-rust-ends-the-session-and-swift-keeps-stale-state)
- **PIV certificates.** A CertInfo byte other than 1 is read as plain DER. Decompression has no output cap;
  the Net iD length is checked afterwards.
  [Details: PV10 and PV11](../sibling-sdk-differences.md#pv10-and-pv11-certinfo-values-other-than-0-and-1-and-the-size-of-a-decompressed-certificate)

## Shared with other SDKs

The large-blob read loop, Security Domain reset, NDEF prefixes and PIV result checks also affect Swift.
See [Shared by several SDKs](README.md#shared-by-several-sdks).
