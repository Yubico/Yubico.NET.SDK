# YubiHSM Auth: Session keys

Each time your application opens a session with a YubiHSM 2 using a YubiHSM Auth credential, the YubiKey
calculates the session keys for it. This page explains what the YubiKey needs for that calculation and what your
application does with the keys, then builds a method that authenticates to a YubiHSM 2 with a symmetric
credential, and covers the asymmetric variant and the touch prompt.

## Before you start

You need:

- The `Yubico.YubiKit.YubiHsm` package and a YubiKey with YubiHSM Auth enabled; see
  [YubiHSM Auth](overview.md#what-you-need).
- A credential on the YubiKey and the matching authentication key object on the YubiHSM 2, as described in
  [Credentials](credentials.md), and the label and object ID that connect them.
- The credential password, from the person or your secret store.
- A YubiHSM 2, its connector, and an HSM library that can run the authentication with session keys supplied from
  outside. Yubico's libyubihsm does this for YubiHSM Auth.
- Someone at the YubiKey, if the credential requires touch.

## What the YubiKey calculates

The YubiHSM 2's authentication is a challenge-response exchange. For a symmetric credential:

1. The host makes an 8-byte random host challenge and sends it to the YubiHSM 2, together with the ID of the
   authentication key object, through the HSM library.
2. The YubiHSM 2 replies with its own 8-byte challenge and an 8-byte card cryptogram, a value it can only calculate
   with the long-lived key.
3. The host passes the YubiKey the credential's label, the 16-byte context (the host challenge followed by the
   YubiHSM 2's challenge, in that order), the credential password and the card cryptogram.
   `CalculateSessionKeysSymmetricAsync` sends them. The YubiKey checks the password, waits for a touch if the
   credential requires one, checks the card cryptogram, and derives the three session keys from the long-lived key
   and the two challenges.
4. The host gives the session keys to the HSM library, which uses them to calculate its own cryptogram and finish
   the authentication.

The card cryptogram is optional in the SDK call. Pass it: then the YubiKey proves that the YubiHSM 2 knows the same
long-lived key before it releases any session keys. Without it, the YubiKey derives the keys without that check,
and you depend on the HSM library to catch an HSM with the wrong key.

The host challenge must be new for each authentication. Generate it with a cryptographic random number generator,
or, on firmware 5.6 and later, ask the YubiKey for one with `GetChallengeAsync(label)`.

## What your application does with the keys

`CalculateSessionKeysSymmetricAsync` returns a `SessionKeys` object with three 16-byte keys:

| Key | Used for |
| --- | --- |
| `SEnc` | Encrypting commands to the YubiHSM 2 and decrypting its responses. |
| `SMac` | Authenticating commands, including the host cryptogram that finishes the authentication. |
| `SRmac` | Checking the authentication of the YubiHSM 2's responses. |

Hand them to your HSM library for one HSM session and nothing else; a new HSM session needs a new calculation. The
keys are secrets for as long as that session is open. `SessionKeys` owns its copy and clears it when disposed, and
reading a key after disposal throws `ObjectDisposedException`. The properties return spans over that copy, so an
HSM library that keeps the keys must copy them, and the library's copy is then its responsibility.

## Sample: authenticate to a YubiHSM 2

The SDK does not talk to the YubiHSM 2, so this method takes an adapter that you implement with your HSM library.
`BeginAsync` sends the host challenge for the given authentication key object and returns the YubiHSM 2's
challenge and card cryptogram; the method takes ownership of the two arrays and clears them.
`CompleteAsync` finishes the authentication with the session keys and runs your HSM work, copying the keys if it
keeps them beyond the call. Disposing the adapter closes the HSM session. The method assumes a discovered `device`,
an optional touch prompt, a credential password your caller owns and disposes, and the default implicit usings.

```csharp
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Core.Sessions;
using Yubico.YubiKit.YubiHsm;

static async Task AuthenticateToHsmAsync(
    IYubiKey device,
    IHsmAuthentication hsm,
    ushort authenticationKeyId,
    string label,
    CredentialPassword credentialPassword,
    IUserPresencePrompt? touchPrompt,
    CancellationToken cancellationToken)
{
    byte[] hostChallenge = RandomNumberGenerator.GetBytes(8);
    byte[]? hsmChallenge = null;
    byte[]? cardCryptogram = null;
    byte[] context = new byte[16];
    try
    {
        (hsmChallenge, cardCryptogram) = await hsm.BeginAsync(authenticationKeyId, hostChallenge, cancellationToken);
        if (hsmChallenge.Length != 8 || cardCryptogram.Length != 8)
        {
            throw new InvalidOperationException("The YubiHSM 2 returned an unexpected handshake.");
        }

        // The context is the host challenge followed by the YubiHSM 2's challenge.
        hostChallenge.CopyTo(context, 0);
        hsmChallenge.CopyTo(context, 8);

        await using HsmAuthSession session = await device.CreateHsmAuthSessionAsync(
            new SessionCreationOptions { UserPresencePrompt = touchPrompt },
            cancellationToken);

        // The YubiKey checks the password and the card cryptogram, and waits for a touch if required.
        using SessionKeys keys = await session.CalculateSessionKeysSymmetricAsync(
            label, context, credentialPassword, cardCryptogram, cancellationToken);

        await hsm.CompleteAsync(keys, cancellationToken);
    }
    finally
    {
        CryptographicOperations.ZeroMemory(hostChallenge);
        CryptographicOperations.ZeroMemory(context);
        if (hsmChallenge is not null) CryptographicOperations.ZeroMemory(hsmChallenge);
        if (cardCryptogram is not null) CryptographicOperations.ZeroMemory(cardCryptogram);
    }
}

// Implement with your YubiHSM 2 library.
interface IHsmAuthentication : IAsyncDisposable
{
    Task<(byte[] HsmChallenge, byte[] CardCryptogram)> BeginAsync(
        ushort authenticationKeyId, ReadOnlyMemory<byte> hostChallenge, CancellationToken cancellationToken);

    Task CompleteAsync(SessionKeys keys, CancellationToken cancellationToken);
}
```

The YubiKey session is open only for the calculation; the HSM session stays open as long as your adapter keeps
it. Your caller creates the adapter and disposes it with `await using` when its HSM work is done.

## Asymmetric credentials

An asymmetric credential (firmware 5.6 and later) replaces the challenges with ephemeral elliptic-curve keys:

1. `GetChallengeAsync(label, credentialPassword)` returns the host's ephemeral public key, EPK-OCE, as a 65-byte
   uncompressed P-256 point. On firmware 5.6.0 to 5.7.0 the SDK leaves the password out of this request; from 5.7.1
   it sends it. The SDK returns the YubiKey's bytes without checking their length, so check that you got 65.
2. Your HSM library sends EPK-OCE to the YubiHSM 2 and receives the YubiHSM 2's ephemeral public key, EPK-SD, and
   a card cryptogram.
3. `CalculateSessionKeysAsymmetricAsync` takes the label, a 130-byte context (EPK-OCE followed by EPK-SD), the
   YubiHSM 2's long-lived public key, the credential password and the card cryptogram, and returns the session
   keys. The card cryptogram is required here.

The YubiHSM 2's long-lived public key must be one you trust, obtained through your HSM provisioning process; it is
what makes the YubiHSM 2's side of the exchange trustworthy. Pass it as an `ECPublicKey` from
`Yubico.YubiKit.Core.Cryptography`, built from its 65-byte point with
`ECPublicKey.CreateFromValue(point, KeyType.P256)`. The session throws `ArgumentException` for a key that is not a
valid P-256 key, before anything is sent.

This fragment shows step 3. It assumes an open `session`, the `label`, the `credentialPassword`, `epkOce` from
step 1, `epkSd` and `cardCryptogram` from your HSM library, the trusted `hsmPublicKey`, a `cancellationToken`, and
the sample's `using` directives:

```csharp
byte[] context = [.. epkOce.Span, .. epkSd.Span];
try
{
    using SessionKeys keys = await session.CalculateSessionKeysAsymmetricAsync(
        label, context, hsmPublicKey, credentialPassword, cardCryptogram, cancellationToken);
    // Hand the keys to your HSM library here, as in the symmetric sample.
}
finally
{
    CryptographicOperations.ZeroMemory(context);
}
```

## Asking for the touch

A credential that requires touch makes the YubiKey wait during the calculation. The session tells your
`IUserPresencePrompt` just before it sends the calculation: it lists the credentials first, and when the
credential's `IsTouchRequired` is `true`, it calls the prompt with `UserPresenceBasis.PolicyRequires`, the
application `UserPresenceApplications.YubiHsmAuth` and the label as `Scope`. When it cannot tell, because the
listing failed or reported an unknown touch setting, it calls the prompt with `PolicyMayRequire`. Without a prompt,
the session skips the listing and sends the calculation straight away, and the YubiKey waits silently.

Show a message and return; the YubiKey, not your callback, waits for the touch. When the calculation ends, the
session calls `OnUserPresenceResolvedAsync`; a calculation that saw no touch ends as `Failed`, because the YubiKey
reports no separate timeout over the smart card interface.
[Asking the user for PINs, keys and touch](../../sdk-programming-guide/user-prompts.md#writing-a-touch-prompt)
has a complete prompt.

## When it fails

| Situation | What your code sees | What to do |
| --- | --- | --- |
| The credential password is wrong | `HsmAuthAuthenticationException`; `RetriesRemaining` is the number of attempts left. | Ask for the password again; never retry with the same bytes. At 0 the YubiKey has deleted the credential: enroll a new one. |
| Nobody touched the YubiKey in time | `ApduException`, not an `HsmAuthAuthenticationException`; no password attempt was spent. Your prompt's resolution receives `UserPresenceOutcome.Failed`. | Ask the person to try again. Starting again from step 1, with a new host challenge, is the simplest path. |
| The label does not exist, for example because the credential was deleted | `ApduException`. | List the credentials and check the label. |
| The context is not 16 bytes (symmetric) or 130 bytes (asymmetric), or the HSM public key is not an uncompressed P-256 point | `ArgumentException`, before anything is sent. | Check what your HSM library returned. |
| An asymmetric call on firmware before 5.6 | `NotSupportedException`, before anything is sent. | Use a symmetric credential. |
| The card cryptogram does not match, because the two devices hold different keys | The YubiKey refuses and the call fails. | Check that the label and the authentication key object ID belong together, and that both halves of the enrollment succeeded. |
| The YubiKey's answer is too short to hold three keys | `BadResponseException`. | Treat it as a failed authentication. |
| You cancel while the YubiKey waits for a touch | A command the YubiKey already has runs to completion; the call returns when someone touches the key or the YubiKey stops waiting. | Keep your touch message visible until the call returns. |

## Related

- [Credentials](credentials.md): enrolling the credential this page uses.
- [Yubico.YubiKit.YubiHsm README](../../../../src/YubiHsm/README.md#calculate-session-keys): the calculation
  contract in brief.
- [HsmAuthTool](../../../../src/YubiHsm/examples/HsmAuthTool/README.md): its menu calculates session keys from a
  symmetric credential and prints them, for testing.
- [Asking the user for PINs, keys and touch](../../sdk-programming-guide/user-prompts.md): touch prompts in general.
