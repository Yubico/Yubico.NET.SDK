# OtpTool

OtpTool is a command-line example that programs and reads the two OTP slots on a YubiKey with
`Yubico.YubiKit.YubiOtp`.

## About this example

OtpTool is an example application, not a reference implementation. It illustrates one way to work with a
YubiKey through the SDK's YubiOTP features. To keep the code short, it takes the shortest route to each
feature: it trusts what the YubiKey returns and leaves out the validation, output sanitizing and other
hardening a production application may need. Review and harden any code you take from it.

The programming commands overwrite the slot you name. Use a slot whose configuration you can lose.

## Run it

Run from the repository root with .NET 10 and the platform setup described in the
[module README](../../README.md). OtpTool has no interactive menu; pass a command after `--`:

```bash
# Show usage
dotnet run --project src/YubiOtp/examples/OtpTool/OtpTool.csproj -- --help

# Show the slot status
dotnet run --project src/YubiOtp/examples/OtpTool/OtpTool.csproj -- info

# Program slot 2 for challenge-response with a random key, then calculate a response
dotnet run --project src/YubiOtp/examples/OtpTool/OtpTool.csproj -- chalresp 2 --generate --require-touch
dotnet run --project src/YubiOtp/examples/OtpTool/OtpTool.csproj -- calculate 2 48656C6C6F
```

`SLOT` is `1` or `2`. Add `--help` after a command to see its options.

Most commands accept these options:

| Option | Effect |
| --- | --- |
| `--access-code HEX` | The slot's current 6-byte access code, for writes to a protected slot. `swap` does not accept it. |
| `--delete-access-code` | With `--access-code`, removes the access code when programming a slot or updating its settings. Without it, the tool keeps the code. |
| `--force`, `-f` | Skips confirmation prompts. |
| `--json`, `-j` | Writes JSON. Commands that change the YubiKey also need `--force`. |

## What it covers

| Command | What it does |
| --- | --- |
| `info` | Shows the firmware version and the state of both slots. |
| `swap` | Swaps the configurations of slot 1 and slot 2. |
| `delete SLOT` | Deletes a slot's configuration. |
| `chalresp SLOT` | Programs HMAC-SHA1 challenge-response with `--key HEX` or `--generate`, and optionally `--require-touch`. |
| `hotp SLOT` | Programs OATH-HOTP with `--key HEX`, `--key-base32 BASE32` or `--generate`, and optionally `--digits 6\|8` and `--imf N`. |
| `static SLOT` | Programs a static password with `--password TEXT` or `--generate` (lowercase ModHex, optional `--length N`, 1 to 38, default 38), and optionally `--keyboard-layout`. |
| `yubiotp SLOT` | Programs Yubico OTP. Choose a public ID (`--public-id HEX`, `--public-id-modhex MODHEX` or `--serial-public-id`), private ID (`--private-id` or `--generate-private-id`) and AES key (`--key` or `--generate-key`). |
| `calculate SLOT CHALLENGE` | Sends a hex challenge to a challenge-response slot and prints the response. |
| `ndef SLOT` | Sets the NFC NDEF record for a slot to the URI or text given with `--prefix`, and `--ndef-type TEXT\|URI` (default URI). Without `--prefix`, it turns off NDEF for the slot. |
| `settings SLOT` | Updates a slot's flags: `--pacing 10\|20` and `--no-enter`. |

Every command except `info` and `calculate` asks for confirmation unless `--force` is given. In
human-readable output, the tool prints the keys, IDs and passwords it generates.

For `yubiotp`, choose exactly one public ID source. Supply 1 to 16 bytes. `--public-id cb` means byte
`CB`, while `--public-id-modhex cb` means byte `01`. After programming, the tool shows the public ID in
hex and lowercase ModHex. In JSON, `publicId` is hex and `publicIdModHex` is ModHex.

For `hotp`, supply exactly 20 bytes in one encoding or use `--generate`. The tool prints a generated key
in hex. Use `--generate --show-base32` to print the same key in Base32 as well. JSON omits both forms of
the key. Protect command history and captured output: both encodings represent the secret.
