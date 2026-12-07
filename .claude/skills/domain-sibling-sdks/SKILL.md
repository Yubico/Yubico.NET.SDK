---
name: domain-sibling-sdks
description: Use when comparing behavior or bytes with another YubiKit SDK, porting code from one (including the v1 .NET SDK), or checking an interoperability claim - where each sibling SDK lives, how to check out its latest source, and how to compare at the protocol level
---

# Sibling SDKs

## Overview

Yubico maintains YubiKey SDKs in several languages, and the v1 .NET SDK lives on this repository's
`develop` branch. This skill says where each one keeps the code that matches a .NET module, how to get its
latest source into a scratch folder, and how to compare it with ours byte for byte.

**Core principle:** Compare the bytes on the wire, against a recorded commit of the sibling, and explain or
fix every difference.

## Use when

**Use this skill when:**
- Porting a feature or a fix from another YubiKit SDK, or from the v1 .NET SDK
- Comparing how this SDK and a sibling encode a command or parse a response
- Checking a claim that this SDK works with data or devices set up by another tool, such as yubikey-manager
- Investigating a bug that a sibling SDK has already fixed

**Don't use when:**
- The question is answered by a specification or by this repository's own code and tests
- Porting platform interop from v1 (use `domain-pinvoke-porting`; it uses this skill to get the v1 source)

## Sibling SDKs

All of these default to `main`, except the v1 SDK, which is `develop` in this repository.

