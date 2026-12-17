# Async, cancellation and threads

Every SDK operation that talks to a YubiKey is asynchronous and takes a `CancellationToken`. That makes it easy to
keep a user interface responsive and to offer a Cancel button, but a YubiKey is not a web service: once it has
received a command, nothing the computer does can take the command back. This page explains what cancellation
can and cannot stop, why a session runs one operation at a time, and how to get results and notifications onto
your user-interface thread.

Read it before you add a Cancel button, a timeout, or a second thread that uses the same YubiKey.

## Where async and cancellation apply

| Area | What cancellation stops | What it cannot stop |
| --- | --- | --- |
| Discovery: `FindAllAsync`, `FindFirstAsync`, `FindFirstOrDefaultAsync` | The SDK's wait for results | Operating-system calls already under way; they finish and clean up in the background |
| Watching: `WatchAsync` | That one stream | The shared monitor, when the stream came from `monitor.WatchAsync` |
| Monitor start-up: `CreateMonitorAsync` | Start-up only | The monitor once it has been returned; dispose it to stop it |
| Session creation: `Create…SessionAsync`, `CreateAsync` | Opening and initializing, between commands | A command already sent |
| Smart-card operations: PIV, OATH, OpenPGP, YubiHSM Auth, Security Domain, Management, and CTAP2 or YubiOTP over the smart card interface | The next command, if cancellation is seen before it is sent | A command already sent; the call returns when the YubiKey answers |
| FIDO HID operations: CTAP2 and WebAuthn over USB HID | A wait for touch or fingerprint: the SDK asks the YubiKey to cancel and waits for its answer | The YubiKey's answer, which can be a success |
| OTP HID operations: YubiOTP over USB HID | A wait for touch: the SDK resets the YubiKey's wait | A configuration write already sent |
| Prompts: `ICredentialPrompt`, `IUserPresencePrompt` | Whatever your callback does with the token it receives | Nothing else; see [Asking the user for PINs, keys and touch](user-prompts.md) |

Methods that do not talk to the YubiKey, such as OATH's `DeriveKey`, are synchronous and take no token.

## What cancellation means

Cancellation in the SDK is cooperative. The SDK checks your token before each command it sends to the YubiKey.
If the token is already canceled, the command is not sent and the call throws `OperationCanceledException`. Once
a smart-card command has been sent, the YubiKey runs it to completion, and the task you are awaiting stays pending
until the answer arrives. That is not a defect you can work around: the YubiKey has no "abort" for a command in
progress, and the SDK keeps your input buffers in use until the exchange is over.

Two consequences follow, and both change how you write code:

- **A successful result can arrive after you canceled.** Over FIDO HID, the SDK asks the YubiKey to stop waiting
  for a touch, but if the person touched it at the same moment, the operation completes. Treat a canceled
  operation as "may or may not have happened" until you have the task's result.
- **Cancellation does not roll back.** Many operations send several commands. PIV `ResetAsync`, for example,
  blocks the PIN and the PUK before it sends the reset, and switching PIV to PIN-protected administration stores
  the management key in one data object and records the mode in another. Canceling between commands leaves the
  first change in place. Read the state back before deciding what to do next.

Always await an operation to the end, including after you cancel it. Only then dispose the session, clear the
buffers you passed in, and reuse or dispose your prompts. Abandoning the task, for example with
`Task.WaitAsync(timeout)`, ends your wait but not the operation: the SDK still holds the session and your buffers,
and the next call on that session throws because the first is still running.

A timeout is cancellation with a clock: use `CancellationTokenSource.CancelAfter` or a linked token source, as in
the sample below. It behaves exactly like a Cancel button, including the delay before a command already sent
returns.

If an exchange fails partway, for example because the key was pulled out or a long response was cut off, the
session can refuse further commands. Dispose it and the connection, and open new ones.

## One operation at a time

The YubiKey itself is effectively single-threaded: it works on one command at a time, and a command from one part
of your program changes state that another part relies on, such as the selected application or a verified PIN.
The SDK makes that visible rather than hiding it:

- **A session runs one operation at a time.** If you start an operation while another on the same session is
  still running, the new call throws `InvalidOperationException` straight away. It does not wait for its turn.
- **The protection covers one exchange with the YubiKey, not a whole operation.** An operation that sends several
  commands releases the session between them. A second operation started during that gap may be refused, or may
  run its own commands in between. Neither is what you want, so keep each session to one caller at a time.
- **Sequential use from different threads is fine.** A session has no thread affinity. Await each operation before
  starting the next and it does not matter which thread starts it.
- **Different YubiKeys are independent.** One session per key, each used by its own task, can run in parallel.
- **Discovery and monitors are safe to use concurrently.** The `YubiKeyManager` methods can be called from any
  thread at the same time, and any number of `WatchAsync` loops can run at once. Do not call a monitor's
  `DisposeAsync` from two places at once.

