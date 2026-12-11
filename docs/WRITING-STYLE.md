# Writing style

This guide is the single source for how text in this repository is written: the voice, the editorial rules,
where each kind of content belongs, and what each kind of text contains. Skills and other guides link here.

## Voice

Write as an experienced engineer explaining the SDK to another capable engineer who is unfamiliar with this codebase. Be direct, precise, and approachable. Include the context needed to act correctly.

**Direct, calm, and explicit. Use natural sentences, preserve important distinctions, and spend words where they save the reader effort.**

## Editorial rules

- Lead with behavior or the reader's task. Remove introductory throat-clearing.
- Name the actor: caller, session, SDK, device, or operating system.
- Use exact terminology consistently. Explain unfamiliar domain terms where needed. Prefer the plain word to
  a design's term of art ("set", not "established") unless the term is a public identifier.
- Use plain words and the active voice. Avoid hype ("comprehensive", "robust", "seamless", "significantly"),
  stacked hedges, "not just X, but Y", and bold scattered through sentences.
- Verify every claim against the current source before writing it. If you cannot confirm something, leave it
  out or say plainly that it is unconfirmed.
- Keep conditions near the claims they qualify. Firmware, transport, ownership, lifetime, cancellation, thread
  safety, and exceptions are part of the meaning, and so is what the caller should do about them.
- Use paragraphs for explanations, numbered steps for procedures, and tables for genuine comparisons.
- Prefer concrete statements to vague assurances and unsupported absolutes.
- Retain useful rationale and examples. Remove repetition, obvious code narration, and obsolete development history.
- Fit the length to the surface. Change notes (PRs, issues, commits, Jira) are short; reference documentation
  is as complete as callers need.
- Optimize for understanding, not minimum word count. Expand compressed text when it makes responsibilities or behavior clearer.
- Keep useful local context even when a canonical explanation exists elsewhere. Do not make API documentation depend on excessive link-following.
- Describe current v2 behavior in the present tense. V2 has not had a stable release, so active docs carry no
  prerelease or intra-v2 history ("now", "previously", "was changed to").
- Write for a reader outside the work. Leave out labels only the team knows (audit card IDs, decision
  labels, branch, pass and agent names, references such as "the November changes") and state the decision or
  change itself. Refer only to what other readers can open; a local path on your machine means nothing to them.
- Do not introduce warnings, headings, lists, or introductory/concluding summaries merely to make a small passage look structured.
- Never remove a technical qualification the caller needs just to improve flow. Return disputed meaning to investigation.

## Qualifications and caveats

To decide whether a sentence stays, ask what the caller would do differently without it. A qualification
changes the caller's code or expectations: without it, they would assume the opposite and write a bug. Keep
it, state it positively, and say what to do. A sentence that changes nothing for the caller is a caveat: it
records something you considered, compares with another implementation, or answers "did you handle X?".
"No preview designation is added", "not an atomic pair", and "there is no parser-only source eligibility
gate" are caveats. Leave caveats out of reference text, comments, and the human section of a change note; a
caveat a reviewer needs goes in the agent notes.

Say what is. Describe what the code does and what the reader must do. When you keep a "does not" to prevent
misuse, name the misuse and write the instruction instead: "To identify a device, use `SerialNumber`", not
"The name is not unique identity." A positive sentence must still be true on its own: do not drop an exception
in a way that broadens the claim. Pointing to the right package or API for an adjacent task is a positive
statement: "The two programmable OTP slots are a different application; use `Yubico.YubiKit.YubiOtp` for
those."

Name another implementation only when the reader can run or read it, such as yubikey-manager or
yubikit-android, and the sentence tells them what works across both: "uses the same challenge padding as
yubikey-manager, so existing credentials keep working". "Rust", "the reference implementation", and
"upstream" are never caller-facing. Leave provenance and design history out of the same places: "based on",
"modelled after", source citations (commit hashes, `file:line`), ticket keys, review rounds, "decided",
"deliberately", and alternatives that were rejected.

## Where content belongs

Each kind of content has one home. Other places link to it, or summarize it while keeping its conditions.

