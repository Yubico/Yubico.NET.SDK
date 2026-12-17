# yk — agent guidance

## Example application rules

- `yk` is an example application, not a reference implementation. Keep the code minimal.
- Do not add hardening that the SDK feature itself doesn't need, such as sanitizing device output or
  defensive validation. Expect the YubiKey to return well-formed content.
- Prefer the shortest readable way to show the feature.
- Escaping text for Spectre.Console markup (`Markup.Escape`) is not hardening: keep it, or the console
  throws on `[` or `]`.
- The repository rules for secrets (zeroing PINs, keys and other sensitive buffers) still apply.

## Purpose

`yk` is a single command-line tool that composes the commands in [Cli.Commands](../../Cli.Commands/CLAUDE.md)
into one Spectre.Console.Cli command tree: `management`, `fido`, `oath`, `openpgp`, `piv`, `hsm-auth` and
`otp`. This project holds only the tree; command logic, device selection and output live in the two support
libraries. The project is not packaged (`IsPackable` is false). Usage is in [README.md](README.md); repository
rules are in the root [CLAUDE.md](../../../CLAUDE.md).

## Build and run

From the repository root:

```bash
dotnet toolchain.cs -- build
dotnet run --project src/Cli/YkTool/Yubico.YubiKit.Cli.YkTool.csproj -- --help
```

`yk` has no test project of its own. Command behavior is tested in Cli.Commands:
`dotnet toolchain.cs -- test --project Cli.Commands`.

## Where the code lives

| Path | Contents |
| --- | --- |
| `Program.cs` | The command tree: one `AddBranch` per application, one `AddCommand` per command, with help descriptions |
| `src/Cli.Commands/src/<Application>/` | Command classes and their settings |
| `src/Cli.Commands/src/Infrastructure/` | `YkCommandBase`, global options, exit codes |
| `src/Cli.Shared/src/` | Device selection, console output and prompts |

## Adding a command

1. Implement it in Cli.Commands by deriving from `YkCommandBase<TSettings>`, with settings derived from
   `GlobalSettings`.
2. Register it in `Program.cs` under its application branch with `AddCommand<T>("name")` and a
   `WithDescription` line; that text is the `--help` output.
3. For secret options or positional secrets, update `MayContainSecrets` and `YkParserTests`. The default
   parser diagnostics can print the entire invocation before the command runs.

`--version` prints the string passed to `SetApplicationVersion` in `Program.cs`; it is not read from the
build version.
