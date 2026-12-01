---
name: write-for-people
description: Use when writing PR descriptions, GitHub issues, commit messages or Jira comments that people will read - plain-language summary first, technical agent notes in a separate section
---

# Write for People

## Overview

Write a short plain-language summary for the person reading the PR, issue, commit or ticket, then add the technical detail that agents and reviewers need in a separate, clearly marked section.

**Core principle:** The reader is a colleague who hasn't followed the work and needs to decide what to do next. Give them only what that decision needs. Put everything else in agent notes.

## Use when

**Use this skill when:**
- Writing or editing a GitHub PR description
- Writing a GitHub issue or Jira ticket description
- Writing a commit message body
- Posting a Jira or GitHub comment that reports status or recommends an action, such as closing a ticket

**Don't use when:**
- Writing code comments or XML docs (follow the module `CLAUDE.md`)
- Writing internal handoff files or plans meant only for agents
- Replying inline to a code review comment, where one or two sentences is enough

## The Human Section

### 1. Verify before you write

Check every claim against the current source, Git history and the PR or ticket it references. A draft isn't verified. If you can't confirm something, leave it out or say plainly that it's unconfirmed. If a posted claim turns out to be wrong, edit the comment rather than adding a correction underneath.

### 2. Write for someone outside the work

Assume the reader has none of your context. Leave out anything only the team knows:

| ❌ Leave out | ✅ Write instead |
|---|---|
| "the November changes" | what changed, in plain words |
| audit card IDs, triage rules, decision labels | the decision itself |
| branch names, pass names, agent names | nothing, or the PR link |
| `Audit-Card: WA-IMP-011` | "PRF now requires user verification" |

### 3. Follow the reader's decision

In order:

1. **What was wrong,** described by its effect: "valid keys were rejected", not "used DP storage width".
2. **What's different now.**
3. **What they should do:** close it, review it, decide something, or nothing.

Mention outstanding work only if it changes that decision. Don't add asides about checks you skipped or tests that "wouldn't add much". Those raise doubts and don't help the reader decide.

**Say what is, never what isn't.** The human section describes what the work does and what the reader should do. It never describes what the work doesn't do, doesn't include, doesn't show or deliberately leaves out: "does not generate a Preview designation", "no extra reads were added", "this doesn't change X". Each one is something extra the reader has to read and reason about. If a reviewer or agent genuinely needs that fact, put it in the agent notes. The positive sentence must still be true on its own: don't drop an exception in a way that makes the claim broader than the work.

| ❌ Human section | ✅ Human section |
|---|---|
| "Use Rust's rules, but do not generate a Preview designation." | "Use Rust's product-name rules as the reference." |
| "No API signatures change." | (leave it out) |

If you ask the reader to act on another PR, ticket or document, link it right there.

### 4. Keep it plain and short

- Usually two to five sentences.
- Use everyday words. If a technical term is unavoidable, explain it once or give a concrete example: "`00 00 10` reports that PIV is missing".
- Use active voice. "We" means the team. Contractions are fine.
- No hype: avoid "comprehensive", "robust", "seamless" and "significantly".
- Avoid stacked hedges, "not just X, but Y" and bold scattered through sentences.
- Put links last: PRs, tickets, docs. Commit hashes belong in agent notes.

## The Agent Notes Section

Dense and exact is fine here. Include what another agent or a reviewer needs to pick the work up or check it:

- Ticket keys, PR numbers, commit hashes, branch names
- Root cause with `file:line` references, and exact inputs and outputs (bytes, sizes, exceptions)
- Evidence: what failed before the fix, what passes now, test counts, warnings, commands, log paths
- What was not verified, such as hardware, platforms or hosted workflows
- Spec sections and comparisons with other SDKs
- Scope limits, follow-ups and open questions

Never include PINs, keys, tokens or other secrets.

Only reference what other readers can open: repository-relative paths, commit hashes, PR and ticket links, CI run links. Local paths such as `/tmp/...` or a home directory mean nothing to anyone else; keep them in local handoff notes.

## Formats

### GitHub PR description

