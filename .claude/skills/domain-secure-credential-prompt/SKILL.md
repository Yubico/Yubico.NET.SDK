---
name: domain-secure-credential-prompt
description: Use when handling a PIN, PUK, password, management key or other secret input - choosing the input API, passing the secret to an async SDK call, and clearing every buffer
---

# Secure Credential Prompt

## Overview

Get a secret from the user, or from your own code, into an SDK call without leaving a copy behind. The
rules are the Security mandates in the root [`CLAUDE.md`](../../../CLAUDE.md) and
[`docs/MEMORY-MANAGEMENT.md` § Sensitive Data Lifetime](../../../docs/MEMORY-MANAGEMENT.md#sensitive-data-lifetime);
this skill picks the API and shows the buffer pattern for the SDK's async methods.

**Core principle:** Each secret buffer has one owner, holds exactly the secret's bytes, and is cleared in a
`finally` after the awaited SDK call completes.

## Use when

**Use this skill when:**
- Prompting the user for a PIN, PUK, password or management key
- Passing a secret to an SDK method that takes `ReadOnlyMemory<byte>`
- Implementing `ICredentialPrompt` for an application or example
- Writing a credential input helper

**Don't use when:**
- Handling non-secret input, such as a serial number or a slot
- Auditing existing code for secret handling (use `workflow-security-audit`)

## Choose the Input Path

| Situation | Use | You get |
|---|---|---|
| A console app or example asks for a secret | `ConsoleCredentialReader` (`Yubico.YubiKit.Core.Credentials`): `ReadCredential(CredentialReaderOptions.ForPin(), ct)`, or `ReadCredentialWithConfirmation` for a new secret. Presets: `ForPin`, `ForPuk`, `ForPassphrase`, `ForHexKey(byteLength)` | `IMemoryOwner<byte>?`; disposing it clears the bytes. Synchronous |
| A command in `src/Cli.Commands/` or a tool built on `Cli.Shared` | `PinPrompt.Resolve(provided, label)` or `PinPrompt.PromptForCredential(label)` (`Yubico.YubiKit.Cli.Shared.Output`); `PinPrompt.ConfirmMatches` for a new secret | `IMemoryOwner<byte>?` sized exactly to the secret, cleared on disposal. Synchronous |
| The SDK asks for a secret during an operation (WebAuthn ceremonies, through `WebAuthnClientOptions.CredentialPrompt`) | Implement `ICredentialPrompt.RequestSecretAsync(CredentialPromptContext, CancellationToken)` | Returns `ValueTask<IMemoryOwner<byte>?>`; `null` means the user declined |
| Your code already has the secret, as characters or bytes | Rent from `ArrayPool<byte>.Shared` and pass a slice | A buffer you clear and return in `finally` |

A `null` credential means there is nothing to send: stop the operation, and never send an empty secret
instead. From `PinPrompt`, `null` means the user declined (Escape, an empty entry, or end of input). From
`ConsoleCredentialReader`, it can also mean the entry failed the length or character rules or the confirmation
didn't match. `ICredentialPrompt` is stricter: `null` means only that the user declined, so an adapter over
`ConsoleCredentialReader` asks again after rejected input and throws when input ends, rather than returning its
`null`. The console reader's behavior with redirected input, cancellation and hex keys is in
[User interaction § Acquiring credentials](../../../docs/usage/user-interaction.md#acquiring-credentials).

## Pass the Secret to the SDK

Session methods borrow the secret: they take `ReadOnlyMemory<byte>`, read it while the returned task runs,
and never clear it. Keep the buffer unchanged until the `await` completes, then clear it.

| Module | Methods that take a secret (examples) |
|---|---|
| Piv (`IPivSession`) | `VerifyPinAsync(pin)`, `AuthenticateAsync(managementKey)`, `ChangePinAsync(currentPin, newPin)` |
| Oath (`IOathSession`) | `DeriveKey(password)` returns a 16-byte access key that you own; pass it to `ValidateAsync(key)` and clear both |
| OpenPgp (`IOpenPgpSession`) | `VerifyPinAsync(pin, extended)`, `VerifyAdminAsync(pin)` |
| Ctap2 (`ClientPin`) | `SetPinAsync(newPin)`, `ChangePinAsync(currentPin, newPin)`, `GetPinTokenAsync(pin)`, `GetPinUvAuthTokenUsingPinAsync(pin, permissions, rpId)`; the returned token is yours to clear |

Each method's XML documentation states its encoding and length rules; read it before you pass a secret.

### Example: prompt in a CLI command

Assumes an open `IPivSession` and these imports: `Yubico.YubiKit.Cli.Shared.Output`, `Yubico.YubiKit.Piv`.

```csharp
static async Task VerifyPinFromCliAsync(IPivSession session, string? pinOption, CancellationToken cancellationToken)
{
    using var pin = PinPrompt.Resolve(pinOption, "PIN");
    if (pin is null)
    {
        return; // The user declined the prompt.
    }

    await session.VerifyPinAsync(pin.Memory, cancellationToken);
}
```

`using var` disposes the owner, which clears the PIN, after the `await` completes or throws. Pass
`pin.Memory` directly; don't copy it with `.ToArray()`.

### Example: encode characters you already hold

Assumes an open `IPivSession` and these imports: `System.Buffers`, `System.Security.Cryptography`,
`System.Text`, `Yubico.YubiKit.Piv`. The caller owns `pin` and clears its characters.

```csharp
static async Task VerifyPinFromCharsAsync(IPivSession session, ReadOnlyMemory<char> pin, CancellationToken cancellationToken)
{
    byte[] rented = ArrayPool<byte>.Shared.Rent(Encoding.UTF8.GetMaxByteCount(pin.Length));
    try
    {
        int length = Encoding.UTF8.GetBytes(pin.Span, rented);
        await session.VerifyPinAsync(rented.AsMemory(0, length), cancellationToken);
    }
    finally
    {
        CryptographicOperations.ZeroMemory(rented);
        ArrayPool<byte>.Shared.Return(rented);
    }
}
```

- The span overload of `Encoding.UTF8.GetBytes` writes straight into the rented buffer, so no other byte
  array holds the PIN.
- A rented array can be longer than requested. Pass `rented.AsMemory(0, length)`, never the whole array.
- Clear the whole rental, not just the slice, before returning it.
- Don't `stackalloc` the buffer: a `Span<byte>` can't live across an `await`, and `ReadOnlyMemory<byte>`
  can't wrap stack memory.

### Example: implement `ICredentialPrompt`

Assumes these imports: `System.Buffers`, `System.Security.Cryptography`, `System.Text`,
`Yubico.YubiKit.Core.Credentials`, `Yubico.YubiKit.Core.Utilities`. `showDialog` is the application's
asynchronous dialog; it returns the entered characters, or `null` if the user cancelled the dialog.

```csharp
internal sealed class DialogCredentialPrompt(
    Func<CredentialPromptContext, CancellationToken, ValueTask<char[]?>> showDialog) : ICredentialPrompt
{
    public async ValueTask<IMemoryOwner<byte>?> RequestSecretAsync(
        CredentialPromptContext context, CancellationToken cancellationToken)
    {
        char[]? entered = await showDialog(context, cancellationToken);
        if (entered is null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return null; // The user declined.
        }

        byte[]? encoded = null;
        try
        {
            encoded = ArrayPool<byte>.Shared.Rent(Encoding.UTF8.GetMaxByteCount(entered.Length));
            int length = Encoding.UTF8.GetBytes(entered, encoded);
            cancellationToken.ThrowIfCancellationRequested();
            return DisposableArrayPoolBuffer.CreateFromSpan(encoded.AsSpan(0, length));
        }
        finally
        {
            if (encoded is not null)
            {
                CryptographicOperations.ZeroMemory(encoded);
                ArrayPool<byte>.Shared.Return(encoded);
            }

            Array.Clear(entered);
        }
    }
}
```

The contract is in the `ICredentialPrompt` XML documentation. The parts that shape this code:
- Return an owner whose `Memory` is exactly the secret's length. The SDK sends all of `Memory`, so a raw
  rented buffer would send its padding as part of the secret. `DisposableArrayPoolBuffer.CreateFromSpan`
  copies into an exactly sized owner; it throws for an empty secret. Have the dialog check the entry
  against `context.MinLengthCodePoints` (Unicode code points) and `context.MaxLengthBytes` (encoded bytes)
  before it returns, so an empty or out-of-range entry is asked for again rather than reaching
  `CreateFromSpan`.
- Return `null` only when the user declined. Report cancellation by throwing `OperationCanceledException`.
- Don't block the calling thread, and don't retry verification inside the prompt. The SDK calls the prompt
  once per attempt; after a rejected attempt, `context.IsRetry` is `true` and `context.RetriesRemaining`
  holds the count when the device reports one.
- Once the task completes with an owner, the SDK owns and disposes it.

## Common Mistakes

The general buffer and secret rules are the Memory Management and Security mandates in the root
`CLAUDE.md` ([Quick Reference](../../../CLAUDE.md#quick-reference--critical-rules)). The mistakes specific
to credentials:

| ❌ Mistake | ✅ Instead |
|---|---|
| `string pin = Console.ReadLine()` | `ConsoleCredentialReader` or `PinPrompt`; a string can't be cleared |
| `Encoding.UTF8.GetBytes(pinString)` | The span overload, writing into a rented buffer |
| Passing a whole rented array | `rented.AsMemory(0, length)` |
| Clearing the buffer before the SDK call's task completes | Clear in `finally` after the `await` |
| A credential owner without `using` | `using var pin = ...` |

## Verification

- [ ] No `string` holds the secret, except a value the user passed on the command line
- [ ] Every rented buffer is cleared with `CryptographicOperations.ZeroMemory` and returned in `finally`
- [ ] Every `IMemoryOwner<byte>` credential is disposed (`using`), after the awaited call completes
- [ ] No `.ToArray()` copies of the secret, and no `stackalloc` buffer crosses an `await`
- [ ] An `ICredentialPrompt` returns an exactly sized owner, `null` only for a decline
- [ ] Byte arrays the SDK returns to you, such as an OATH access key or a CTAP2 PIN token, are cleared after use
- [ ] The build passes with 0 warnings (`domain-build`)

## Related Skills

- `workflow-security-audit` - auditing sensitive-data handling across the codebase
- `domain-build` - building after the change
