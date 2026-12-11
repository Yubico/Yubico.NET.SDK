# PIN and user verification

The FIDO2 PIN and, on a YubiKey Bio, the person's fingerprints are how a YubiKey checks who is using it, as opposed
to merely that someone is touching it. This page explains the PIN's rules, when the YubiKey asks for verification,
how wrong attempts lead to a blocked PIN, and what happens when the minimum PIN length changes. It covers both
layers: the WebAuthn client handles verification during registration and sign-in, while setting the PIN,
changing it and reading its retry counter happen at the CTAP2 layer. You also need verification to manage
stored credentials.

## The FIDO2 PIN

A new YubiKey has no FIDO2 PIN. The YubiKey reports its state in the `clientPin` option of its capabilities, which
you read with `Ctap2Session.GetInfoAsync`: the option is present on every YubiKey, `false` means no PIN is set yet,
and `true` means one is. Absence of a PIN is not the same as absence of PIN support, so test the value, not only
whether the option exists.

The FIDO2 PIN belongs to the FIDO2 authenticator alone. It is independent of the PIV PIN and every other credential on
the YubiKey, except on the YubiKey Bio Multi-protocol Edition, where FIDO2 and PIV share one PIN; see
[YubiKey Bio Multi-protocol Edition](../../sdk-programming-guide/yubikey-bio-mpe.md).

The PIN is text, and the specifications define exactly how it becomes bytes:

- It is encoded as UTF-8 after Unicode normalization form C (NFC), so that the same characters typed on different
  keyboards produce the same bytes.
- It has at least 4 Unicode code points, or the YubiKey's own higher minimum, which it reports in
  `AuthenticatorInfo.MinPinLength`.
- It has at most 63 bytes after encoding, and it must not end in a zero byte.

When you set or change the PIN with `ClientPin`, the SDK normalizes the new PIN to NFC and checks these limits
before sending it; a PIN outside them throws `ArgumentException` and nothing is sent. Normalizing a non-ASCII PIN
needs .NET globalization support, so an application running in invariant globalization mode can set only ASCII PINs.
When you supply an existing PIN, to verify it or to change it, the SDK sends a hash of exactly the bytes you give it.
Normalize existing PINs the same way before you encode them, or a PIN with accented characters may not match the one
that was set. Restricting PINs to ASCII characters avoids the question. Some YubiKeys also enforce a complexity
policy; see [PIN complexity policy](../../sdk-programming-guide/pin-complexity.md).

The YubiKey never sees the PIN in the clear: the SDK encrypts it, or a hash of it, under a key agreed with the
YubiKey for each request. [PIN/UV auth tokens](pin-uv-auth-tokens.md) describes that exchange.

## Verifying with a fingerprint

A YubiKey Bio can verify the person by fingerprint instead of PIN. This is called built-in user verification, and
the YubiKey reports it in the `uv` option: present when the YubiKey has a sensor, `true` once at least one
fingerprint is enrolled. Set a PIN before you [enroll the first fingerprint](bio-enrollment.md).

Fingerprint matches have their own attempt counter, which `ClientPin.GetUvRetriesAsync` reads. When it runs out,
the YubiKey blocks fingerprint verification. A successful PIN verification makes the fingerprint usable again.

When verification is needed, the WebAuthn client tries an enrolled fingerprint before prompting for a PIN. A PIN
you supply as `pinBytes` takes precedence if it is set, the YubiKey permits it for this operation and no PIN
change is pending. For example, `noMcGaPermissionsWithClientPin` set to `true` rules out a PIN for registration and
sign-in. The client can still try a fingerprint.

If the YubiKey supports tokens with permissions (`pinUvAuthToken`), the client checks the fingerprint counter
first. If no attempts remain, the client skips the fingerprint. If the YubiKey does not support the counter
query, the client can still try once. When the client is ready to try, it calls your credential prompt's
`RequestUserVerificationAsync` at most once per ceremony. Tell the person to place a finger on the sensor then;
a touch notification may never arrive. Returning `false` skips the fingerprint. Without a prompt the client
proceeds with the fingerprint.

