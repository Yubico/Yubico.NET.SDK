# Cli.Shared — agent guidance

## Example application rules

- Cli.Shared is a support library for the example applications, not a reference implementation.
  Keep the code minimal.
- Do not add hardening that the SDK feature itself doesn't need, such as sanitizing device output or
  defensive validation. Expect the YubiKey to return well-formed content.
- Prefer the shortest readable way to show the feature.
- Escaping text for Spectre.Console markup (`Markup.Escape`) is not hardening: keep it, or the console
  throws on `[` or `]`.
- The repository rules for secrets (zeroing PINs, keys and other sensitive buffers) still apply.

## Purpose

Cli.Shared holds the console plumbing that `yk`, Cli.Commands and the example tools under
`src/<Module>/examples/` share: device selection, Spectre.Console output, confirmation and touch prompts,
masked credential entry, and small argument and menu helpers. It is not packaged (`IsPackable` is false).
An overview is in [README.md](README.md); repository rules are in the root [CLAUDE.md](../../CLAUDE.md).

## Build and test

```bash
dotnet toolchain.cs -- build
dotnet toolchain.cs -- test --project Cli.Shared
```

## Where the code lives

| Path | Contents |
| --- | --- |
| `src/Device/` | `DeviceSelector`, `DeviceSelection`, `NonInteractiveSelection`, transport and form-factor display names |
| `src/Output/` | `OutputHelpers`, `ConfirmationPrompts`, `ConsoleUserPresencePrompt`, `PinPrompt`, `SecureCredential` |
| `src/Cli/` | `ArgumentParser`, `CommandHelper`, `InteractiveMenuBuilder`, `SessionHelper` |
| `tests/Yubico.YubiKit.Cli.Shared.UnitTests/` | Unit tests; no YubiKey needed |

## Working here

- A change here reaches every tool that references the library. Build the solution, not only this project.
- The `OutputHelpers` write methods take plain text and escape it. `WriteKeyValueMarkup` and the `content`
  of `CreatePanel` take markup; escape any plain text you put in them.
- `PinPrompt` and `SecureCredential` return an `IMemoryOwner<byte>` that zeroes its buffer on disposal.
  Callers consume it with `using`.
- Tests replace discovery and the device-info read through the internal `DeviceSelector` constructor, and
  console I/O through the internal `ConsoleUserPresencePrompt` constructor and the `SecureCredential`
  `...ForTesting` members. OathTool also uses the internal `DeviceSelector` constructor (`InternalsVisibleTo`
  in the project file).
