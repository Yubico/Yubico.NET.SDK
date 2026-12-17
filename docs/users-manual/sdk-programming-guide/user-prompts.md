# Asking the user for PINs, keys and touch

Many YubiKey operations cannot finish until the person at the keyboard does something: types a PIN,
supplies a password or management key, or touches the YubiKey. The SDK knows *when* that moment
arrives, because it is the one talking to the YubiKey. Only your application knows *how* to ask: a
console line, a dialog, a password vault, a test fake. This page explains how the two meet: who asks,
who owns the secret, and what happens when the person cancels, mistypes, or never touches the key.

The samples use a dialog for credentials and the console for touch notifications. They assume .NET 10
with the default implicit usings.

## Who asks for what

How you ask depends on what the YubiKey needs:

| What the operation needs | Who decides when to ask | How it reaches the SDK |
| --- | --- | --- |
| A PIN, PUK, password, access code or management key for an application session (PIV, OATH, OpenPGP, YubiOTP, YubiHSM Auth, CTAP2) | Your code | A method argument, such as the `ReadOnlyMemory<byte>` you pass to `IPivSession.VerifyPinAsync` |
| A PIN for a WebAuthn registration or sign-in | Your code, or the `WebAuthnClient` | The `pinBytes` argument, or your `ICredentialPrompt` in `WebAuthnClientOptions.CredentialPrompt` |
| Approval to try a fingerprint during WebAuthn registration or sign-in | The WebAuthn client | `ICredentialPrompt.RequestUserVerificationAsync` |
| A touch | The session | Your `IUserPresencePrompt` in `SessionCreationOptions.UserPresencePrompt` |

Both interfaces are in `Yubico.YubiKit.Core.Credentials`. Only the WebAuthn client calls `ICredentialPrompt`.
It asks whether to try a fingerprint or requests PIN bytes. The session uses `IUserPresencePrompt` to tell you
when to show and dismiss a touch message. A sign-in can involve both prompts. For PIV `VerifyUvAsync`, show
your own fingerprint instruction before the call; neither prompt runs.

## Rules for secrets

Read these before you write any code that touches a secret. Mistakes here are easy to miss: a PIN left in
memory causes no visible failure, and padding sent with a PIN looks like a mistyped PIN while using up
one of its retries.

- **Keep secrets in arrays you can clear.** A `string`, such as the result of `Console.ReadLine` or a
  text box's `Text`, cannot be erased, so never read a PIN into one. Collect characters into a `char[]`,
  encode them with the span overload of `Encoding.UTF8.GetBytes` into a `byte[]` you own, and clear both
  with `Array.Clear` or `CryptographicOperations.ZeroMemory` in a `finally` block. Before you return a
  rented array to its pool, clear the whole array, not only the part you used.
- **Hand over exactly the secret's bytes.** The SDK sends everything it is given. A rented `ArrayPool`
  array is usually longer than you asked for, and its padding would be sent as part of the PIN. Pass a
  slice of exactly the encoded length; when you must return an owner, `DisposableArrayPoolBuffer.CreateFromSpan`
  (in `Yubico.YubiKit.Core.Utilities`) copies the secret into one of exactly the right size. It throws
  for an empty secret, so check the length first.
- **A method that takes a secret only borrows it.** Methods such as `IPivSession.VerifyPinAsync` read
  your `ReadOnlyMemory<byte>` while the task runs and never clear it. Keep the buffer unchanged until the
  `await` completes, then clear it, normally with `using` on the owner or `ZeroMemory` in `finally`.
  For the same reason, do not `stackalloc` a secret: a `Span<byte>` cannot survive an `await`.
- **Secrets the SDK returns are yours to clear.** An OATH access key from `DeriveKey` or a CTAP2 PIN
  token belongs to you once the method returns.
- **Keep secrets out of text.** Do not put a PIN, key or password in an exception message, a log line,
  or a `UserPresenceIntent` string.

