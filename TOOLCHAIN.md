# Build Script

This project uses a .NET 10 C# script for build automation with Bullseye task runner.

## Prerequisites

- .NET 10 SDK, 10.0.300 or newer (pinned by `global.json`; `toolchain.cs` and the metric scripts use the `#:include` directive)
- Bash for `docs-inventory` and `docs-architecture` (macOS/Linux, Git Bash, or WSL)

## Usage

Run targets with:
```bash
dotnet toolchain.cs [target]
dotnet toolchain.cs -- [target] [options]
```

### When to Use `--` Separator

The `--` separator tells the .NET file runner to pass arguments to the script instead of interpreting them. It is required before every script long option, including `--project`; otherwise the runner can reject the command because it sees both `--project` and the script file.

```bash
# These work WITHOUT -- (target names only)
dotnet toolchain.cs build

# These REQUIRE -- (every script long option)
dotnet toolchain.cs -- --help          # --help conflicts with dotnet's help
dotnet toolchain.cs -- -h              # Same issue
dotnet toolchain.cs -- test --project Piv
dotnet toolchain.cs -- build --clean

# Put -- before the target whenever the script receives a long option
dotnet toolchain.cs -- build --project Piv --clean
```

**Rule:** Use `dotnet toolchain.cs -- <target> <script-long-options>` for any script `--option`. Target-only commands may omit the separator. The other examples in this guide, and the commands in the other guides, `CLAUDE.md` files and skills, always include it, so adding an option never means moving it.

### Targets and Options

The script generates its own lists from the code that runs, so they are always current:

```bash
dotnet toolchain.cs                    # no target: short usage and the target list (runs nothing)
dotnet toolchain.cs -- --help          # targets, options, filter syntax, how to read the output
dotnet toolchain.cs -- --list-tree     # targets and what each one runs first
```

Two behaviours worth knowing:

- With no target the script prints usage and exits; it does **not** run `default` (test + publish, which adds a NuGet source). Name `default` explicitly to run it.
- `--clean` with `build` cleans and rebuilds from scratch (`--no-incremental`), only the `--project` matches when one is given. Use it to rule out stale incremental diagnostics. With `clean` it also runs `dotnet clean`.
- Typos get a suggestion (`tset` → "Did you mean 'test'?") and exit code `2`, as does an option missing its value.

### Examples

```bash
# Show help (requires -- to avoid dotnet intercepting --help)
dotnet toolchain.cs -- --help

# Clean artifacts
dotnet toolchain.cs -- clean

# Build the solution
dotnet toolchain.cs -- build

# Build specific project (partial match)
dotnet toolchain.cs -- build --project Piv

# Run tests
dotnet toolchain.cs -- test

# Validate active documentation hygiene
dotnet toolchain.cs -- docs-qa

# Generate report-only active documentation inventory
dotnet toolchain.cs -- docs-inventory

# Run tests for specific project with filter
dotnet toolchain.cs -- test --project Piv --filter "Method~Sign"

# Run tests with code coverage (all unit test projects)
dotnet toolchain.cs -- coverage

# Rank methods by CRAP score using the collected coverage
dotnet toolchain.cs -- crap
dotnet toolchain.cs -- crap --crap-args "--top 50 --json artifacts/crap/crap.json"

# Check the complexity of the methods you changed (pre-commit gate)
dotnet toolchain.cs -- complexity
dotnet toolchain.cs -- complexity --complexity-args "--module Piv"

# Run integration tests for a specific module
dotnet toolchain.cs -- test --integration --project Piv

# Quick smoke test (skips slow RSA keygen and user-presence tests)
dotnet toolchain.cs -- test --integration --project Piv --smoke

# Create and publish packages with custom version
dotnet toolchain.cs -- publish --package-version 1.0.0-preview.2

# Dry run to see what would be published
dotnet toolchain.cs -- publish --dry-run

# Full clean build (delete artifacts, then build)
dotnet toolchain.cs -- clean build
```

## Script Layout

`toolchain.cs` is the only entry point. It parses the options, registers every target, and hands over to Bullseye; the targets themselves live in `scripts/toolchain/` and are pulled in with `#:include`:

