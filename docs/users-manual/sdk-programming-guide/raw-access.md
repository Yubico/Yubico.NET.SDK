# Raw access: sending your own commands

The application sessions cover what most applications need, and they do a lot of work for you: they select the
right application on the YubiKey, check that the firmware supports an operation, format each command, interpret
each response, and report errors as typed exceptions. Occasionally you need something they do not model: a command
from a newer firmware, a vendor-specific command, or a test that must send exact bytes. For that the SDK has two
lower levels. This page explains what each level still does for you, what you take on at each step down, and how
to send a command through a raw smart-card session.

Use the highest level that can express what you need. Before you step down, check the application's README: the
operation may exist under a name you did not expect.

## The three levels

| Level | What you use | What the SDK still does | What you take on |
| --- | --- | --- | --- |
| Application session | `PivSession`, `OathSession` and the other application sessions | Everything described on the other pages of this guide | Nothing beyond the application's own rules |
| Raw session | `RawSmartCardSession`, `RawCtapHidSession`, `RawOtpHidSession` | Frames and chains commands, reassembles long responses, refuses overlapping calls, applies the one-connection and one-session rules, sets up a secure channel if you ask for one | Selecting the application, building each command, interpreting each response and status, knowing which firmware supports what |
| Raw connection | `TransmitAndReceiveAsync` on `ISmartCardConnection`; `SendAsync` and `ReceiveAsync` on `IFidoHidConnection` and `IOtpHidConnection` | Moves bytes, and the connection still claims the YubiKey against other connections in your process | Everything else: formatting, chaining, sequencing, never overlapping with anything, and recovery after a failure |

Each step down removes guarantees, not just convenience. A raw session cannot tell that a command will change the
YubiKey in a way a PIV session would have refused, and a raw connection cannot tell that it is interleaving with
a session.

## Raw sessions

A raw session gives you the transport handling of an application session without any application behind it. Over
the smart card interface, that means ISO 7816 commands (APDUs) and responses:

- **Creating one.** `device.CreateRawSmartCardSessionAsync()` opens the smart card interface and returns a session
  that owns the connection. `RawSmartCardSession.CreateAsync(connection)` borrows a connection you opened, so you
  can use it for an application session afterwards. Both follow the rules in
  [Sessions and connections](sessions-and-connections.md): one session per connection, one connection per YubiKey.
- **Selecting.** Creation sends nothing. Call `SelectAsync` with the application identifier, such as
  `ApplicationIds.Piv` or `ApplicationIds.Oath`, before the first command.
- **Framing.** `Configure(firmwareVersion)` tells the session which YubiKey it is talking to, which decides how it
  formats long commands. Call it before the first command when you know the version, for example from
  `device.CachedDeviceInfo`. A raw session does not read the firmware version itself; its `FirmwareVersion` is
  0.0.0 until you configure one.
- **Sending.** `TransmitAndReceiveAsync` takes an `ApduCommand` and returns an `ApduResponse`. With `throwOnError`
  left at `true`, any final status other than `0x9000` throws `ApduException`, whose `StatusWord` holds the status. With
  `throwOnError: false`, you get the response whatever its status and check `SW` yourself.
- **Buffers.** `ApduCommand` refers to the data you give it; it does not copy it. Keep that buffer unchanged until
  the call has finished, then clear it if it is secret. `ApduResponse` owns a copy of the YubiKey's answer: read
  its status and data, then call `Clear()`, which also invalidates `Data`, `RawData` and the status.

The HID raw sessions follow the same pattern, at their own protocol's level. `device.CreateRawCtapHidSessionAsync()`
returns a `RawCtapHidSession` whose `SendAndReceiveAsync` sends one CTAPHID command, such as a CBOR message, and
returns the response payload. It allocates the HID channel on the first exchange, handles keep-alive messages while
the YubiKey waits for a touch, and throws when the YubiKey answers with a CTAPHID error. It adds no CTAP2 or WebAuthn
meaning. `device.CreateRawOtpHidSessionAsync()` returns a `RawOtpHidSession` for the OTP interface: it adds the
checksum to what you send, but cannot check the checksum of what comes back, because only you know how long the
response should be. Check it with `ChecksumUtils.CheckCrc` (namespace `Yubico.YubiKit.Core.Protocols.Otp.Hid`).

### Sample: send an APDU through a raw smart-card session

This method selects the PIV application and sends GET VERSION, a Yubico command that returns the PIV application's
version as three bytes. It assumes a discovered `device` with a smart card interface and the default implicit
usings. It sends only a short command, so it does not call `Configure`.

