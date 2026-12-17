# Cli.Shared

Support library for the SDK's example command-line tools.

## About this library

Cli.Shared is part of the example tooling, not a reference implementation. It illustrates one way to
handle device selection, console output and credential prompts around the SDK. To keep the code short, it
takes the shortest route to each feature: it trusts what the YubiKey returns and leaves out the validation,
output sanitizing and other hardening a production application may need. Review and harden any code you take
from it. The library is not published as a package.

## What's in it

- **Device selection.** `DeviceSelector` finds YubiKeys over the transports a tool supports, filters by
  serial number, and selects one or prompts for a choice. An explicit serial must match exactly one
  eligible device's `SerialNumber`. Display-only metadata cannot establish that match. Otherwise, `NonInteractiveSelection` sets what happens with
  several devices when there is no terminal to prompt on. The result is a `DeviceSelection` with display
  details.
- **Output.** `OutputHelpers` writes headers, messages, key-value pairs, hex and tables with
  Spectre.Console. `ConfirmationPrompts` asks before dangerous or destructive operations.
  `ConsoleUserPresencePrompt` tells the user when to touch the YubiKey.
- **Credentials.** `PinPrompt` and `SecureCredential` read PINs and passwords with masked input and return
  buffers that are cleared when disposed.
- **Command-line plumbing.** `ArgumentParser` reads flags and options from `args`, `InteractiveMenuBuilder`
  runs a menu loop, `SessionHelper` wraps device selection and session setup, and `CommandHelper` creates a
  cancellation source that fires on Ctrl+C.

## Used by

- [yk](../Cli/YkTool/README.md)
- [Cli.Commands](../Cli.Commands/README.md)
- The example tools: [FidoTool](../Ctap2/examples/FidoTool/README.md),
  [HsmAuthTool](../YubiHsm/examples/HsmAuthTool/README.md),
  [ManagementTool](../Management/examples/ManagementTool/README.md),
  [OathTool](../Oath/examples/OathTool/README.md),
  [OpenPgpTool](../OpenPgp/examples/OpenPgpTool/README.md),
  [OtpTool](../YubiOtp/examples/OtpTool/README.md) and
  [PivTool](../Piv/examples/PivTool/README.md)