| File | Contents |
|---|---|
| `Conventions.cs` | Constants: solution, configuration, artifact paths, trait names, runner marker strings |
| `Options.cs` | The single option table: parsing, the arguments hidden from Bullseye, and `--help` all read it |
| `Context.cs` | `ToolchainContext`: repository root, parsed options, discovered projects |
| `Discovery.cs` | Project and active-documentation discovery, `--project` matching |
| `Output.cs` | Console helpers, test summary, generated `--help` |
| `Process.cs` | `Exec`, `Dotnet` and `Bash`: every process the toolchain starts, with its output saved per step |
| `RunLog.cs` | Run logs under `artifacts/toolchain/`, target/project bookkeeping, the RESULT block and `result.json` |
| `Results.cs` | `ProjectResult`/`Outcome`, `TestCounts`, `FailedTest` (parses failing tests from runner output), and the shared pass/fail gates |
| `TargetRegistry.cs` | Registers Bullseye targets and records them for `--help` |
| `Usage.cs` | Validates targets and options before anything runs; suggests the closest name for a typo |
| `BuildTargets.cs` | `clean`, `restore`, `build`, `test-infrastructure-qa`, `native-aot-contract-qa`, opt-in `linux-hid-verification-publish` |
| `TestTargets.cs` | `test`, `resilience`, `--filter` translation for xUnit v2/v3 |
| `CoverageTargets.cs` | `coverage`, `crap`, `complexity` |
| `BenchmarkTargets.cs` | `benchmark` |
| `DocsTargets.cs` | `docs-qa`, `docs-inventory`, `docs-architecture` |
| `PackageTargets.cs` | `pack`, `pack-existing`, `setup-feed`, `publish`, `publish-remote` |

Every target stays in one process so Bullseye can resolve dependencies across areas (`pack` depends on `build`).

### Rehearse a beta locally

Use a clean worktree with Python 3 and an empty `artifacts/packages` directory. Run from the root:

```bash
version=2.0.0-beta.1
python3 -B scripts/beta/test_beta.py
dotnet toolchain.cs -- docs-qa
YubiKitBetaVersion="$version" dotnet toolchain.cs -- build --clean
YubiKitBetaVersion="$version" dotnet toolchain.cs test
python3 scripts/beta/beta.py pack "$version"
python3 -B scripts/beta/consume.py "$version"
```

`pack-existing` skips the build so the packages contain the exact assemblies submitted for packing.
The consumer check uses a fresh package cache, the staged packages and nuget.org. Neither script signs
or publishes. The list of shipping assemblies lives in `.github/scribe/sdk-assemblies.yaml`.

In `build.yml`, manually dispatch with `release` unchecked for the same unsigned rehearsal. Only select
`release` on `yubikit` to request both Scribe rounds and the `nuget-org` deployment. Supply the full
approved commit in `expected_commit` for publication. The workflow stops if the branch moved. If publication
stops partway through, rerun the failed publish job in the original run to reuse the signed artifacts.

- **New target:** call `TargetRegistry.Define(name, description, …)` in the matching `*Targets.cs` file. The description appears in `--help` and `--list-targets`.
- **New option:** add it to the table in `Options.cs` and read it in `ToolchainContext.FromArgs`. It is then hidden from Bullseye and listed in `--help` automatically.
- **New file:** add its `#:include` line to `toolchain.cs`.

## Target Dependencies

`dotnet toolchain.cs -- --list-tree` prints them. `clean` and `default` only run when named.

## Output

- **Packages**: `artifacts/packages/*.nupkg`
- **Coverage reports**: `artifacts/coverage/**/coverage.cobertura.xml`
- **CRAP report**: `artifacts/crap/crap.json` (when `--json` is passed)
- **Complexity report**: wherever `--complexity-args "--json <path>"` points
- **Local NuGet feed**: `artifacts/nuget-feed/`
- **Run logs**: `artifacts/toolchain/runs/<time>-<targets>/`, newest at `artifacts/toolchain/latest/`

## Reading the Output

The toolchain is mostly driven by AI agents and CI, so its output is built to be read without guessing.

**Every run ends with a RESULT block.** Read that, not the lines above it:

```text
============================================================
RESULT: FAILED  (dotnet toolchain.cs -- test --project Management.UnitTests)
Targets:
  ✓ test-infrastructure-qa     0.0s
  ✗ test                       1.9s  1 test project(s) failed
Projects (test):
  ✗ FAIL      Management.UnitTests  2 test(s) failed
      - Yubico.YubiKit.Management.UnitTests.ZZProbeTests.ZZ_Fails_Equal: Assert.Equal() Failure: Values differ | Expected: 1 | Actual:   2
      - Yubico.YubiKit.Management.UnitTests.ZZProbeTests.ZZ_Throws: System.InvalidOperationException : boom
      output: artifacts/toolchain/runs/20261020-174154-059-test/01-test-Management.UnitTests.log
Totals: projects: 0 passed, 1 failed, 0 with no tests executed; tests: 89 executed, 2 failed, 0 skipped
Warnings: 0
Next: dotnet toolchain.cs -- test --project Management.UnitTests --filter "FullyQualifiedName~Yubico.YubiKit.Management.UnitTests.ZZProbeTests.ZZ_Fails_Equal|FullyQualifiedName~Yubico.YubiKit.Management.UnitTests.ZZProbeTests.ZZ_Throws"
Run log: artifacts/toolchain/runs/20261020-174154-059-test/run.log (result.json and step logs beside it; reprint this block: dotnet toolchain.cs -- last)
============================================================
```

