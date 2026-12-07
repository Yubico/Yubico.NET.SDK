# yubikey-manager 6: what we found

**Status:** research record. It summarizes [the full comparison](../sibling-sdk-differences.md), checked at
yubikey-manager `09fc4b72d` (2026-11-25). If this page and the full comparison disagree, the full
comparison is correct.

These came up while comparing the yubikey-manager 6 Rust crate (`crates/yubikit`) and `ykman` CLI
(`crates/ykman-cli`) with the .NET SDK and the other YubiKey SDKs. Each is a candidate for a closer look,
not a verdict. They are ordered by how likely they are to affect users. Each finding links to a worked
example with the bytes and the Rust source lines.

The Python bindings (`packages/yubikit/`) call the Rust crate, so the library findings here generally
apply to them too. The bindings differ where they implement behavior in Python and where they convert
results, for example into immutable `bytes`; [Python bindings](#python-bindings) lists selected
differences. CLI findings apply to `ykman`, not to the bindings. For how 6 differs from 5.9.2, see
[yubikey-manager 6 compared with 5.9.2](ykman-6-vs-python.md).

For what the labels mean, see [Impact labels](README.md#impact-labels).

## A large-blob write without a token panics

**Impact:** crash

When an assertion returns a large-blob key, the array read succeeds, and no PIN/UV token was obtained (for
example, no PIN is set and UV is discouraged), the client attempts the large-blob write with an empty
token. Under PIN protocol 2, which is also the fallback when no protocol
was chosen, `authenticate` slices `token[..32]` and panics before the write is sent. Under protocol 1 the
client signs `pinUvAuthParam` with an empty HMAC key, and the key rejects the write.

**Possible fix:** report `written: false` without attempting the write, as .NET does.

[Details: WA17](../sibling-sdk-differences.md#wa14-and-wa17-rust-checks-large-blob-support-from-the-extension-alone-and-panics-on-a-tokenless-write)

## Large-blob support is checked from the extension alone

**Impact:** crash

Large-blob support needs both the `largeBlobKey` extension and the `largeBlobs` GetInfo option. Rust checks
only the extension, so on a device without the option it accepts `largeBlob: required`. When an assertion
reply then carries `largeBlobKey`, `LargeBlobs::new` fails its own option check and the client reaches
`unreachable!()`, which panics.

**Possible fix:** for `largeBlob: required`, check both the extension and the option, as the other SDKs
do, and return an error instead of `unreachable!()` when `LargeBlobs::new` fails.

[Details: WA14](../sibling-sdk-differences.md#wa14-and-wa17-rust-checks-large-blob-support-from-the-extension-alone-and-panics-on-a-tokenless-write)

## A corrupt large-blob array blocks all large blobs

**Impact:** spec difference

CTAP 2.1 §6.10.2 says a platform must treat an array whose trailing hash does not match as the initial
(empty) array. Rust's `read_blob_array` returns an error instead. Because `get_blob`, `put_blob` and
`delete_blob` read the array first, no large blob can be read or stored until another client rewrites the
array. Separately, `Nonce::from_slice` panics when a stored entry's nonce is not 12 bytes, and `get_blob`
and `put_blob` reach it for every entry they try.

**Possible fix:** treat a short or hash-mismatched array as empty, as CTAP 2.1 says, and check the nonce
length before calling `Nonce::from_slice`.

[Details: CT36](../sibling-sdk-differences.md#ct36-and-ct37-a-short-or-corrupt-large-blob-array-is-handled-three-ways)

## Device-reported counts are trusted

**Impact:** crash

The reply to a credential-management "begin" command carries the total number of entries. Rust converts
the `i64` with `as usize` and passes it to `Vec::with_capacity`, so a negative or very large total panics
or allocates before the next request. The device-reported assertion count also goes to `with_capacity`,
with no bound.

```text
enumerateCredentialsBegin reply, totalCredentials = -1
Rust     -1 as usize = 18446744073709551615; Vec::with_capacity panics (capacity overflow)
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
sequence (byte 3) advanced. Rust reads a missing byte 3 as 0 and accepts a missing byte 4. When the check
reaches the reset-to-zero branch, a 3-byte status counts as a successful reset, and a status under 3 bytes
panics. Rust also stores the new sequence and status
before the check, so a rejected write still changes the cached state.

**Possible fix:** reject a status under 6 bytes, and store it only after the check passes.

[Details: OT6 and OT7](../sibling-sdk-differences.md#ot6-and-ot7-rust-accepts-a-short-write-status-and-stores-it-before-the-check)

## pivman key rotation can leave PIV metadata out of step

**Impact:** wrong result

`pivman_set_mgm_key` has two cases where the stored metadata no longer matches the key:

- When it rotates the management key, it keeps the legacy PIN-derivation salt (tag `82`). A tool that sees
  the salt derives a key that no longer matches. The migration guide documents this.
- When it moves away from a stored key and the PRINTED object cannot be read, it logs the error, changes
  the key and clears the stored-key flag, and PRINTED keeps the old key.

**Possible fix:** clear the salt on rotation, and stop before any write when PRINTED cannot be read.

[Details: PV14 and PV19](../sibling-sdk-differences.md#pv14-and-pv19-rusts-pivman_set_mgm_key-keeps-the-legacy-salt-and-continues-past-an-unreadable-printed)

## OpenPGP reset continues after any error

**Impact:** reset proceeds after an unconfirmed block

OpenPGP reset sends wrong PINs until the User and Admin PINs are blocked, then TERMINATE and ACTIVATE. Rust
ignores every error in that loop, including transport errors, and sends TERMINATE without checking that the
PINs are blocked. A failure then shows up as a TERMINATE error instead of the original one.

**Possible fix:** as .NET does, retry on recognized wrong-PIN statuses, take a blocked status as
confirmation, return any other error, and read the retry counters to confirm the block before TERMINATE. Ignoring only APDU errors, as Python does, stops on transport errors but still
sends TERMINATE without confirming the block.

[Details: PG6](../sibling-sdk-differences.md#pg6-errors-while-blocking-pins-at-reset-are-ignored-so-terminate-follows-an-unconfirmed-block)

## An assertion without a credential ID gets an empty ID

**Impact:** wrong result

CTAP lets an authenticator leave out the credential ID when the allow list it received had one entry. Rust
fills the missing ID with `unwrap_or_default` and returns an assertion with an empty ID as valid, so the
relying party cannot look up the credential.

**Possible fix:** fill in the ID when the one entry sent was the descriptor the probe matched, as .NET
does. Never fill it in from the dummy ID sent when nothing matched.

[Details: WA9](../sibling-sdk-differences.md#wa9-an-assertion-that-omits-its-credential-id-gets-a-different-id-in-each-sdk)

## The origin is not escaped in clientDataJSON

**Impact:** spec difference

Rust inserts the origin into a `format!` template without escaping. Non-ASCII characters stay raw UTF-8, as
WebAuthn Level 3 expects, but a `"`, `\` or control character in the origin produces invalid JSON or
injected fields.

**Possible fix:** escape the origin as CCDToString does (`"`, `\` and U+0000 to U+001F).

[Details: WA22](../sibling-sdk-differences.md#not-documented-and-not-clearly-a-fix)

## CLI: key material and access codes

- **YubiHSM Auth keys (hardening).** `ykman hsmauth credentials symmetric` prompts for passwords with hidden input but
  takes the ENC and MAC keys only as `--enc-key`/`--mac-key` hex (or `--generate`), so key material lands
  in process listings and shell history.
  [Details: TL3](../sibling-sdk-differences.md#tl3-ykman-6-takes-hsm-auth-enc-and-mac-keys-only-on-the-command-line)
- **OTP access code (regression).** The programming commands use `--access-code` only as the new code, so
  reprogramming a slot that already has an access code fails. By default, `otp settings` uses it as both
  the current and the new code, as 5.9.2 did for all commands.
  [Details: TL8](../sibling-sdk-differences.md#tl8-ykman-6-otp-programming-commands-send---access-code-only-as-the-new-code)

## Smaller items

- **OATH counter for TOTP.** `build_put_data` writes the HOTP starting counter whenever it is above zero,
  for TOTP credentials too. Neither `ykman oath accounts add` nor `oath accounts uri` rejects a counter for
  TOTP. [Details: OA6](../sibling-sdk-differences.md#oa4-and-oa6-android-and-python-drop-a-negative-counter-rust-and-python-send-a-counter-for-totp)
- **YubiHSM Auth LIST.** A 3-byte record becomes a credential with an empty label, a label over 64 bytes is
  accepted, and a touch byte other than 0 or 1 reads as "touch required".
  [Details: HS2](../sibling-sdk-differences.md#hs2-an-unknown-touch-policy-byte-reads-as-touch-required-in-rust-and-python),
  [HS3](../sibling-sdk-differences.md#hs3-and-hs6-rust-accepts-an-empty-list-label-and-keeps-the-calculate-reply-unzeroed)
- **YubiHSM Auth CALCULATE.** `SessionKeys` is zeroed on drop, but the reply `Vec` that held the same 48
  key bytes is dropped without zeroing.
  [Details: HS6](../sibling-sdk-differences.md#hs3-and-hs6-rust-accepts-an-empty-list-label-and-keeps-the-calculate-reply-unzeroed)
- **OpenPGP PIN width.** The PIN length is checked only when no KDF is set. An unknown signature PIN-policy
  byte maps to Always, where Android and Python map it to Once.
  [Details: PG4 and PG11](../sibling-sdk-differences.md#pg4-and-pg11-pin-width-checks-and-an-unknown-signature-pin-policy-byte)

## Python bindings

These come from Python code in `packages/yubikit/`, not from the Rust crate:

- **Legacy SET_MODE.** `set_mode` sends the legacy SET_MODE command for any version below 5.0.0. Only the
  exact development version 0.0.1 is resolved from DeviceInfo, so any other `0.x` version takes the legacy
  path. [Details: MG16](../sibling-sdk-differences.md#mg16-rust-and-python-send-legacy-set_mode-to-development-firmware)
- **OpenPGP application data.** `OpenPgpSession` still parses the raw application data in Python at session
  start. That parser reads the C4 maximum-length bytes with bit 7 included, raises on an unknown algorithm
  ID or RSA import format, and needs RSA attributes of exactly 5 bytes, which Rust does not. It maps an
  unknown signature PIN-policy byte to Once, while `get_pin_status()`, which takes the Rust value, reports
  Always. [Details: PG2](../sibling-sdk-differences.md#pg2-bit-7-of-the-c4-max-length-bytes-is-read-as-part-of-the-length),
  [PG12 and PG13](../sibling-sdk-differences.md#pg12-pg13-and-pg14-an-unknown-algorithm-attribute-value-stops-session-start)

## Shared with other SDKs

The large-blob read loop, the large-blob key request for non-discoverable credentials, Security Domain
reset, NDEF prefixes and PIV result checks also affect Rust. See
[Shared by several SDKs](README.md#shared-by-several-sdks).
