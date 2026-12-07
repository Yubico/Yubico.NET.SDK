---
name: domain-test
description: Use when running unit or integration tests or collecting coverage - wraps `dotnet toolchain.cs`; never run `dotnet test` directly
---

# Running .NET Tests

## Overview

Run tests through `dotnet toolchain.cs`, which detects each project's runner (xUnit v3 on Microsoft
Testing Platform, or xUnit v2 on VSTest) and translates `--filter` for it. Its reference is
[`TOOLCHAIN.md`](../../../TOOLCHAIN.md); test conventions are in [`docs/TESTING.md`](../../../docs/TESTING.md).

**Core principle:** Always use `dotnet toolchain.cs -- test`, never `dotnet test`. Judge a run by its
RESULT block and its per-project counts.

## Use when

**Use this skill when:**
- Running unit or integration tests
- Running specific tests with a filter
- Collecting code coverage
- Checking that a change breaks no existing tests

**Don't use when:**
- Only building or packing (use `domain-build`)

## Core Command

```bash
dotnet toolchain.cs -- test [options]
```

Put `--` before the target whenever you pass a script option; see
[`TOOLCHAIN.md` § When to Use `--` Separator](../../../TOOLCHAIN.md#when-to-use----separator).
`dotnet toolchain.cs -- --help` lists every target and option, and the filter syntax.

| Option | Effect |
|--------|--------|
| `--project <name>` | Test only projects whose name contains `<name>` (case-insensitive) |
| `--filter <expression>` | Test filter, translated for both runners (see below) |
| `--integration` | Add the matching integration test projects to the unit projects; requires `--project` |
| `--smoke` | Skip `Slow` and `RequiresUserPresence` tests |
| `--verbose` | Stream the runner output; it is always saved in the step log |

## Common Workflows

```bash
# All unit tests
dotnet toolchain.cs -- test

# One module's unit tests
dotnet toolchain.cs -- test --project Piv

# Specific tests: always combine --project with --filter, or every test project is built and run
dotnet toolchain.cs -- test --project Piv --filter "FullyQualifiedName~Sign"

# Integration tests for one module, skipping slow and touch tests
dotnet toolchain.cs -- test --integration --project Piv --smoke

# Coverage for one module (artifacts/coverage)
dotnet toolchain.cs -- coverage --project Piv
```

Which integration tests to run at each stage of work is in
[`docs/TESTING.md` § Integration Test Strategy](../../../docs/TESTING.md#integration-test-strategy).
Hardware tests need an authorized key; see
[`docs/TESTING.md` § Hardware Authorization](../../../docs/TESTING.md#hardware-authorization).

## Filters

Use `FullyQualifiedName~<text>` to select tests by class or method name, and `Category` terms to select
by trait. Both forms work on unit and integration projects:

```bash
dotnet toolchain.cs -- test --project Core --filter "FullyQualifiedName~DeviceChannelTests"
dotnet toolchain.cs -- test --project Core --filter "Category!=RequiresUserPresence"
dotnet toolchain.cs -- test --project Core --filter "Category!=RequiresHardware&Category!=RequiresUserPresence&Category!=Slow"
```

- `Method~` and `Name~` are rewritten to `FullyQualifiedName~` for integration projects, which run on
  VSTest. `ClassName~` has no such rewrite and matches nothing there; use `FullyQualifiedName~` instead.
- xUnit v3 projects reject a filter that mixes `&` and `|`. Alternatives joined with `|` must be of one
  kind, for example `"FullyQualifiedName~A|FullyQualifiedName~B"`.
- Always exclude `RequiresUserPresence` when no one can touch or insert a key.

The category names and when to apply each are in
[`docs/TESTING.md` § Test Traits and Categories](../../../docs/TESTING.md#test-traits-and-categories); the
constants are in
[`src/Tests.Shared/Infrastructure/TestCategories.cs`](../../../src/Tests.Shared/Infrastructure/TestCategories.cs).
Filter translation details: [`TOOLCHAIN.md` § Test Filtering Tips](../../../TOOLCHAIN.md#test-filtering-tips).

## Reading the Result

- Test runner output is not printed; pass `--verbose` to stream it.
- `RESULT: PASSED` does not prove that every selected project ran tests. The target fails only when
  every selected project is `NO-TESTS`, and a project whose counts cannot be parsed can still pass. Check
  each project's executed count before you report that the tests you meant to run passed.
- The RESULT block, its `Next:` command, the run logs and `dotnet toolchain.cs -- last` are described in
  [`TOOLCHAIN.md` § Reading the Output](../../../TOOLCHAIN.md#reading-the-output).

| Output | Location |
|--------|----------|
| Coverage reports | `artifacts/coverage/**/coverage.cobertura.xml` |
| Run logs (5 newest) | `artifacts/toolchain/runs/<time>-<targets>/`, newest at `artifacts/toolchain/latest/` |

Test runs, and coverage runs especially, can take several minutes; give the command a timeout that allows
for it.

## Troubleshooting

```bash
# Run the Next: command from the RESULT block; it re-runs only the failing tests
dotnet toolchain.cs -- test --project <project> --filter "FullyQualifiedName~Namespace.Class.Method"

# Need the full runner output (stack traces)? Read the step log named in the RESULT block, or:
dotnet toolchain.cs -- test --project <project> --verbose
```

`test` builds the projects it runs. If a project fails to build, fix that first with `domain-build`.

## Verification

Tests completed successfully when:
- [ ] Exit code is 0 and the output ends with `RESULT: PASSED`
- [ ] Every project you meant to test shows `✓ PASS` with the executed count you expected (not 0)
- [ ] `Warnings: 0` in the RESULT block and no unexpected `! WARN` lines

## Related Skills

- `domain-build` - building without testing
- `workflow-tdd` - test-driven development
