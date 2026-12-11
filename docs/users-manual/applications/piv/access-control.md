# PIV: Access control

Before the YubiKey uses a private key or changes what PIV holds, someone has to prove they are allowed to: by
entering the PIN, by authenticating with the management key, by touching the YubiKey, or by a combination of
these. The SDK never collects any of them for you. If your code calls an operation before it has supplied what
the operation needs, the call fails. This page lists what each operation needs, how long a verified PIN and an
authenticated management key last, and how touch fits in, so you can put the right step in front of every
operation.

## What each operation needs

| What you want to do | Methods | What the YubiKey requires |
| --- | --- | --- |
| Read what PIV holds | `GetSlotMetadataAsync`, `GetCertificateAsync`, `GetObjectAsync` for most objects, `GetCardholderUniqueIdAsync` and the other typed readers, `GetPinOnlyModeAsync` | Nothing |
| Check PIN verification | `IsPinVerifiedAsync` | Nothing |
| Read the counters and the serial number | `GetPinAttemptsAsync`, `GetPinMetadataAsync`, `GetPukMetadataAsync`, `GetManagementKeyMetadataAsync`, `GetSerialNumberAsync` | Nothing |
| Attest a key | `AttestKeyAsync` | Nothing |
| Use a private key | `SignOrDecryptAsync`, `DecryptAsync`, `CalculateSecretAsync` | The PIN and a touch, as the key's [PIN and touch policies](pin-and-touch-policies.md) require |
| Read a PIN-protected data object | `GetObjectAsync` with `DataObject.PrintedInformation`, `DataObject.Fingerprints` or `DataObject.FacialImage` | A verified PIN |
| Change the PIN or PUK, or unblock the PIN | `ChangePinAsync`, `ChangePukAsync`, `UnblockPinAsync` | The current PIN or PUK, passed to the method |
| Change keys, certificates or data objects | `GenerateKeyAsync`, `PutKeyAsync`, `MoveKeyAsync`, `DeleteKeyAsync`, `StoreCertificateAsync`, `DeleteCertificateAsync`, `PutObjectAsync`, `SetCardholderUniqueIdAsync` and the other typed writers | An authenticated management key |
| Change the management key | `SetManagementKeyAsync`, `SetManagementKeyWithMetadataAsync` | An authenticated management key |
| Change the retry limits | `SetPinAttemptsAsync`, `SetPinAttemptsWithMetadataAsync` | An authenticated management key and a verified PIN |
| Turn on PIN-protected administration | `EnablePinProtectedModeAsync` | Authenticate the management key first, then pass the PIN and that same key. |
| Turn off PIN-only administration | `DisablePinOnlyModeAsync` | An authenticated management key |
| Reset PIV | `ResetAsync` | Nothing; see [Reset](reset.md) |

Wherever the management key is required, a touch is required too if the management key was installed with
`requireTouch: true`.

Two kinds of requirement appear in the table, and they behave differently:

- **A credential passed with the command.** `ChangePinAsync`, `ChangePukAsync` and `UnblockPinAsync` send the
  current PIN or PUK as part of the command. A PIN verified earlier does not stand in for it, and the change
  does not leave the PIN verified for the operations that follow. Verify the PIN separately when you need it
  next.
- **A security state set beforehand.** Call `VerifyPinAsync` or `AuthenticateAsync` first. The YubiKey then
  allows operations that need that state for as long as it lasts.

`EnablePinProtectedModeAsync` needs both kinds of authorization: authenticate the management key
first, then pass it along with the PIN so the session can verify the key before storing it.

## Verify first, then call

Every PIV method that needs a credential takes it as an argument or expects your code to have set the state
already. The session never pauses an operation to ask for a PIN or a management key, and it never retries an
operation after a failure. The consequence for your code is that the order of calls is your responsibility:

- An operation that needs the management key, called before `AuthenticateAsync` has succeeded in this session,
  throws `InvalidOperationException`. The SDK checks this itself, so nothing is sent to the YubiKey.
- A private-key operation whose key needs the PIN, called before the PIN is verified, reaches the YubiKey, which
  refuses it. The SDK reports that refusal as `InvalidOperationException` with a message that PIN verification
  may be required.
- A PIN-protected data object read without a verified PIN throws `ApduException` from the YubiKey's refusal.

