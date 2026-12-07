# Developer Guide

## Branches

v2 (this SDK) lives only on `yubikit` and `yubikit-*` branches. `develop` (the repository's default branch) and `main` hold the legacy v1 SDK and share no git history with `yubikit`. Base v2 branches and PRs on `yubikit`, or on the `yubikit-*` branch the work belongs to, and always pass that base explicitly: tools that use the default branch would pick `develop`, and GitHub closes a v2 PR retargeted there. v2 is expected to move to `main` in the future.

## Stacked PR Workflow

- Use GitHub stacked PRs (`gh stack`) for multi-step work that lands in layers.
- Unrelated work must start a **new stack**. Do not mix unrelated concerns into an existing stack or PR.
- Keep every PR focused and independently reviewable: one purpose per PR, minimal diff, clear review boundary.

Always pass `--base`: without it `gh stack` targets the repository default `develop`. The commands are in the
[Git workflow](../CLAUDE.md#git-workflow) section of the root `CLAUDE.md` and in the `workflow-stack` skill.

## Analyzer and Formatting Workflow

- Roslyn analyzers are enabled via `Directory.Build.props` for every project. The solution defaults to `AnalysisLevel=latest` with `AnalysisMode=AllEnabledByDefault` so new rules surface automatically.
- Test projects run with `AnalysisMode=Recommended`. If a test project needs a stricter or more relaxed profile, add scoped overrides in `.editorconfig` or adjust the conditional property group in `Directory.Build.props`.
- The analyzer package set lives in `Directory.Build.targets`. Add new analyzer dependencies there so every project picks them up consistently.
- Run analyzers locally with either `dotnet toolchain.cs -- build` or `dotnet format analyzers`. Both commands respect the analyzer configuration and report diagnostics.

## .editorconfig Ownership

- `.editorconfig` is the single source of truth for formatting and style. Update it when you need to change indentation, brace layout, or rule severities.
- Use additional `.editorconfig` files or folder-scoped sections when tests or legacy code paths require a different configuration. Roslyn will pick the closest match automatically.
- Do not rely on IDE-specific settings to express shared conventions. If Rider or Visual Studio disagrees, the build wins.

## Building and testing

```bash
dotnet toolchain.cs -- build
dotnet toolchain.cs -- test
dotnet toolchain.cs -- pack
```

Always go through `toolchain.cs`; it handles the xUnit v2/v3 runner differences and per-module scoping.
See [TOOLCHAIN.md](../TOOLCHAIN.md) for the full target list.

Unit test projects use xUnit v3 on the Microsoft Testing Platform, which the VS Code C# extensions do not
yet discover; run them from the CLI. Integration test projects remain on xUnit v2 and appear in Test
Explorer.

Module-specific test setup and safety rules are in the module's `CLAUDE.md` and, where present, its
`tests/CLAUDE.md`. The read-only discovery
hardware tests, their only safe filters and the separate attended hot-plug pass are in
[`src/Management/tests/CLAUDE.md`](../src/Management/tests/CLAUDE.md#discovery-hardware-tests).

## IDE Configuration Notes

- Rider: enable **Editor → Code Style → General → Read settings from .editorconfig**. Use the shared `.DotSettings` file only for features that `.editorconfig` cannot express (e.g., custom cleanup profiles that invoke "Apply .editorconfig rules").
- Visual Studio: ensure **Tools → Options → Text Editor → C# → Code Style → General → Enable .editorconfig support** is turned on.
- Avoid IDE cleanup profiles that perform conflicting actions (e.g., rearranging members). Prefer tooling that consumes `.editorconfig` directly.

## Making Rule Changes

1. Update `.editorconfig` (or add a scoped file) with the new rule or severity.
2. If the change introduces a new analyzer package, add the dependency in `Directory.Build.targets`.
3. Run `dotnet format` (unscoped, across the whole solution) to apply the resulting fixes everywhere — this is the one case where full-solution formatting is expected, since a rule/editorconfig change affects every file. For routine feature work, scope `dotnet format` to your staged files instead (see `CLAUDE.md` Pre-Commit Checklist).
4. Capture the resulting changes and update this guide or other docs if the workflow shifts.

## Continuous Integration Expectations

- CI should run `dotnet toolchain.cs -- test` at minimum. Add a dedicated formatting or analyzer step (`dotnet format --verify-no-changes`) if you want the pipeline to enforce style automatically.
- Suppress diagnostics only with justification. Prefer targeted `.editorconfig` overrides or `[SuppressMessage]` attributes over global disables.