If the client skips the fingerprint, it can ask for a PIN when the YubiKey permits one. Once the client requests
a token by fingerprint, only `UV_INVALID` (no match) or `UV_BLOCKED` from that request can lead to a PIN prompt.
`OPERATION_DENIED` means the person refused the permissions and ends the ceremony with `NotAllowed`. Cancellation,
communication errors, malformed replies and prompt failures also stop the ceremony. On a YubiKey without permission
tokens, the client requests verification on the credential command itself (`uv: true`). It never repeats a failed
command of that kind with a PIN.

## When the YubiKey asks for verification

| Operation | Verification needed |
| --- | --- |
| Registration and sign-in | When the relying party asks for it, when the credential's `credProtect` policy demands it, and when the YubiKey is configured to always require it (`alwaysUv`). On some YubiKeys, creating any credential needs it once a PIN is set. |
| PRF evaluation, large-blob writes | Always. |
| Credential management, fingerprint enrollment, authenticator configuration | Always, through a PIN/UV auth token with the matching permission. |
| Reading capabilities, reading retry counters, setting the first PIN, reset | Never. |

The last row has a consequence worth designing for: anyone holding a YubiKey without a PIN can set one, and anyone
holding any YubiKey can reset its FIDO2 authenticator. The PIN protects the credentials' use, not the YubiKey's
existence.

