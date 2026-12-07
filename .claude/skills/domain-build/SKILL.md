---
name: domain-build
description: Use when building, restoring, packing or publishing .NET code - wraps `dotnet toolchain.cs`; never run `dotnet build` directly
---

# Building .NET Projects

## Overview

Build, restore, pack and publish through `dotnet toolchain.cs`, the repository's Bullseye script. Its
reference is [`TOOLCHAIN.md`](../../../TOOLCHAIN.md).

**Core principle:** Always use `dotnet toolchain.cs -- build`, never `dotnet build`, `dotnet restore` or
`dotnet pack` directly.

## Use when

**Use this skill when:**
- Building the solution or specific projects
- Restoring NuGet dependencies
- Cleaning build artifacts
- Creating or publishing NuGet packages

**Don't use when:**
- Running tests or collecting coverage (use `domain-test`)

## Core Command

```bash
dotnet toolchain.cs -- build [options]
```

Put `--` before the target whenever you pass a script option such as `--project` or `--clean`; without it
the .NET file runner can take the option for itself. Commands with only target names may omit it.
[`TOOLCHAIN.md` § When to Use `--` Separator](../../../TOOLCHAIN.md#when-to-use----separator) has the rule.

## Targets and Options

The script prints its own target and option lists, generated from the code that runs:

```bash
dotnet toolchain.cs -- --help          # targets, options, filter syntax, how to read the output
dotnet toolchain.cs -- --list-tree     # targets and what each one runs first
```

The build options you need most:

| Option | Effect |
|--------|--------|
| `--project <name>` | Build only projects whose name contains `<name>` (case-insensitive, e.g. `Piv`) |
| `--clean` | With `build`: clean, then rebuild from scratch (`--no-incremental`), only the `--project` matches when one is given. With `clean`: also run `dotnet clean` |
| `--verbose` | Stream the build output; it is always saved in the step log |
| `--package-version <version>` | Override the NuGet package version for `pack` and `publish` |
| `--include-docs` | Include XML documentation in packages |
| `--dry-run` | With `publish`: show what would be published without publishing |

## Common Workflows

```bash
# Build everything
dotnet toolchain.cs -- build

# Build one project (partial, case-insensitive match)
dotnet toolchain.cs -- build --project Piv

# Rebuild from scratch to rule out stale incremental diagnostics
dotnet toolchain.cs -- build --clean

# Create packages
dotnet toolchain.cs -- pack
dotnet toolchain.cs -- pack --include-docs

# Publish to the local feed, with a custom version or as a dry run
dotnet toolchain.cs -- publish --package-version 1.0.0-preview.1
dotnet toolchain.cs -- publish --dry-run

# Empty artifacts/ (keeps run logs), then build
dotnet toolchain.cs -- clean build
```

If `--project` matches nothing, the target fails and lists the valid project names. Only projects whose path
contains `Yubico.YubiKit.` can be matched, so example apps such as `src/Piv/examples/PivTool/` are built
only by a full `build`. Project discovery is described in
[`TOOLCHAIN.md` § Project Discovery](../../../TOOLCHAIN.md#project-discovery).

## Reading the Output

- Build output is not printed; only compiler and MSBuild `error` lines are. Pass `--verbose` to stream it.
- Judge the run by the RESULT block at the end, including its `Warnings:` line. The block, the run logs
  and `dotnet toolchain.cs -- last` are described in
  [`TOOLCHAIN.md` § Reading the Output](../../../TOOLCHAIN.md#reading-the-output).

| Output | Location |
|--------|----------|
| Packages | `artifacts/packages/*.nupkg` |
| Local NuGet feed | `artifacts/nuget-feed/` |
| Run logs (5 newest) | `artifacts/toolchain/runs/<time>-<targets>/`, newest at `artifacts/toolchain/latest/` |

A full solution build can take a minute or more; give the command a timeout that allows for it.

## Verification

Build completed successfully when:
- [ ] Exit code is 0 and the output ends with `RESULT: PASSED`
- [ ] `Warnings: 0` in the RESULT block (or only expected warnings)

## Related Skills

- `domain-test` - running tests and coverage
