# OpenPgpTool

OpenPgpTool is a command-line example that manages the OpenPGP application on a YubiKey with
`Yubico.YubiKit.OpenPgp`: PINs, keys, certificates and reset.

## About this example

OpenPgpTool is an example application, not a reference implementation. It illustrates one way to work with a
YubiKey through the SDK's OpenPGP features. To keep the code short, it takes the shortest route to each
feature: it trusts what the YubiKey returns and leaves out the validation, output sanitizing and other
hardening a production application may need. Review and harden any code you take from it.

## Run it

Run from the repository root with .NET 10 and the platform setup described in the
[module README](../../README.md). OpenPgpTool has no interactive menu; pass a command after `--`:

```bash
# Show usage
dotnet run --project src/OpenPgp/examples/OpenPgpTool/OpenPgpTool.csproj -- --help

# Show the OpenPGP application status
dotnet run --project src/OpenPgp/examples/OpenPgpTool/OpenPgpTool.csproj -- info

# Generate an Ed25519 signature key
dotnet run --project src/OpenPgp/examples/OpenPgpTool/OpenPgpTool.csproj -- keys generate sig --algorithm Ed25519
```

Commands that need a PIN, Admin PIN or Reset Code prompt for it, or take it from an option such as `--pin` or
`--admin-pin`. Add `--help` after any command to see its arguments and options. `KEY` is a key slot: `sig`,
`dec`, `aut` or `att`.

## What it covers

| Command | What it does |
| --- | --- |
| `info` | Shows the application version, serial number, PIN status, signature counter, keys and touch policies. |
| `reset [--force]` | Resets the OpenPGP application: deletes the `sig`, `dec` and `aut` keys and certificates and restores the default PINs, but keeps the attestation key and certificate. Asks for confirmation unless `--force` is given. |
| `access change-pin` | Changes the User PIN. |
| `access change-admin-pin` | Changes the Admin PIN. |
| `access set-reset-code` | Sets or changes the Reset Code. |
| `access unblock-pin` | Unblocks the User PIN with the Reset Code. |
| `access set-retries USER RESET ADMIN` | Sets the retry counts for the User PIN, Reset Code and Admin PIN. |
| `keys generate KEY [--algorithm ALG]` | Generates a key in `sig`, `dec` or `aut`. `ALG` is `RSA2048` (default), `RSA3072`, `RSA4096`, `ECCP256`, `ECCP384`, `ECCP521`, `Ed25519` or `X25519`. |
| `keys import KEY PEM_FILE` | Imports a private key from a PEM file. |
| `keys set-touch KEY POLICY [--force]` | Sets the touch policy: `on`, `off`, `fixed`, `cached` or `cached-fixed`. Asks for confirmation before a fixed policy unless `--force` is given. |
| `keys attest KEY` | Creates an attestation certificate for a key, replacing the slot's certificate. |
| `certificates export KEY [--format PEM\|DER]` | Writes a slot's certificate to standard output. |
| `certificates import KEY CERT_FILE` | Stores a certificate from a PEM or DER file in a slot. |
| `certificates delete KEY [--force]` | Deletes a slot's certificate. Asks for confirmation unless `--force` is given. |
