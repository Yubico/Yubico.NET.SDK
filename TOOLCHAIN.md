# Build and release toolchain

Run `dotnet toolchain.cs` from the repository root. Install the .NET SDK specified in
[`global.json`](global.json), and use Bash for `docs-inventory` and `docs-architecture`.

## Usage

### When to use `--` separator

Put `--` before the target when passing options such as `--project` or `--clean`, so the .NET runner
passes them to the script. Use it even for target-only commands if you expect to add options later.

```bash
dotnet toolchain.cs                    # Print usage without running a target
dotnet toolchain.cs -- --help          # Targets, options, and discovered projects
dotnet toolchain.cs -- --list-tree     # Target dependencies
dotnet toolchain.cs -- build --clean
dotnet toolchain.cs -- test --project Piv
dotnet toolchain.cs -- pack --include-docs
```

Use `--clean` with `build` to rule out stale incremental diagnostics. `clean` removes artifacts
but preserves toolchain logs. Pack writes to `artifacts/packages/`. For local consumer testing,
`dotnet toolchain.cs -- publish` packs and copies packages to a local feed, registering
`artifacts/nuget-feed/` as a NuGet source by default.

## Reading the output

Read the final `RESULT` block and the exit code. The block lists target and project outcomes,
failing tests, warnings, and the log path. Use `Next:` to rerun just the failed tests, or `--verbose`
to stream build and test output. Usage errors exit `2`.

### Run logs

Use `dotnet toolchain.cs -- last` to reprint the newest result without rerunning it. The five newest
runs are saved under `artifacts/toolchain/runs/`, with `run.log`, per-step logs, `result.txt`, and
`result.json`. The first output line names the log even if the run is interrupted. Avoid running two
builds in one checkout, and keep credentials out of command arguments, which the logs record.
The logs redact the value after the retired `--nuget-api-key` option. Review logs before sharing them.

## Project discovery

`--project` matches part of the project name, ignoring case, and fails if nothing matches. The
toolchain discovers projects under `src/` by the `Yubico.YubiKit.` naming convention. Packing
excludes projects with `IsPackable=false`. Test discovery uses the `.UnitTests` and
`.IntegrationTests` project names; `--integration` adds integration tests to the unit-test selection.

### Test filtering tips

Use the toolchain rather than `dotnet test` directly so it can select the runner and translate
filters. Pair `--filter` with `--project` to avoid building unrelated tests. For unattended hardware
runs, use `--smoke` to exclude `Slow` and `RequiresUserPresence` tests.

```bash
dotnet toolchain.cs -- test --project Piv --filter 'FullyQualifiedName~Sign'
dotnet toolchain.cs -- test --project Piv --integration --smoke
```

Check per-project counts and logs before claiming tests ran. A passing target can contain
`NO-TESTS` or projects with unparsed counts. Compound same-kind filters may not retain their
Boolean meaning across runners. See [testing guidelines](docs/TESTING.md) for runner and filter details.

## Documentation QA

Run `dotnet toolchain.cs -- docs-qa` before submitting active documentation or agent guidance.
It checks fences, local links, stale patterns, provenance in package-facing text and shipping
code comments, package readme URLs, and skill metadata and references. It does not compile snippets.
It checks `docs/migration/v1-to-v2-map.yml` for unique lowercase kebab-case IDs and validates
`map:` references in inline code in the migration guide and prompts. It skips code blocks for that check.
Historical and planning directories are excluded from the active documentation scan.

Edit the beta notice in the root `PACKAGE_README.md`, then run `dotnet toolchain.cs -- sync-package-pages`.
It refreshes the marked notice in `README.md` and the notice and installation blocks on module pages.

Use `dotnet toolchain.cs -- docs-list-active` to see the exact file set and
`dotnet toolchain.cs -- docs-inventory` to regenerate the report-only inventory. See
[live documentation governance](docs/live-documentation-governance.md) for the architecture and
migration checks.

## Package distribution

Set `YubiKitVersionPrefix` in `Directory.Packages.props` to start a new version line. `global.json`
selects the build tools. `TargetFramework` in `Directory.Build.props` selects the target for the
shipping libraries and consumer tests. Run `dotnet toolchain.cs -- release-inventory` to inspect
the evaluated packages and framework in `artifacts/release/manifest.json`.

- **Unmerged builds:** retrieve `yubikit-dev-packages-RUN_ID-ATTEMPT` from the build run's artifacts.
  These packages use the suffix `-dev.RUN_ID.ATTEMPT` and are not published to a feed.
