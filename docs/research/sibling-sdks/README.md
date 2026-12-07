# What we found in the other YubiKey SDKs

**Status:** research record, checked in December 2026 at the commits listed in
[Compared versions](../sibling-sdk-differences.md#compared-versions).

While building the .NET SDK, we compared its applets with the matching implementations in yubikey-manager
(Python and Rust), python-fido2, yubikit-android and yubikit-swift, where they exist. These pages list what
we noticed in your SDK. Each finding is a candidate for a closer look, not a verdict.

These pages summarize [the full comparison](../sibling-sdk-differences.md). Each finding points to
its supporting details there, by a link or by its row ID, such as `OA7`.

## Pick your SDK

| SDK | Page |
| --- | --- |
| yubikit-swift | [swift.md](swift.md) |
| yubikit-android | [android.md](android.md) |
| yubikey-manager 6 (Rust crate, `ykman` CLI, Python bindings) | [rust.md](rust.md) |
| python-fido2 | [python.md](python.md) |
| yubikey-manager 6 compared with 5.9.2 and python-fido2 | [ykman-6-vs-python.md](ykman-6-vs-python.md) |
| Where the .NET SDK differs from one or more of the others | [dotnet.md](dotnet.md) |

## Most likely to affect users

| SDK | What happens | Impact |
| --- | --- | --- |
| Swift | A HOTP counter of 1 reaches the YubiKey as 16,777,216 on Apple CPUs. [Details](swift.md#swift-writes-the-hotp-starting-counter-in-host-byte-order) | Wrong bytes |
| Swift | PIV reset blocks the PIN and PUK without checking for biometrics, so on a key with biometrics configured, both end up blocked. [Details](swift.md#piv-reset-blocks-the-pin-and-puk-even-when-biometrics-are-configured) | User locked out |
| Android | A large-blob array with a valid hash over malformed CBOR, or with an entry whose `origSize` is 2³¹ or more, reads as empty as a whole. The next `putBlob` replaces it with an array holding only its own entry. [Details](android.md#a-malformed-large-blob-array-is-overwritten) | Data loss |
| Android | On firmware 3.0 to below 5.0, the legacy SET_MODE auto-eject timeout is written big-endian, so 300 arrives as 11,265. [Details](android.md#the-set_mode-auto-eject-timeout-is-big-endian) | Wrong bytes |
| Android, Swift | When an `otpauth` URI has different issuers in its label and query, Android and Swift name the credential with the label issuer; .NET, yubikey-manager 5.9.2, and the yubikey-manager 6 CLI and Python bindings use the query issuer. [Details](android.md#the-same-otpauth-uri-gives-a-different-credential-name) | Wrong bytes |
| Rust | A requested large-blob write that reaches authentication without a PIN/UV token panics under PIN protocol 2, the fallback when no protocol was chosen. [Details](rust.md#a-large-blob-write-without-a-token-panics-under-pin-protocol-2) | Crash |
| Rust, Android | On the YubiOTP HMAC-SHA1 challenge-response slot, a challenge over 64 bytes is cut to 64 without an error. [Details](rust.md#a-challenge-over-64-bytes-is-truncated) | Wrong result |
| Swift | clientDataJSON escapes `/`. A relying party that rebuilds it with WebAuthn Level 3 serialization and compares bytes sees a mismatch when a string, such as the origin, contains `/`. [Details](swift.md#clientdatajson-escapes-) | Spec difference |

## Shared by several SDKs

- **Large-blob read loop.** python-fido2, Rust, Android and Swift read fragments of `maxMsgSize - 64`
  bytes and stop on a shorter one. If GetInfo reports a `maxMsgSize` of 64, the fragment length is 0 and
  the loop keeps going while the device answers. Android also rejects a reply longer than it asked for, so
  only empty replies keep its loop going; in Swift a smaller `maxMsgSize` traps instead.
  [Details](../sibling-sdk-differences.md#ct34-and-ct35-large-blob-reads-and-inflation-have-no-local-bound)
- **Large-blob key for a non-discoverable credential.** On a device that advertises both the
  `largeBlobKey` extension and the `largeBlobs` option, with `residentKey: discouraged`, python-fido2,
  Rust, Android and Swift still ask for `largeBlobKey` without `rk: true` for `largeBlob: required` and
  `preferred`. A conforming CTAP 2.3 authenticator rejects that MakeCredential, so the registration can
  fail.
  [Details](../sibling-sdk-differences.md#wa12-and-wa13-the-siblings-request-largeblobkey-for-a-non-discoverable-credential)
- **Security Domain reset.** Reset sends failing authentication attempts to each key until the device
  answers with a blocking status. Rust, yubikey-manager 5.9.2, Android and Swift continue on `6A80` or
  `9000` and return normally after 65 such answers for a key, even though no blocking status arrived, so a
  caller cannot tell a completed reset from an incomplete one. Other errors still abort. None refreshes the
  session after the reset.
  [Details](../sibling-sdk-differences.md#sd1-and-sd3-security-domain-reset-can-return-without-a-key-having-blocked)
- **NDEF prefixes.** A first-match search picks `urn:` before `urn:nfc:` or any of the longer `urn:epc:`
  prefixes, so those are never used. [Details](../sibling-sdk-differences.md#ot19-the-siblings-never-use-the-urnepc-and-urnnfc-ndef-prefixes)
- **PIV results.** No other SDK checks raw sign or ECDH results against the requested key (RSA width,
  ECDSA DER structure, ECDH width) before returning them. [Details](../sibling-sdk-differences.md#piv)

## Impact labels

| Label | Meaning |
| --- | --- |
| Wrong bytes | The SDK sends or stores different bytes than the other SDKs or the protocol expect |
| Wrong result | The call succeeds but returns something other than what the caller asked for |
| Data loss, user locked out | Stored data is lost, or PINs are blocked |
| Crash | The SDK panics or traps instead of returning a result or an error |
| Operation fails | The call raises an error where another SDK, or the spec, would succeed |
| Regression | Something that worked in the previous version fails |
| Spec difference | Differs from the CTAP, WebAuthn or applet specification |
| Policy | A choice where SDKs differ; not wrong in itself |
| Hardening | Missing limits, checks or zeroing |

## Going deeper

The [full comparison](../sibling-sdk-differences.md) has 209 rows across the applet, shared-policy, and
tools and examples tables, and its [evidence file](../sibling-sdk-differences-evidence.md) links each row
to the source lines behind it. Both are long; an agent can read them for you. Ask it about a row ID, such
as `OA7`, or about an applet.
