# HsmAuthTool

HsmAuthTool is an example that manages YubiHSM Auth credentials on a YubiKey with `Yubico.YubiKit.YubiHsm`,
from an interactive menu or the command line.

## About this example

HsmAuthTool is an example application, not a reference implementation. It illustrates one way to work with a
YubiKey through the SDK's YubiHSM Auth features. To keep the code short, it takes the shortest route to each
feature: it trusts what the YubiKey returns and leaves out the validation, output sanitizing and other
hardening a production application may need. Review and harden any code you take from it.

The tool prints generated keys and calculated session keys, so use disposable test credentials.

## Run it

Run from the repository root with .NET 10 and the platform setup described in the
[module README](../../README.md):

```bash
# Interactive menu
dotnet run --project src/YubiHsm/examples/HsmAuthTool/HsmAuthTool.csproj

# Show usage
dotnet run --project src/YubiHsm/examples/HsmAuthTool/HsmAuthTool.csproj -- --help

# Show the YubiHSM Auth status
dotnet run --project src/YubiHsm/examples/HsmAuthTool/HsmAuthTool.csproj -- info
```

The tool prompts for management keys, credential passwords and imported keys. Secret prompts need an
interactive console for masked input.

## What it covers

The interactive menu offers:

- Info: the management key retries left and the number of stored credentials
- List, add (symmetric or derived), delete and generate (asymmetric) credentials
- Calculate session keys from a stored symmetric credential
- Change the management key, and read its retry count
- Factory reset of the YubiHSM Auth application

Session key calculation is available only from the menu. The command line covers the rest:

| Command | What it does |
| --- | --- |
| `info` | Shows the management key retries left and the number of stored credentials. |
| `reset [--force]` | Deletes all credentials and restores the default management key. Asks for confirmation unless `--force` is given. |
| `access change-management-key` | Changes the management key. |
| `credentials list` | Lists the stored credentials. |
| `credentials add LABEL [options]` | Adds a credential. `--algorithm symmetric` (default) stores random keys, which it prints, keys you enter with `--import-keys`, or keys derived from a password with `--derive`. `--algorithm asymmetric` imports an EC P-256 private key you enter. `--touch` requires touch to use the credential. |
| `credentials generate LABEL [--touch]` | Generates an asymmetric credential on the YubiKey and prints its public key. |
| `credentials delete LABEL [--force]` | Deletes a credential. Asks for confirmation unless `--force` is given. |
