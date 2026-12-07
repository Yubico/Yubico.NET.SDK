# What we found in the other YubiKey SDKs

**Status:** research record, checked in December 2026 at the commits listed in
[Compared versions](../sibling-sdk-differences.md#compared-versions).

While building the .NET SDK, we compared each applet with yubikey-manager (Python and Rust),
python-fido2, yubikit-android and yubikit-swift. These pages list what we noticed in your SDK. Each finding
is a candidate for a closer look, not a verdict.

These pages summarize [the full comparison](../sibling-sdk-differences.md). Each finding links to its
worked example there, with the bytes and the source lines in each SDK.

## Pick your SDK

| SDK | Page |
| --- | --- |
| yubikit-swift | [swift.md](swift.md) |
| yubikit-android | [android.md](android.md) |
| yubikey-manager 6 (Rust crate, `ykman` CLI, Python bindings) | [rust.md](rust.md) |
| python-fido2 | [python.md](python.md) |
| yubikey-manager 6 compared with 5.9.2 | [ykman-6-vs-python.md](ykman-6-vs-python.md) |
| Where the .NET SDK differs from one or more of the others | [dotnet.md](dotnet.md) |

## Most likely to affect users

| SDK | What happens | Impact |
| --- | --- | --- |
| Swift | A HOTP counter of 1 reaches the YubiKey as 16,777,216 on Apple CPUs. [Details](swift.md#hotp-credentials-start-at-the-wrong-counter) | Wrong bytes |
| Swift | PIV reset blocks the PIN and PUK without checking for biometrics, so on a key with biometrics configured, both end up blocked. [Details](swift.md#piv-reset-blocks-the-pin-and-puk-on-a-yubikey-bio) | User locked out |
| Android | A large-blob array with a valid hash over malformed CBOR, or with an entry whose `origSize` is 2³¹ or more, reads as empty as a whole. The next `putBlob` replaces it with an array holding only its own entry. [Details](android.md#a-malformed-large-blob-array-is-overwritten) | Data loss |
| Android | On firmware 3.0 to below 5.0, the legacy SET_MODE auto-eject timeout is written big-endian, so 300 arrives as 11,265. [Details](android.md#the-set_mode-auto-eject-timeout-is-big-endian) | Wrong bytes |
| Android, Swift | When an `otpauth` URI has different issuers in its label and query, the OATH credential gets a different name than in the other SDKs. [Details](android.md#the-same-otpauth-uri-gives-a-different-credential-name) | Wrong bytes |
| Rust | When an assertion returns a large-blob key but no PIN/UV token was obtained, the large-blob write panics under PIN protocol 2, the fallback when no protocol was chosen. [Details](rust.md#a-large-blob-write-without-a-token-panics) | Crash |
| Rust, Android | A challenge-response challenge over 64 bytes is cut to 64 without an error. [Details](rust.md#a-challenge-over-64-bytes-is-truncated) | Wrong result |
| Swift | clientDataJSON escapes `/`, so a relying party that rebuilds it and compares bytes sees a mismatch. [Details](swift.md#clientdatajson-escapes-) | Spec difference |

## Shared by several SDKs

- **Large-blob read loop.** python-fido2, Rust, Android and Swift read fragments of `maxMsgSize - 64`
  bytes and stop on a shorter one. If GetInfo reports a `maxMsgSize` of 64, the fragment length is 0 and
  the loop keeps going while the device answers. Android stops at the advertised array size, so only empty
  replies keep its loop going; in Swift a smaller `maxMsgSize` traps instead.
  [Details](../sibling-sdk-differences.md#ct34-and-ct35-large-blob-reads-and-inflation-have-no-local-bound)
- **Large-blob key for a non-discoverable credential.** On a device that advertises large-blob support,
  with `residentKey: discouraged`, python-fido2, Rust, Android and Swift still ask for `largeBlobKey` for
  `largeBlob: required` and `preferred`. A conforming CTAP 2.3 authenticator rejects that MakeCredential,
  so the registration can fail.
  [Details](../sibling-sdk-differences.md#wa12-and-wa13-the-siblings-request-largeblobkey-for-a-non-discoverable-credential)
- **Security Domain reset.** Reset sends failing authentication attempts to each key until the device
  answers with a blocking status. Rust, yubikey-manager 5.9.2, Android and Swift continue on `6A80` or
  `9000` and return normally after 65 such answers for a key, even though no blocking status arrived, so a
  caller cannot tell a completed reset from an incomplete one. Other errors still abort. None refreshes the
  session after the reset.
  [Details](../sibling-sdk-differences.md#sd1-and-sd3-security-domain-reset-can-return-without-a-key-having-blocked)
- **NDEF prefixes.** A first-match search puts `urn:` before `urn:epc:` and `urn:nfc:`, so those longer
  prefixes are never used. [Details](../sibling-sdk-differences.md#ot19-the-siblings-never-use-the-urnepc-and-urnnfc-ndef-prefixes)
- **PIV results.** No other SDK checks raw sign or ECDH results against the requested key (RSA width,
  ECDSA DER structure, ECDH width) before returning them. [Details](../sibling-sdk-differences.md#piv)

## Impact labels

| Label | Meaning |
| --- | --- |
| Wrong bytes | The SDK sends or stores different bytes than the other SDKs or the protocol expect |
| Wrong result | The call succeeds but returns something other than what the caller asked for |
| Data loss, user locked out | Stored data is lost, or PINs are blocked |
| Crash | A panic or trap on unexpected device or caller input |
| Operation fails | The call raises an error where another SDK, or the spec, would succeed |
| Regression | Something that worked in the previous version fails |
| Spec difference | Differs from the CTAP, WebAuthn or applet specification |
| Policy | A choice where SDKs differ; not wrong in itself |
| Hardening | Missing limits, checks or zeroing |

## Going deeper

The [full comparison](../sibling-sdk-differences.md) has a table for every applet (209 rows), and its
[evidence file](../sibling-sdk-differences-evidence.md) links each row to the source lines behind it. Both
are long; an agent can read them for you. Ask it about a row ID, such as `OA7`, or about an applet.
