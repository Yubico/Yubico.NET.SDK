# APDUs

Every application that runs over the YubiKey's smart card interface talks in APDUs (application protocol data
units): the command and response format that ISO 7816-4 defines for smart cards. An application session builds
the commands, sends them and decodes the answers for you, so you can use PIV or OATH without ever seeing one.
This page matters to you when you read a YubiKey protocol specification, read the SDK's trace logs, handle an
`ApduException` and want to know what its status word means, or send your own commands through
[raw access](../sdk-programming-guide/raw-access.md). It explains the parts of a command and a response, the
short and extended formats, how long data is split across several APDUs, and how the SDK represents all of it.

## Command and response

The host sends a command APDU, and the YubiKey answers with exactly one response APDU. For example, this
exchange asks the PIV application for a challenge to authenticate the management key:

```text
command:   00 87 03 9B 04 7C 02 80 00
response:  7C 0A 80 08 3D 12 D6 71 F7 32 75 0D 90 00
```

The command reads as follows:

| CLA | INS | P1 | P2 | Lc | Data |
| --- | --- | --- | --- | --- | --- |
| `00` | `87` | `03` | `9B` | `04` | `7C 02 80 00` |

- **CLA** (class) is `00` for ordinary commands. Bit `0x10` marks a command that continues in the next APDU,
  described under [Long data](#long-data).
- **INS** (instruction) says what to do. `87` is PIV's GENERAL AUTHENTICATE.
- **P1** and **P2** (parameters) qualify the instruction. Their meaning depends on INS; here they name the key
  algorithm (`03`) and the key (`9B`, the management key).
- **Lc** is the number of data bytes that follow, and **Data** is the command's payload, often itself a TLV
  structure (see [TLV](../support/tlv.md)). A command without data has neither.
- **Le** is the most response data the host will accept. It comes last and is absent from this example.

The response is the data the YubiKey returns, if any, followed by two status bytes, SW1 and SW2, which together
form the status word. `90 00` means success. A response can be the status word alone, which is what a failure
always looks like and what a successful command that returns nothing looks like.

## Status words

The status word is how the YubiKey reports the outcome. The values come from ISO 7816-4, with some meanings
specific to an application. `SWConstants` gives names to the common ones:

| Status word | Name in `SWConstants` | What it usually means |
| --- | --- | --- |
| `90 00` | `Success` | The command succeeded. |
| `61 xx` | | Success, and more response data is waiting; `xx` is how much (`00` means 256 or more). See [Long data](#long-data). |
| `63 Cx` | `VerifyFail` plus the count | A PIN or password was wrong; `x` is the number of attempts left. `SWConstants.ExtractRetryCount` reads it. |
| `67 00` | `WrongLength` | Lc or the data has the wrong length for this command. |
| `69 82` | `SecurityStatusNotSatisfied` | The command needs a PIN, key or touch that has not been given in this session. |
| `69 83` | `AuthenticationMethodBlocked` | The PIN, PUK or key is blocked. |
| `69 85` | `ConditionsNotSatisfied` | The YubiKey is not in a state that allows the command, such as a reset while the PIN still works. |
| `6A 80` | `InvalidCommandDataParameter` | The data is malformed. |
| `6A 82` | `FileOrApplicationNotFound` | The application or data object does not exist on this YubiKey, or the application is disabled. |
| `6A 84` | `NotEnoughSpace` | The YubiKey has no room for the data. |
| `6A 86` | `IncorrectP1orP2` | P1 or P2 is not valid for this instruction. |
| `6D 00` | `InsNotSupported` | The selected application does not know this instruction. |
| `6E 00` | `ClaNotSupported` | The selected application does not accept this class byte. |

Each application documents its own use of these values. PIV, for example, reports a wrong PIN as `63 Cx`, and
the PIV session turns that into a `PivAuthenticationException` with the remaining attempts.

## Short and extended APDUs

ISO 7816-4 defines two encodings of the length fields:

| | Short | Extended |
| --- | --- | --- |
| Lc | One byte: 1 to 255 data bytes | Three bytes, `00` then two bytes: 1 to 65,535 |
| Le | One byte; `00` means 256 | Two bytes, or three without data; `00 00` means 65,536 |
| Longer data | Split across several commands (chaining) | Sent in one command, up to the card's limit |

YubiKeys accept both over USB. The SDK uses extended APDUs over a USB smart card connection and short APDUs
with chaining over NFC. You can make it use short APDUs over USB as well by setting
`ProtocolConfiguration.ForceShortApdus`, for example in `SessionCreationOptions.ProtocolConfiguration`.

In extended mode the SDK limits a complete command, header and length fields included, to 3,062 bytes on
firmware 5.0 and later, and rejects a longer command with `NotSupportedException` before sending it.

The SDK always includes an Le field. When you leave `ApduCommand.Le` at 0, it sends `00`, which asks the
YubiKey for as much data as it has. With `Le` at 0, the GENERAL AUTHENTICATE command above goes out over NFC
as `00 87 03 9B 04 7C 02 80 00 00`.

## Long data

### Commands: chaining

In the short format, a command carries at most 255 data bytes. To send more, the host splits the data across
several commands with the same INS, P1 and P2, and sets bit `0x10` in CLA on every one except the last. The
YubiKey answers each intermediate command with `90 00` and acts only when the last one arrives. The pieces are
split by length alone: a TLV structure can be cut anywhere, and the next piece continues where the previous
one stopped.

For example, a PIV signature with a 2048-bit RSA key sends 268 bytes of data. In short mode, the SDK sends the
first 255 bytes with CLA `10` and the remaining 13 with CLA `00`. If the YubiKey rejects an intermediate piece,
the SDK stops and returns that response.

### Responses: GET RESPONSE

A short response carries at most 256 data bytes. When the YubiKey has more, it returns the first part with
SW1 `61`, and the host asks for the rest with GET RESPONSE (`00 C0 00 00`), repeating until the status is
`90 00`. Reading the PIV attestation certificate looks like this:

```text
command:   00 CB 3F FF 05 5C 03 5F FF 01      GET DATA, attestation certificate
response:  53 82 02 F5 ... 61 FF              first part; at least 255 bytes remain
command:   00 C0 00 00                        GET RESPONSE
response:  A9 E9 C1 5B ... 61 F9              next part; 249 bytes remain
command:   00 C0 00 00                        GET RESPONSE
response:  28 42 E5 8D ... 90 00              last part
```

Some applications use their own instruction for this follow-up: OATH, for example, uses `A5` (SEND REMAINING).
The SDK knows each application's instruction and joins the parts into one response for you, over USB and NFC
alike. If you send your own commands to an application that uses a different instruction, set
`ProtocolConfiguration.InsSendRemaining`.

## How the SDK represents APDUs

The types are in `Yubico.YubiKit.Core.Protocols.SmartCard.Apdu`:

- **`ApduCommand`** holds `Cla`, `Ins`, `P1`, `P2`, `Data` and `Le`. You describe the logical command; the SDK
  chooses short or extended encoding, chains the data and collects the response parts. `ApduCommand` keeps a
  reference to your `Data` buffer rather than a copy, so keep the buffer unchanged until the exchange has
  finished, and clear it afterwards if it holds a secret.
- **`ApduResponse`** holds the complete response after any GET RESPONSE rounds: `Data` without the status word,
  `SW`, `SW1`, `SW2`, and `IsOK()`, which is `true` for `90 00`. It owns a copy of the bytes. When the response
  carries secret material, read the status and the data, then call `Clear()`, which zeroes them.
- **`SWConstants`** names the common status words, as in the table above.
- **`ApduException`** is what you catch when a status word means failure. Its `StatusWord` property holds the status
  word, and `Cla`, `Ins`, `P1` and `P2` identify the command when they are known.

The status word is a `short`. Every status word from `80 00` up, including `90 00`, is therefore a negative
number: `response.SW == 0x9000` is always `false`, and the compiler only warns about it. Compare with
`SWConstants.Success` or `IsOK()`, and format the value with `{response.SW:X4}`, which prints `9000`.

When you use an application session, none of this appears in your code: the session builds every APDU,
interprets the status words it expects, and reports failures as exceptions. Where a session reports a failure
as `ApduException`, read its `StatusWord` with the table above. To send your own commands, see
[Raw access: sending your own commands](../sdk-programming-guide/raw-access.md), which covers
`RawSmartCardSession`, selecting an application and what you take on when you bypass a session.

## Related

- [USB and NFC interfaces](transports.md): which applications use the smart card interface.
- [TLV](../support/tlv.md): the encoding inside most command and response data.
- [Core README: Send raw APDUs](../../../src/Core/README.md#send-raw-apdus): the raw-session API at task level.
