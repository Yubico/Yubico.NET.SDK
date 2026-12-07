# python-fido2: what we found

**Status:** research record. It summarizes [the full comparison](../sibling-sdk-differences.md), checked at
python-fido2 `9d5991d67` (2026-10-20).

These came up while comparing python-fido2 with the .NET SDK and the other YubiKey SDKs. Each is a
candidate for a closer look, not a verdict. We put the ones we expect to matter most first. The findings
link to supporting details in the full comparison, directly or through the shared findings list.

For yubikey-manager 5.9.2, which is compared as the predecessor of yubikey-manager 6, see
[yubikey-manager 6 compared with 5.9.2](ykman-6-vs-python.md).

For what the labels mean, see [Impact labels](README.md#impact-labels).

## A failed large-blob read or write loses the assertion

**Impact:** spec difference

When the authenticator returns a largeBlobKey and reading the large-blob array or writing the blob then
fails, the error escapes from `get_response`, so the caller loses an assertion that already succeeded.
WebAuthn Level 3 §10.1.5 says to return the assertion: without `blob` when the read fails, and with
`written: false` when the write fails.

**Possible fix:** catch the error and report it in the largeBlob output.

[Details: WA18 and WA19](../sibling-sdk-differences.md#fixes-a-problem-in-the-predecessor)

## The new PIN can be longer than CTAP allows

**Impact:** spec difference

The length check runs after the PIN is padded to a multiple of 16, so padded PINs of up to 240 bytes are
accepted. CTAP 2.1 §6.5.1 fixes the padded PIN at 64 bytes, so `newPinEnc` can be longer than a conforming
authenticator expects.

**Possible fix:** limit the new PIN to 63 UTF-8 bytes before padding, as .NET does.

[Details: CT3](../sibling-sdk-differences.md#ct3-python-and-rust-accept-a-new-pin-up-to-240-padded-bytes)

## largeBlobKey is requested for a non-discoverable credential

**Impact:** spec difference

A large-blob key is only defined for a discoverable credential, and a conforming CTAP 2.3 authenticator
rejects a MakeCredential that asks for `largeBlobKey` without `rk: true`. With `residentKey: discouraged`,
on a device that lists the `largeBlobKey` extension and the `largeBlobs` option, python-fido2 asks for the
key anyway, for `largeBlob: required` and `preferred`, so the registration can fail. Rust, Android and
Swift do the same. If the device lacks either, python-fido2 rejects `required` before sending, but still
asks for the key for `preferred`.

**Possible fix:** for `required`, fail before sending; for `preferred`, register without the key and
report `supported: false`, as .NET does.

[Details: WA12](../sibling-sdk-differences.md#wa12-and-wa13-the-siblings-request-largeblobkey-for-a-non-discoverable-credential)

## Non-ASCII characters are escaped in clientDataJSON

**Impact:** spec difference

clientDataJSON is built with `json.dumps`, which escapes non-ASCII characters as `\uXXXX`. WebAuthn Level 3
(CCDToString, §5.8.1.1) expects raw UTF-8. A relying party that rebuilds the same client data with
CCDToString and compares bytes sees a mismatch when a serialized string contains a non-ASCII character.

**Possible fix:** write non-ASCII characters as raw UTF-8, as CCDToString does.

[Details: WA22](../sibling-sdk-differences.md#not-documented-and-not-clearly-a-fix)

## A fingerprint without a name breaks the enrollment list

**Impact:** operation fails

`enumerate_enrollments` reads the template name with a plain index. CTAP 2.1 allows a fingerprint enrolled
without a friendly name, and such a template makes the call raise `KeyError`, which also breaks
`ykman fido fingerprints list` in yubikey-manager 5.9.2.

**Possible fix:** treat the name as optional.

[Details: CT26](../sibling-sdk-differences.md#fixes-a-problem-in-the-predecessor)

## An unlisted fingerprint feedback code raises

**Impact:** operation fails

`enroll_begin` and `enroll_capture_next` return the sample status as a `FEEDBACK` enum, so a status code
that is not listed raises `ValueError`. Low-level capture then fails on newer feedback codes.

**Possible fix:** return unknown codes as plain integers.

[Details: CT24](../sibling-sdk-differences.md#ct24-python-raises-and-swift-traps-on-an-unlisted-fingerprint-feedback-code)

## previewSign output is checked strictly

**Impact:** operation fails; wrong bytes for an empty `additionalArgs`

- A registration output whose inner attestation object has no credential data raises `AssertionError`.
  Under `python -O` the `assert` is skipped and the code fails later with `AttributeError`.
- A previewSign assertion output that is a nonempty map without a signature raises `KeyError`. .NET,
  Rust and Android leave the output out and return the assertion. An empty or absent output is skipped.
- An empty `additionalArgs` is dropped, where Rust, Android and Swift send an empty byte string.

[Details: CT38, CT39 and SP24](../sibling-sdk-differences.md#ct38-ct39-and-sp24-python-raises-on-malformed-previewsign-output)

## No local cap on large-blob inflation or assertion count

**Impact:** hardening

Large-blob decompression has no local cap, and `get_assertions` loops on whatever count the device reports.

[Details: CT35](../sibling-sdk-differences.md#ct34-and-ct35-large-blob-reads-and-inflation-have-no-local-bound),
[WA11](../sibling-sdk-differences.md#wa11-the-device-reported-assertion-count-is-not-bounded-and-swift-traps-below-1)

## Shared with other SDKs

The large-blob read loop also affects python-fido2. See
[Shared by several SDKs](README.md#shared-by-several-sdks).
