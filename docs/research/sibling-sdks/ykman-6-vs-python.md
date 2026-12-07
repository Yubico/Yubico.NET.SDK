# yubikey-manager 6 compared with 5.9.2 and python-fido2

**Status:** research record. It summarizes
[yubikey-manager 6 compared with Python](../sibling-sdk-differences.md#yubikey-manager-6-compared-with-python)
in the full comparison, checked at yubikey-manager 6 `09fc4b72d` (2026-11-25), yubikey-manager 5.9.2
`4ca60f70` and python-fido2 `9d5991d67`.

This page is for the yubikey-manager team. It compares the yubikey-manager 6 Rust crate and CLI with 5.9.2
for the smart-card applets and the CLI, and with python-fido2 for CTAP2 and WebAuthn. It is not a full
comparison. A difference counts as documented only when `doc/Migration_5-6.adoc`, `NEWS` or
a code comment says it is deliberate.

| Group | Rows |
| --- | --- |
| [Not documented, and not clearly a fix](../sibling-sdk-differences.md#not-documented-and-not-clearly-a-fix) | 58 |
| [Fixes a problem in the predecessor](../sibling-sdk-differences.md#fixes-a-problem-in-the-predecessor) | 8 |
| [Documented, or marked deliberate in the code](../sibling-sdk-differences.md#documented-or-marked-deliberate-in-the-code) | 15 |

## Not documented: what CLI users will notice

- **`ykman config mode` on a YubiKey 5.** 5.9.2 turns the mode into a DeviceConfig write when the session
  version is 5.0.0 or later, and sends legacy SET_MODE below that, including on 0.x development firmware.
  In the 6 Rust crate, `set_mode` always sends legacy SET_MODE. The ykman 6 CLI refuses `config mode` on a
  YubiKey 5 unless `--force` is given, and then sends legacy SET_MODE to it. (MG16)
- **Reprogramming a protected OTP slot.** 5.9.2 passes `--access-code` to the programming subcommands
  (`yubiotp`, `static`, `chalresp`, `hotp`) as both the current and the new code. ykman 6 passes it to them
  only as the new code, so reprogramming a slot that already has an access code fails. In both versions,
  `otp settings` uses `--access-code` as the current code and, by default, as the new code too. (TL8)
- **Piping the lock code.** 5.9.2 reads the current lock code from piped stdin when stdin is not a
  terminal. 6 reads it from the terminal and echoes `*` for each character, so piping no longer works.
  (TL7)
- **YubiHSM Auth keys.** For `ykman hsmauth credentials symmetric`, when importing keys rather than using
  `--generate`, 5.9.2 prompts for a missing ENC or MAC key. ykman 6 does not prompt: the caller passes the
  keys as `--enc-key` and `--mac-key`, which can expose them in process listings and shell history, or uses
  `--generate`. (TL3)
- **OpenPGP attestation.** 5.9.2 asks before it overwrites a certificate in the key's certificate slot. 6
  writes the attestation without asking. (TL11)
- **FIDO reset of a key whose serial cannot be read.** Both accept a reinserted key with the same serial
  and firmware version. When the serial cannot be read, 5.9.2 also compares the CTAP2 GetInfo data before
  and after reinsertion and stops if it differs. 6 does not, so a different key whose serial also cannot
  be read would be reset if its firmware version matches. (TL14)
- **NFC restriction on firmware 5.0 to 5.6.** 5.9.2 stops with "NFC restriction requires YubiKey 5.7 or
  later." 6 sends the write if the device supports NFC. (MG1)

## Not documented: what library callers will notice

- **OATH access key width.** 5.9.2 accepts an access key of any length. 6 accepts only 16 bytes, so a key
  set through the 5.9.2 library with another length cannot be unlocked through the Rust API. (OA1)
- **FIDO PIN length.** For the 4-character minimum on a new PIN, python-fido2 counts code points and 6
  counts UTF-8 bytes. A 2- or 3-character non-ASCII PIN of at least 4 bytes, such as "äöü" (6 bytes),
  passes the check in 6, and the key can then refuse it. For the current PIN, python-fido2 hashes it as
  given with no length check, and 6 refuses one under 4 bytes or over 240 bytes before sending. (CT2, CT6)
- **Bio metadata errors during PIV reset.** Both refuse the reset when the Bio metadata reports configured biometrics.
  If the metadata read fails, 5.9.2 treats only 6A88 and 6D00 as "no Bio" and stops on any other error or
  malformed data. 6 ignores the error, blocks the PIN and PUK, and attempts the reset. (PV2, PV3)
- **RSA decrypt.** 5.9.2 removes the padding and rejects a malformed block. The 6 crate returns the raw
  block; the 6 Python wrapper still unpads. (PV5)
- **OTP challenge-response over 64 bytes.** For the YubiOTP HMAC-SHA1 challenge-response slot, 5.9.2 sends
  a challenge over 64 bytes whole over SmartCard and raises over HID. 6 truncates it to 64 bytes over both
  transports without an error. (OT20)
- **SCP handshake errors.** 5.9.2 maps 6E00 to `NotSupportedError` ("This YubiKey does not support secure
  messaging") and 6A88 or a bad response to `ValueError` ("Incorrect SCP parameters"); other errors stay
  raw. The 6 Rust crate returns the raw status word, or an `InvalidData` or `InvalidState` error. (SD10)
- **WebAuthn timeout.** python-fido2 cancels the ceremony when `options.timeout` expires. 6 parses the
  timeout but never uses it. (WA24)
- **clientDataJSON origin.** 6 inserts the origin without escaping, so a `"`, `\` or control character
  produces invalid JSON or injected fields. (WA22)
- **Large blobs.** When the array is under 16 bytes or its hash does not match, python-fido2 treats it as
  empty and 6 returns an error. If an assertion returns a largeBlobKey and a large-blob write reaches
  authentication without a PIN/UV token, 6 panics under PIN protocol 2, which it uses when none was chosen.
  (CT36, WA17)

The remaining undocumented rows are in
[the full list](../sibling-sdk-differences.md#not-documented-and-not-clearly-a-fix).

## Fixes in 6

- **Out-of-range CLI values.** The ykman 6 CLI rejects an out-of-range OATH counter (from `--counter` or a
  URI) and an out-of-range `--autoeject-timeout` or `--chalresp-timeout` before connecting. (OA4, MG7)
- **Fingerprint without a friendly name.** python-fido2 raises `KeyError`, which also breaks
  `ykman fido fingerprints list` in 5.9.2. 6 lists the fingerprint. (CT26)
- **Large-blob failures.** When the authenticator returns a largeBlobKey and the array read or an ordinary
  storage write fails, python-fido2 raises and the caller loses the assertion. The 6 Rust client keeps the
  assertion and reports a largeBlob output without a blob, or with `written: false`. A write that reaches
  authentication under PIN protocol 2 without a PIN/UV token still panics (WA17). (WA18, WA19)
- **Programming sequence wrap.** For SmartCard writes, 6 accepts a programming sequence that wraps from
  255 to 0. 5.9.2 accepts it only when the write status shows no configured slot or reports firmware 5.0.0
  to 5.4.2. (OT5)
- **Short YubiHSM Auth session keys.** 6 rejects a CALCULATE reply under 48 bytes, and its session-key
  parser rejects any input under 48 bytes. 5.9.2 returns short or empty keys in both cases. (HS4, HS7)

See [Fixes a problem in the predecessor](../sibling-sdk-differences.md#fixes-a-problem-in-the-predecessor).

## Documented or marked deliberate in code

The migration guide, `NEWS` or code comments cover OATH reset ending the session, the pivman helper
changes, Security Domain curves other than P-256, NEO OpenPGP key deletion, and the new
`ykman piv keys sign` command. Two more are deliberate in the 6 Rust crate's code rather than documented:
session methods take `&mut self`, and the YubiHSM Auth `SessionKeys` arrays are zeroed on drop. See
[Documented, or marked deliberate in the code](../sibling-sdk-differences.md#documented-or-marked-deliberate-in-the-code).

Two caveats qualify those Rust crate changes. In the 6 Rust crate, the CALCULATE reply buffer that held
the same key bytes is not zeroed; see
[HS3 and HS6](../sibling-sdk-differences.md#hs3-and-hs6-rust-accepts-an-empty-list-label-and-keeps-the-calculate-reply-unzeroed).
In the 6 Python bindings, overlapping calls on one session raise `RuntimeError`, and session keys are
returned as immutable `bytes`; see [Compared versions](../sibling-sdk-differences.md#compared-versions).
