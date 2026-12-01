---
name: docs-write-change-notes
description: Use when writing PR descriptions, GitHub issues, commit message bodies, Jira descriptions or comments, or status updates - plain summary for people first, then agent notes in a separate section (status comments have none)
---

# Write Change Notes

## Overview

This skill gives the format for PR descriptions, issues, commit messages, Jira text and status comments: a
short human section, then agent notes with the exact detail a reviewer or another agent needs. A status comment
has only the human section. What the human
section says, and in what order, is in [Change notes](../../../docs/WRITING-STYLE.md#change-notes).

**Core principle:** People read the human section and decide what to do; reviewers and agents read the agent
notes to check or continue the work.

## Use when

**Use this skill when:**
- Writing or editing a GitHub PR description
- Writing a GitHub issue or Jira ticket description
- Writing a commit message body
- Posting a Jira or GitHub comment that reports status or recommends an action, such as closing a ticket

**Don't use when:**
- Writing anything stored in the repository, such as code comments, XML docs, READMEs or `CLAUDE.md` (use `docs-write-docs`)
- Writing internal handoff files or plans meant only for agents
- Replying inline to a code review comment, where one or two sentences is enough

## Process

1. **Read the rules.** Read [Voice](../../../docs/WRITING-STYLE.md#voice),
   [Editorial rules](../../../docs/WRITING-STYLE.md#editorial-rules),
   [Qualifications and caveats](../../../docs/WRITING-STYLE.md#qualifications-and-caveats) and
   [Change notes](../../../docs/WRITING-STYLE.md#change-notes).
2. **Verify.** Check each claim against the current source, Git history, and the PR or ticket it references.
3. **Write.** Use the format for the artifact below: the human section, then the agent notes.
4. **Check.** Answer the **Check:** questions in Change notes and the
   [Editorial acceptance check](../../../docs/WRITING-STYLE.md#editorial-acceptance-check).
5. **Correct in place.** If a posted claim turns out to be wrong, edit the comment rather than adding a
   correction underneath.

## The Agent Notes Section

Dense and exact is fine here. Include what another agent or a reviewer needs to pick the work up or check it:

- Ticket keys, PR numbers, commit hashes, branch names
- Root cause with `file:line` references, and exact inputs and outputs (bytes, sizes, exceptions)
- Evidence: what failed before the fix, what passes now, test counts, warnings, commands, log paths
- What was not verified, such as hardware, platforms or hosted workflows
- Spec sections and comparisons with other SDKs
- Scope limits, follow-ups and open questions

Never include PINs, keys, tokens or other secrets.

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

### GitHub issue

```markdown
<What's wrong and who it affects, with a concrete example.>

<What we want instead, in one or two sentences.>

<details>
<summary>Agent notes</summary>

- Location, reproduction input, suspected fix, related tickets and PRs

</details>
```

### Jira ticket description or substantive comment

Use this for a ticket description, or for a comment that hands over findings or decisions someone will act
on. A progress update or recommendation is a [status comment](#status-comment-jira-or-github). Jira doesn't
render `<details>`; use a final **Technical details** heading.

```markdown
<What's wrong and who it affects, with a concrete example.>

<What we want instead, in one or two sentences.>

**Technical details**

- Acceptance criteria, key decisions, links to the PR or design
```

### Commit message

Follow [`docs/COMMIT_GUIDELINES.md`](../../../docs/COMMIT_GUIDELINES.md): it has the subject line, the body
with its `Agent notes:` line, trailers, and an example.

### Status comment (Jira or GitHub)

A progress update or a recommendation, such as closing a ticket: human section only, no agent notes.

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

## Verification

- [ ] Every claim was checked against source, Git history or the linked PR
- [ ] The **Check:** in Change notes and the Editorial acceptance check pass
- [ ] The text uses the format for its artifact, with agent notes in their own section
- [ ] No secrets anywhere
- [ ] Any claim found wrong after posting was corrected by editing the comment

## Related Skills

- `git-commit` - staging and commit rules; this skill and `docs/COMMIT_GUIDELINES.md` for the message
- `tool-jira-update` / `tool-jira-create` - posting the text this skill produces
- `review-request` - opening PRs for review
- `docs-write-docs` - anything stored in the repository