```markdown
<What was wrong, by its effect. What this changes. What callers or reviewers will notice.>

<Optional: one short paragraph on a decision or risk that reviewers need to weigh.>

Fixes [YESDK-1670](https://yubico.atlassian.net/browse/YESDK-1670).

<details>
<summary>Agent notes</summary>

- Root cause: `src/Core/src/Cryptography/RSAPrivateKey.cs:64` sized keys from `DP.Length * 16`.
- Inputs: 127-byte DP → `NotSupportedException` (2032 bits); 192-byte padded DP → RSA-3072 label.
- Evidence: 5/6 new tests failed before the fix, all pass after. Core unit tests 2,259 pass; build 0 warnings.
- Not run: hardware tests (host-side change).
- Follow-up: `RSAPublicKey` leading-zero handling is separate.

</details>
```

### GitHub issue or Jira ticket description

```markdown
<What's wrong and who it affects, with a concrete example.>

<What we want instead, in one or two sentences.>

<details>
<summary>Agent notes</summary>

- Location, reproduction input, suspected fix, related tickets and PRs

</details>
```

Jira doesn't render `<details>`. In Jira, put the agent notes under a final **Technical details** heading. Jira readers come from across the company, so keep it short: acceptance criteria, key decisions and links to the PR or design. Detailed evidence belongs in the PR.

### Commit message

Conventional subject, a short human paragraph, then agent notes after a separate `Agent notes:` line. Follow `docs/COMMIT_GUIDELINES.md`: describe what changed, and don't invent a reason that wasn't given.

```text
fix(core): derive RSA private key size from modulus (YESDK-1670)

Some valid RSA private keys were rejected or reported as the wrong
size because the size came from a private key component. The size now
comes from the modulus, ignoring leading zero bytes.

Agent notes:
- 127-byte DP gave 2032 bits; 192-byte padded DP gave RSA-3072.
- Plain Modulus.Length also fails with leading zeros (2056 bits).
- Perturbation test now uses a fixed short-DP key.
```

### Status comment (Jira or GitHub)

Human section only, links at the end. Readers across the company get these as notifications.

```text
PC/SC connections now default to strict exclusive access in yubikit. Before closing,
I recommend a focused hardware check to confirm that another application can't use
the key while the SDK has it open, and that the PIN is cleared when the connection
closes. PR: https://github.com/Yubico/Yubico.NET.SDK/pull/725
```

## Example: Before and After

**❌ Mechanical:**
> PRF translation is implemented in yubikit, and the November changes require user verification for supported PRF evaluation (`cde63882f`, with credential-selection refinements in `da8c3e631` and `61d374c87`). I recommend checking the current regression results before closing.

The reader doesn't know what "the November changes" are, the hashes mean nothing to them, and "checking the current regression results" leaves them without a decision.

**✅ Human:**
> PRF requests now work as expected. Previously the SDK didn't pass them to the security key correctly, and it could return different secrets depending on whether the user had entered a PIN or used a fingerprint. Now it requires that verification whenever PRF is used, as the WebAuthn specification requires. I recommend closing this ticket.
> PRs: https://github.com/Yubico/Yubico.NET.SDK/pull/698 https://github.com/Yubico/Yubico.NET.SDK/pull/798

## Common Mistakes

**❌ Negative asides:** "Hardware testing would not add much here."
**✅ Leave it out,** unless the missing check affects the decision.

**❌ Internal vocabulary:** "Approved under AG-21 (G1/G2)."
**✅ The decision itself:** "We decided to keep vendor-distribution trust."

**❌ Evidence dump in the human section:** "2,259 passed, 6 skipped, 0 warnings, complexity passed."
**✅ One sentence in the human section,** such as "Tests cover both cases". Put the numbers in agent notes.

**❌ Posting unverified drafts.**
**✅ Check source, history and PR first.** Edit the comment if a claim was wrong.

## Verification

- [ ] Every claim was checked against source, Git history or the linked PR
- [ ] The human section makes sense to someone who hasn't followed the work
- [ ] No internal labels, card IDs, branch names or commit hashes in the human section
- [ ] The reader can tell what to do next
- [ ] Outstanding work is mentioned only if it affects that decision
- [ ] The human section says nothing about what the work doesn't do, include or show
- [ ] Anything the reader is asked to act on is linked
- [ ] Published text has no local paths
- [ ] Agent notes are separate: `<details>` on GitHub, a **Technical details** heading in Jira, an `Agent notes:` line in commits
- [ ] No secrets anywhere

## Related Skills

- `commit` (`git-commit`) - staging and commit rules; use this skill for the message body
- `jira-update` / `jira-create` - posting the text this skill produces
- `request-review` - opening PRs for review