| SDK | Repository | Language | Where the code is | Matches |
|---|---|---|---|---|
| yubikey-manager, Rust crate | [Yubico/yubikey-manager](https://github.com/Yubico/yubikey-manager) | Rust | `crates/yubikit/src/` (`piv.rs`, `oath.rs`, `openpgp.rs`, `management.rs`, `yubiotp.rs`, `hsmauth.rs`, `securitydomain.rs`, `smartcard.rs`, `ctap2/`, `webauthn/`, `platform/`) | Core, Management, Piv, Oath, OpenPgp, YubiOtp, YubiHsm, SecurityDomain, Ctap2, WebAuthn |
| yubikey-manager, Python `yubikit` package | [Yubico/yubikey-manager](https://github.com/Yubico/yubikey-manager) | Python | `packages/yubikit/yubikit/` (`piv.py`, `oath.py`, `openpgp.py`, `management.py`, `yubiotp.py`, `hsmauth.py`, `securitydomain.py`, `core/`) | The Python API. On `main` its sessions call the Rust crate through `_yubikit_native` (built from `crates/yubikit-pyo3/`), so read the Rust crate for protocol bytes |
| yubikit-android | [Yubico/yubikit-android](https://github.com/Yubico/yubikit-android) | Java | `<module>/src/main/java/com/yubico/yubikit/<module>/` for `core`, `management`, `piv`, `oath`, `openpgp`, `yubiotp`, `fido`, `support` | Core, Management, Piv, Oath, OpenPgp, YubiOtp, Ctap2, WebAuthn; SCP is in the `core` module's `smartcard/scp/` package |
| python-fido2 | [Yubico/python-fido2](https://github.com/Yubico/python-fido2) | Python | `fido2/` (`ctap2/`, `client/`, `hid/`, `webauthn.py`, `cose.py`) | Ctap2, WebAuthn |
| libfido2 | [Yubico/libfido2](https://github.com/Yubico/libfido2) | C | `src/` | Ctap2 |
| yubikit-swift | [Yubico/yubikit-swift](https://github.com/Yubico/yubikit-swift) | Swift | `YubiKit/YubiKit/` (`PIV/`, `OATH/`, `FIDO/`, `Management/`, `SCP/`, `YubiOTP/`) | Piv, Oath, Ctap2, Management, SecurityDomain, YubiOtp |
| yubikit-ios | [Yubico/yubikit-ios](https://github.com/Yubico/yubikit-ios) | Objective-C | `YubiKit/YubiKit/` | Older iOS SDK; its README directs new projects to yubikit-swift |
| v1 .NET SDK | this repository, branch `develop` | C# | `Yubico.YubiKey/src/Yubico/YubiKey/` (`Piv/`, `Oath/`, `Otp/`, `Fido2/`, `U2f/`, `Management/`, `Scp/`, `YubiHsmAuth/`); platform interop in `Yubico.Core/src/Yubico/PlatformInterop/` | Core, Management, Piv, Oath, YubiOtp, Ctap2, SecurityDomain, YubiHsm; v1 has no OpenPGP. Differences for callers are in `docs/migration/` |

The Rust crate may move from yubikey-manager to a repository of its own. When it does, update this table.

## Get the Source

Check out each sibling in its own folder under the operating system's temporary directory, never inside
this repository and never at a path that exists only on your machine. Treat the folder as scratch: don't
edit files in it.

1. **Clone the sibling, or update an existing clone to its latest default branch.**
   ```bash
   repo=yubikey-manager                                  # repository name from the table
   dir="${TMPDIR:-/tmp}/yubikit-siblings/$repo"
   if [ -d "$dir/.git" ]; then
     git -C "$dir" fetch --prune
     git -C "$dir" remote set-head origin --auto
     git -C "$dir" checkout --detach origin/HEAD
   else
     git clone https://github.com/Yubico/$repo.git "$dir"
   fi
   ```

2. **For the v1 SDK, add or update a worktree of `origin/develop`.** Run this from this repository. A
   comparison needs both trees at once; the worktree puts v1 beside your checkout without a second clone.
   ```bash
   v1="${TMPDIR:-/tmp}/yubikit-siblings/Yubico.NET.SDK-v1"
   git fetch origin develop
   if [ -e "$v1/.git" ]; then
     git -C "$v1" checkout --detach origin/develop
   else
     git worktree prune
     git worktree add --detach "$v1" origin/develop
   fi
   ```

3. **Record the commit you compare against.**
   ```bash
   git -C "$dir" rev-parse HEAD                          # "$v1" for the v1 SDK
   ```
   Put the hash in your notes for the PR (see [Record Findings](#record-findings)).

## Compare at the Protocol Level

The rules are in the root `CLAUDE.md` (Quick Reference, "Legacy Code Reference"). The steps:

1. **Find both code paths.** Start from the .NET session method and follow it to where the APDU or CBOR
   request is built and the response parsed. Find the same operation in the sibling with the paths above.
2. **Write out the request bytes for one concrete input, from each side.** For an APDU: CLA, INS, P1, P2,
   Lc, the data field with every TLV tag and length, and Le. For CTAP2: the command byte and the CBOR map
   keys, value types and order. Use the same input on both sides, such as the same PIN or key, slot and
   flags.
3. **Write out how each side reads the response.** Which status words it accepts or maps to which error,
   which tags it reads, which fields are optional, and what it does with fields it doesn't know.
4. **Compare field by field.** Look for byte order, short or long length forms, padding, default values, a
   field omitted versus sent empty, firmware gates, and chaining or extended-length use.
5. **Resolve every difference.** Either explain it (a specification section, a firmware gate, a platform
   difference, a bug in the sibling) or fix this SDK. Pin the agreed bytes in a unit test with the
   expected hex.
6. **Check against a device when the difference depends on firmware behavior.** Hardware tests follow
   [`docs/TESTING.md` § Hardware Authorization](../../../docs/TESTING.md#hardware-authorization).

## Record Findings

Where each kind of finding goes follows
[Qualifications and caveats](../../../docs/WRITING-STYLE.md#qualifications-and-caveats) and
[Code comments](../../../docs/WRITING-STYLE.md#code-comments):

| Finding | Where it goes |
|---|---|
| Sibling, commit hash, `file:line`, the bytes compared, differences and how each was resolved | Agent notes of the PR or commit (`docs-write-change-notes`) |
| A fact callers rely on, such as "uses the same challenge padding as yubikey-manager, so existing credentials keep working" | XML documentation or the module README, naming a tool the reader can run |
| Code that must stay compatible with a sibling | A code comment that says what must match and names the implementation and function, with no hash or line number |
| A constraint that affects several files in a module | The module `CLAUDE.md` |

## Common Mistakes

| ❌ Mistake | ✅ Instead |
|---|---|
| Porting from memory or from a sibling's documentation | Read the sibling's source at a recorded commit |
| Comparing class structure or method names | Compare the bytes each side sends and accepts |
| A clone under your home directory, or a path in a skill or doc that only exists on your machine | `${TMPDIR:-/tmp}/yubikit-siblings/<repo>` |
| "Based on the Rust implementation" or a commit hash in XML docs | The provenance goes in agent notes; XML docs state the behavior |
| Copying a sibling's Java or Python idioms | Follow this SDK's patterns in the root and module `CLAUDE.md` |

## Verification

- [ ] The sibling is at its latest default branch (or `origin/develop` for v1), and its commit hash is recorded
- [ ] Request and response bytes for at least one concrete input are written out for both sides
- [ ] Every difference is explained or fixed, and the agreed bytes are pinned in a unit test
- [ ] Hashes and `file:line` references appear only in agent notes

## Related Skills

- `domain-pinvoke-porting` - porting platform interop from the v1 SDK
- `workflow-tdd` - the unit test that pins the bytes
- `docs-write-change-notes` - agent notes for the findings
