# Sessions and connections

Every YubiKey application in the SDK is used the same way. You find a YubiKey, open a session for the application
you need, call the session's methods, and dispose the session. Under the session is a connection: an open channel
to one of the YubiKey's interfaces. Most of the time a single call opens both, and you never see the connection.
This page explains what that call does, the two rules the SDK enforces about connections and sessions, who
disposes what, and what you can configure when a session is created.

Read it before you open a second session in the same program. The rules on this page are what turn "the
PIV operation failed for no reason" into an exception on the call that caused it.

## From a YubiKey to a session

Three objects are involved:

- **The `IYubiKey`** stands for the physical key. Holding one opens nothing. See
  [Finding and watching YubiKeys](finding-yubikeys.md).
- **A connection** is an open channel through one interface: `ISmartCardConnection` for the smart card interface,
  `IFidoHidConnection` for FIDO HID, or `IOtpHidConnection` for OTP HID. It moves bytes and knows nothing about
  applications.
- **A session**, such as `PivSession` or `OathSession`, runs one application over one connection. Creating it
  selects the application on the YubiKey and reads the firmware version, and its methods are the application's
  operations.

Each application package adds a `Create…Async` extension method to `IYubiKey` that opens the right connection and
creates the session over it in one call. For PIV, import `Yubico.YubiKit.Piv` and supply a discovered `IYubiKey`
named `device` and a `CancellationToken` named `cancellationToken`:

```csharp
await using PivSession piv = await device.CreatePivSessionAsync(cancellationToken: cancellationToken);
```

The session that call returns owns the connection it opened, and disposing the session closes that connection.

| Application | Factory on `IYubiKey` | Interfaces it can use, in the order it tries them |
| --- | --- | --- |
| Management | `CreateManagementSessionAsync` | `SmartCard`, `HidFido`, `HidOtp` |
| PIV | `CreatePivSessionAsync` | `SmartCard` |
| OATH | `CreateOathSessionAsync` | `SmartCard` |
| OpenPGP | `CreateOpenPgpSessionAsync` | `SmartCard` |
| YubiHSM Auth | `CreateHsmAuthSessionAsync` | `SmartCard` |
| Security Domain | `CreateSecurityDomainSessionAsync` | `SmartCard` |
| YubiOTP | `CreateYubiOtpSessionAsync` | `SmartCard`, `HidOtp` |
| CTAP2 | `CreateCtap2SessionAsync` | `HidFido`, `SmartCard` |
| WebAuthn | `CreateWebAuthnClientAsync` | As CTAP2, whose session it creates |

The factory picks the first interface in its list that the key exposes and opens only that one. If opening or
initializing fails, it disposes what it opened and throws; it never falls back to the next interface. Using CTAP2
over the smart card interface of a USB YubiKey needs firmware 5.8 or later; over NFC it is the only option.

## One connection per YubiKey, one session per connection

A YubiKey's smart card interface has one selected application at a time. If a second session selected
Management while your PIV session was in the middle of its work, PIV would stop answering correctly, and the error
would surface later, in the PIV session, with no hint of the cause. Because the YubiKey has no way to protect
itself from this, the SDK enforces two rules, and refuses a violation before anything is sent:

