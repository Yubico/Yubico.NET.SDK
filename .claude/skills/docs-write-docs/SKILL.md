---
name: write-docs
description: Use when writing or editing text stored in the repo - XML docs, code comments, exception or log messages, a module README or PACKAGE_README, anything under docs/, a CLAUDE.md, the text of a skill or agent (load `write-skill`/`write-agent` for the file structure), or test names - finds the docs/WRITING-STYLE.md section for that reader (for PRs, issues, commits and Jira use write-change-notes)
---

# Write Docs

## Overview

Find the section of [`docs/WRITING-STYLE.md`](../../../docs/WRITING-STYLE.md) for the file you are editing,
check each claim against the code, write, then run that section's check and `docs-qa`. The guide holds every
writing rule; this skill is the order in which to apply them.

**Core principle:** One file, one reader, one section of the guide. Everything that reader does not need goes
to the home the guide gives it.

## Use when

**Use this skill when:**
- Writing or editing XML documentation, `//` comments, or exception and log messages
- Writing or editing a module `README.md` or `PACKAGE_README.md`, the root `README.md`, or anything under `docs/`
- Writing or editing a root, module or test `CLAUDE.md`, a skill, or an agent file
- Naming tests or commenting them
- Creating a module or test directory that needs its own README and `CLAUDE.md`

**Don't use when:**
- Writing a PR description, GitHub issue, commit message, Jira text or status comment (use `write-change-notes`)

To create a skill or agent, load `write-skill` or `write-agent` first for the file structure, then use this skill
for the text.

## Process

1. **Find the section for the file.**
   Find the file in [Which section to read](../../../docs/WRITING-STYLE.md#which-section-to-read) and read that
   section. If the text includes code, also read [Code examples](../../../docs/WRITING-STYLE.md#code-examples).

2. **Read the rules.**
   Read [Voice](../../../docs/WRITING-STYLE.md#voice),
   [Editorial rules](../../../docs/WRITING-STYLE.md#editorial-rules),
   [Qualifications and caveats](../../../docs/WRITING-STYLE.md#qualifications-and-caveats), and the section
   from step 1. For XML documentation, also read
   [Example 3](../../../docs/WRITING-STYLE.md#example-3-reviewer-caveats-in-api-reference) and
   [Example 4](../../../docs/WRITING-STYLE.md#example-4-a-negative-turned-into-an-instruction).

3. **Check every claim against the current code.**
   Read the member, its callers and its tests on the current branch. A design, plan, ticket or PR description
   tells you what was intended; the code tells you what to write.

4. **Write for the section's reader, and move the rest.**
   For each sentence the reader does not need, find its home in
   [Where content belongs](../../../docs/WRITING-STYLE.md#where-content-belongs) and put it there. If the file
   already has a section the guide rules out, such as notes on changes between alpha builds, don't add to it;
   removing it is a separate change.

5. **Run the checks.**
   Answer the section's **Check:** questions, then the
   [Editorial acceptance check](../../../docs/WRITING-STYLE.md#editorial-acceptance-check). Revise until each
   answer is yes.

6. **Run the tools.**
   Run `dotnet toolchain.cs -- docs-qa`. What it scans and checks is in
   [`TOOLCHAIN.md` § Documentation QA](../../../TOOLCHAIN.md#documentation-qa). If you edited `.cs` files,
   build with the `build-project` skill: XML documentation is generated and warnings are errors, so a broken
   `cref` fails the build.

## New module or test directory

1. For a module, create `src/<Module>/README.md` following
   [Package README](../../../docs/WRITING-STYLE.md#package-readme). If the module is packed, create
   `src/<Module>/PACKAGE_README.md` following [Package page](../../../docs/WRITING-STYLE.md#package-page).
2. Create `src/<Module>/CLAUDE.md` in the submodule format of
   [`docs/AI-DOCS-GUIDE.md`](../../../docs/AI-DOCS-GUIDE.md) (section 4, "Submodule CLAUDE.md"), with the
   content [Agent guidance](../../../docs/WRITING-STYLE.md#agent-guidance) assigns to a module `CLAUDE.md`.
3. For a test directory with its own harness or setup, create `src/<Module>/tests/CLAUDE.md` in the same
   format. Add `src/<Module>/tests/README.md` when contributors need steps to run or set up the tests.
4. Add the module to the module table in the root [`CLAUDE.md`](../../../CLAUDE.md) and to the package table in
   the root [`README.md`](../../../README.md).

Skip a file when the directory has nothing of its own to say and its parent already covers it.

## Common mistakes

Each row links the rule it breaks.

| ❌ Mistake | Rule |
|---|---|
| Reviewer caveats in XML docs: "No preview designation is added", "not an atomic pair" | [Qualifications and caveats](../../../docs/WRITING-STYLE.md#qualifications-and-caveats); [Example 3](../../../docs/WRITING-STYLE.md#example-3-reviewer-caveats-in-api-reference) |
| Provenance in XML docs or comments: "Rust-compatible", "based on", commit hashes, ticket keys | [Qualifications and caveats](../../../docs/WRITING-STYLE.md#qualifications-and-caveats) |
| A bare "does not" where the reader needs an instruction | [Example 4](../../../docs/WRITING-STYLE.md#example-4-a-negative-turned-into-an-instruction) |
| Test names, evidence or "maintainer verification" in XML docs or a README | [Where content belongs](../../../docs/WRITING-STYLE.md#where-content-belongs) |
| A README or usage guide that links `docs/research/` or names `CLAUDE.md` | [Where content belongs](../../../docs/WRITING-STYLE.md#where-content-belongs) |
| "Now", "previously" or alpha-to-alpha changes in active docs | [Editorial rules](../../../docs/WRITING-STYLE.md#editorial-rules) |
| A skill or `CLAUDE.md` that restates a guide rule instead of linking it | [Agent guidance](../../../docs/WRITING-STYLE.md#agent-guidance) |

## Verification

- [ ] Read Voice, Editorial rules, Qualifications and caveats, and the one section for the file
- [ ] Every claim matches the code on the current branch
- [ ] The section's **Check:** and the Editorial acceptance check pass
- [ ] Content the reader does not need is in its home from Where content belongs, or removed
- [ ] `dotnet toolchain.cs -- docs-qa` passes
- [ ] After `.cs` edits, the build shows 0 warnings and 0 errors

## Related Skills

- `write-change-notes` - PR descriptions, issues, commit message bodies, Jira and status comments
- `write-skill`, `write-agent` - file structure for a new skill or agent
- `build-project` - building after `.cs` edits