When several parts of your application need the same YubiKey, give them one session and a gate that hands out
turns.

### Sample: sharing a session with a timeout

This class serializes access to one PIV session and applies a time limit to each turn. It assumes the default
implicit usings; whoever creates it owns the session and disposes it after the last turn has finished.

```csharp
using Yubico.YubiKit.Piv;

// Lets several parts of an application share one PIV session, one operation at a time.
public sealed class PivSessionGate(IPivSession session)
{
    private readonly SemaphoreSlim _turn = new(1, 1);

    public async Task<T> RunAsync<T>(
        Func<IPivSession, CancellationToken, Task<T>> operation,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);

        await _turn.WaitAsync(limit.Token);
        try
        {
            // Await the whole operation before releasing the turn, even after the timeout fires:
            // a command the YubiKey has already received runs to completion.
            return await operation(session, limit.Token);
        }
        finally
        {
            _turn.Release();
        }
    }
}
```

Pass the whole workflow to `RunAsync` as one turn. For instance, verify the PIN and sign in the same delegate
so another caller cannot use the session in between. Allow enough time for the person to find and touch the key.

## Updating a user interface

The SDK does not use your user-interface thread. Three kinds of code reach you on other threads:

- Callbacks: `IUserPresencePrompt` and `ICredentialPrompt` methods can run on any thread.
- Device changes, when you read the stream with `ConfigureAwait(false)` or from a background service.
- Anything you start with `Task.Run`.

When you `await` an SDK method from the user-interface thread, your code continues on that thread afterwards, as
with any `await` in .NET; you need nothing extra for results. For the cases above, hand the work to the
user-interface thread asynchronously, with `SynchronizationContext.Post` or your framework's dispatcher, and
return. Never block one thread while waiting for another:

- Do not call `.Result`, `.Wait()` or `GetAwaiter().GetResult()` on an SDK task from the user-interface thread.
  Await it.
- Do not wait synchronously for the dispatcher from inside a prompt callback. The operation that called your
  prompt is waiting for it to return.
- Do not call back into the session, or dispose it, from inside a prompt callback; schedule that work for after
  the operation completes.
- Keep `ConsoleCredentialReader` and other blocking readers off the user-interface thread.

### Sample: device changes on a user-interface thread

Capture `ui` from `SynchronizationContext.Current` on the user-interface thread. The watch loop can resume without
that context. It posts each change to `ui` so your `apply` handler can update the screen.

```csharp
using Yubico.YubiKit.Core.Devices;

static async Task WatchForUiAsync(
    SynchronizationContext ui,
    Action<DeviceChange> apply,
    CancellationToken ct)
{
    await foreach (var change in YubiKeyManager.WatchAsync(ct).ConfigureAwait(false))
    {
        ui.Post(_ => apply(change), null);
    }
}
```

The SDK limits how many changes wait in its own buffer, but not how many you post. If your handler is slow,
posted work piles up on the user-interface thread; redraw from the latest state rather than once per change if
that matters to you.

## Shutting down cleanly

Shut down in the reverse order of creation, and await each step:

1. Cancel the token your operations and watch loops use.
2. Await the operations and loops until they have ended, including any that throw `OperationCanceledException`.
3. Dispose the sessions, then any connections you opened yourself.
4. Dispose the monitor, if you created one.
5. Dispose your prompts and your logger factory, if they need it.

Prefer `DisposeAsync` (`await using`) everywhere. Synchronous `Dispose` waits for the same work and blocks the
calling thread while it does.

## What happens if…

- **…you cancel before the command is sent.** The call throws `OperationCanceledException` and the YubiKey sees
  nothing.
- **…you cancel while the YubiKey is working on a smart-card command.** Nothing visible happens until the YubiKey
  answers. Then the operation either completes normally or, if it had more commands to send, throws
  `OperationCanceledException` before sending the next one.
- **…you cancel while a FIDO HID operation waits for a touch.** The SDK asks the YubiKey to cancel and waits for
  its answer. The call usually throws, but completes successfully if the touch won the race.
- **…you cancel while the YubiKey waits for a touch over the smart card interface.** The YubiKey keeps waiting
  until it is touched or gives up by itself; the call returns then.
- **…two operations overlap on one session.** The later one throws `InvalidOperationException` immediately and
  sends nothing. The earlier one continues.
- **…you dispose a session while an operation is running.** Disposal waits for the exchange in progress, then
  closes the session. Operations started after disposal began throw `ObjectDisposedException`.
- **…a prompt callback blocks waiting for the user-interface thread, which is blocked waiting for the SDK.** Both
  wait forever. Dispatch asynchronously and return.

## Related

- [Sessions and connections](sessions-and-connections.md): the one-connection and one-session rules.
- [Asking the user for PINs, keys and touch](user-prompts.md): cancellation and threading rules for prompts.
- [Device discovery](../../usage/device-discovery.md#thread-safety): thread safety of discovery and monitors.
