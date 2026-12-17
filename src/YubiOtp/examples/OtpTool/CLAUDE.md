# OtpTool — agent guidance

## Example application rules

- OtpTool is an example application, not a reference implementation. Keep the code minimal.
- Do not add hardening that the SDK feature itself doesn't need, such as sanitizing device output or
  defensive validation. Expect the YubiKey to return well-formed content.
- Prefer the shortest readable way to show the feature.
- Escaping text for Spectre.Console markup (`Markup.Escape`) is not hardening: keep it, or the console
  throws on `[` or `]`.
- The repository rules for secrets (zeroing PINs, keys and other sensitive buffers) still apply.

## Purpose

OtpTool shows how to read, program and use the two OTP slots with `Yubico.YubiKit.YubiOtp`: Yubico OTP,
static password, OATH-HOTP and HMAC-SHA1 challenge-response, plus swap, delete, NDEF and slot settings. It is
command-line only; there is no interactive menu. Commands and options are in [README.md](README.md); module
rules are in the [YubiOTP CLAUDE.md](../../CLAUDE.md) and the repository root [CLAUDE.md](../../../../CLAUDE.md).

## Build and run

From the repository root:

```bash
# Builds the whole solution, including this tool
dotnet toolchain.cs -- build

dotnet run --project src/YubiOtp/examples/OtpTool/OtpTool.csproj -- info
```

`OtpEncodingTests` in Cli.Commands covers the shared provisioning options and OtpTool's password generator.
Run `dotnet toolchain.cs -- test --project Cli.Commands --filter "FullyQualifiedName~OtpEncodingTests"`.

## Where the code lives

| Path | Contents |
| --- | --- |
| `Program.cs` | Parses options and dispatches to a command; maps errors to exit codes |
| `CliOptions.cs` | The option record, the parser, and the general and per-command help text |
| `Commands/` | One static class per command, such as `ChalRespCommand` and `NdefCommand` |
| `DeviceHelper.cs` | Device selection over `Cli.Shared` (SmartCard or OTP HID) and session creation |
| `OutputHelper.cs` | Console and JSON output, and hex parsing |

`calculate` opens the session over OTP HID when the key has it; other commands use the default connection order.

To add a command, add its options to `CliOptions`, its help text to `PrintHelp` and `PrintCommandHelp`, a class
in `Commands/`, its case in `Program.cs`, and a row in this tool's README. If it changes the YubiKey, also add
it to the list in `CliOptions.Validate` that requires `--force` with `--json`.
