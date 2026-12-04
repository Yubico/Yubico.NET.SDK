# HsmAuthTool — agent guidance

## Example application rules

- HsmAuthTool is an example application, not a reference implementation. Keep the code minimal.
- Do not add hardening that the SDK feature itself doesn't need, such as sanitizing device output or
  defensive validation. Expect the YubiKey to return well-formed content.
- Prefer the shortest readable way to show the feature.
- Escaping text for Spectre.Console markup (`Markup.Escape`) is not hardening: keep it, or the console
  throws on `[` or `]`.
- The repository rules for secrets (zeroing PINs, keys and other sensitive buffers) still apply.

## Purpose

HsmAuthTool shows how to manage YubiHSM Auth credentials and calculate session keys with
`Yubico.YubiKit.YubiHsm`. Without arguments it shows an interactive menu; with arguments it runs one
command. Commands and menus are in [README.md](README.md); module rules are in the
[YubiHSM CLAUDE.md](../../CLAUDE.md) and the repository root [CLAUDE.md](../../../../CLAUDE.md).

## Build and run

From the repository root:

```bash
# Builds the whole solution, including this tool
dotnet toolchain.cs -- build

# Interactive menu, then a single command
dotnet run --project src/YubiHsm/examples/HsmAuthTool/HsmAuthTool.csproj
dotnet run --project src/YubiHsm/examples/HsmAuthTool/HsmAuthTool.csproj -- info
```

The tool's input tests are `HsmAuthToolInputTests` in `src/YubiHsm/tests/Yubico.YubiKit.YubiHsm.UnitTests/`,
which references the tool and can reach its `internal` types:

```bash
dotnet toolchain.cs -- test --project YubiHsm.UnitTests --filter "FullyQualifiedName~HsmAuthToolInputTests"
```

## Where the code lives

| Path | Contents |
| --- | --- |
| `Program.cs` | Interactive menu, command dispatch and usage text |
| `HsmAuthExamples/` | One class per SDK task, taking an open session; used by most menus |
| `Cli/Menus/` | Menu handlers: select a device, open a session, call an `HsmAuthExamples` class |
| `Cli/Commands/` | Command-line handlers for `info`, `reset`, `access` and `credentials`, and the `CommandArgs` parser |
| `Cli/Prompts/DeviceSelector.cs` | SmartCard-only device selection over `Cli.Shared` |
| `Cli/Output/` | Console output and masked secret prompts |

Secrets are prompted for, never taken as arguments. Keep new commands and menu items on that pattern, and add
them to this tool's README.