1. **One live connection per physical YubiKey** within your process. The SDK recognizes two device objects as
   the same key if they share at least one interface ID. It then rejects a second connection with
   `ConnectionInUseException`, even if you choose different interfaces. If
   [separate scans](finding-yubikeys.md#looking-once) return objects with no interface in common, coordinate
   access yourself.
2. **One live session per connection.** Creating a second session over a connection that already hosts one throws
   `ConnectionInUseException`.

Both rules are about overlap, not about the number of uses. When a session is disposed, its connection can host the
next session, and when a connection is disposed, the key can take the next connection. Keys that are physically
different are independent: you can have one session on each at the same time.

Another process is kept out by the operating system rather than by these rules. The SDK opens the smart card
interface exclusively, so while another program holds it, opening it throws `ConnectionInUseException` too, and
while you hold it, the other program cannot use it. See
[Sharing the smart card with other programs](#sharing-the-smart-card-with-other-programs).

`ConnectionInUseException` derives from `InvalidOperationException`. If you catch both, catch it first.

## Who disposes what

Whoever creates an object disposes it:

- A session from a `device.Create…Async` factory owns the connection the factory opened. Disposing the session
  closes it.
- A connection you open with `device.ConnectAsync<TConnection>()` is yours. A session you create over it with the
  application's static `CreateAsync(connection, …)` borrows it and leaves it open when disposed, so you can create
  the next session over the same connection.

Use `await using` for every session and connection. When you open a connection yourself, declare it before the
sessions that use it, so the sessions are disposed first. A connection that is never disposed keeps the YubiKey
claimed, and every later attempt to open it in your process throws `ConnectionInUseException`; the SDK may release
it from a finalizer eventually, but you cannot rely on when.

Dispose a session only after the last operation on it has finished. Disposal waits for an exchange that is in
progress, so disposing from inside a callback that the operation is waiting for, such as a touch prompt, can wait
forever.

## Opening the connection yourself

Opening the connection yourself is useful when you run several applications one after another on the same key
and want to keep hold of it in between, so that no other program can take it. The connection type also chooses
the interface, so the factories' choice no longer applies.

### Sample: PIV and OATH on one connection

This fragment reads the PIV PIN attempt counter and then checks whether OATH has a password, using one connection.
It assumes a discovered `IYubiKey device` and a cancellation token `ct`.

```csharp
using Yubico.YubiKit.Core.Transports.SmartCard;
using Yubico.YubiKit.Oath;
using Yubico.YubiKit.Piv;

await using var connection = await device.ConnectAsync<ISmartCardConnection>(ct);

await using (var piv = await PivSession.CreateAsync(connection, cancellationToken: ct))
{
    Console.WriteLine($"PIV PIN attempts left: {await piv.GetPinAttemptsAsync(ct)}");
}

await using var oath = await OathSession.CreateAsync(connection, cancellationToken: ct);
Console.WriteLine($"OATH password protected: {oath.IsPasswordProtected}");
```

Each session selects its own application when it is created, so the OATH session does not depend on what PIV
left selected. PIN verification is a different matter: verify the PIN in the session that performs the operation
that needs it, rather than relying on a verification from an earlier session.

The parameterless `device.ConnectAsync()` opens the key's only interface, and throws when the key has more than
one. Use the typed form for any YubiKey connected over USB.

## Choosing the interface

To make a factory use a specific interface, set `PreferredConnectionType` in `SessionCreationOptions`. This example
uses `device` and `cancellationToken` from the PIV example, with `Yubico.YubiKit.Management`,
`Yubico.YubiKit.Core.Devices` and `Yubico.YubiKit.Core.Sessions` in scope. Close the PIV session first:

```csharp
await using ManagementSession management = await device.CreateManagementSessionAsync(
    new SessionCreationOptions { PreferredConnectionType = ConnectionType.HidOtp },
    cancellationToken);
```

The value must be exactly one of `ConnectionType.SmartCard`, `ConnectionType.HidFido` or `ConnectionType.HidOtp`,
and one the application can use. When you pass secure-channel keys (see below) and no preferred interface, the
factory picks the smart card interface, the only one that carries a secure channel. A session reports the
interface it actually opened in `ConnectionType`.

## What you can set when a session is created

Each factory and each static `CreateAsync` takes an optional `SessionCreationOptions` (namespace
`Yubico.YubiKit.Core.Sessions`):

| Property | What it does | Applies to |
| --- | --- | --- |
| `UserPresencePrompt` | Your `IUserPresencePrompt`, which the session calls when an operation waits for a touch. See [Asking the user for PINs, keys and touch](user-prompts.md). | Every application except Management and Security Domain, which ignore it |
| `ScpKeyParameters` | Keys for a secure channel to the YubiKey. See [Secure channels](secure-channel.md). | Sessions over the smart card interface |
| `PreferredConnectionType` | The interface a factory opens, as above. | `IYubiKey` factories |
| `FirmwareVersionOverride` | The firmware version the session assumes for its feature checks, instead of the one it reads. See [Maintaining compatibility across firmware versions](compatibility.md). | Every application, each by its own rules |
| `ProtocolConfiguration` | Smart-card framing overrides: `ForceShortApdus` to avoid extended-length commands, for a reader that cannot carry them, and `InsSendRemaining` for the instruction that fetches the rest of a long response. | Sessions over the smart card interface |

The session reads the options while it is being created and keeps the values it needs, not the options object.
The prompt and the secure-channel keys are references to your objects: the session uses them for its lifetime but
never disposes them. Dispose them, if they need it, after every session that uses them has been disposed.

## Secrets go in as method arguments

A session never asks for a PIN, password or key by itself. Methods that need one take it as an argument, such as
the `ReadOnlyMemory<byte>` you pass to `IPivSession.VerifyPinAsync`, and your code decides when and how to collect
it. The session borrows the buffer for the duration of the call and never clears it. How to collect the secret
from a person is in [Asking the user for PINs, keys and touch](user-prompts.md); how to keep it out of memory
afterward is in [Handling sensitive data](sensitive-data.md). The WebAuthn client can call your
`ICredentialPrompt` to offer a fingerprint before asking for a PIN.

The YubiKey keeps track of whether the PIV PIN is verified. `IPivSession.IsPinVerifiedAsync` asks the YubiKey
directly without spending an attempt. A session's own state, such as whether a PIV management key was
authenticated, ends with the session.

## What a session tells you about itself

Every session implements `IApplicationSession`:

| Member | Meaning |
| --- | --- |
| `FirmwareVersion` | The firmware version the session works with: read from the YubiKey, or your `FirmwareVersionOverride`. |
| `ConnectionType` | The interface the session runs over. |
| `IsInitialized` | `true` once creation finished, `false` again from the moment disposal starts. |
| `IsAuthenticated` | `true` when a secure channel was set up. It says nothing about PINs, passwords or management keys; each application has its own members for those, such as `IsManagementKeyAuthenticated` on a PIV session. |
| `IsSupported(feature)` | Whether the firmware is new enough for a feature, such as `PivSession.Features.MoveKey`. See [Maintaining compatibility across firmware versions](compatibility.md). |

## Sharing the smart card with other programs

By default the SDK opens the smart card interface exclusively. Programs that commonly hold it are GnuPG's
`scdaemon`, browsers with smart-card support, and operating-system smart card services. When one of them has it
open, your session creation throws `ConnectionInUseException` with the operating system's error as its
`InnerException`. The SDK does not retry. Ask the person to close the other program, or have your program stop it
if it is yours.

If your application must run alongside such a program, you can choose shared access, once, at start-up, before
any discovery or monitoring. Import `Yubico.YubiKit.Core.Transports.SmartCard`:

```csharp
SmartCardConnectionFactory.DefaultSharing = SmartCardSharing.Shared;
```

`SmartCardSharing.ExclusiveWithSharedFallback` tries exclusive access first and falls back to shared. With shared
access, the other program can select a different application or change security state on the YubiKey in the
middle of your session, which is the problem the exclusive default prevents. Choose it only when you understand
what the other program does. `ISmartCardConnection.IsExclusive` reports which access a connection actually got.

## What happens if…

- **…your process already has a connection to the key.** If the SDK recognizes the same key by a shared
  interface ID, it throws `ConnectionInUseException` before sending anything. Dispose the other session or
  connection first, including one opened by a component that watches for devices.
- **…another program holds the smart card.** `ConnectionInUseException`, with the operating system's sharing
  error as `InnerException`. Close the other program and try again.
- **…you create a second session on a connection that has one.** `ConnectionInUseException`. Dispose the first.
- **…you start a second operation before the first finishes.** The second call throws `InvalidOperationException`
  straight away; it does not wait its turn. See
  [Async, cancellation and threads](async-cancellation-and-threads.md#one-operation-at-a-time).
- **…the key does not expose the interface you asked for.** `NotSupportedException`. If no interface the
  application can use is exposed, the factory throws `NotSupportedException` too.
- **…`PreferredConnectionType` is not a single interface, or not one the application can use.**
  `ArgumentException`, before anything is opened.
- **…session creation fails.** The factory disposes the connection it opened before the exception reaches you. A
  session over your own connection leaves that connection open; dispose it if the failure leaves the YubiKey's
  state uncertain.
- **…the key is removed during an operation.** The operation fails with an exception from the transport. Dispose
  the session, and find the key again before opening a new one.
- **…the SDK cannot prove that an earlier connection was released.** Opening throws
  `UnrecoveredConnectionException`. The SDK keeps the key claimed rather than risk two native handles to it. Restart
  the process once the reader or driver problem is resolved.

## Related

- [Core README](../../../src/Core/README.md): connection types, PC/SC sharing and the full ownership constraints.
- [Asking the user for PINs, keys and touch](user-prompts.md): the touch prompt in `SessionCreationOptions`.
- [Migrating from v1: session lifecycle](../../migration/v1-to-v2.md#session-lifecycle): how v1 session and
  connection code maps to these rules.