[Registration and sign-in with the WebAuthn client](webauthn-client.md#user-verification) explains how the client
turns a relying party's `UserVerification` preference into a decision.

## Retries and blocking

The YubiKey counts wrong PINs in two ways at once:

- **Attempts remaining.** The YubiKey allows 8 wrong PINs in total. Each wrong PIN uses one; a correct PIN restores
  all 8. When none remain, the PIN is blocked, and the YubiKey rejects even the correct one.
- **Wrong PINs in a row.** After 3 consecutive wrong PINs, the YubiKey refuses further attempts until it is powered
  off and on again: removed and reinserted over USB, or taken away from and returned to an NFC reader. This slows
  down guessing without using up the total. Power cycling does not restore any attempts.

The two states look different to your code. A temporary lock reaches the CTAP2 layer as `CtapException` with
`Status` set to `CtapStatus.PinAuthBlocked`; a blocked PIN as `CtapStatus.PinBlocked`. `ClientPin.GetPinRetriesAsync`
returns a `PinRetryStatus` whose `RetriesRemaining` is the attempts left and whose `IsPowerCycleRequired` is `true`
when the YubiKey says a power cycle is needed. It is `null` when the YubiKey does not report that, so act only on
`is true`.

A blocked FIDO2 PIN has no unblock code. The only way back is to [reset the authenticator](reset.md), which
erases every credential on it. Tell people this before they set a PIN, and when few attempts remain, say how many.

This fragment changes the PIN and reports each of these outcomes. It assumes an open `Ctap2Session` that its caller
owns, the current and new PINs as UTF-8 bytes that the caller clears afterwards, and the default implicit usings.

```csharp
using Yubico.YubiKit.Ctap2;
using Yubico.YubiKit.Ctap2.Pin;

static async Task<bool> ChangePinAsync(
    Ctap2Session session, byte[] currentPin, byte[] newPin, CancellationToken cancellationToken)
{
    AuthenticatorInfo info = await session.GetInfoAsync(cancellationToken);
    IPinUvAuthProtocol protocol = info.PinUvAuthProtocols.Contains(2)
        ? new PinUvAuthProtocolV2()
        : new PinUvAuthProtocolV1();

    using var clientPin = new ClientPin(session, protocol); // Disposing it disposes the protocol.
    try
    {
        await clientPin.ChangePinAsync(currentPin, newPin, cancellationToken);
        return true;
    }
    catch (CtapException ex) when (ex.Status == CtapStatus.PinInvalid)
    {
        PinRetryStatus retries = await clientPin.GetPinRetriesAsync(cancellationToken);
        Console.WriteLine(retries.IsPowerCycleRequired is true
            ? "Wrong PIN. Remove and reinsert the YubiKey before you try again."
            : $"Wrong PIN. {retries.RetriesRemaining} attempt(s) left before the PIN is blocked.");
    }
    catch (CtapException ex) when (ex.Status == CtapStatus.PinAuthBlocked)
    {
        Console.WriteLine("Too many wrong PINs in a row. Remove and reinsert the YubiKey, then try again.");
    }
    catch (CtapException ex) when (ex.Status == CtapStatus.PinBlocked)
    {
        Console.WriteLine("The PIN is blocked. Only a FIDO2 reset, which erases all credentials, can clear it.");
    }
    catch (CtapException ex) when (ex.Status == CtapStatus.PinPolicyViolation)
    {
        Console.WriteLine($"The YubiKey does not accept that new PIN. Use at least {info.MinPinLength ?? 4} characters.");
    }

    return false;
}
```

Never retry with the same PIN on your own: every attempt with a wrong PIN uses one of the 8. Ask the person again.

## Minimum PIN length and forced PIN change

The YubiKey's minimum PIN length starts at its factory value, 4 on most YubiKeys, and an administrator can raise it
through [authenticator configuration](authenticator-config.md). It can never be lowered again, except by a reset,
which returns it to the factory value.

Raising the minimum above the length of the current PIN, or explicitly requesting it, makes the YubiKey require a new
PIN. `AuthenticatorInfo.ForcePinChange` is then `true`. Use the current PIN with `ClientPin.ChangePinAsync` to
set a new one. At the CTAP2 layer a refused PIN token request returns `CtapStatus.PinPolicyViolation`. The
WebAuthn client skips the PIN and can still try built-in verification. If it needs the PIN, it fails with
`WebAuthnClientException` and `NotAllowed`. The WebAuthn client does not change PINs, so check
`ForcePinChange` before a ceremony if your application manages YubiKeys whose policy can change, and send the person
to your PIN-change screen.

## What each layer does for you

| | WebAuthn client | CTAP2 session |
| --- | --- | --- |
| Setting the first PIN, changing it | Not offered | `ClientPin.SetPinAsync`, `ClientPin.ChangePinAsync` |
| Asking the person for the PIN | Calls your `ICredentialPrompt` when a ceremony needs it, or uses `pinBytes` | You collect it and pass it to each method |
| Retrying after a wrong PIN | Retries prompted PINs up to `MaxPromptAttempts`, stopping on lock or block. Sends `pinBytes` at most once. | Your code; each wrong attempt throws `CtapException` |
| Reading attempts remaining | `CredentialPromptContext.RetriesRemaining` on a PIN retry, `WebAuthnClientException.RetriesRemaining` on failure | `ClientPin.GetPinRetriesAsync`, `ClientPin.GetUvRetriesAsync` |
| Choosing between PIN and fingerprint | Usable `pinBytes`, then fingerprint, then prompted PIN | You choose: `GetPinUvAuthTokenUsingPinAsync` or `GetPinUvAuthTokenUsingUvAsync` |
| Clearing the PIN | A prompted PIN is cleared by the client; `pinBytes` are yours | Every PIN buffer you pass is yours to clear |

[Asking the user for PINs, keys and touch](../../sdk-programming-guide/user-prompts.md) explains the credential
prompt's contract, and [Handling sensitive data](../../sdk-programming-guide/sensitive-data.md) how to keep PIN bytes
out of strings and clear them.

## Related

- [PIN/UV auth tokens](pin-uv-auth-tokens.md): how a verified PIN becomes permission for one operation.
- [Configure the authenticator](authenticator-config.md): raising the minimum PIN length and forcing a change.
- [Yubico.YubiKit.Ctap2 README: Verify the user with a PIN](../../../../src/Ctap2/README.md#verify-the-user-with-a-pin).
- [FidoTool](../../../../src/Ctap2/examples/FidoTool/README.md#access): `access set-pin` and `access change-pin`.
