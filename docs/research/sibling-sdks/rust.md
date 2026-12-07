# yubikey-manager 6: what we found

**Status:** research record. It summarizes [the full comparison](../sibling-sdk-differences.md), checked at
yubikey-manager `09fc4b72d` (2026-11-25).

These came up while comparing the yubikey-manager 6 Rust crate (`crates/yubikit`) and `ykman` CLI
(`crates/ykman-cli`) with the .NET SDK and the other YubiKey SDKs. Each is a candidate for a closer look,
not a verdict. We put the ones we expect to matter most first. The links point to the supporting details in
the full comparison: a worked example, a table row or a summary section.

The Python bindings (`packages/yubikit/`) call the Rust crate, so the library findings here generally
apply to them too. The bindings differ where they implement behavior in Python and where they convert
results, for example into immutable `bytes`; [Python bindings](#python-bindings) lists selected
differences. CLI findings apply to `ykman`, not to the bindings. For how 6 differs from 5.9.2, see
[yubikey-manager 6 compared with 5.9.2](ykman-6-vs-python.md).

For what the labels mean, see [Impact labels](README.md#impact-labels).

## A large-blob write without a token panics under PIN protocol 2

**Impact:** crash

When a large-blob write is requested, the first assertion returns a large-blob key, the array read succeeds,
and no PIN/UV token was obtained (for example, no PIN is set and UV is discouraged), the client uses an empty
token. If the write reaches authentication, PIN protocol 2, which is also the fallback when no protocol was
chosen, panics on `shared_secret[..32]` before the write is sent. Under protocol 1 the client signs
`pinUvAuthParam` with an empty HMAC key, and the key rejects the write.

**Possible fix:** report `written: false` without sending a write command, as .NET does.

[Details: WA17](../sibling-sdk-differences.md#wa14-and-wa17-rust-checks-large-blob-support-from-the-extension-alone-and-panics-on-a-tokenless-write)

## Large-blob support is checked from the extension alone

**Impact:** crash

Large-blob support needs both the `largeBlobKey` extension and the `largeBlobs` GetInfo option. At
registration, Rust accepts `largeBlob: required` if the device advertises `largeBlobKey`, even without the
`largeBlobs` option. On such a device, if the client requests the key and the first assertion returns it,
`LargeBlobs::new` fails its own option check and the client panics at `unreachable!()`.

**Possible fix:** for `largeBlob: required`, check both the extension and the option, as the other SDKs
do, and return an error instead of `unreachable!()` when `LargeBlobs::new` fails.

[Details: WA14](../sibling-sdk-differences.md#wa14-and-wa17-rust-checks-large-blob-support-from-the-extension-alone-and-panics-on-a-tokenless-write)

## A corrupt large-blob array blocks all large blobs

**Impact:** spec difference

CTAP 2.1 §6.10.2 says a platform must treat an array whose trailing hash does not match as the initial
(empty) array. Rust's `read_blob_array` returns an error instead, and does the same for an array shorter
than 16 bytes. Because `get_blob`, `put_blob` and `delete_blob` read the array first, no large blob can be
read or stored until another client rewrites the array. Separately, `Nonce::from_slice` panics when a
stored entry's nonce is not 12 bytes, and `get_blob` and `put_blob` reach it for every entry they try.

**Possible fix:** treat a hash-mismatched array as empty, as CTAP 2.1 requires, and a short array the same
way, as .NET, Python and Android do. Check the nonce length before calling `Nonce::from_slice`.

[Details: CT36](../sibling-sdk-differences.md#ct36-and-ct37-a-short-or-corrupt-large-blob-array-is-handled-three-ways)

## Device-reported counts are trusted

**Impact:** crash

The reply to a credential-management "begin" command carries the total number of entries. Rust converts
the `i64` with `as usize` and passes it to `Vec::with_capacity`, so a negative or very large total can
cause a panic or a large allocation before the next request. The device-reported assertion count also goes
to `with_capacity`, with no bound.

```text
enumerateCredentialsBegin reply, totalCredentials = -1
Rust     -1 as usize = 18446744073709551615 on a 64-bit target; Vec::with_capacity panics (capacity overflow)
```

**Possible fix:** check the count before reserving memory.

[Details: CT20](../sibling-sdk-differences.md#ct20-rust-reserves-memory-for-whatever-total-the-device-reports),
[WA11](../sibling-sdk-differences.md#wa11-the-device-reported-assertion-count-is-not-bounded-and-swift-traps-below-1)

## A challenge over 64 bytes is truncated

**Impact:** wrong result

The HMAC-SHA1 challenge-response slot takes a challenge of up to 64 bytes. Rust copies only the first 64
bytes of a longer challenge, over both SmartCard and HID, so the caller gets an HMAC over a different input
with no error. Android does the same. .NET and Swift reject the challenge before sending.

**Possible fix:** reject a challenge over 64 bytes.

[Details: OT20](../sibling-sdk-differences.md#ot20-a-challenge-over-64-bytes-is-truncated-in-rust-and-android-sent-whole-by-python-and-rejected-in-net-and-swift)

## A short OTP write status is accepted

**Impact:** crash

After a SmartCard slot write, the YubiKey returns a 6-byte status, and the SDK checks that the programming
sequence (byte 3) advanced. Rust reads a missing byte 3 as 0. For example, with a previous sequence of 5, a
missing byte 3 takes the reset-to-zero branch. That branch accepts a missing byte 4: a 3-byte status
counts as a successful reset, and a status under 3 bytes panics. Rust also stores the new sequence and
status before the check, so a rejected write can change the cached state.

**Possible fix:** reject a status under 6 bytes, and store it only after the check passes.

[Details: OT6 and OT7](../sibling-sdk-differences.md#ot6-and-ot7-rust-accepts-a-short-write-status-and-stores-it-before-the-check)

## pivman key rotation can leave PIV metadata out of step

**Impact:** wrong bytes

`pivman_set_mgm_key` has two cases where the stored metadata no longer matches the key:

- When it rotates the management key, it keeps the legacy PIN-derivation salt (tag `82`). A tool that sees
  the salt derives a key that no longer matches. The migration guide documents this.
- When it moves away from a stored key and reading PRINTED fails for a reason other than "not found", it
  logs the error, changes the key and clears the stored-key flag, and PRINTED keeps the old key.

**Possible fix:** clear the salt on rotation, and stop before any write when that PRINTED read fails, as
.NET does.

[Details: PV14 and PV19](../sibling-sdk-differences.md#pv14-and-pv19-rusts-pivman_set_mgm_key-keeps-the-legacy-salt-and-continues-past-an-unreadable-printed)

## OpenPGP reset ignores errors while blocking PINs

**Impact:** hardening

OpenPGP reset tries to block the User and Admin PINs with wrong PINs, then sends TERMINATE and ACTIVATE.
Rust ignores every error in that loop, including transport errors, and sends TERMINATE without confirming
that the PINs are blocked. If TERMINATE fails, the caller gets that error, not the earlier one.

**Possible fix:** follow .NET. Treat a recognized blocked status as confirmation, retry only on recognized
wrong-PIN statuses, and stop on any other response or transport error. If the loop ends without a blocked
status for a PIN, require a C4 retry count of zero before sending TERMINATE. Ignoring only APDU errors, as
yubikey-manager 5.9.2 does, stops on transport errors but still sends TERMINATE without confirming the
block.

[Details: PG6](../sibling-sdk-differences.md#pg6-errors-while-blocking-pins-at-reset-are-ignored-so-terminate-follows-an-unconfirmed-block)

## An assertion without a credential ID gets an empty ID

**Impact:** wrong result

CTAP lets an authenticator leave out the credential when the allow list it received had one entry. Rust
uses `unwrap_or_default` when it is missing and returns an assertion with an empty credential ID, so the
relying party cannot look up the credential.

**Possible fix:** fill in the ID when the one entry sent was the descriptor the probe matched, as .NET
does. Never fill it in from the dummy ID sent when nothing matched.

[Details: WA9](../sibling-sdk-differences.md#wa9-an-assertion-that-omits-its-credential-id-gets-a-different-id-in-each-sdk)

## The origin is not escaped in clientDataJSON

**Impact:** spec difference

Rust inserts the origin into a `format!` template without escaping. Non-ASCII characters stay raw UTF-8, as
WebAuthn Level 3 expects, but an unescaped quote, backslash or control character in the origin can make the
JSON invalid, change the decoded origin, or add fields.

**Possible fix:** escape the origin as CCDToString does (`"`, `\` and U+0000 to U+001F).

[Details: WA22](../sibling-sdk-differences.md#wa22-and-wa23-swift-writes-https-in-clientdatajson),
[WA22 table row](../sibling-sdk-differences.md#not-documented-and-not-clearly-a-fix)

## CLI: key material and access codes

- **YubiHSM Auth keys (hardening).** `ykman hsmauth credentials symmetric` prompts for passwords with
  hidden input but has no prompt for the ENC and MAC keys. Caller-supplied keys can only be given as
  `--enc-key`/`--mac-key` hex, which can expose them in process listings and shell history.
  [Details: TL3](../sibling-sdk-differences.md#tl3-ykman-6-takes-hsm-auth-enc-and-mac-keys-only-on-the-command-line)
- **OTP access code (regression).** In `ykman otp yubiotp`, `static`, `chalresp` and `hotp`,
  `--access-code` supplies only the new code, so reprogramming a slot that already has an access code
  fails. By default, `otp settings` uses it as both the current and the new code, as 5.9.2 did for all five
  commands.
  [Details: TL8](../sibling-sdk-differences.md#tl8-ykman-6-otp-programming-commands-send---access-code-only-as-the-new-code)

## Smaller items

- **OATH counter for TOTP.** `build_put_data` writes the HOTP starting counter whenever it is above zero,
  for TOTP credentials too. Neither `ykman oath accounts add` nor `oath accounts uri` rejects a counter for
  TOTP. [Details: OA6](../sibling-sdk-differences.md#oa4-and-oa6-android-and-python-drop-a-negative-counter-rust-and-python-send-a-counter-for-totp)
- **YubiHSM Auth LIST.** LIST accepts an otherwise valid record with an empty label (3 bytes in total) or a
  label over 64 bytes. A touch byte other than 0 or 1 reads as "touch required".
  [Details: HS2](../sibling-sdk-differences.md#hs2-an-unknown-touch-policy-byte-reads-as-touch-required-in-rust-and-python),
  [HS3](../sibling-sdk-differences.md#hs3-and-hs6-rust-accepts-an-empty-list-label-and-keeps-the-calculate-reply-unzeroed)
- **YubiHSM Auth CALCULATE.** `SessionKeys` is zeroed on drop, but the reply `Vec` that held the same 48
  key bytes is dropped without zeroing.
  [Details: HS6](../sibling-sdk-differences.md#hs3-and-hs6-rust-accepts-an-empty-list-label-and-keeps-the-calculate-reply-unzeroed)
- **OpenPGP PIN width.** The raw PIN and Reset Code length is checked only when no KDF is set. With a KDF,
  the missing check matters only when the card's maximum is below the KDF digest size (32 or 64 bytes). An
  unknown signature PIN-policy byte maps to Always, where Android and yubikey-manager 5.9.2 map it to
  Once.
  [Details: PG4 and PG11](../sibling-sdk-differences.md#pg4-and-pg11-pin-width-checks-and-an-unknown-signature-pin-policy-byte)

## Python bindings

These describe the Python code in `packages/yubikit/`, including behavior it shares with the Rust crate:

- **Legacy SET_MODE.** `set_mode` sends legacy SET_MODE when the session version is below 5.0.0. Only the
  development version 0.0.1 is resolved from DeviceInfo, and if that still reports 0.0.1 the session fails
  to open. Any other `0.x` version takes the legacy path. [Details: MG16](../sibling-sdk-differences.md#mg16-rust-and-python-send-legacy-set_mode-to-development-firmware)
- **OpenPGP application data.** `OpenPgpSession` still parses the raw application data in Python at session
  start. That parser reads bit 7 of the C4 User and Admin maximum-length bytes as part of the length. It
  raises on an unknown algorithm ID or RSA import format, and needs exactly 5 bytes of RSA attributes after
  the algorithm ID, where Rust ignores extra bytes. It maps an unknown signature PIN-policy byte to Once,
  while `get_pin_status()`, which takes the Rust value, reports Always.
  [Details: PG2](../sibling-sdk-differences.md#pg2-bit-7-of-the-c4-max-length-bytes-is-read-as-part-of-the-length),
  [PG11](../sibling-sdk-differences.md#pg4-and-pg11-pin-width-checks-and-an-unknown-signature-pin-policy-byte),
  [PG12 and PG13](../sibling-sdk-differences.md#pg12-pg13-and-pg14-an-unknown-algorithm-attribute-value-stops-session-start),
  [PG15](../sibling-sdk-differences.md#yubikey-manager-6-python-bindings)

## Shared with other SDKs

The large-blob read loop, the large-blob key request for non-discoverable credentials, Security Domain
reset, NDEF prefixes and PIV result checks also affect Rust. See
[Shared by several SDKs](README.md#shared-by-several-sdks).
