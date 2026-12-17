# Cli.Commands — agent guidance

## Example application rules

- Cli.Commands is a support library for the example applications, not a reference implementation.
  Keep the code minimal.
- Do not add hardening that the SDK feature itself doesn't need, such as sanitizing device output or
  defensive validation. Expect the YubiKey to return well-formed content.
- Prefer the shortest readable way to show the feature.
- Escaping text for Spectre.Console markup (`Markup.Escape`) is not hardening: keep it, or the console
  throws on `[` or `]`.
- The repository rules for secrets (zeroing PINs, keys and other sensitive buffers) still apply.

## Purpose

Cli.Commands holds the Spectre.Console.Cli commands that `yk` registers in `src/Cli/YkTool/Program.cs`,
plus per-application helpers that several example tools under `src/<Module>/examples/` also call. It builds
on Cli.Shared for device selection and output. It is not packaged (`IsPackable` is false). An overview is in
[README.md](README.md); repository rules are in the root [CLAUDE.md](../../CLAUDE.md).

## Build and test

```bash
dotnet toolchain.cs -- build
dotnet toolchain.cs -- test --project Cli.Commands
```

The unit test project also references FidoTool, OtpTool and `yk`. Keep OtpTool and `yk` provisioning options
consistent through `OtpHelpers` and `OtpEncodingTests`.

## Where the code lives

| Path | Contents |
| --- | --- |
| `src/Infrastructure/` | `YkCommandBase`, `GlobalSettings`, `YkDeviceContext`, `ExitCode`, `YkCommandInterceptor` |
| `src/Management/`, `src/Fido/`, `src/Oath/`, `src/OpenPgp/`, `src/Piv/`, `src/HsmAuth/`, `src/Otp/` | Commands, their settings classes and the application's `*Helpers` class |
| `tests/Yubico.YubiKit.Cli.Commands.UnitTests/` | Unit tests; no YubiKey needed |

## Writing a command

- Derive from `YkCommandBase<TSettings>`, with settings derived from `GlobalSettings`, and implement
  `ExecuteCommandAsync`. Return an `ExitCode` constant.
- Set `AppletTransports` to the transports the application supports, in preference order. `--transport`
  restricts selection to one of them; an unknown or unsupported value fails before device discovery.
- The base class selects the device and prints the active-device banner. It returns
  `ExitCode.UserCancelled` on `OperationCanceledException`, and `ExitCode.AuthenticationFailed` with the
  message on `OpenPgpAuthenticationException` or `HsmAuthAuthenticationException`. For any other exception it prints the
  message and returns `ExitCode.GenericError`.
- `YkDeviceContext.Info` is the snapshot from device selection, suitable for display. Call
  `ReadLiveInfoAsync` when the command depends on the current configuration.
- `YkDeviceContext.SessionOptions` carries the `--transport` choice and the console touch prompt.
- Override `ExecuteWithSelectionAsync` to do work, such as prompting for a PIN, before device selection.
- Tests replace device selection by setting the internal `SelectDeviceAsync` property.
- `--interactive` is declared in `GlobalSettings` and appears in `--help`, but no command reads it.
  `YkCommandInterceptor` does nothing.
