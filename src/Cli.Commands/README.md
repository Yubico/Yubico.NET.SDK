# Cli.Commands

Support library for the SDK's example command-line tools.

## About this library

Cli.Commands is part of the example tooling, not a reference implementation. It illustrates one way to
build YubiKey commands on the SDK. To keep the code short, it takes the shortest route to each feature: it
trusts what the YubiKey returns and leaves out the validation, output sanitizing and other hardening a
production application may need. Review and harden any code you take from it. The library is not published
as a package.

## What's in it

- **Commands.** The Spectre.Console.Cli commands that [yk](../Cli/YkTool/README.md) is built from, one
  folder per application: Management, FIDO2, OATH, OpenPGP, PIV, YubiHSM Auth and Yubico OTP.
- **Command infrastructure.** `YkCommandBase<TSettings>` handles the `--serial` and `--transport` options,
  selects the YubiKey, prints which one is in use and maps failures to exit codes. `GlobalSettings` declares
  the shared options, `YkDeviceContext` carries the selected device to the command, and `ExitCode` lists the
  exit codes.
- **Helpers.** `FidoHelpers`, `HsmAuthHelpers`, `OathHelpers`, `OpenPgpHelpers`, `OtpHelpers` and
  `PivHelpers` hold the argument parsing, display and prompting code that each application's commands share.

## Used by

- [yk](../Cli/YkTool/README.md)
- The example tools: [FidoTool](../Ctap2/examples/FidoTool/README.md),
  [HsmAuthTool](../YubiHsm/examples/HsmAuthTool/README.md),
  [ManagementTool](../Management/examples/ManagementTool/README.md),
  [OathTool](../Oath/examples/OathTool/README.md),
  [OpenPgpTool](../OpenPgp/examples/OpenPgpTool/README.md),
  [OtpTool](../YubiOtp/examples/OtpTool/README.md) and
  [PivTool](../Piv/examples/PivTool/README.md)
