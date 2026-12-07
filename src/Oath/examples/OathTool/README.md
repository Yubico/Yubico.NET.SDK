# OathTool

OathTool is a command-line example that manages TOTP and HOTP accounts on a YubiKey with `Yubico.YubiKit.Oath`.

## About this example

OathTool is an example application, not a reference implementation. It illustrates one way to work with a
YubiKey through the SDK's OATH features. To keep the code short, it takes the shortest route to each feature:
it trusts what the YubiKey returns and leaves out the validation, output sanitizing and other hardening a
production application may need. Review and harden any code you take from it.

## Run it

Run from the repository root with .NET 10 and the platform setup described in the
[module README](../../README.md). OathTool has no interactive menu; pass a command after `--`:

```bash
# Show usage
dotnet run --project src/Oath/examples/OathTool/OathTool.csproj -- --help

# Show the OATH application status
dotnet run --project src/Oath/examples/OathTool/OathTool.csproj -- info

# Calculate codes for all accounts
dotnet run --project src/Oath/examples/OathTool/OathTool.csproj -- accounts code
```

When the OATH application has a password, commands prompt for it. `--password` (`-p`) supplies it on the
command line instead.

## What it covers

| Command | What it does |
| --- | --- |
| `info` | Shows the OATH version, whether a password is set, and the device ID. |
| `reset [--force]` | Erases all accounts and the password. Asks for confirmation unless `--force` is given. |
| `access change [--new-password PASSWORD] [--clear]` | Sets or changes the access password, or removes it with `--clear`. |
| `accounts list` | Lists the stored accounts. |
| `accounts code [QUERY]` | Calculates codes for all accounts, or for the one account whose name contains `QUERY`. |
| `accounts add NAME SECRET` | Adds an account from a Base32 secret. Options: `--issuer`, `--oath-type TOTP\|HOTP`, `--digits`, `--algorithm SHA1\|SHA256\|SHA512`, `--period`, `--touch`. Defaults are TOTP, 6 digits, SHA1 and 30 seconds. |
| `accounts uri URI [--touch]` | Adds an account from an `otpauth://` URI. |
| `accounts rename NAME NEW_NAME` | Renames an account. Write `NEW_NAME` as `issuer:name` to set an issuer. |
| `accounts delete NAME` | Deletes an account. |

`QUERY` and `NAME` match any part of an account's `issuer:name` and must match exactly one account.
`accounts add`, `accounts uri`, `accounts rename` and `accounts delete` ask for confirmation unless `--force`
is given.
