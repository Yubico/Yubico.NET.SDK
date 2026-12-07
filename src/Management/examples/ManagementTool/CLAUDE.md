# ManagementTool — agent guidance

## Example application rules

- ManagementTool is an example application, not a reference implementation. Keep the code minimal.
- Do not add hardening that the SDK feature itself doesn't need, such as sanitizing device output or
  defensive validation. Expect the YubiKey to return well-formed content.
- Prefer the shortest readable way to show the feature.
- Escaping text for Spectre.Console markup (`Markup.Escape`) is not hardening: keep it, or the console
  throws on `[` or `]`.
- The repository rules for secrets (zeroing PINs, keys and other sensitive buffers) still apply.

## Purpose

ManagementTool shows how to use `Yubico.YubiKit.Management` to read device information and change
persistent configuration: USB and NFC capabilities, timeouts, device flags, the configuration lock code
and the combined reset. Usage details are in [README.md](README.md); module rules are in the
[Management CLAUDE.md](../../CLAUDE.md) and the repository root [CLAUDE.md](../../../../CLAUDE.md).

## Build and run

From the repository root:

```bash
# Builds the whole solution, including this tool
dotnet toolchain.cs -- build

# No arguments starts the interactive menu, which holds every configuration change.
dotnet run --project src/Management/examples/ManagementTool/ManagementTool.csproj

# The two read-only commands.
dotnet run --project src/Management/examples/ManagementTool/ManagementTool.csproj -- info
dotnet run --project src/Management/examples/ManagementTool/ManagementTool.csproj -- config
```

Device selection offers SmartCard devices only, and both commands can still prompt for a device.

## Where the code lives

| Path | Contents |
| --- | --- |
| `Program.cs` | Interactive menu, command dispatch and usage text |
| `Features/` | The SDK calls for each feature, with no console UI |
| `Features/Results/` | Result records returned by the feature classes |
| `Commands/` | The `info` and `config` command handlers |
| `Cli/Menus/` | One interactive menu per feature area |
| `Cli/Prompts/` | Device selection and lock-code entry |
| `Cli/Output/` | Console output helpers |
