# FidoTool — agent guidance

## Example application rules

- FidoTool is an example application, not a reference implementation. Keep the code minimal.
- Do not add hardening that the SDK feature itself doesn't need, such as sanitizing device output or
  defensive validation. Expect the YubiKey to return well-formed content.
- Prefer the shortest readable way to show the feature.
- Escaping text for Spectre.Console markup (`Markup.Escape`) is not hardening: keep it, or the console
  throws on `[` or `]`.
- The repository rules for secrets (zeroing PINs, keys and other sensitive buffers) still apply.

## Purpose

FidoTool shows how to use `Yubico.YubiKit.Ctap2` for authenticator info, FIDO2 PIN management,
authenticator config, discoverable credentials, fingerprint enrollment and FIDO reset. Commands and
options are in [README.md](README.md); module rules are in the [Ctap2 CLAUDE.md](../../CLAUDE.md) and the
repository root [CLAUDE.md](../../../../CLAUDE.md).

## Build and run

From the repository root:

```bash
# Builds the whole solution, including this tool
dotnet toolchain.cs -- build

# No arguments starts the interactive menu; arguments run one command.
dotnet run --project src/Ctap2/examples/FidoTool/FidoTool.csproj
dotnet run --project src/Ctap2/examples/FidoTool/FidoTool.csproj -- info
dotnet run --project src/Ctap2/examples/FidoTool/FidoTool.csproj -- help

# Unit tests for the example live in Cli.Commands.UnitTests.
dotnet toolchain.cs -- test --project Cli.Commands.UnitTests --filter "FullyQualifiedName~UnitTests.FidoTool"
```

Commands are `info`, `reset`, `access`, `config`, `credentials` and `fingerprints`. When input is not an
interactive terminal, pass `--serial SERIAL` to choose the device.

## Where the code lives

| Path | Contents |
| --- | --- |
| `Program.cs` | Interactive menu and command routing, argument parsing and help text |
| `FidoExamples/` | The SDK calls for each feature, with no console UI |
| `Cli/Menus/` | One interactive menu per feature area |
| `Cli/Prompts/` | Device selection and FIDO2 PIN entry |
| `Cli/Output/` | Console output helpers |
