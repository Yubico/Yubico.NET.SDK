# Migration Documentation Post-Merge Prompt

You are updating v1-to-v2 migration documentation after changes landed on the `yubikit` branch.

## Branch and Range Rules

- Use `develop` at `731225e0f1747f9d54e621409e24017d14503ba5` as the v1 baseline.
- Treat `yubikit` as the authoritative v2 integration branch.
- Analyze only the supplied post-merge range from `docs/migration/.state.yml` `last_analyzed_commit` to current `HEAD`, normally `last_analyzed_commit..HEAD`.
- Scheduled reconciliation compares the pinned v1 baseline with current v2.
- Do not push directly to `yubikit`. The workflow opens a documentation PR.
- Advance `docs/migration/.state.yml` `last_analyzed_commit` after successful analysis. If there is no migration impact, update only the state file.

## Required Inputs

Read the deterministic context files produced under `.migration-context/`:

- `.migration-context/context-summary.md`
- `.migration-context/changed-files.txt`
- `.migration-context/diff.patch`
- `.migration-context/public-api-candidates.txt`
- `.migration-context/api-added.txt`
- `.migration-context/api-removed.txt`
- `.migration-context/package-changes.txt`
- `.migration-context/namespace-changes.txt`
- `.migration-context/session-patterns.txt`
- `.migration-context/v1-symbol-candidates.txt`
- `.migration-context/existing-map-hits.txt`
- `.migration-context/docs-coverage-hits.txt`
- `.migration-context/migration-state.txt`

Read and preserve the existing migration artifacts:

- `docs/migration/v1-to-v2.md`
- `docs/migration/v1-to-v2-map.yml`
- `docs/migration/.state.yml`

## Anti-Hallucination Rules

- Update docs only for migration-relevant changes supported by the supplied range or reconciliation evidence.
- V2 is unreleased. Update the existing guide and map in place to describe migration from v1 to current v2. Exclude alpha-to-alpha instructions, comparisons to earlier v2 builds, and dated change logs.
- Do not invent type, member, package, or behavior mappings.
- Preserve the `Common Migration Recipes` section in `docs/migration/v1-to-v2.md`. Add or update recipes only when both the v1 and v2 sides are supported by source evidence, and use the existing format: scenario heading, `V1` snippet, `V2` snippet, and `Migration notes` bullets.
- Every new recipe must have a corresponding source-backed `v1-to-v2-map.yml` entry or reuse an existing precise map entry. If the evidence is incomplete, keep the recipe out of the guide and add a manual-review item instead.
- Cite a mapping ID in the guide with a map: prefix inside a Markdown code span, for example `map:core-find-first-discovery-helpers`. Leave ordinary inline code unmarked.
- Mark uncertain mappings as manual-review with `status: manual` or `status: unknown` and `confidence: low` or `medium`.
- Never claim automatic migration for lifecycle, transport, security-sensitive, protocol, exception-contract, or behavior-dependent changes unless the evidence is direct and unambiguous.
- Treat internal-only changes as `none`; advance only the watermark.
- Keep all generated documentation ASCII-only.

## Confidence and Mapping Requirements

For every new or changed map entry include:

- `status`: `automatic`, `assisted`, `manual`, `removed`, or `unknown`.
- `confidence`: `high`, `medium`, or `low`.
- `migration_kind`: package, namespace, type, member, construction, async lifecycle, behavior, transport, command, or removal.
- `evidence`: source paths or symbols supporting the mapping.
- `last_reviewed_commit`: the current analyzed `HEAD` commit.

Use `manual` or `unknown` when evidence is incomplete.

## Output Expectations

Make the smallest documentation-only changes needed, limited to:

- `docs/migration/v1-to-v2.md`
- `docs/migration/v1-to-v2-map.yml`
- `docs/migration/.state.yml`

Then provide a PR-ready summary with:

1. Analyzed refs and range.
2. Migration impact classification: `none`, `low`, `medium`, or `high`.
3. Files changed.
4. Supported findings and evidence.
5. Manual-review items that remain.
6. Whether `last_analyzed_commit` was advanced, and to which commit.

If no migration-relevant changes are present, advance only `docs/migration/.state.yml` to the analyzed `HEAD`.
