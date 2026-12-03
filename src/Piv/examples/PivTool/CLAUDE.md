# PivTool — agent guidance

## Example application rules

- PivTool is an example application, not a reference implementation. Keep the code minimal.
- Do not add hardening that the SDK feature itself doesn't need, such as sanitizing device output or
  defensive validation. Expect the YubiKey to return well-formed content.
- Prefer the shortest readable way to show the feature.
- Escaping text for Spectre.Console markup (`Markup.Escape`) is not hardening: keep it, or the console
  throws on `[` or `]`.
- The repository rules for secrets (zeroing PINs, keys and other sensitive buffers) still apply.

## Purpose

PivTool shows how to use `Yubico.YubiKit.Piv` for PIN and management-key handling, key generation,
certificates, signing, decryption, attestation, slot inspection and PIV reset. The command list is in
[README.md](README.md); module rules are in the [PIV CLAUDE.md](../../CLAUDE.md) and the repository root
[CLAUDE.md](../../../../CLAUDE.md).

## Build and run

From the repository root:

```bash
# Builds the whole solution, including this tool
dotnet toolchain.cs -- build

# No arguments starts the interactive menu; arguments run one command.
dotnet run --project src/Piv/examples/PivTool/PivTool.csproj
dotnet run --project src/Piv/examples/PivTool/PivTool.csproj -- help
dotnet run --project src/Piv/examples/PivTool/PivTool.csproj -- device-info --json

# Unit tests for the example live in Piv.UnitTests.
dotnet toolchain.cs -- test --project Piv.UnitTests --filter "FullyQualifiedName~PivToolTests"
```

Every operational command accepts `--serial` and `--json`. Pass `--serial` when more than one key is
attached.

## Where the code lives

| Path | Contents |
| --- | --- |
| `Program.cs` | Chooses interactive or command mode and sets up Ctrl+C cancellation |
| `PivExamples/` | The SDK calls for each feature, with no console UI |
| `PivExamples/Results/` | Result records returned by the example classes |
| `Cli/Commands/` | Command dispatch and argument parsing (`CliRunner`), device selection and JSON output |
| `Cli/Menus/` | One interactive menu per feature area |
| `Cli/Prompts/` | Device, slot and PIN prompts |
| `Cli/Output/` | Console output helpers |
