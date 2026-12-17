# Handling sensitive data

PINs, passwords, management keys, access keys and secure-channel keys pass through your application on their way
to the YubiKey, and some secrets come back from it. While they are in your process, they are ordinary bytes in
memory, and the SDK cannot protect bytes it does not own. This page explains which buffers you own, which the SDK
owns, when each side clears them, and the handful of .NET habits that keep a secret from lingering.

Read it before you write the code that collects or stores a secret. Mistakes here have no visible symptom: a PIN
left in memory, in a log or in a pooled array causes no error, and you find out only when someone else reads it.

## What clearing protects against, and what it does not

Clearing a buffer shortens the time a secret sits in memory. That matters when memory is copied somewhere you did
not intend: a crash dump, a swap file or hibernation image, a pooled array handed to unrelated code, or a debugger
attached later. It does not protect against code that is already running in your process or an attacker who can
read its memory while the secret is in use. Treat these practices as limiting exposure, not as a guarantee.

## Who owns which buffer

The rule throughout the SDK is the same: whoever allocated a buffer clears it. The table lists what that means for
each kind of buffer you meet.

| Buffer | What the SDK does | What you do |
| --- | --- | --- |
| A secret you pass in, such as the `ReadOnlyMemory<byte>` PIN for `IPivSession.VerifyPinAsync` | Reads it while the call runs, and clears working copies it makes, such as the padded PIN a PIV command needs. It never clears yours. | Keep it unchanged until the awaited call has finished, then clear it, including when the call throws. |
| A secret returned to you, such as the `byte[]` access key from OATH's `DeriveKey` or the temporary PIN from PIV's `VerifyUvAsync` | Hands you a new buffer and keeps no reference. | Clear it when you no longer need it. |
| An `IMemoryOwner<byte>` from `ConsoleCredentialReader` | Clears the bytes when the owner is disposed. | Dispose it with `using`, after the last call that uses it has finished. |
| An `IMemoryOwner<byte>` your `ICredentialPrompt` returns | Takes ownership once your prompt returns it, then clears and disposes it. | Stop using it. See [Asking the user for PINs, keys and touch](user-prompts.md#writing-a-credential-prompt). |
| `StaticKeys` and `Scp03KeyParameters` or `Scp11KeyParameters` | `StaticKeys` copies the key bytes you give it and clears its copy when disposed; the parameter objects dispose what they hold. | Clear your source arrays yourself. Dispose the parameters after every session that uses them. See [Secure channels](secure-channel.md#who-owns-the-keys). |
| An `ApduResponse` from a raw session | Owns a copy of the YubiKey's answer. | Read what you need, then call `Clear()` in `finally`. See [Raw access](raw-access.md). |
| The data in an `ApduCommand` you build | Refers to your buffer; it does not copy it. | Keep it unchanged until the exchange has finished, then clear it. |
| A `string`, such as OATH's `Code.Value` | Nothing; a string cannot be cleared. | Keep the reference short-lived, and never put a secret into a string yourself. |

## Rules for code that handles secrets

- **Keep secrets in arrays, never in strings.** A .NET `string` cannot be overwritten, and the runtime can copy it
  freely. That rules out reading a PIN with `Console.ReadLine` or from a text box's `Text` property. Collect
  characters into a `char[]`, encode them into a `byte[]` you own with the span overload of
  `Encoding.UTF8.GetBytes`, and clear both. `SecureString` is not a substitute: Microsoft no longer recommends it
  for new code, and the SDK does not accept it.
- **Clear in `finally`, with `CryptographicOperations.ZeroMemory`.** Setting a reference to `null` leaves the
  bytes in memory until the garbage collector happens to reuse them. `ZeroMemory` overwrites them, and the
  compiler does not remove the call as an optimization. Put it in a `finally` block so that it runs when the call
  fails too.
- **Clear only after the awaited call has finished.** The SDK reads your buffer while its task runs. Clearing it
  from another thread, or after abandoning the task with `WaitAsync`, would change the secret mid-operation.
  Canceling does not end the call early; see
  [Async, cancellation and threads](async-cancellation-and-threads.md#what-cancellation-means).
- **Hand over exactly the secret.** The SDK sends every byte it is given. A rented `ArrayPool` array is usually
  longer than you asked for, so pass a slice of exactly the encoded length, and clear the whole array before you
  return it to the pool.
- **Do not put secrets on the stack for SDK calls.** SDK operations are asynchronous and take
  `ReadOnlyMemory<byte>`. Memory from `stackalloc` is a `Span<byte>`, which cannot become a `ReadOnlyMemory<byte>`
  or survive an `await`, so a secret has to live in an array.
- **Avoid hidden copies.** Growing a `List<byte>` or `StringBuilder` copies its contents into a new buffer and
  leaves the old one uncleared. Allocate the largest size you will need up front: 8 bytes covers a PIV PIN, 63 a
  FIDO2 PIN. The garbage collector can also move an ordinary array and leave its old location uncleared; for a
  secret that lives a long time, allocate it with `GC.AllocateArray<byte>(length, pinned: true)` so it stays in
  one place.
- **Collect secrets just before use, and clear them straight after.** The less time a secret spends in memory, the
  less there is to find.
- **Keep secrets out of text.** Never put a PIN, password or key into a log message, an exception message, or a
  `UserPresenceIntent` string. See [What the SDK logs](#what-the-sdk-logs).

## Sample: a PIN from your own input code

Your user interface has collected a PIN as characters. This method encodes it into a rented buffer, verifies it,
and clears the buffer however the call ends. It assumes an open PIV session that its caller owns and the default
implicit usings. The characters belong to the caller, which clears them after this method returns.

```csharp
using System.Text;
using Yubico.YubiKit.Core.Utilities;
using Yubico.YubiKit.Piv;

static async Task VerifyPinAsync(
    IPivSession session, ReadOnlyMemory<char> pin, CancellationToken ct)
{
    using var buffer = new DisposableArrayPoolBuffer(
        Encoding.UTF8.GetMaxByteCount(pin.Length));

    int length = Encoding.UTF8.GetBytes(pin.Span, buffer.Span);
    await session.VerifyPinAsync(buffer.Memory[..length], ct);
}
```

Pass only the bytes the encoder wrote. Disposing `DisposableArrayPoolBuffer` clears the entire rental, even
when a wrong PIN causes `VerifyPinAsync` to throw `PivAuthenticationException`.
[PIV: PIN, PUK and management key](../applications/piv/pin-puk-management-key.md#attempt-counters-and-blocking)
shows what to do with it.

## Sample: a secret in, a secret out

Unlocking an OATH application involves two secrets: the password the person types, and the access key the SDK
derives from it. You own both. This method reads the password with the SDK's console reader, derives the access
key, unlocks the session, and clears both buffers. It assumes an open OATH session and the default implicit
usings.

```csharp
using System.Buffers;
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Oath;
using Yubico.YubiKit.Oath.Credentials;

static async Task<bool> UnlockAsync(IOathSession session, CancellationToken cancellationToken)
{
    // You own the password: disposing the reader's owner clears it.
    using IMemoryOwner<byte>? password = new ConsoleCredentialReader()
        .ReadCredential(OathCredentialOptions.ForOathPassword(), cancellationToken);
    if (password is null)
    {
        return false;
    }

    // You also own what the SDK returns: a new array holding the access key.
    byte[] accessKey = session.DeriveKey(password.Memory);
    try
    {
        await session.ValidateAsync(accessKey, cancellationToken);
        return true;
    }
    catch (OathException ex) when (ex.Reason == OathFailureReason.WrongPassword)
    {
        return false;
    }
    finally
    {
        CryptographicOperations.ZeroMemory(accessKey);
    }
}
```

In an interactive terminal, `ConsoleCredentialReader` masks the typing and keeps the characters in a buffer it
clears. When input is redirected it falls back to `Console.ReadLine`, which creates a string it cannot clear, so do
not use it to read secrets from a pipe.

## What the SDK logs

Logging is off until you configure it; see [Logging](logging.md). When it is on, SDK log messages describe
operations and record the length of command data, not its contents. The one exception is the application
identifier sent with SELECT, which is public. Serial numbers, smart card reader names and FIDO2 relying-party
identifiers such as `example.com` can appear at Debug and Information level, and together they can identify a
person and the services they use, so treat logs as personal data even though they hold no secrets.

Exceptions are a separate path. An exception you throw from a prompt callback can reach the SDK's logger and your
caller with your message intact. Keep secrets, and text that could identify a person's accounts, out of your own
exception messages.

## What happens if…

- **…you clear a buffer while the call that uses it is still running.** The YubiKey may receive the cleared
  bytes, or a mix, and count it as a wrong attempt. Await the call first.
- **…you pass a rented array without slicing it.** The SDK sends the padding as part of the secret, and the
  YubiKey counts it as a wrong attempt. PIV checks the length first and throws `ArgumentException` for a PIN
  shorter than 6 or longer than 8 bytes, without sending anything.
- **…an operation fails.** Your `finally` block runs and clears your buffers.
- **…you return a secret from an `ICredentialPrompt` and then clear it.** The SDK may send the cleared bytes. Once
  your prompt returns an owner, it belongs to the SDK.
- **…a secret ends up in a string.** You cannot clear it. Change the code that produced it, so the secret goes
  from input straight into an array.

## Related

- [Asking the user for PINs, keys and touch](user-prompts.md): collecting secrets from a person and the rules for
  credential prompts.
- [User interaction: acquiring credentials](../../usage/user-interaction.md#acquiring-credentials): how the console
  credential reader encodes and limits input.
- [Core README: security notes](../../../src/Core/README.md#security-notes): ownership rules for APDU buffers.
- [TLV: who owns the bytes](../support/tlv.md#who-owns-the-bytes): what `TlvReader` and `TlvWriter` copy and
  clear when you build or read data that holds a secret.