```csharp
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Sessions;

static async Task<FirmwareVersion?> ReadPivVersionAsync(
    IYubiKey device, CancellationToken ct)
{
    await using var raw = await device.CreateRawSmartCardSessionAsync(ct);
    await raw.SelectAsync(ApplicationIds.Piv, ct);

    var response = await raw.TransmitAndReceiveAsync(
        new ApduCommand(0x00, 0xFD, 0x00, 0x00),
        throwOnError: false,
        cancellationToken: ct);

    try
    {
        return response.IsOK() && response.Data.Length == 3
            ? FirmwareVersion.FromBytes(response.Data.Span)
            : null;
    }
    finally
    {
        response.Clear();
    }
}
```

`IsOK()` checks for status `9000`. `FirmwareVersion.FromBytes` parses the three version bytes. The method
returns `null` for any other status or response length.

The command format, the status words and the meaning of each byte come from the application's specification,
not from the SDK. [APDUs](../yubikey-reference/apdu.md) explains the format.

### A raw session over a secure channel

`CreateRawSmartCardSessionAsync` and `RawSmartCardSession.CreateAsync` each have an overload that takes
`ScpKeyParameters` and a firmware version, and sets up a secure channel when the session is created. Unlike an
application session, it selects no application first, and a `SelectAsync` sent afterwards travels outside the
channel and does not set it up again. Select the application on a plain raw session over your own connection,
dispose that session, then create the secure one over the same connection. The framing is fixed when the channel
is set up, so pass any `ProtocolConfiguration` to the overload rather than calling `Configure` later. See
[Secure channels](secure-channel.md) for the keys.

## Raw connections

`ISmartCardConnection.TransmitAndReceiveAsync` sends the bytes you give it and returns the bytes the YubiKey sends
back. Import `Yubico.YubiKit.Core.Transports.SmartCard` and supply a discovered `IYubiKey device`, the command
as `ReadOnlyMemory<byte> commandBytes` and a `CancellationToken cancellationToken`:

```csharp
await using ISmartCardConnection connection = await device.ConnectAsync<ISmartCardConnection>(cancellationToken);

// You format the complete command, and handle chaining and status words, yourself.
ReadOnlyMemory<byte> reply = await connection.TransmitAndReceiveAsync(commandBytes, cancellationToken);
```

Nothing protects a raw connection from misuse, so these rules are yours to keep:

- **Never mix it with a session.** Do not send raw bytes on a connection while a session, raw or not, is using it.
  The SDK cannot detect the interleaving, and both sides end up with state they did not expect.
- **Never overlap calls.** Await each call before the next. The built-in smart card connection refuses an
  overlapping call; other connections may not.
- **Keep your buffer unchanged until the call finishes**, even after canceling, then clear it if it is secret.
- **After any interrupted or failed exchange, dispose the connection and open a new one.** You cannot tell how
  much of the exchange the YubiKey saw.

If you opened the smart card with shared access (see
[Sessions and connections](sessions-and-connections.md#sharing-the-smart-card-with-other-programs)), other
programs can send commands between yours. To keep a sequence together, wrap it in a PC/SC transaction with
`BeginTransactionAsync`, and end the transaction before you dispose the connection.

## What happens if…

- **…the YubiKey returns an error status.** With `throwOnError: true`, `TransmitAndReceiveAsync` throws
  `ApduException` and its `StatusWord` property holds the status, for example `SWConstants.InsNotSupported` when the
  selected application does not know the instruction. With `throwOnError: false`, you get the response and check
  `SW`.
- **…you forget to select an application.** The YubiKey runs the command in whichever application it has
  selected, if any. At best it answers with an error status; at worst the command means something else there.
- **…you start a second call on a raw session before the first finishes.** The second call throws
  `InvalidOperationException` and sends nothing.
- **…a long command or response is cut off partway.** The raw session refuses further commands. Dispose it and
  the connection, and open new ones; a new raw session over the same connection does not repair the YubiKey's
  state.
- **…you cancel.** As for every operation: the token is checked before each command, and a command already sent
  runs to completion. See [Async, cancellation and threads](async-cancellation-and-threads.md).
- **…another session in your process holds the YubiKey.** Creating the raw session or opening the connection
  throws `ConnectionInUseException`, as for any session.

## Related

- [Core README: send raw APDUs](../../../src/Core/README.md#send-raw-apdus): the raw session and connection
  contracts in full, including HID transport details.
- [Sessions and connections](sessions-and-connections.md): ownership and the one-connection rule.
- [Handling sensitive data](sensitive-data.md): clearing command and response buffers.