## Where each application asks

For each application, this table shows where its secrets come from and which operations report touch
to a session created with a `UserPresencePrompt`.

| Application | How it gets secrets | Operations that notify about touch |
| --- | --- | --- |
| WebAuthn (`WebAuthnClient`) | The `pinBytes` argument, or `CredentialPrompt` when you pass none | Registration and sign-in, through the CTAP2 session underneath |
| CTAP2 (`Ctap2Session`) | Method arguments, such as the PINs you pass to `ClientPin` | `MakeCredential` and `GetAssertion`; `Selection` and `Reset` over FIDO HID only |
| PIV | Method arguments: `VerifyPinAsync`, `AuthenticateAsync`, `ChangePinAsync` | `SignOrDecrypt`, `Decrypt` and `CalculateSecret` on slots whose touch policy is `Always` or `Cached` |
| OATH | `DeriveKey` from the password, then `ValidateAsync` | `CalculateAsync` and `CalculateCodeAsync` on credentials that require touch. `CalculateAllAsync` stays silent |
| OpenPGP | Method arguments: `VerifyPinAsync`, `VerifyAdminAsync` | `Sign`, `Decrypt`, `Authenticate` and `AttestKey` when the key's touch policy requires it or cannot be read |
| YubiOTP | Method arguments, such as the slot access code | Challenge-response over the OTP HID interface only. Over smart card it stays silent, whether or not the slot needs touch |
| YubiHSM Auth | Method arguments: a `CredentialPassword` | Session-key calculation for credentials that require touch |
| Management, Security Domain | Method arguments | None. They accept `SessionCreationOptions` but do not use the prompt |

Each application's README has a **User interaction** section with the details, such as which slot
policies produce which notification; the links are at the end of this page.

For every application except WebAuthn, collecting the secret is your code's job, and so is the retry
loop: when the YubiKey rejects a secret, the session throws and leaves the decision to ask again with
you. PIV, for example, throws `PivAuthenticationException`, whose `RetriesRemaining` says how many attempts
are left before the PIN is blocked. [PIV: PIN, PUK and management key](../applications/piv/pin-puk-management-key.md)
walks through that loop.

## Writing a credential prompt

When a ceremony needs verification, a PIN you pass as `pinBytes` takes precedence if the YubiKey has a PIN,
allows it for the operation and does not require a change. Otherwise `WebAuthnClient` tries an enrolled
fingerprint before asking for a PIN. This lets you wait to collect a secret until you need it.

### Offering a fingerprint

Implement `RequestUserVerificationAsync` to tell the person to use the fingerprint sensor. The client calls
it at most once per ceremony, before requesting built-in verification. Show the instruction here rather than
waiting for a touch notification. The `UserVerificationContext` gives you three things:

- `Operation` identifies registration (`UserPresenceOperations.Ctap2.MakeCredential`) or sign-in
  (`UserPresenceOperations.Ctap2.GetAssertion`).
- `Scope` is optional display text. The WebAuthn client supplies the relying-party ID.
- `CanUsePin` tells you whether to offer **Use PIN instead**. It says the YubiKey allows a configured PIN for
  this operation, not that the client has the PIN.

Return `true` to proceed with the fingerprint or `false` to skip it and use the PIN if possible. To cancel the
ceremony, throw `OperationCanceledException`. The default implementation approves unless the cancellation
token is already canceled. With no prompt configured, the client also proceeds with the fingerprint.

### Collecting the PIN

`RequestSecretAsync` receives a `CredentialPromptContext` and a cancellation token. Return an
`IMemoryOwner<byte>` holding the PIN, or `null` if the person declines. Your implementation must do five things:

1. **Return promptly without blocking the calling thread.** Do the waiting asynchronously, and honor
   `cancellationToken`. When it is canceled, throw `OperationCanceledException`; report any other
   failure by throwing too.