- It is the only summary: each project appears once, with its failing tests and log nested under it.
- The exit code is `0` only for `RESULT: PASSED`. Usage errors (an unknown target or option) exit `2`.
- The first line of every run names its log (`▶ toolchain: test  (log: …/run.log)`), so a run cut short by a timeout can still be read. `dotnet toolchain.cs -- last` reprints the newest RESULT block without running anything.
- `Next:` re-runs only the tests that failed.
- `Warnings:` counts distinct compiler and MSBuild warnings, with a line per step giving the codes and the step log, e.g. `build-Management: 3 (CS1030 x2, CS0168)`. Warnings are not shown while running and never fail a run on their own. In this repository most compiler warnings are already errors (`TreatWarningsAsErrors`), so the count mainly catches NuGet/MSBuild warnings.
- A preflight no-match or a parsed all-skipped project is reported as `○ NO-TESTS`. The shared gate fails
  when every selected project has that outcome, not when just one does. An exit-zero process whose
  counts cannot be parsed, or whose parsed executed/skipped counts are both zero, can still be marked
  passed. Inspect every project's counts and raw log before claiming the requested tests executed;
  a green target alone does not establish that.
- `--project` that matches nothing fails and lists the valid names.
- Expected failures (failed tests or gates, usage errors, a failing command) print their message without a stack trace. A stack trace means a bug in the toolchain itself.

**While running**, each status line starts with a fixed marker:

| Marker | Meaning |
|---|---|
| `▶ target: <name>` | A target starts |
| `▶ RUN <command>` | A process starts. `output: <log>` follows when its output goes to a step log |
| `✓ PASS` | A project passed, with its test counts |
| `✗ FAIL` | A project failed, with the reason |
| `○ NO-TESTS` | A project executed no test |
| `! WARN` | A problem that did not stop the run |

Build and test output is not shown on the console. Only compiler and MSBuild error lines are shown, plus the last 30 lines when a command fails without one. `--verbose` streams everything. Report-style output (`crap`, `complexity`, `benchmark`, the docs scripts) is always shown. Project names omit the `Yubico.YubiKit.` prefix. Colours are off when output is redirected or `NO_COLOR` is set.

## Run Logs

Every run that executes a target is saved, so diagnostics can be read after the fact:

```text
artifacts/toolchain/
├── latest -> runs/20261020-170419-512-test     (symlink; latest.txt names it where symlinks are unavailable)
└── runs/
    └── 20261020-170419-512-test/
        ├── run.log                           all console output, with the command, git commit and runtime
        ├── 01-test-Management.UnitTests.log  the full output of each build/test/pack step
        ├── result.txt                        the RESULT block as printed (`last` shows it)
        └── result.json                       the RESULT block as JSON (targets, projects, failed tests, warnings, next)
```

- Only the 5 newest runs are kept. Older ones are deleted when a new run starts.
- `--help`, `--list-targets` and usage errors are not saved.
- `clean` deletes everything in `artifacts/` except `artifacts/toolchain/`.
- `result.txt` beside `run.log` is the RESULT block as printed; `dotnet toolchain.cs -- last` shows the newest one.
- While a run is active, `artifacts/toolchain/active-run.txt` names its process and log. A second run in the same checkout (parallel agents) prints `! WARN` because their builds can collide.
- `artifacts/` is gitignored.

Run logs retain the toolchain argument list in `run.log`, the RESULT text and `result.json`, with the
value following `--nuget-api-key` redacted. Review logs before sharing them.

## Analyzers and Formatting

- For routine development, run scoped `dotnet format` with `--include` so formatting fixes apply directly to staged files. For repository-wide rule changes and CI enforcement workflow, follow `docs/DEV-GUIDE.md`.
- Analyzer configuration details live in `docs/DEV-GUIDE.md`; review that guide before introducing new rules or suppressions.

## Documentation QA