- **Nightly:** a successful build for a push to `yubikit` triggers publication to the public Sleet feed.
  The feed keeps up to 14 recent builds, subject to storage. See
  [nightly installation](README.md#nightly-development-builds) for the feed URL, version format, and
  six-month `/alpha/index.json` migration alias.
- **Beta:** publish signed releases to nuget.org. Use `/Release v2` and the
  [beta workflow](.claude/skills/Release/Workflows/DropBetaRelease.md). V2 packages are not published
  to the internal feed.

For a manual nightly, dispatch `build.yml` on `yubikit`. The repository defaults to `develop`,
so specify `--ref yubikit` and do not dispatch `publish-nightly.yml` directly:

```bash
commit=$(git ls-remote origin refs/heads/yubikit | cut -f1)
gh workflow run build.yml --ref yubikit -f operation=nightly -f expected_commit="$commit"
```

### Prepare a beta

From the selected `yubikit` commit, inspect the next version, packages and release notes:

```bash
dotnet toolchain.cs -- beta-next
version=$(cat artifacts/release/next-beta.txt)
dotnet toolchain.cs -- beta-prepare --package-version "$version"
```

`beta-prepare` checks the [Scribe assembly list](.github/scribe/sdk-assemblies.yaml) against the
shipping projects and writes `manifest.json` and `release-notes.md` under `artifacts/release/`.
`beta-test` checks the release tooling. The workflow uses `beta-pack` to package signed assemblies
without rebuilding and `beta-consume` to test staged packages. After publication, run
`dotnet toolchain.cs -- beta-consume-public --package-version "$version"` at the release commit.

The `beta-release` operation requires the approved `yubikit` commit in `expected_commit`, both Scribe rounds (assemblies,
then packages), Windows verification, and `nuget-org` deployment approval. If publication stops partway
through, retry the failed jobs in the original run to reuse its signed artifacts.

## Native AOT publish verification

The [Native AOT workflow](.github/workflows/native-aot.yml) publishes the
[all-module verification host](verification/NativeAotVerification). This checks reachable compilation
and linking, not every public operation or device behavior. See [Native AOT support](docs/NATIVE-AOT.md).

On Linux, `dotnet toolchain.cs -- linux-hid-verification-publish` builds and seals separate JIT and
AOT hosts for [Linux HID route verification](verification/LinuxHidRouteVerification).
Use `python3 verification/LinuxHidRouteVerification/capture.py --native-only` to check them without
hardware. Run the publish target first; the capture rejects stale or unbound binaries.

## Benchmark evidence

Use `dotnet toolchain.cs -- benchmark --benchmark-args 'OPTIONS'` on a dedicated hardware rig.
The fixture can probe other attached devices and selects the first compatible view; it does not enforce
a serial allow list or firmware version. Record the actual key, firmware, transport, and runtime.
In the async-boundary baseline, a watchdog-killed child is a censored sample, not evidence of
native cleanup. The file hash check does not identify the library loaded by the process.

## Code coverage

Run `dotnet toolchain.cs -- coverage` or add `--project Piv` to narrow the collection. Both test
platforms use the filters defined in [`coverlet.runsettings.xml`](coverlet.runsettings.xml). The
Cobertura reports are written under `artifacts/coverage/`.

## CRAP scores

Run `dotnet toolchain.cs -- crap` after collecting coverage. The Change Risk Anti-Patterns (CRAP)
score combines coverage with source-level cyclomatic complexity, so it differs from reports that
use compiled branch counts. Use `--crap-args '--top 50 --min-crap 15'` to narrow the report. This
report is advisory; the complexity check does not use coverage.

## Complexity check

Run `dotnet toolchain.cs -- complexity` to flag changed methods that exceed cyclomatic complexity
of 10 (control-flow paths) or cognitive complexity of 20 (difficulty of following the flow).
The check needs no build, test, or coverage run.

```bash
dotnet toolchain.cs -- complexity
dotnet toolchain.cs -- complexity --complexity-args "--base $(git merge-base HEAD origin/yubikit)"
dotnet toolchain.cs -- complexity --complexity-args '--module Piv'
```

Simplify findings marked **new** or **worse**, or use the printed `Complexity-Justification:`
template in the commit message. **Unchanged** and **improved** findings are existing debt.
Full scans have no comparison base. For available flags see `dotnet complexity.cs --help`.
To fail on findings, use `--fail-on-findings`; the direct script exits `3` for findings that need
action, while the toolchain reports target failure and exits `1`.

### Pull request report

The [report workflow](.github/workflows/coverage-crap-report.yml) posts the source-only complexity
section first and adds coverage and CRAP comparisons after collecting both the base and head.
Neither report fails the pull request. Forks get job summaries instead of a comment.

### Scope options

Both metric targets cover shipping source only. Pass options to `--complexity-args` or `--crap-args`.
`--module NAME` limits the scope, `--changed` selects methods overlapping changed lines and methods
in untracked source files, and `--base REF` compares against that ref instead of `HEAD`. Complexity
defaults to changed methods; CRAP defaults to all shipping source. Limiting what CRAP reports does
not narrow its stale-coverage check.