2. **Return `null` only when the person declined.** `null` never means "the input was invalid" or
   "try again". If the entry is too short or too long, ask again inside the prompt.
3. **Return an owner whose `Memory` is exactly the secret**, as described in
   [Rules for secrets](#rules-for-secrets).
4. **Let go of the buffer once you return it.** Your prompt owns the buffer until its task completes
   successfully with a non-null owner. From then on the SDK owns it, clears it and disposes it; do not
   read or dispose it yourself. A `null`, faulted or canceled result transfers nothing, so clear and
   dispose whatever you were holding before you return or throw.
5. **Leave verification to the client.** Return one PIN per call. If the YubiKey rejects it and another
   attempt is allowed, the client calls you again with a fresh context.

### What the context tells you

Use these `CredentialPromptContext` properties when asking for the PIN:

| Property | Meaning |
| --- | --- |
| `Kind` | What to ask for: `Pin`, `Puk`, `Password`, `ManagementKey`, `NewPin`, `NewPuk`, `NewPassword` or `ResetCode`. Treat a value you do not recognize as a generic secret. The WebAuthn client asks for `Pin`. |
| `Scope` | Display text for what the secret unlocks. For WebAuthn it is the relying-party ID, such as `example.com`. It can be `null`. |
| `IsRetry` | `true` when the previous attempt was rejected. Tell the person so. |
| `RetriesRemaining` | Attempts left before the PIN is blocked, when the authenticator reports it; otherwise `null`. The client fills it in on retries, so the first request carries `null`. |
| `MinLengthCodePoints` | The shortest acceptable secret, counted in Unicode code points. The WebAuthn client sets the authenticator's minimum PIN length, or 4 when the authenticator does not report one. |
| `MaxLengthBytes` | The longest acceptable secret, counted in encoded bytes. The WebAuthn client sets 63. |
| `RequiresConfirmation` | `true` when the person is setting a new secret and should type it twice. |

The two length limits use different units, because the FIDO2 minimum is defined in code points and the
maximum in UTF-8 bytes. Check each in its own unit. Later SDK versions can add properties to the
context; ignore the ones you do not use.

### Sample: a credential prompt with dialogs

Use an input method that distinguishes a declined prompt from an invalid entry. For example,
`ConsoleCredentialReader.ReadCredential` returns `null` both for Escape and for an entry that exceeds
the length limit. Passing that result straight to the WebAuthn client would end the ceremony in both cases.

In this example your application implements `ICredentialDialogs`. Both dialogs wait asynchronously and
throw `OperationCanceledException` when the token is canceled.

- `OfferFingerprintAsync` shows the sensor instruction and returns `true` to proceed. Offer **Use PIN
  instead** only when `CanUsePin` is `true` and return `false` if the person chooses it.
- `ReadPinAsync` masks the input. If `showInputError` is `true`, show the PIN requirements. Otherwise,
  if `IsRetry` is `true`, explain that the YubiKey rejected the previous PIN and show `RetriesRemaining`
  when available. Return `null` only if the person declines. For every submission, even an empty or
  overlong one, give the prompt ownership of a `byte[]` containing the complete entry without padding.
  Clear the dialog's own buffers on every exit.

In `ReadPinAsync`, normalize the PIN to Unicode normalization form C (NFC) before encoding it as UTF-8.
The client hashes the bytes you return exactly as they are, so a different encoding of the same text
can cost a PIN attempt.

```csharp
using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Core.Utilities;

public interface ICredentialDialogs
{
    Task<bool> OfferFingerprintAsync(UserVerificationContext context, CancellationToken ct);
    Task<byte[]?> ReadPinAsync(CredentialPromptContext context, bool showInputError, CancellationToken ct);
}

public sealed class DialogCredentialPrompt(ICredentialDialogs dialogs) : ICredentialPrompt
{
    public async ValueTask<bool> RequestUserVerificationAsync(
        UserVerificationContext context, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        bool useFingerprint = await dialogs.OfferFingerprintAsync(context, ct);
        ct.ThrowIfCancellationRequested();
        return useFingerprint;
    }

    public async ValueTask<IMemoryOwner<byte>?> RequestSecretAsync(
        CredentialPromptContext context, CancellationToken ct)
    {
        if (context.Kind != CredentialKind.Pin || context.RequiresConfirmation)
            throw new NotSupportedException("This prompt reads existing PINs only.");

        bool showInputError = false;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            byte[]? pin = await dialogs.ReadPinAsync(context, showInputError, ct);
            try
            {
                ct.ThrowIfCancellationRequested();
                if (pin is null)
                    return null;

                if (HasValidFormat(pin, context))
                    return DisposableArrayPoolBuffer.CreateFromSpan(pin);

                showInputError = true;
            }
            finally
            {
                if (pin is not null)
                    CryptographicOperations.ZeroMemory(pin);
            }
        }
    }

    private static bool HasValidFormat(ReadOnlySpan<byte> pin, CredentialPromptContext context)
    {
        if (pin.IsEmpty || pin.Length > context.MaxLengthBytes || pin[^1] == 0)
            return false;

        int codePoints = 0;
        while (!pin.IsEmpty)
        {
            if (Rune.DecodeFromUtf8(pin, out _, out int bytes) != OperationStatus.Done)
                return false;

            pin = pin[bytes..];
            codePoints++;
        }

        return codePoints >= context.MinLengthCodePoints;
    }
}
```

The prompt checks the [FIDO2 PIN length limits](../applications/fido2/pin-and-user-verification.md)
before returning a PIN. Correcting an entry in the dialog costs no YubiKey retries and counts as part
of the same attempt toward `MaxPromptAttempts`.

If your prompt also collects new credentials, implement confirmation. Keep the first entry until you have
compared it with the second in fixed time. Dispose the second entry and every rejected entry.

### What happens if…

- **…the fingerprint does not match.** If a PIN is usable, the client can request it after `UV_INVALID` or
  `UV_BLOCKED` from the fingerprint token request. It also skips straight to PIN entry when no fingerprint
  attempts remain or your prompt declines the fingerprint. `OPERATION_DENIED` ends the ceremony with
  `NotAllowed`. A failed credential command that included built-in verification is never repeated with a PIN.
- **…the person declines PIN entry** (your prompt returns `null`), or the client needs a PIN and you supplied
  neither `pinBytes` nor a prompt. The ceremony stops with a `WebAuthnClientException` whose `Code` is
  `WebAuthnClientErrorCode.PinRequired` and whose `RetriesRemaining` is `null`.
- **…the PIN is wrong.** The client clears and disposes the rejected buffer, never sends it again, and
  calls your prompt with `IsRetry = true` and a fresh `RetriesRemaining` (`null` if the client could not
  read the count). After `WebAuthnClientOptions.MaxPromptAttempts` attempts, three by default, it stops
  and fails with `NotAllowed`. The exception's `RetriesRemaining` reports the YubiKey's own count if available.
  The client tries a PIN passed as `pinBytes` only once and never asks your prompt to replace it.
- **…the PIN is blocked**, or PIN entry is locked until the YubiKey is removed and reinserted. The
  client fails with `NotAllowed` straight away, without calling your prompt again. A blocked FIDO2 PIN
  can only be cleared by resetting the FIDO2 authenticator.
- **…the operation is canceled** while your prompt is waiting. The client stops waiting and
  `OperationCanceledException` reaches your caller. If your prompt completes later with a secret, the
  client clears and disposes it. Still honor the token: a prompt that never completes keeps its
  dialog open and its buffers alive.
- **…the request's `Timeout` expires** while your prompt is waiting. The client cancels the token it
  gave your prompt in the same way, and the ceremony fails with `NotAllowed`.
- **…your prompt throws** any other exception. It propagates to your caller, and that attempt sends
  nothing to the YubiKey.

## Writing a touch prompt

`IUserPresencePrompt` has two methods. The session calls `OnUserPresenceRequestedAsync` before or while
the YubiKey waits, and, if that call succeeded, `OnUserPresenceResolvedAsync` once when the operation
ends. The same `UserPresenceContext` object is passed to both, so you can match them up. Its equality
is by reference, which makes it a safe dictionary key even when two requests carry the same values.
`OnUserPresenceResolvedAsync` has a default implementation that does nothing; implement it when you
have something to take down.

The request is informational. Show the message, or schedule it, and return. Do not wait for the touch:
the YubiKey decides whether presence was given, and your callback returning does not complete anything.
If your callback does any work of its own, honor the token passed to it.

### What the context tells you

| Property | Meaning |
| --- | --- |
| `Basis` | How sure the SDK is that a touch is needed. See the next table. |
| `Application` | The application, one of the `UserPresenceApplications` constants such as `"PIV"` or `"FIDO2"`. |
| `Operation` | The SDK operation, one of the `UserPresenceOperations` constants such as `UserPresenceOperations.Ctap2.GetAssertion`. Each value is unique across applications, so you can switch on it alone. These are stable identifiers, not display text. |
| `Scope` | Display text for the object involved: a relying-party ID, OATH credential name or PIV slot. It can be `null`. It can identify the person's accounts, so decide whether it is fit to show, and keep it out of logs. |
| `Intent` | Your own description of why the person is doing this, set with `UserPresenceIntent.BeginScope`; `null` when you set none. See [Saying why a touch is needed](#saying-why-a-touch-is-needed). |

`ToString` leaves out `Scope` and `Intent`. Later SDK versions can add applications and operations, so
keep a default branch when you switch on `Operation` or `Application`.

| `Basis` | What the SDK knows | How to present it |
| --- | --- | --- |
| `DeviceWaiting` | The YubiKey has reported that it is waiting for a touch right now. | Show immediately. |
| `PolicyRequires` | The key's or credential's policy requires a touch, but the transport cannot report a live wait (smart-card connections). | Show immediately. |
| `PolicyMayRequire` | The SDK cannot tell in advance, for example because a PIV slot's touch is cached or its policy could not be read. | Wait briefly and show only if the operation is still running. |

When the operation ends, the outcome is `Completed`, `Cancelled`, `TimedOut` or `Failed`. It tells you
how the operation ended, not whether or when the person touched the key. Use it to take your message
down; never use a notification to authorize anything or to conclude that a touch happened.

### Sample: a console touch prompt

The console prompt tells the person whether a touch is required or might be needed. A graphical application
can instead delay an uncertain notification briefly and cancel it if the operation finishes in the meantime.

```csharp
using Yubico.YubiKit.Core.Credentials;

public sealed class ConsoleTouchPrompt : IUserPresencePrompt
{
    public ValueTask OnUserPresenceRequestedAsync(
        UserPresenceContext context, CancellationToken ct)
    {
        string operation = context.Operation switch
        {
            UserPresenceOperations.Ctap2.MakeCredential => "passkey registration",
            UserPresenceOperations.Ctap2.GetAssertion => "sign-in",
            UserPresenceOperations.Oath.CalculateCode => "one-time code",
            _ => "YubiKey operation"
        };

        string action = context.Basis == UserPresenceBasis.PolicyMayRequire
            ? "You may need to touch your YubiKey"
            : "Touch your YubiKey";

        Console.WriteLine(context.Intent is { } intent
            ? $"{action} to {intent} ({operation})."
            : $"{action} to confirm the {operation}.");

        return ValueTask.CompletedTask;
    }

    public ValueTask OnUserPresenceResolvedAsync(
        UserPresenceContext context, UserPresenceOutcome outcome, CancellationToken ct)
    {
        if (outcome == UserPresenceOutcome.TimedOut)
            Console.WriteLine("The YubiKey stopped waiting for a touch.");

        return ValueTask.CompletedTask;
    }
}
```

The message shows the intent next to the operation, not instead of it. One call into the SDK can perform
several operations on the YubiKey, and naming the operation lets the person notice a touch request they
did not expect.

### What happens if…

- **…your request callback throws.** The SDK does whatever the transport needs to stop safely, then
  propagates your exception. There is no resolution call for that request. For PIV, the private-key
  command is not sent.
- **…the operation is canceled.** Cancellation is cooperative. Over FIDO HID the SDK asks the
  authenticator to cancel and waits for its answer; over OTP HID it resets the YubiOTP touch wait; a
  smart-card command already sent runs to completion. A successful result can therefore arrive after you
  canceled. Treat `Cancelled` as a reason to take the message down, not as proof that the YubiKey undid
  anything.
- **…the person never touches the key.** The outcome is `TimedOut` when the YubiKey itself reports
  that it stopped waiting: a FIDO2 user-action timeout, or a YubiOTP touch wait over OTP HID. The
  smart-card applications (PIV, OATH, OpenPGP, YubiHSM Auth) get no such report, so a failed wait ends
  as `Failed`.
- **…your resolution callback throws.** If the operation succeeded, your exception propagates. If the
  operation was already failing or canceled, the SDK logs your exception and keeps the original one.
  The resolution call always receives `CancellationToken.None`, so your clean-up runs even after
  cancellation.
- **…no notification arrives.** Silence does not prove that no touch is needed: YubiOTP over smart card
  never notifies, and an OATH credential reports touch only when its metadata says so. When you know an
  operation needs a touch that the SDK does not announce, show your own message before you call it.

## Wiring prompts into your application

### Sample: a passkey sign-in with verification and touch prompts

This fragment uses `DialogCredentialPrompt` with your `ICredentialDialogs dialogs` and an
`IUserPresencePrompt touchPrompt`, such as `ConsoleTouchPrompt` above. Supply a discovered `IYubiKey yubiKey`
and a cancellation token `ct`. The relying party supplies a fresh `challenge` and the `credentialId` registered
for the selected account, both as `ReadOnlyMemory<byte>`. The `RpIdValidator` accepts exactly one origin and
relying party. Your application owns that policy.

```csharp
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Core.Sessions;
using Yubico.YubiKit.Ctap2.Credentials;
using Yubico.YubiKit.WebAuthn;
using Yubico.YubiKit.WebAuthn.Client;
using Yubico.YubiKit.WebAuthn.Client.Authentication;
using Yubico.YubiKit.WebAuthn.Preferences;

if (!WebAuthnOrigin.TryParse("https://example.com", out var origin))
    throw new InvalidOperationException("Invalid WebAuthn origin.");

var clientOptions = new WebAuthnClientOptions
{
    RpIdValidator = (requestOrigin, rpId) =>
        requestOrigin.StringValue == "https://example.com" && rpId == "example.com",
    CredentialPrompt = new DialogCredentialPrompt(dialogs)
};

var sessionOptions = new SessionCreationOptions
{
    UserPresencePrompt = touchPrompt
};

await using var client = await yubiKey.CreateWebAuthnClientAsync(
    origin, clientOptions, sessionOptions, ct);

var request = new PublicKeyCredentialRequestOptions
{
    Challenge = challenge,
    RpId = "example.com",
    AllowCredentials = [new PublicKeyCredentialDescriptor(credentialId)],
    UserVerification = UserVerificationPreference.Required
};

using var intent = UserPresenceIntent.BeginScope("sign in to example.com");
var matches = await client.GetAssertionAsync(request, cancellationToken: ct);

AuthenticationResponse? assertion = matches.Count == 0
    ? null
    : await matches[0].SelectAsync(ct);
```

The factory passes `sessionOptions` to the CTAP2 session it opens, and that session is what reports
the touch. If you build a `WebAuthnClient` over a `Ctap2Session` you created yourself, set
`UserPresencePrompt` when you create that session. An application session takes the touch prompt the
same way, for example
`yubiKey.CreatePivSessionAsync(new SessionCreationOptions { UserPresencePrompt = touchPrompt }, cancellationToken)`.

`UserVerificationPreference.Required` requires verification at every sign-in. The client reads the YubiKey's
capabilities each time, so the next sign-in can use a newly enrolled fingerprint. With neither a PIN nor a
fingerprint set up, the ceremony fails with `NotAllowed`.

The allow list names one credential, so at most one passkey can match. If you receive an assertion, send it
to your relying party for verification. Without an allow list, several passkeys can match. Let the person
choose among them as in the
[account picker example](../applications/fido2/webauthn-client.md#sample-sign-in-and-let-the-person-choose-an-account).
Disposing the client disposes the CTAP2 session it created, but neither prompt.

### Saying why a touch is needed

`Operation` says what the YubiKey is doing; only your application knows why, such as approving a
payment. Wrap the SDK call in `UserPresenceIntent.BeginScope`, as the sample does, and every
notification that call raises carries the text in `Intent`. The same prompt instance stays registered
for the session; nothing about the prompt changes per call.

- **Always dispose the scope**, normally with `using`. A scope that is never disposed keeps reporting its
  text for every later operation in the same async flow.
- **Open it in the method that awaits the SDK call.** A scope opened inside an `async` helper and
  returned does not flow back to the caller, so the caller's operation gets no intent.
- **Scopes follow the async flow.** The SDK copies the intent when the operation starts, concurrent
  operations keep their own intent, and an inner scope replaces an outer one until it is disposed.
- **Write a lowercase verb phrase**, such as `"approve the transfer of 500 EUR"`, so it reads naturally
  after "Touch your YubiKey to".

## Ownership, lifetime and threading

- **You own both prompts.** A session keeps a reference to its `IUserPresencePrompt` for its whole
  lifetime but never disposes it, and the WebAuthn client does the same with its `ICredentialPrompt`.
  Keep each prompt usable, and dispose it if it needs disposing, only after every session and client
  using it has ended and its last callback has returned. That includes a resolution, or a late
  `RequestSecretAsync` result, that arrives after you canceled.
- **One prompt can serve several sessions.** It then receives concurrent calls and must be safe for
  them. The console touch prompt keeps no state between calls.
- **Callbacks can run on any thread.** To update a window, dispatch to your user-interface thread
  asynchronously and return; do not block waiting for the dispatcher.
- **Never call back into the session from a prompt.** The operation that called your prompt is still
  running. Calling another method on that session or client, or disposing it, from inside the callback
  can wait forever for the operation that is waiting for you. Schedule that work after the operation
  completes.
- **Await the whole operation before you dispose.** Canceling the token does not end the operation at
  once. Await it, then dispose the session, then dispose or reuse the prompt.

## Related

- [User interaction](../../usage/user-interaction.md): the full callback contracts, the transport
  behavior of each application, and the rules for intent scopes.
- User interaction in each application's README: [PIV](../../../src/Piv/README.md#user-interaction),
  [OATH](../../../src/Oath/README.md#user-interaction),
  [OpenPGP](../../../src/OpenPgp/README.md#configure-touch-and-signature-policy),
  [YubiOTP](../../../src/YubiOtp/README.md#user-interaction),
  [YubiHSM Auth](../../../src/YubiHsm/README.md#user-interaction),
  [CTAP2](../../../src/Ctap2/README.md#user-interaction) and
  [WebAuthn](../../../src/WebAuthn/README.md#user-interaction).
- The [WebAuthn README](../../../src/WebAuthn/README.md): registration, sign-in and relying-party
  validation with `WebAuthnClient`.
