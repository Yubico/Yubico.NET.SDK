# yubikey-manager 6 compared with 5.9.2

**Status:** research record. It summarizes
[yubikey-manager 6 compared with Python](../sibling-sdk-differences.md#yubikey-manager-6-compared-with-python)
in the full comparison, checked at yubikey-manager 6 `09fc4b72d` (2026-11-25), yubikey-manager 5.9.2
`4ca60f70` and python-fido2 `9d5991d67`. If this page and the full comparison disagree, the full
comparison is correct.

This page is for the yubikey-manager team. It covers only the rows in the comparison, so it is not a full
comparison of the two versions. A difference counts as documented only when `doc/Migration_5-6.adoc`,
`NEWS` or a code comment says it is deliberate.

| Group | Rows |
| --- | --- |
| [Not documented, and not clearly a fix](../sibling-sdk-differences.md#not-documented-and-not-clearly-a-fix) | 58 |
| [Fixes a problem in the predecessor](../sibling-sdk-differences.md#fixes-a-problem-in-the-predecessor) | 8 |
| [Documented, or marked deliberate in the code](../sibling-sdk-differences.md#documented-or-marked-deliberate-in-the-code) | 15 |

## Not documented: what CLI users will notice

- **`ykman config mode` on a YubiKey 5.** 5.9.2 turns the mode into a DeviceConfig write on firmware 5.0
  and later. In the 6 Rust crate, `set_mode` always sends legacy SET_MODE, and the CLI refuses `config mode` on a YubiKey 5
  unless `--force` is given, and then sends legacy SET_MODE to it. (MG16)
- **Reprogramming a protected OTP slot.** 5.9.2 passes `--access-code` to the programming commands as both
  the current and the new code. 6 passes it only as the new code, so reprogramming a slot that already has
  an access code fails. (TL8)
- **Piping the lock code.** 5.9.2 reads the current lock code from piped stdin when stdin is not a
  terminal. 6 reads it from the terminal and echoes `*` for each character, so piping no longer works.
  (TL7)
- **YubiHSM Auth keys.** 5.9.2 prompts for the ENC and MAC keys when they are not given. 6 does not
  prompt: the caller passes them as command-line arguments, where they land in process listings and shell
  history, or uses `--generate`. (TL3)
- **OpenPGP attestation.** 5.9.2 asks before it overwrites a certificate in the key's certificate slot. 6
  writes the attestation without asking. (TL11)
- **FIDO reset of a key without a serial.** 5.9.2 also compares the CTAP2 GetInfo data before and after
  reinsertion. 6 does not, so a different serial-less key with the same firmware version would be reset.
  (TL14)
- **NFC restriction on firmware 5.0 to 5.6.** 5.9.2 stops with "NFC restriction requires YubiKey 5.7 or
  later." 6 sends the write if the device supports NFC. (MG1)
- **SCP errors.** 5.9.2 explains a failed handshake ("This YubiKey does not support secure messaging",
  "Incorrect SCP parameters"). 6 returns the raw status word, or an `InvalidData` or `InvalidState`
  error. (SD10)

## Not documented: what library callers will notice

- **OATH access key width.** 5.9.2 accepts an access key of any length. 6 accepts only 16 bytes, so a key
  set through the 5.9.2 library with another length cannot be unlocked through the Rust API. (OA1)
- **FIDO PIN length.** For the 4-character minimum on a new PIN, python-fido2 counts code points and 6
  counts UTF-8 bytes, so a 2- or 3-character non-ASCII PIN of at least 4 bytes, such as "äöü" (6 bytes),
  passes the local check and the key can then refuse it. 6 also refuses a
  current PIN under 4 bytes or over 240 bytes locally, where python-fido2 sends it to the key. (CT2, CT6)
- **PIV reset on a Bio key.** 5.9.2 stops the reset on an unexpected error or malformed data from the Bio
  metadata read. 6 ignores those errors and blocks the PIN and PUK and resets anyway. (PV2, PV3)
- **RSA decrypt.** 5.9.2 removes the padding and rejects a malformed block. The 6 crate returns the raw
  block; the 6 Python wrapper still unpads. (PV5)
- **OTP challenge over 64 bytes.** 5.9.2 sends it whole over SmartCard and raises over HID. 6 truncates it
  to 64 bytes without an error. (OT20)
- **WebAuthn timeout.** python-fido2 cancels the ceremony when `options.timeout` expires. 6 parses the
  timeout but never uses it. (WA24)
- **clientDataJSON origin.** 6 inserts the origin without escaping, so a `"`, `\` or control character
  produces invalid JSON or injected fields. (WA22)
- **Large blobs.** A corrupt array is an error in 6 rather than empty, and a write without a PIN/UV token
  panics under PIN protocol 2. (CT36, WA17)

The remaining undocumented rows are in
[the full list](../sibling-sdk-differences.md#not-documented-and-not-clearly-a-fix).

## Fixes in 6

6 rejects out-of-range OATH counters and `ykman config` timeouts before connecting (OA4, MG7), lists a
fingerprint without a friendly name (CT26), returns the assertion when a large-blob read or storage write
fails (WA18, WA19; a write without a token still panics under PIN protocol 2, see WA17), accepts a programming sequence that wraps from 255 to 0 (OT5), and rejects a YubiHSM Auth
CALCULATE reply under 48 bytes (HS4, HS7). See
[Fixes a problem in the predecessor](../sibling-sdk-differences.md#fixes-a-problem-in-the-predecessor).

## Documented differences

The migration guide, `NEWS` or code comments cover OATH reset ending the session, the pivman helper
changes, Security Domain curves other than P-256, NEO OpenPGP key deletion, and the new
`ykman piv keys sign` command. Two more are deliberate in the code itself rather than documented:
`&mut self` session methods, and YubiHSM Auth session keys zeroed on drop. See
[Documented, or marked deliberate in the code](../sibling-sdk-differences.md#documented-or-marked-deliberate-in-the-code).
