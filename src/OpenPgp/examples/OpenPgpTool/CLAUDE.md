# OpenPgpTool — agent guidance

## Example application rules

- OpenPgpTool is an example application, not a reference implementation. Keep the code minimal.
- Do not add hardening that the SDK feature itself doesn't need, such as sanitizing device output or
  defensive validation. Expect the YubiKey to return well-formed content.
- Prefer the shortest readable way to show the feature.
- Escaping text for Spectre.Console markup (`Markup.Escape`) is not hardening: keep it, or the console
  throws on `[` or `]`.
- The repository rules for secrets (zeroing PINs, keys and other sensitive buffers) still apply.

## Purpose

OpenPgpTool shows how to manage PINs, keys, certificates and reset on the OpenPGP application with
`Yubico.YubiKit.OpenPgp`. It is command-line only, built on `Spectre.Console.Cli`; there is no interactive
menu. Commands and options are in [README.md](README.md); module rules are in the
[OpenPGP CLAUDE.md](../../CLAUDE.md) and the repository root [CLAUDE.md](../../../../CLAUDE.md).

## Build and run

From the repository root:

```bash
# Builds the whole solution, including this tool
dotnet toolchain.cs -- build

dotnet run --project src/OpenPgp/examples/OpenPgpTool/OpenPgpTool.csproj -- info
```

The tool has no tests of its own.

## Where the code lives

| Path | Contents |
| --- | --- |
| `Program.cs` | Registers every command and branch (`access`, `keys`, `certificates`) with `CommandApp` |
| `Cli/Commands/OpenPgpCommand.cs` | Base class: selects a device, opens the session, reads PINs and confirms destructive actions |
| `Cli/Commands/` | One class per command, named after its branch and verb, such as `KeysGenerateCommand` |
| `Cli/Prompts/DeviceSelector.cs` | SmartCard-only device selection over `Cli.Shared` |
| `Cli/Output/` | Console output and confirmation helpers |

To add a command, derive from `OpenPgpCommand<TSettings>`, implement `ExecuteCommandAsync`, register it in
`Program.cs`, and add it to this tool's README.
