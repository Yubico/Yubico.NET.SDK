# yubikit-android: what we found

**Status:** research record. It summarizes [the full comparison](../sibling-sdk-differences.md), checked at
yubikit-android `606a9b0e3` (2026-11-27).

These came up while comparing yubikit-android with the .NET SDK and the other YubiKey SDKs. Each is a
candidate for a closer look, not a verdict. We put the ones we expect to matter most first. The links
point to the relevant examples or comparison tables.

For what the labels mean, see [Impact labels](README.md#impact-labels).

## A malformed large-blob array is overwritten

**Impact:** data loss

CTAP 2.1 §6.10.2 says a platform must treat a large-blob array as empty (the initial array) when its
trailing hash does not match. Android does this, and it also reads two other cases as empty: an array with
a valid hash over malformed CBOR, and an array with an entry whose `origSize` is 2³¹ or more. The next
`putBlob` then writes an array that holds only its own entry, and the other credentials' blobs are lost.

**Possible fix:** like .NET and Python, treat a short or hash-mismatched array as empty. With a valid
hash, return a decode error instead of an empty array, including when `origSize` cannot be represented.

[Details: CT36 and CT37](../sibling-sdk-differences.md#ct36-and-ct37-a-short-or-corrupt-large-blob-array-is-handled-three-ways);
for the `origSize` cutoff, [CT18](../sibling-sdk-differences.md#ct18-rust-narrows-a-64-bit-vendor-command-id)

## The SET_MODE auto-eject timeout is big-endian

**Impact:** wrong bytes, legacy SET_MODE on firmware 3.0 to below 5.0

SET_MODE is the pre-5.0 command that sets the USB mode and its timeouts in 4 bytes. Android writes the
2-byte auto-eject timeout big-endian. Rust, Python and the .NET encoder write it little-endian (Python's
source notes "This is little endian!"). Read little-endian, Android's 300 arrives as 11,265.

```text
SET_MODE data, challenge-response timeout = 15, auto-eject timeout = 300 (0x012C)
Rust, Python, .NET         <mode> 0F 2C 01
Android                    <mode> 0F 01 2C
```

**Possible fix:** write the timeout little-endian.

[Details: MG15](../sibling-sdk-differences.md#mg15-android-writes-the-legacy-set_mode-auto-eject-timeout-big-endian)

## The same otpauth URI gives a different credential name

**Impact:** wrong bytes

When an `otpauth` URI has an issuer in both the label (`issuer:account`) and the `issuer=` query parameter,
Android and Swift keep the label issuer. .NET, Python and the Rust CLI use the query issuer. The name is
what the device stores and looks credentials up by, so when the two issuers differ, the same QR code creates
two different credentials depending on the SDK that added it.

```text
otpauth://totp/ACME:alice?secret=JBSWY3DPEHPK3PXP&issuer=Acme
.NET, Rust CLI, Python         name TLV  71 0A "Acme:alice"
Android, Swift                 name TLV  71 0A "ACME:alice"
```

**Possible fix:** use the query issuer when both are present, as .NET, Python and the Rust CLI do.

[Details: OA2](../sibling-sdk-differences.md#oa2-android-and-swift-take-the-issuer-from-the-label-not-the-query)

## Two PIV object IDs can reach the same object

**Impact:** wrong bytes

`ObjectId.getBytes` writes one byte for the discovery object and otherwise keeps only the low three bytes
of the `int`. An application that passes a wider ID reads or overwrites the object with the masked ID,
without an error.

```text
Object ID           0x5FC105          0x015FC105
Android             5C 03 5F C1 05    5C 03 5F C1 05
Rust, Python        5C 03 5F C1 05    5C 04 01 5F C1 05
```

**Possible fix:** reject IDs wider than 3 bytes, as .NET does.

[Details: PV7](../sibling-sdk-differences.md#pv7-android-masks-piv-object-ids-to-24-bits-so-two-ids-reach-the-same-object)

## Capability masks and flags are narrowed silently

**Impact:** wrong bytes

The enabled-applications mask has a 2-byte wire field. For a value with bit 16 set, Android drops the high
bits without an error, so the device receives a different mask than the caller asked for. Device flag
values that do not fit their field are narrowed the same way.

```text
USB enabled mask = 0x10201, WRITE CONFIG tag 03
Android        03 02 02 01         bit 16 dropped, no error
.NET           ArgumentOutOfRangeException, nothing sent
```

**Possible fix:** throw when a value does not fit its field.

[Details: MG5](../sibling-sdk-differences.md#mg5-and-mg7-a-capability-mask-wider-than-16-bits); flags in the
[Management table](../sibling-sdk-differences.md#management)

## A short current OTP access code is padded

**Impact:** wrong bytes

A slot protected by an access code needs the current 6-byte code appended to every write. Android checks
the length of a new access code, but not the current one. A short current code is padded with zeros, so the
key receives a different code than the caller passed. A long one fails with `BufferOverflowException`.

**Possible fix:** when a current access code is supplied, require exactly 6 bytes, as for the new one.

[Details: OT16](../sibling-sdk-differences.md#ot16-android-zero-pads-a-short-current-access-code-and-overflows-on-a-long-one)

## A challenge over 64 bytes is truncated

**Impact:** wrong result

The HMAC-SHA1 challenge-response slot takes a challenge of up to 64 bytes. Android, like Rust, uses only
the first 64 bytes of a longer challenge, so the caller gets an HMAC over a different input with no error.
.NET and Swift reject the challenge before sending.

**Possible fix:** reject a challenge over 64 bytes.

[Details: OT20](../sibling-sdk-differences.md#ot20-a-challenge-over-64-bytes-is-truncated-in-rust-and-android-sent-whole-by-python-and-rejected-in-net-and-swift)

## An assertion without a credential ID can throw

**Impact:** spec difference

CTAP lets an authenticator leave out the credential ID when the allow list it received had one entry. With a
nonempty allow list, all SDKs probe it first, then send the matched descriptor, or a dummy ID when nothing
matches.
Android fills in the ID only when the caller's original allow list had one entry. When the probe narrowed a
longer list to one match and the reply omits the credential, Android throws `RuntimeException` for an
assertion the authenticator answered correctly.

```text
allow list [A, B]; the probe matches A; GetAssertion is sent with [A]; the reply omits the credential
.NET, Swift    credential ID A
Android        RuntimeException (the original list has two entries)
```

**Possible fix:** fill in the ID when the one entry sent was the descriptor the probe matched. Never fill
it in from the dummy ID sent when nothing matched.

[Details: WA9](../sibling-sdk-differences.md#wa9-an-assertion-that-omits-its-credential-id-gets-a-different-id-in-each-sdk)

## OpenPGP: unknown curves and older firmware

- **Unknown curve (operation fails).** At session start Android reads the algorithm attributes of every key slot, and an
  unknown curve OID makes session start fail, even for operations that do not touch that slot. .NET
  (after checking the OID's shape), Python and Rust keep it. Unknown algorithm IDs and RSA import formats
  fail in Android, Python and Rust.
  [Details: PG12, PG13 and PG14](../sibling-sdk-differences.md#pg12-pg13-and-pg14-an-unknown-algorithm-attribute-value-stops-session-start)
- **Wrong PIN on firmware below 4.0.** A VERIFY with a wrong PIN answers `63Cx`, where `x` is the retries left. Android does
  not handle it, so the caller gets `ApduException` instead of `InvalidPinException`.
  [Details: PG5](../sibling-sdk-differences.md#pg5-a-wrong-pin-on-pre-40-firmware-answers-63cx)
- **PIN width (hardening).** Android does not check PIN or Reset Code length locally, neither the
  minimum nor the maximum.
  [Details: PG4](../sibling-sdk-differences.md#pg4-and-pg11-pin-width-checks-and-an-unknown-signature-pin-policy-byte)

## The ROCA guard starts at firmware 4.2.6

**Impact:** policy

All SDKs refuse on-device RSA key generation on firmware affected by ROCA (advisory YSA-2017-01). Android
(PIV and OpenPGP) and Swift (PIV) follow the advisory's range, 4.2.6 to 4.3.4. Rust, Python and .NET
refuse on 4.2.0 to 4.3.4 (.NET's OpenPGP guard applies when the firmware version is known), so on 4.2.0 to 4.2.5 Android generates keys that the others refuse to generate. Imported keys are not affected.

[Details: SP10 and SP11](../sibling-sdk-differences.md#sp10-and-sp11-the-roca-guard-starts-at-426-in-android-and-swift-at-420-elsewhere)

## Smaller items

- **PIV certificates.** Android treats a certificate as compressed whenever the first CertInfo byte is
  nonzero, not only for `01`.
  [Details: PV10](../sibling-sdk-differences.md#pv10-and-pv11-certinfo-values-other-than-0-and-1-and-the-size-of-a-decompressed-certificate)

## Shared with other SDKs

The large-blob read loop, the large-blob key request for non-discoverable credentials, Security Domain
reset and NDEF prefixes affect Android as well. Android also returns raw PIV sign and ECDH results without
checking them against the requested key. See [Shared by several SDKs](README.md#shared-by-several-sdks).