Run `dotnet toolchain.cs -- docs-qa` to check active Markdown, the migration map, and package READMEs.

The target scans:

- root `*.md` files
- top-level `docs/*.md`
- `docs/usage/**`, `docs/troubleshooting/**`, and `docs/architecture/**`
- top-level `docs/migration/*.md`, including the historical gaps baseline for Markdown hygiene only
- module `src/**/README.md` and `src/**/CLAUDE.md`
- agent guidance: root `CLAUDE.md` and `AGENTS.md`, `src/**/CLAUDE.md`, `.claude/**/*.md`, `.github/*.md`, `.github/prompts/*.md` and `.agent/rules/*.md`

It intentionally excludes archived or planning material under `docs/archive`, `docs/completed`, `docs/plans`, `docs/research`, `docs/reviews`, `docs/specs`, and `docs/templates`.

Current checks:

- fenced code blocks (```` ``` ```` or `~~~`, closed by the same character at least as long) are balanced; the link and provenance checks skip their content, while the stale-pattern and agent-file checks also scan code examples
- local markdown links outside fenced code examples resolve to existing files or directories
- stale FIDO2 user-presence trait examples that do not use `Category=RequiresUserPresence` are rejected
- `docs/migration/v1-to-v2-map.yml` must parse as YAML with a non-empty `mappings` sequence and unique lowercase kebab-case IDs
- in the migration guide and migration prompts, a code span whose text starts with `map:` must contain
  exactly a lowercase kebab-case map ID after the prefix, for example `map:core-find-first-discovery-helpers`.
  Unmarked code spans are ignored. CommonMark rules allow matching backtick runs (including double
  backticks) and remove one surrounding space when present on both sides. Fenced code blocks opened
  with three or more backticks or tildes, and indented code blocks, are ignored for reference checking.
- human-facing docs (`README.md`, `PACKAGE_README.md` and `docs/usage/**`) do not reference the agent instruction files `CLAUDE.md` or `AGENTS.md`
- package readmes (`src/<Module>/PACKAGE_README.md` and the root `PACKAGE_README.md`) use absolute https links, and every repository link names the `YubiKitDocsBranch` branch from `Directory.Build.props`
- package-facing docs (root `README.md` and `PACKAGE_README.md`, `src/<Module>/README.md`, `src/<Module>/PACKAGE_README.md` and `docs/usage/**`), outside fenced code blocks, have no links into internal `docs/research/` material and no GitHub links pinned to a commit SHA (`blob`, `tree`, `commit` and `raw.githubusercontent.com`). A pinned link freezes a package reader on a revision that no longer matches the package and carries review provenance that belongs in the PR or commit; branch and tag links still pass. See `docs/WRITING-STYLE.md`
- the same package-facing docs contain no bare 40-hex commit SHAs, `YESDK-` ticket keys, local machine paths (`/tmp/`, `/home/`, `/Users/`, `C:\Users\`) or source-line citations of other-language files (`piv.py:1111`, `PivSession.java#L42`). Inline code spans are checked like prose
- `//` and `///` comments in shipping code (`src/<Module>/src/**/*.cs`, excluding `bin/`, `obj/` and generated files) contain no references into `docs/research/`, commit-pinned GitHub links, `YESDK-` ticket keys, local machine paths or other-language source-line citations. Bare 40-hex strings are allowed there because they can be SHA-1 test vectors; `/* */` comments are not checked. `//` inside string and char literals is not a comment, but the scan is line by line: verbatim and raw strings that span lines are not tracked, so a `//` on their continuation lines is checked as a comment
- agent guidance files not in the active set (`.claude/`, `.github/` and `.agent/`) also have balanced fenced code blocks, and their local markdown links outside fenced code examples resolve to existing files or directories
- every skill's `.claude/skills/<id>/SKILL.md` has single-line `name:` and `description:` frontmatter fields; `name` equals the folder name `<id>` and `description` starts with "Use when"
- in agent guidance and active docs, outside fenced code examples, every `.claude/skills/`, `.claude/agents/` or `.github/agents/` path exists; paths containing `<` or `*`, such as `.claude/skills/<id>/SKILL.md`, are placeholders and are skipped
- in the same files, outside fenced code examples, every backticked name of the form `domain-`, `workflow-`, `tool-`, `docs-`, `git-`, `review-` or `agent-` followed by lowercase letters, digits and hyphens is a skill folder in `.claude/skills/` or a toolchain target, such as `docs-qa`

Snippet compilation is not part of this target. README examples are treated as documentation samples whose local links and fences must stay valid; compile-time snippet validation needs a separate approved phase.

Use `dotnet toolchain.cs -- docs-list-active` to print the exact active documentation set consumed by `docs-qa`. Use `dotnet toolchain.cs -- docs-inventory` to regenerate `docs/docs-inventory-report.md`; the inventory is report-only triage input and must not be treated as an auto-rewrite instruction.

## Project Discovery

The build script recursively finds `.csproj` files and filters their paths:

- **Build/package candidates**: paths containing a `src` directory segment and `Yubico.YubiKit.`.
  Libraries normally live at `src/<Module>/src/Yubico.YubiKit.<Module>.csproj`, but this is not a
  strict-depth glob; tests and examples under the source tree can also match. Packaging excludes
  projects explicitly declaring `IsPackable=false`.
- **Test projects**: `src/<Module>/tests/Yubico.YubiKit.<Module>.UnitTests/*.csproj` and corresponding
  `.IntegrationTests` projects. Tests select unit projects by default; `--integration` adds integration
  projects to that selection rather than replacing unit projects.

This means you don't need to manually update the build script when adding new projects that follow the standard structure. Run `dotnet toolchain.cs -- --help` to see the current list of discovered projects.

## Native AOT Publish Verification

The all-module Native AOT publish workflow is
[`.github/workflows/native-aot.yml`](.github/workflows/native-aot.yml), which runs
`dotnet publish -p:PublishAot=true` directly against
[`verification/NativeAotVerification`](verification/NativeAotVerification), a minimal internal
console host that references every in-scope SDK library. Publishing checks reachable compilation and
linking; it does not execute every public API or qualify native/device behavior on every platform. See
[`docs/NATIVE-AOT.md`](docs/NATIVE-AOT.md) for the full support contract. To reproduce locally:

```bash
dotnet publish verification/NativeAotVerification/Yubico.YubiKit.NativeAotVerification.csproj \
  -c Release -r osx-arm64 --self-contained -p:PublishAot=true
```

The normal `build` target also validates that the exact ten supported SDK projects opt in and that
the verification host references and anchors each one.

Linux additionally has an **opt-in** `linux-hid-verification-publish` target for the standalone
[`LinuxHidRouteVerification`](verification/LinuxHidRouteVerification) host. It is not a dependency
of `build`, `test`, or `default`, and the host is outside the solution. Linux Native AOT CI invokes
it explicitly to retain no-hardware libc/reactor regression coverage in both JIT and AOT; this is
not a one-off local acceptance capture or a replacement for the all-module publish above.

```bash
dotnet toolchain.cs -- linux-hid-verification-publish
python3 verification/LinuxHidRouteVerification/capture.py --native-only
```

The target restores isolated JIT/AOT dependency trees, records inputs, publishes both without
implicit restore, and seals the unchanged inputs and resulting artifacts. Keep that transaction
intact: the capture rejects stale or unbound binaries. Publishing requires the Linux Native AOT
toolchain; it does not run hardware scenarios.

## Benchmark evidence

The manual `benchmark` target forwards `--benchmark-args` to the performance project. Use a dedicated
hardware rig: the ordinary hardware fixture picks the first view exposing the requested connection,
without enforcing a serial allow list or firmware 5.8. Discovery can probe other attached devices
before a benchmark selects its fixture. Record the actual key, firmware, transport and runtime with
each result rather than treating the fixture's error message as a checked prerequisite.

The async-boundary baseline separates invocation return from task-terminal timing. A watchdog-killed
child is censored, not a measured native cleanup success. Native duration and report count are not
observed. Its cached-package/deployed-file hash comparison also does not identify the process-loaded
library or its producer. Synthetic self-tests classify samples; they do not execute device lifecycles
or qualify every cancellation schedule. Keep these limits with any performance conclusion.

## Code Coverage

The `coverage` target picks a collector per project, because the two test platforms need different mechanisms:

| Test platform | Mechanism | Why |
|---|---|---|
| xUnit v3 / Microsoft Testing Platform | `coverlet.console` against the test executable | `--collect:"XPlat Code Coverage"` is a VSTest data collector and requires `Microsoft.NET.Test.Sdk`, which MTP projects deliberately omit. Using it aborts the run with a missing `testhost.deps.json`. |
| xUnit v2 | `dotnet test --collect:"XPlat Code Coverage"` | The VSTest data collector path. |

All unit test projects currently use MTP, so the second row is not exercised today; it remains for xUnit v2 projects.

`coverlet.runsettings.xml` is the single definition of coverage policy. The VSTest collector reads it directly, and `toolchain.cs` projects the same settings onto `coverlet.console` flags, so both paths filter identically. Change filters there, not in `toolchain.cs`.

Use `--project` to run coverage for a specific module.

`Microsoft.Testing.Extensions.CodeCoverage` is not used: it currently throws `TypeLoadException` against `xunit.v3` 3.0.0, whose `Microsoft.Testing.Platform.MSBuild` 1.7.3 dependency is not binary compatible with `Microsoft.Testing.Platform` 2.3.3. It also does not emit the per-method complexity that CRAP analysis reads.

## CRAP Scores

The `crap` target ranks methods by the CRAP (Change Risk Anti-Patterns) metric:

```
CRAP(m) = cc(m)^2 * (1 - cov(m))^3 + cc(m)
```

It runs `crap.cs`, which computes **source-level cyclomatic complexity** with Roslyn and takes only coverage from the Cobertura reports.

This deliberately differs from the "crap score" ReportGenerator shows for the same reports. ReportGenerator reads coverlet's `complexity` attribute, which is `Math.Max(1, branches.Count)` over recorded IL branch outcomes — a single `if` contributes 2. Measured on this repo the ratio to source complexity ranges from 0.5x to 6x with no stable multiplier, and it follows Roslyn codegen, so an SDK upgrade can move the numbers with no source change.

Pass script options through `--crap-args`:

```bash
dotnet toolchain.cs -- crap --crap-args "--top 50 --min-crap 15"
dotnet toolchain.cs -- crap --crap-args "--json artifacts/crap/crap.json"
dotnet toolchain.cs -- crap --crap-args "--module Piv"
dotnet toolchain.cs -- crap --crap-args "--changed"
```

The [scope options](#scope-options) narrow what is reported. Coverage is still correlated against every method, so the stale-coverage check keeps judging the whole report. `--changed` cannot be combined with `--baseline`; `--module` with `--baseline` filters both sides to the same modules.

### Two complexity axes

CRAP is driven by cyclomatic complexity, which answers *how many paths* — not *how risky is this to change*. Those diverge badly on lookup tables, so the report also computes **cognitive complexity** (SonarSource rule S3776).

| method | cyclomatic | cognitive | reading |
|---|---:|---:|---|
| `SCardException.GetErrorString` | 69 | 1 | a flat status-word table: large, obvious |
| `LinuxHidIOReportConnection.ParseReportSizes` | 13 | 24 | a nested parser: small, genuinely hard |

Cognitive complexity applies three rules that produce this split: a `switch` increments **once** regardless of arm count, nesting compounds, and readable shorthand (`??`, `??=`, `?.`) is ignored.

Filter with both to get the actionable set, which avoids maintaining a hand-written ignore list of "big but harmless" methods:

```bash
dotnet toolchain.cs -- crap --crap-args "--min-crap 8 --min-cognitive 15"
```

`--min-cognitive` defaults to 15, which is Sonar's own threshold for S3776.

### Cyclomatic complexity rules

The rules follow the [SonarQube C# specification](https://docs.sonarsource.com/sonarqube-server/user-guide/code-metrics/metrics-definition), so the numbers are comparable to any SonarQube report: base 1 per member, plus one for each conditional expression, conditional access (`?.`), switch case or switch-expression arm, `and`/`or` pattern, `do`/`for`/`foreach`/`if`/`while`, and `??`/`??=`/`||`/`&&`.

**One deliberate deviation:** `catch` clauses and `when` guards also increment. SonarQube's C# list omits them; textbook McCabe and the original crap4j both count them, and an exception handler is a real alternate path. This repo has 186 catch clauses, so the difference is material and is stated here rather than hidden.

`default:` and the `_` switch-expression arm do not increment, since neither adds an independent path.

Cognitive complexity does not implement the recursion increment, which needs a semantic model; directly recursive methods score one low.

Verify every rule against its golden fixtures with `dotnet crap.cs --self-check` (94 fixtures, several taken from the SonarSource white paper; they also cover the module report, the scope options, and the base comparison and markdown section used by `complexity`).

The CRAP report has no CI gate and no baseline ratchet. The soft gate for day-to-day work is the complexity check below, which leaves coverage out on purpose.

## Complexity check

The `complexity` target flags methods with **cyclomatic complexity above 10** or **cognitive complexity above 20**, the two axes described above. It measures source only: no build, no tests, and no coverage, so a warm run takes a few seconds. It exists to keep the codebase easy to read for people and agents, not to chase a coverage number.

```bash
dotnet toolchain.cs -- complexity                                             # methods you changed vs HEAD (pre-commit)
dotnet toolchain.cs -- complexity --complexity-args "--base $(git merge-base HEAD origin/yubikit)"
dotnet toolchain.cs -- complexity --complexity-args "--module Piv"            # whole module
dotnet toolchain.cs -- complexity --complexity-args "--module Piv --changed"  # changed lines in Piv
dotnet toolchain.cs -- complexity --complexity-args "--all"                   # whole shipping SDK
```

The script runs directly too: `dotnet complexity.cs [options]`.

| Option | Default | Meaning |
|---|---|---|
| `--changed` | on unless `--all` or `--module` | methods overlapping changed lines |
| `--base <ref>` | `HEAD` | comparison ref; implies `--changed` |
| `--module <Name>` | all | repeatable module filter |
| `--all` | off | whole shipping SDK |
| `--max-cyclomatic <n>` | 10 | flag when cyclomatic > n |
| `--max-cognitive <n>` | 20 | flag when cognitive > n |
| `--top <n>` | 25 | rows in the console table |
| `--json <path>` | off | write every in-scope method as JSON |
| `--fail-on-findings` | off | exit 3 when a finding needs action |
| `--markdown` | off | print a GitHub markdown section instead of the console table |
| `--link-base <url>` | off | with `--markdown`, link each method to `<url><path>#L<start>-L<end>` |

In a changed scope, each flagged method is compared with the same member in the base version of its file:

| Status | Meaning | Action |
|---|---|---|
| new | the method or its file did not exist at the base | simplify it, or justify it |
| worse | cyclomatic or cognitive complexity went up | simplify it, or justify it |
| unchanged | both scores are the same | optional: existing debt you touched |
| improved | neither score went up, and at least one went down | optional |

To justify a method instead of simplifying it, add a line to the commit message; the report prints a template for each method that needs action:

```
Complexity-Justification: PivSession.PutKeyAsync: <why this complexity is warranted>
```

Full scans (`--all`, or `--module` without `--changed`) have no base to compare with and list every finding.

Exit codes: `0` on success whether or not methods were flagged, `1` for a usage, IO, or git error, and `3` when `--fail-on-findings` is set and a finding needs action. Through `dotnet toolchain.cs`, any non-zero exit fails the target and the toolchain exits `1`; call `dotnet complexity.cs --fail-on-findings` directly (for example from a git hook) when you need the exact code.

### Pull request report

`.github/workflows/coverage-crap-report.yml` keeps one comment up to date on each pull request that touches C# or the metric tooling. It has two sections, each written by its own job:

- **Complexity** comes from a fast job that needs no build and no tests. It checks out the pull request's head commit and runs `dotnet complexity.cs --markdown --base <merge base> --link-base <blob URL of the head commit>`, so it covers the same diff as the "Files changed" tab and every method links to its exact lines. The heading is the verdict (for example "Complexity: 1 method needs action"); methods that need action come first, scores that moved show as `12 → **14**`, and bold marks a score over its limit. It usually appears within a couple of minutes.
- **Coverage and CRAP (background)** comes from the slower job, which runs two full coverage passes (head and base, both measured with the pull request's tooling). It opens with a neutral one-line summary and lists only the modules whose CRAP or coverage moved, plus the total. It waits for the complexity job so the two never write the comment at the same time, and runs even if that job failed.

Neither job fails the pull request. Forks get both reports in the job summaries instead of the comment. To preview the complexity section locally:

```bash
dotnet complexity.cs --markdown --base origin/yubikit
```

The comment logic lives in `.github/scripts/report-comment.js`; `node .github/scripts/report-comment.test.js` tests it, and the complexity job runs that test first.

### Scope options

`crap` and `complexity` share these options. Both only ever measure shipping source: `src/<Module>/src/`, excluding tests, examples, `Tests.*`, `bin`, `obj`, and generated files.

- `--module <Name>` (repeatable) keeps only `src/<Name>/src/`. Unknown names fail and list the valid modules.
- `--changed` keeps methods whose span overlaps a line changed in the working tree (staged and unstaged) versus `HEAD`, plus every method in untracked `.cs` files. A pure deletion counts only when it falls strictly inside a method.
- `--base <ref>` compares with `<ref>` instead of `HEAD` and implies `--changed`.
- Options combine: `--module Piv --changed` means changed lines inside Piv.

`complexity` defaults to `--changed` because it is the pre-commit gate; `crap` defaults to everything.

The shared code lives in `scripts/code-metrics/` and is pulled into both entry points with `#:include`. `crap.cs` owns the coverage-based report and the self-check; `complexity.cs` owns the source-only report. A member is matched to its base version by type, name, and parameter list, so moving it or adding an overload beside it does not change its status.

## xUnit v2 vs v3 Test Runner Detection

**IMPORTANT: Always use `dotnet toolchain.cs -- test` instead of invoking `dotnet test` directly.**

This codebase uses a mix of xUnit v2 and xUnit v3 test projects, which require different command-line invocation:

| Runner | Detection | Command | Filter Syntax |
|--------|-----------|---------|---------------|
| **xUnit v3** (Microsoft.Testing.Platform) | `<UseMicrosoftTestingPlatformRunner>true</UseMicrosoftTestingPlatformRunner>` in .csproj | `dotnet run --project <proj>` | `-- --filter "..."` |
| **xUnit v2** (traditional) | No such setting | `dotnet test <proj>` | `--filter "..."` |

### Why This Matters

If you invoke `dotnet test` on an xUnit v3 project, or use the wrong filter syntax, the tests will fail with confusing errors. The build script automatically detects which runner each project uses and invokes the correct command.

### Examples

```bash
# ✅ CORRECT - Let the build script handle runner detection
dotnet toolchain.cs -- test
dotnet toolchain.cs -- test --project Core
dotnet toolchain.cs -- test --filter "FullyQualifiedName~MyTest"

# ❌ WRONG - May fail if project uses xUnit v3
dotnet test src/Ctap2/tests/Yubico.YubiKit.Ctap2.UnitTests/Yubico.YubiKit.Ctap2.UnitTests.csproj
```

### Test Filtering Tips

- **Always combine `--project` with `--filter`** to avoid building and running all test projects:
  ```bash
  # ✅ Fast — only builds and runs WebAuthn tests
  dotnet toolchain.cs -- test --project WebAuthn --filter "FullyQualifiedName~PreviewSign"

  # ⚠️ Slow — builds ALL test projects, runs filter against each (most find 0 matches)
  dotnet toolchain.cs -- test --filter "FullyQualifiedName~PreviewSign"
  ```
- Filter syntax: `FullyQualifiedName~Substring`, `Method~Name`, `Category!=Slow`
- The toolchain auto-translates VSTest filter expressions to xUnit v3 native options (`--filter-method`, `--filter-trait`, etc.)
- The translator emits a separate native argument for each same-kind term; it does not combine two
  method patterns into one wildcard for an AND expression. Do not assume compound same-kind filters
  preserve VSTest boolean semantics. Check the selected test list and execution counts for the actual
  runner/package before using such a filter as coverage evidence.
- It also normalises `Method~` / `Name~` to `FullyQualifiedName~` for the xUnit v2 (VSTest) projects, which have no `Method` property. Without that, `Method~Sign` matches **zero** tests on every integration project while working fine on the unit projects. `FullyQualifiedName~` is the precise form if you want to be explicit
- **Inspect every project's filter outcome.** The toolchain preflights both runners and records
  no-match projects as `NO-TESTS`; the shared gate rejects an all-`NO-TESTS` selection but can accept a
  mixed selection. VSTest itself can exit zero after matching nothing. Runner count parsing and the
  current gate limits above are why a target-level pass is not sufficient execution evidence.

### For AI Agents / Automation

When writing scripts or automation that runs tests:

1. **Always use `dotnet toolchain.cs -- test`** - it handles the complexity for you
2. **Never assume** `dotnet test` will work for all projects
3. **Use `--project`** to filter to specific projects: `dotnet toolchain.cs -- test --project Ctap2`
4. **Combine `--project` with `--filter`** for targeted test runs: `dotnet toolchain.cs -- test --project Ctap2 --filter "Method~Sign"`
5. **Read the RESULT block and the exit code**, not runner lines. `RESULT: PASSED` (exit code 0)
   means every recorded target passed its current gates. It does not prove every selected project
   executed tests; inspect per-project counts and logs as described in "Reading the Output" above.
   After a timeout or in a later session, `dotnet toolchain.cs -- last` reprints the newest RESULT block.
6. **Add `--smoke` to any unattended hardware run.** It skips `Slow` and `RequiresUserPresence`,
   so a missing human cannot leave a ceremony parked and wedge the key. Be aware it can thin
   coverage sharply — on WebAuthn it reduces the integration lane to a single SmartCard test, so
   check the `total:` figure before treating a smoke pass as meaningful validation.
