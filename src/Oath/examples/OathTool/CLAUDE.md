# OathTool — agent guidance

## Example application rules

- OathTool is an example application, not a reference implementation. Keep the code minimal.
- Do not add hardening that the SDK feature itself doesn't need, such as sanitizing device output or
  defensive validation. Expect the YubiKey to return well-formed content.
- Prefer the shortest readable way to show the feature.
- Escaping text for Spectre.Console markup (`Markup.Escape`) is not hardening: keep it, or the console
  throws on `[` or `]`.
- The repository rules for secrets (zeroing PINs, keys and other sensitive buffers) still apply.

## Purpose

OathTool shows how to manage TOTP and HOTP accounts and the OATH access password with `Yubico.YubiKit.Oath`.
It is command-line only: every run takes one command, and there is no interactive menu. Commands and options
are in [README.md](README.md); module rules are in the [OATH CLAUDE.md](../../CLAUDE.md) and the repository
root [CLAUDE.md](../../../../CLAUDE.md).

## Build and run

From the repository root:

```bash
# Builds the whole solution, including this tool
dotnet toolchain.cs -- build

dotnet run --project src/Oath/examples/OathTool/OathTool.csproj -- info
```

The tool's parsing, dispatch, cancellation and device-selection tests are the `OathTool*Tests` classes in
`src/Oath/tests/Yubico.YubiKit.Oath.UnitTests/`, which references the tool:

```bash
dotnet toolchain.cs -- test --project Oath.UnitTests --filter "FullyQualifiedName~OathTool"
```

## Where the code lives

| Path | Contents |
| --- | --- |
| `Program.cs` | Ctrl+C handling; calls `OathToolApplication.RunAsync` |
| `OathToolApplication.cs` | Argument parsing (`OathInvocation`), usage text and command dispatch |
| `Commands/` | One class per command group: `info`, `reset`, `access`, `accounts` |
| `Cli/SessionHelper.cs` | Opens an OATH session and unlocks it with a prompted or supplied password |
| `Cli/OathToolServices.cs` | Session, credential-reader and confirmation dependencies that tests replace |
| `Cli/Prompts/DeviceSelector.cs` | SmartCard-only device selection over `Cli.Shared` |
| `Cli/Output/` | Console output helpers |

When you add or change a command, update `OathInvocation.Shapes`, the dispatch in `OathToolApplication`,
the usage text and this tool's README together.
