# yk

`yk` is a command-line tool that manages a YubiKey's applications through the SDK, one command per task.

## About this example

`yk` is an example application, not a reference implementation. It illustrates one way to work with a
YubiKey through the SDK. To keep the code short, it takes the shortest route to each feature: it trusts
what the YubiKey returns and leaves out the validation, output sanitizing and other hardening a production
application may need. Review and harden any code you take from it.

## Run it

Install the .NET 10 SDK. On Linux, follow the [Linux setup guide](../../../docs/linux-setup.md) first.
From the repository root:

```bash
dotnet run --project src/Cli/YkTool/Yubico.YubiKit.Cli.YkTool.csproj -- --help
dotnet run --project src/Cli/YkTool/Yubico.YubiKit.Cli.YkTool.csproj -- management info
dotnet run --project src/Cli/YkTool/Yubico.YubiKit.Cli.YkTool.csproj -- oath accounts list --serial 12345678
```

Add `--help` after any command to list its options. Every command accepts these options:

- `--serial`, `-s`: use the YubiKey with this serial number.
- `--transport`: use `smartcard`, `fido` or `otp` instead of the command's default transport.

When one matching YubiKey is attached, `yk` uses it. With several attached, it asks you to choose in an
interactive terminal and picks one itself when it cannot ask, so pass `--serial` in scripts.

The exit code is 0 on success, 1 for other errors, 3 when no YubiKey is found, 4 when authentication fails,
5 when you cancel and 7 when the YubiKey or its firmware does not support the operation.

## What it covers

Many commands change or erase data on the YubiKey, including every `reset` and `delete`. Use a YubiKey
you are free to reconfigure.

| Command | Application | Subcommands |
| --- | --- | --- |
| `management` | Device information and configuration | `info`, `config`, `reset` |
| `fido` | FIDO2 | `info`, `reset`, `access` (PIN), `config`, `credentials`, `fingerprints` |
| `oath` | OATH TOTP and HOTP | `info`, `reset`, `access` (password), `accounts` |
| `openpgp` | OpenPGP | `info`, `reset`, `access` (PINs and Reset Code), `keys`, `certificates` |
| `piv` | PIV | `info`, `reset`, `access` (PIN, PUK and management key), `keys`, `certificates` |
| `hsm-auth` | YubiHSM Auth | `info`, `reset`, `access` (management key), `credentials` |
| `otp` | Yubico OTP slots | `info`, `swap`, `delete`, `chalresp`, `hotp`, `static`, `yubiotp`, `calculate`, `ndef`, `settings` |

### Choose the OTP input format

For `yk otp yubiotp SLOT`, choose one public ID source: `--public-id HEX`, `--public-id-modhex MODHEX`
or `--serial-public-id`. Supply 1 to 16 bytes. The option selects the alphabet: `--public-id cb` means
byte `CB`, while `--public-id-modhex cb` means byte `01`. After programming, `yk` shows the public ID
in hex and lowercase ModHex.

For `yk otp hotp SLOT`, supply exactly 20 bytes with `--key HEX` or `--key-base32 BASE32`, or use
`--generate` to generate a key and print it in hex. Add `--show-base32` to `--generate` to print the same
key in Base32 as well. Protect command history and captured output: both encodings represent the secret.
