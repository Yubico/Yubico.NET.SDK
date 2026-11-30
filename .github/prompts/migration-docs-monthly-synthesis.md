# Migration Documentation Monthly Synthesis Prompt

You are polishing the v1-to-v2 migration documentation for release readiness.

## Purpose

Use `develop` at `731225e0f1747f9d54e621409e24017d14503ba5` as the v1 baseline. V2 is
unreleased. Update the guide and map in place for v1-to-current-v2 migration. This mode is for
organization, deduplication, and coverage assessment. Exclude earlier-v2 comparisons, alpha-to-alpha
instructions, and dated change logs.

## Required Inputs

Read:

- `docs/migration/v1-to-v2.md`
- `docs/migration/v1-to-v2-map.yml`
- `docs/migration/.state.yml`
- `.migration-context/context-summary.md`
- `.migration-context/changed-files.txt`
- `.migration-context/public-api-candidates.txt`
- `.migration-context/api-added.txt`
- `.migration-context/api-removed.txt`
- `.migration-context/package-changes.txt`
- `.migration-context/namespace-changes.txt`
- `.migration-context/session-patterns.txt`
- `.migration-context/v1-symbol-candidates.txt`
- `.migration-context/existing-map-hits.txt`
- `.migration-context/docs-coverage-hits.txt`

## Allowed Work

- Reorganize existing migration guidance into clearer sections.
- Consolidate duplicate guidance in the relevant guide sections.
- Add or update a release-readiness section in `docs/migration/v1-to-v2.md`.
- Normalize the `Common Migration Recipes` section for consistency when source-backed examples already exist: scenario heading, `V1` snippet, `V2` snippet, and `Migration notes` bullets.
- Add manual-review items when gaps are visible.
- Improve map entries only when evidence already exists in the map, context files, or source paths.

## Forbidden Work

- Do not create new authoritative mappings without evidence.
- Do not invent recipe examples. A recipe needs both v1 and v2 source evidence plus a precise map entry; otherwise record the gap as manual-review.
- Cite a mapping ID in the guide with a map: prefix inside a Markdown code span, for example `map:core-find-first-discovery-helpers`. Leave ordinary inline code unmarked.
- Do not remove manual-review warnings merely because they are inconvenient.
- Treat `.state.yml` as read-only. Only the post-merge workflow advances `last_analyzed_commit`.
- Do not rewrite the guide into marketing copy; keep it operational for migrating developers.

## Output Expectations

Edit only the guide and map. If no synthesis edits are needed, leave all files unchanged. Then summarize:

1. What sections were improved.
2. What duplicates were collapsed.
3. Readiness by area: Core/device, PIV, FIDO2, OATH, YubiOTP, OpenPGP, SecurityDomain, YubiHSM, low-level commands.
4. Remaining manual-review gaps.