Collecting the PIN, PUK or management key from a person is your application's job; [Asking the user for PINs,
keys and touch](../../sdk-programming-guide/user-prompts.md) shows how, and [PIN, PUK and management
key](pin-puk-management-key.md#attempt-counters-and-blocking) shows how to handle a wrong PIN.

## How long a verified PIN lasts

The YubiKey, not the session object, remembers that the PIN was verified. What ends that state depends on the
key's PIN policy and on what happens to the YubiKey:

- **PIN policy `Once`.** The verification lasts for further operations until the YubiKey stops being selected
  for PIV: when it is removed, when another application is selected on the same connection (for example, when
  you create an OATH session over a connection you opened yourself), or when PIV is reset.
- **PIN policy `Always`.** Each private-key operation uses up the verification. Verify again immediately before
  every operation with that key.
- **PIN policy `Never`.** The key never needs the PIN.

Do not carry a verification from one session into the next. Verify the PIN in the session that performs the
operation that needs it, even if an earlier session verified it a moment ago.

For a key with policy `Once`, call `IsPinVerifiedAsync` before asking for the PIN. Each call asks the YubiKey
directly, without sending a PIN or spending an attempt. A result of `false` can mean either that the PIN has
not been verified or that it is blocked. Use `GetPinAttemptsAsync` to check how many attempts remain.

This fragment checks the slot's policy and skips the prompt for `Once` if the PIN is verified. It assumes a session
on firmware 5.3 or later, owned by its caller; a `readPin` delegate that returns the PIN as bytes in a buffer that
clears itself on disposal, or `null` when the person declines; and a digest prepared as [Signing](signing.md)
describes.

```csharp
using System.Buffers;
using Yubico.YubiKit.Piv;

static async Task<Memory<byte>> SignAsync(
    IPivSession session, Slot slot, ReadOnlyMemory<byte> digest,
    Func<IMemoryOwner<byte>?> readPin, CancellationToken cancellationToken)
{
    SlotMetadata key = await session.GetSlotMetadataAsync(slot, cancellationToken)
        ?? throw new InvalidOperationException($"Slot {(byte)slot:X2} has no key.");

    if (key.PinPolicy is PinPolicy.Always ||
        (key.PinPolicy is PinPolicy.Once && !await session.IsPinVerifiedAsync(cancellationToken)))
    {
        using IMemoryOwner<byte> pin = readPin() ?? throw new OperationCanceledException();
        await session.VerifyPinAsync(pin.Memory, cancellationToken);
    }

    return await session.SignOrDecryptAsync(slot, digest, cancellationToken);
}
```

A key with policy `MatchOnce` or `MatchAlways`, on a YubiKey Bio Multi-protocol Edition, accepts a fingerprint
in place of the PIN. The fragment leaves those policies to you; [YubiKey Bio Multi-protocol
Edition](../../sdk-programming-guide/yubikey-bio-mpe.md#using-the-fingerprint-for-piv) shows how to verify a
fingerprint.

## How long an authenticated management key lasts

Management-key authentication belongs to the session. `IsManagementKeyAuthenticated` turns `true` when
`AuthenticateAsync` succeeds and stays `true` for the rest of the session, unless a later authentication fails or
PIV is reset. A new session starts unauthenticated. [PIN, PUK and management
key](pin-puk-management-key.md#the-management-key) covers the details, and [PIN-protected management
key](pin-protected-management-key.md) shows how a session can authenticate with only the PIN.

`IsAuthenticated`, which every session has, is a different thing: it reports whether a secure channel (SCP03 or
SCP11) was set up. A secure channel neither verifies the PIN nor authenticates the management key.

## Touch

Touch is a separate requirement, set per key by its touch policy and, for the management key, by
`requireTouch`. The YubiKey waits for the touch itself; the session cannot satisfy it and cannot skip it. To
tell the person when to touch, pass an `IUserPresencePrompt` in `SessionCreationOptions.UserPresencePrompt`
when you create the session. The session calls it before `SignOrDecryptAsync`, `DecryptAsync` and
`CalculateSecretAsync` on a key whose touch policy is `Always` or `Cached`, or whose policy it cannot read. It
does not call it for
management-key authentication, so when the management key requires touch, show your own message before you call
`AuthenticateAsync`. [Asking the user for PINs, keys and touch](../../sdk-programming-guide/user-prompts.md#writing-a-touch-prompt)
explains how to write the prompt.

## Related

- [PIN, PUK and management key](pin-puk-management-key.md): the three credentials and their attempt counters.
- [PIN and touch policies](pin-and-touch-policies.md): choosing when a key asks for the PIN or a touch.
- [PIV package README: user interaction](../../../../src/Piv/README.md#user-interaction).