| Content | Home | Not in |
| --- | --- | --- |
| Exhaustive API contracts: parameters, return values, exceptions, ownership | XML documentation on the public member | READMEs beyond what a task needs |
| How to use a package for common tasks | `src/<Module>/README.md` | XML documentation |
| Whether this is the right package, and how to install it | `src/<Module>/PACKAGE_README.md` | Anywhere else on its own |
| Tasks that span packages (discovery, user interaction) | `docs/usage/` | Repeated in each README |
| Concepts and guided tasks for a reader learning the SDK or one application | `docs/users-manual/` | README beyond a link |
| Rationale, constraints, trade-offs, known limitations, full protocol detail | `docs/architecture/`, or a design note beside the code; linked from the README | READMEs beyond a summary |
| Platform setup (PC/SC, udev) | `docs/linux-setup.md`, following [Usage guides](#usage-guides) | Repeated in READMEs |
| Differences from v1 | The documents in [Migration from v1](#migration-from-v1) | READMEs, XML documentation, usage guides |
| Changes between alpha or preview builds | Commits and PRs | Every active doc |
| Release status | The root README and the release banner on each package page | |
| Internal mechanics, invariants, known limitations, and protocol gotchas | The module `CLAUDE.md`, or a code comment; see [Code comments](#code-comments) | READMEs, XML documentation on public members |
| Behavior on firmware below 5.0 (its feature gates, NEO or YubiKey 4 specifics) | The module `CLAUDE.md`, or a code comment where the code still handles it | READMEs, package pages, usage guides, API reference |
| Maintainer and test guidance, including "maintainer verification" sections | The module `CLAUDE.md` or `src/<Module>/tests/README.md` | Module READMEs, package pages, `docs/usage/` |
| Evidence and audit records: test transcripts, findings, verification results | The PR, a record in `docs/research/`, or the module `CLAUDE.md` | |
| Provenance, design history, and reviewer caveats | PR descriptions, commit messages, agent notes, `docs/research/`, `docs/plans/` | |
| Commit message format, `Agent notes:` line, trailers | [`docs/COMMIT_GUIDELINES.md`](COMMIT_GUIDELINES.md) | |
| File formats for skills and `CLAUDE.md` | [`docs/AI-DOCS-GUIDE.md`](AI-DOCS-GUIDE.md) | |
| Build, test, branch, and staging commands | [`TOOLCHAIN.md`](../TOOLCHAIN.md); root [`CLAUDE.md`](../CLAUDE.md) carries the mandates | |

`docs/research/` is internal. READMEs, package pages, `docs/usage/`, and API reference state the guarantee and
its conditions; they do not link research records. READMEs, package pages, and usage guides also do not
mention `CLAUDE.md` or `AGENTS.md`; `docs-qa` rejects those names in these markdown files. Point contributors
to the [developer guide](DEV-GUIDE.md) instead.

## Code examples

These rules apply wherever code appears: READMEs, usage guides, example apps, and the command-line tool,
including their READMEs and help text.

- Examples compile against the current API.
- Use `await using` for sessions and connections. `IApplicationSession` and `IConnection` implement
  `IAsyncDisposable`.
- Show cleanup of secrets in the example itself (for example, `CryptographicOperations.ZeroMemory` in
  `finally`), not only in prose.
- State what a fragment assumes (for example, "a discovered `device` and these imports") so each fragment can
  run on its own.
- Around the code, explain what the reader must decide or own.
- An example app's README says what the tool demonstrates and how to run it.

## Which section to read

This table routes each place that holds prose to the section that governs it.

| Path or kind of text | Section |
| --- | --- |
| XML documentation on public members in `src/*/src/**/*.cs` | [API reference](#api-reference) |
| `//` comments and XML documentation on non-public members | [Code comments](#code-comments) |
| Exception messages and log calls | [Exception and log messages](#exception-and-log-messages) |
| `src/<Module>/README.md` for a package, and the root `README.md` | [Package README](#package-readme) |
| `src/<Module>/PACKAGE_README.md` and the root `PACKAGE_README.md` | [Package page](#package-page) |
| `docs/usage/` and `docs/linux-setup.md` | [Usage guides](#usage-guides) |
| `docs/users-manual/` | [User manual](#user-manual) |
| `docs/architecture/` and design notes beside the code, such as `src/Core/src/Devices/README.md` | [Architecture docs](#architecture-docs) |
| `docs/migration/`, `docs/v1-to-v2-comparison.md`, and `docs/v2-highlights.md` | [Migration from v1](#migration-from-v1) |
| `TOOLCHAIN.md`, the other topic guides in `docs/*.md`, `docs/troubleshooting/`, and test READMEs, such as `src/<Module>/tests/README.md`, `src/Tests.Shared/README.md`, and `src/PublicApi/README.md` | [Contributor guides](#contributor-guides) |
| Example app READMEs and help text in `src/<Module>/examples/<Tool>/`, and help text in `src/Cli/`, `src/Cli.Commands/`, and `src/Cli.Shared/` | [Code examples](#code-examples) |
| `AGENTS.md`, every `CLAUDE.md`, `.claude/skills/`, `.github/prompts/`, `.github/copilot-instructions.md`, `.github/commit-guidelines-copilot-autogenerate.md`, and `.agent/rules/` | [Agent guidance](#agent-guidance) |
| Test methods, test classes, and comments in tests | [Test names and comments](#test-names-and-comments) |
| PR descriptions, GitHub issues, commit messages, Jira tickets and comments, and status comments | [Change notes](#change-notes) |
| `docs/research/`, `docs/plans/`, `verification/`, and `docs/docs-inventory-report.md` | [Historical records](#historical-records) |

## Package README

A package README is the full documentation for one package. Its reader is an application developer who has
installed the package and wants to use it correctly. They know .NET and roughly what the applet does; they do
not know this codebase. The README answers: what is this, what do I need, how do I start, how do I do the
common tasks, and what must I not get wrong. The root `README.md` serves the same reader for the SDK as a
whole: status, requirements, installation, getting started, the package list, and links to the documentation.

### Section order

Use this order. Omit a section that has nothing useful to say; do not add one for symmetry.

1. **Title and introduction.** The package name, then one paragraph: what the package does, how it relates
   to Core, and which package to use for adjacent tasks. Follow with the one-line pre-release status note
   linking the repository README.
2. **Requirements.** Runtime, platforms, supported devices and firmware (5.0 and later, or the later minimum
   the application or a feature needs), and transports. Link setup guides rather than repeating them.
3. **Installation.** The feed and `dotnet add package` commands, and when to install this package directly.
4. **Getting started.** One complete, runnable example with all `using` directives.
5. **Common operations.** One `###` subsection per task, titled as the task ("Calculate codes", "Store and
   read a certificate"). Lead with what the task does, then the code, then the conditions and
   responsibilities that apply.
6. **User interaction.** Applets only: which operations need touch, a PIN or other user verification; which
   prompt callback fires and when; and what happens on timeout or cancellation.
7. **Advanced.** Only where the package exposes lower-level access that most callers should not need, such
   as sending raw APDUs. Say who needs it and what guarantees they give up.
8. **Constraints.** Rules the caller must follow: concurrency, lifetime, disposal, ownership, cancellation,
   and firmware or transport limits. One rule per bullet, each with its consequence.
9. **Security notes.** Secret handling, buffer ownership and clearing, diagnostics, and defaults with
   security effect. Make each note actionable.
10. **Example.** A link to the example app or usage guide, with one line on what it shows.
11. **Related.** Links to sibling packages, architecture and usage docs, and the migration guide.

**Check:** Can a developer go from installation to a working first operation using only this README? Does
every constraint and security note say what the caller must do? Does any sentence describe history, internals
or evidence that belongs in another location?

## Package page

The package page is the short page shown on the NuGet package, read by a developer browsing NuGet who wants to
know whether this is the right package and how to install it. The beta workflow pins the install command
and repository links in `src/<Module>/PACKAGE_README.md` to the release version before packing it as
`README.md`. See the [nightly installation instructions](../README.md#nightly-development-builds)
for unsigned development packages.

Follow [`src/Oath/PACKAGE_README.md`](../src/Oath/PACKAGE_README.md):

1. The package name as the title.
2. One paragraph: what the package does, and which package to use for adjacent tasks.
3. The shared beta notice. Edit the `release-notice` block in the root `PACKAGE_README.md` and run
   `dotnet toolchain.cs -- sync-package-pages` to refresh the marked blocks on every module page.
4. **Installation:** `dotnet add package <PackageId> --prerelease`, with a line on
   transitive dependencies where useful. Keep explanatory text outside the `install-command` markers.
5. **Documentation:** links to the module README and the repository.

Requirements, code, and constraints live in the module README, which the page links to, so the two never
drift. Every link is an absolute `https` URL, because nuget.org does not resolve relative links, and every
repository link names the v2 docs branch (`YubiKitDocsBranch` in `Directory.Build.props`). `docs-qa` checks
the install command, the banner, and the links.

**Check:** Can a reader on NuGet tell what the package is for and install it? Does every link work from
nuget.org?

## API reference

XML documentation on public members in `src/*/src/**/*.cs` is read in IntelliSense and shipped in the
package's XML documentation file. Its reader is a caller at the point of use who reads the contract and not the
implementation. State contracts precisely; retain conditions, ownership, exceptions, and useful
cross-references.

- `<summary>`: what the member does or returns, from the caller's side, in one or two sentences.
- `<param>` and `<returns>`: what the caller supplies or receives, the valid range, and who owns a buffer.
- `<remarks>`: the conditions in the order the caller meets them, such as when a value is available, what
  changes it, firmware or transport requirements, buffer lifetime, cancellation, and thread safety.
- `<exception>`: each exception a caller should handle, with the condition that raises it.
- `<see cref="..."/>`: the members the caller needs next.
- `<inheritdoc />`: on implementations of interface members, so the contract is written once, on the
  interface. Add `<remarks>` to the implementation only for behavior specific to it.

For an interface member with a default implementation, or a virtual member, state what the default does and
what an implementation or override must preserve.

**Check:** Can a caller use the member correctly from this text alone? Does every sentence describe behavior
the caller relies on, rather than how it is implemented or why it was designed that way?

## Code comments

Code comments are read by a maintainer who needs to change the code safely. They explain local intent or a
non-obvious constraint, without restating the code: why an order matters, which invariant a lock protects,
which device behavior forces an unusual shape. When code matches another implementation for interoperability,
say what must stay compatible and name the implementation and function, for example the Rust yubikit crate's
`get_name`; commit hashes and line numbers go in the PR. A constraint that explains one piece of code goes in
a comment beside it; one that affects several files or how to work in the module goes in the module
`CLAUDE.md`.

**Check:** Does each comment tell the maintainer something the code does not show? Is it still true and useful
to someone who never saw the PR that introduced it?

## Exception and log messages

Exception and log messages are read by a developer or operator, often without the code at hand. Say what was
wrong and what the reader can do about it. Name the operation the caller called, not the internal type that
failed. Never put PINs, keys, or buffer contents in an exception message. Log calls follow the [logging
conventions for contributors](LOGGING.md#logging-conventions-for-contributors), including what must never be
logged.

**Check:** Can someone who sees only the message tell what failed and what to try next? Is it free of secrets?

## Usage guides

Usage guides cover tasks that span packages, and platform setup. They are read by a developer completing a
specific task, such as finding devices or handling user interaction. Address the reader directly; explain
prerequisites and the path to completing a task. A tutorial introduces concepts in the order needed for a
guided learning experience.

**Check:** Can the reader finish the task by following the guide in order? Is every prerequisite stated before
the step that needs it?

## User manual

The user manual is read by an application developer learning the SDK or one YubiKey application, who may not
know the YubiKey itself. It explains concepts before tasks. Address the reader directly for what they must do,
decide, or own; name the actor (the session, the YubiKey, the SDK, the operating system) for what happens.

Each page has one of four shapes:

- An **overview** says what the application is, when to use it, and what the reader needs (firmware,
  credentials, an enabled application) before the other pages make sense.
- A **concept** page explains one mechanism, such as PIV slots or FIDO2 PIN/UV auth tokens, with at most one
  short illustrative fragment. Its first paragraph answers "when does this matter to me". Model:
  [PIV: PIN, PUK and management key](users-manual/applications/piv/pin-puk-management-key.md).
- A **how-to** states the goal, lists prerequisites including firmware and credentials, explains what the
  YubiKey does before showing code, and closes with what can fail: a table of the situation, what the code sees,
  and what to do, followed by any failure that needs more than a row.
- A **guide** page in the SDK programming guide explains one cross-cutting mechanism with a table of where it
  applies, a "what happens if" list per contract, and focused examples. Model:
  [Asking the user for PINs, keys and touch](users-manual/sdk-programming-guide/user-prompts.md).

The manual is read for understanding, not scanned for a signature. A page may run longer than the package
README on the same topic when each paragraph explains something the reader would otherwise have to infer; it
may not repeat a fact it already stated or narrate what the code plainly shows.

A how-to gives one complete example of the task. Use a runnable `Program.cs` when discovery, session lifetime,
interaction or several operations are part of what the reader needs to learn. Otherwise, state the prerequisites
and show the operation in a fragment that compiles with those prerequisites. Link to the application's first
complete example for setup. Keep security checks and resource cleanup visible in either form.

Before committing a page, compile every sample against the current source with warnings as errors. Compile a
program on its own and a fragment inside a method that supplies exactly what the fragment says it assumes.

- **Setup.** Use top-level statements. Show Ctrl+C handling when stopping matters to the task, such as watching
  for devices. Pass the caller's cancellation token in fragments. Short programs can use the default token.
- **Discovery.** Choose the call that expresses what the example needs. Restrict the scan to one interface only
  if the program needs no other interface. A predicate selects a key after the scan.

  | What the example needs | Call on `YubiKeyManager` |
  | --- | --- |
  | A connected key | `FindFirstAsync()` |
  | A key if one is present | `FindFirstOrDefaultAsync()` |
  | A known serial number | `FindFirstOrDefaultAsync(k => k.SerialNumber == serial)` |
  | Only the smart card interface | `FindFirstAsync(interfaces: ConnectionType.SmartCard)` |
  | A list of keys | `FindAllAsync()` |
  | Insertion and removal events | `WatchAsync(ct)` |

- **Single operations.** Look for an extension on `IYubiKey` first. Show the session when its lifetime,
  authentication, prompts or state across calls matter.
- **SDK types.** Use the SDK's models, parsers and status checks instead of recreating them in the sample.
- **Focus.** Give the main example one result. Move argument parsing, presentation choices and optional variants
  out of the way of the operation. Keep authorization, trust checks and confirmation of destructive changes in code.
- **Helpers.** Show a fragment when a helper would just repeat the SDK call. Keep helpers for distinct tasks such
  as verifying a certificate chain or asking the person to choose an account.
- **Failures.** Catch an exception when the example teaches how to handle it, recover or clean up. Describe other
  failures in the table.
- **Types and missing values.** Use `var` when the type is clear. Spell out types when the distinction matters.
  Handle missing values where they arise. Treat a missing flag as false only if both mean the same thing.

Facts about the YubiKey itself (firmware rules, defaults, retry behavior, what a reset erases) may come from
the v1 manual on the `develop` branch or from Yubico product documentation when the SDK source does not cover
them; the v2 source wins where the two disagree. Facts about the SDK come only from the current source and
its tests. State either kind plainly; the page does not say where a fact came from.

Protocol detail that most readers skip belongs in the application's command reference pages, not inline.
Each application section ends with Related: the package README, the example tool, and the migration recipe.
The manual states conditions itself; it does not link `docs/architecture/` or `docs/research/`.

**Check:** Can a reader who has never used this application finish the how-to in order? Does each concept
page answer "when does this matter to me" in its first paragraph?

## Architecture docs

Architecture docs explain how the SDK is built and why. They are read by a maintainer, or by an integrator who
needs to understand the design before relying on it. They cover the rationale, constraints, and trade-offs of
the current design. Diagrams, the architecture map, and their evidence follow the architecture lane in [live
documentation governance](live-documentation-governance.md).

**Check:** Does the reader understand why the design is the way it is, and which constraints a change must
respect? Does the text describe the current design rather than how it was reached?

## Migration from v1

The migration documents are read by a developer with a working v1 application who is deciding whether to move
to v2, or moving it. `docs/migration/` maps each v1 API to its v2 equivalent, and updates to it follow the
migration lane in [live documentation governance](live-documentation-governance.md).
[`docs/v1-to-v2-comparison.md`](v1-to-v2-comparison.md) sorts the differences by status, and
[`docs/v2-highlights.md`](v2-highlights.md) summarizes what v2 offers a v1 user and what moving costs.

**Check:** Can a v1 developer find the v2 equivalent of what they use today, and the behavior that differs?

## Contributor guides

Contributor guides are read by a contributor building, testing, or porting the SDK. Each guide owns one topic
and states current practice: the commands, settings, and conventions, with procedures as numbered steps.

**Check:** Can a contributor complete the task with the commands and settings as written? Does the topic appear
only in this guide?

## Agent guidance

Agent guidance is read by a coding agent that scans for the rule or command relevant to its task. It keeps the
same voice and the same factual standard as human docs. Dense, scannable tables and lists suit this reader:
use them for rules, commands, and mappings. A module `CLAUDE.md` holds internal mechanics, invariants,
gotchas, and maintainer and test guidance. Skills are workflows: they link to the rules in this guide and the
other canonical documents rather than restating them. A `CLAUDE.md` may carry a one-line mandate, with a link
to the document that holds the rule. Link to sections of this guide by their `##` anchors only. File formats
are in [`docs/AI-DOCS-GUIDE.md`](AI-DOCS-GUIDE.md). The one deliberate copy is
`.github/commit-guidelines-copilot-autogenerate.md`: VS Code reads it as a single file, so it repeats the
message rules of [`docs/COMMIT_GUIDELINES.md`](COMMIT_GUIDELINES.md#5-commit-message-format) and names that
section as its source.

**Check:** Can an agent find the rule it needs, and does each rule appear once? Is every statement true of the
current code, with no residue of design history?

## Test names and comments

Tests and their comments are read by a maintainer looking at a failing test. Name each test for the behavior
under test, following the pattern in [`docs/TESTING.md`](TESTING.md#use-descriptive-test-names). Tests cover
behavior the code has; a proposal that was dropped leaves no test or name behind. Keep a test if any assertion
would fail under a plausible regression of current behavior, and name it for that behavior; delete it only when
every assertion guards a design that no longer exists. A test may name the ticket
it reproduces, for example with an `Audit` trait. Comments in tests follow [Code comments](#code-comments).

**Check:** Does the test name tell the maintainer which behavior broke?

## Change notes

Change notes are read by a colleague who has not followed the work and needs to decide what to do next. Each
one except a status comment has two sections. The human section comes first and gives the reader only what
their decision needs, in this order:

1. What was wrong, described by its effect: "valid keys were rejected", not "used DP storage width".
2. What changes.
3. What the reader should do: close it, review it, decide something, or nothing.

The human section is usually two to five sentences. "We" means the team, and contractions are fine. Mention
outstanding work only if it changes the reader's decision, and leave out asides about checks that were skipped.
Summarize evidence in one sentence, such as "Tests cover both cases". Link anything the reader is asked to act
on, and put links last.

The agent notes follow, kept separate: in `<details>` on GitHub, and under a final **Technical details** heading
in Jira, kept to acceptance criteria, key decisions, and links, with detailed evidence in the PR. The commit
form is in [`docs/COMMIT_GUIDELINES.md`](COMMIT_GUIDELINES.md). Agent notes carry the exact detail a reviewer or
another agent needs; the `docs-write-change-notes` skill lists what they contain.

**Check:** Does the human section make sense to someone who has not followed the work, and can they tell what
to do next? Is anything they must act on linked? Are the agent notes separate, and free of secrets?

## Historical records

Historical records are read by a maintainer looking for the evidence or reasoning behind a past decision.
Preserve historical meaning and clearly identify status; avoid implying current authority. State the status at
the top (for example, proposed, approved, or superseded) and what the record reflects, such as a date or
commit.

**Check:** Can a reader tell at a glance whether the record is current, and where current guidance lives?

## Example 1: API reference

Source: `src/Oath/src/IOathSession.cs`, `IsLocked` documentation. The file carries the revised wording.

### Original

> Gets whether the **current session** is locked and must call `ValidateAsync` before protected operations can be performed.
>
> This reflects only the current session's unlock state, not whether the device has a password configured at all: it starts `true` when the device has a password configured, and becomes `false` once `ValidateAsync` succeeds — even though the device remains password-protected for the next session. To check whether the device has a password configured, independent of this session's unlock state, use `IsPasswordProtected` instead.

### Revised wording

> Gets whether the current session must be unlocked before performing protected operations.
>
> When a password is configured, the session starts locked. Call `ValidateAsync` to unlock it. Successful validation sets this property to `false` without removing the password.
>
> To check whether a password is configured, use `IsPasswordProtected`.

### Editorial lesson

State the contract first, then explain the state transition in the order the caller encounters it. Preserve the difference between unlocking a session and removing password protection. Shortening to “Gets the session lock state” would lose useful guidance.

## Example 2: usage guide

Source: `src/Oath/README.md`, introduction to password protection. The file carries the revised wording.

### Original

> `DeriveKey` runs PBKDF2 over the device salt, so it needs a live session. Both buffers are yours to zero.

### Revised wording

> Use `DeriveKey` on an open OATH session to derive an access key from a UTF-8-encoded password. The method uses the device’s salt.
>
> You own both the password buffer and the returned key. Clear each with `CryptographicOperations.ZeroMemory` when it is no longer needed, including when an operation fails. The example below uses a `finally` block to clear both buffers.

### Editorial lesson

Start with the task, name both buffers, and make cleanup actionable. The longer wording requires less inference. The exact derivation algorithm belongs in the API reference when it does not help the immediate task.

## Example 3: reviewer caveats in API reference

Source: `src/Core/src/Abstractions/IYubiKey.cs`, `IYubiKey.Name` documentation. The file carries the revised
wording; the original is an earlier draft.

### Original

Excerpts from the remarks:

> The first such result used for this snapshot establishes its name permanently, after serial consistency
> checks. Missing optional fields do not defer establishment. […] Older firmware has Rust-compatible display
> naming without changing the SDK's minimum supported firmware of 5.0. No preview designation is added.
>
> […] Retained and removed objects may expose historical information. This property does not check presence,
> open a connection, or refresh data. Separate DeviceName and CachedDeviceInfo getter calls do not provide an
> atomic pair.
>
> […] A UI placeholder is not an established name.

### Revised wording

> Gets the product name to display for this YubiKey, for example "YubiKey 5C NFC", or `null` until device
> information is available.
>
> Use the name only as a display label. It is computed from `CachedDeviceInfo` each time it is read, so it
> always matches the device information the SDK currently holds. To identify a device, use `SerialNumber`; to
> check what it supports, use `CachedDeviceInfo`.

### Editorial lesson

The original answers its reviewers: it cites the reference implementation, lists what the property does not do,
and records design choices such as the missing preview designation and the absence of an atomic pair. A caller
needs to know when the value appears, what to use it for, where it comes from and so when it can change, and
what to use for identity and features instead. Said positively, each fits in a sentence.

## Example 4: a negative turned into an instruction

Source: `src/Core/src/Devices/DeviceInfo.cs`, `DeviceInfo.Name` documentation. The file carries the revised
wording; the original is an earlier draft.

### Original

Excerpts from the remarks:

> An absent, empty, or invalid UTF-8 value produces null without rejecting otherwise valid device information.
> Valid text is preserved without trimming, normalization, or localization. […] This property alone does not
> establish a device name.

### Revised wording

> The product name the device reports, or `null` when it reports none.
>
> Not every key reports a name. To get a name to display for any key, use `IYubiKey.Name`.

### Editorial lesson

A bare "not" leaves the reader to work out what to do instead. "This property alone does not establish a device
name" tells the reader what they won't get; the revision says what to use. The other negatives describe decoding
details a caller does not act on, so the shipped reference leaves them out.


## External references

Use these as supporting guidance, not sources of SDK behavior:

- Primary prose reference: [Google developer documentation style highlights](https://developers.google.com/style/highlights).
- Supporting clarity guidance: [Microsoft: simple and human](https://learn.microsoft.com/en-us/style-guide/brand-voice-above-all-simple-human).
- Document-purpose guidance: [Diátaxis](https://diataxis.fr/).

The examples in this guide settle routine voice questions. External guides do not justify repeated preference-driven rewrites or an unsolicited repository-wide reorganization.

## Editorial acceptance check

Can the intended reader find the main point, understand the necessary conditions, identify their responsibilities, and act correctly without reconstructing the implementation? Is each remaining explanation useful in this location? Has any shortening made the text cryptic or inaccurate?

Then apply the **Check:** at the end of the section for the kind of text you wrote.
