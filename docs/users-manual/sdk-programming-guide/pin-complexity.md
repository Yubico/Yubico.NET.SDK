# PIN complexity policy

Some YubiKeys refuse PINs that are easy to guess. If your application lets people set or change a PIV PIN, a PIV
PUK or a FIDO2 PIN, this matters to you: on such a YubiKey, a value your own checks accept can still be rejected,
and your application has to tell the person why and ask for another value instead of reporting a generic failure.
This page explains which YubiKeys enforce the policy, how to tell in advance, and how each application reports a
rejected value.

## What the policy does

PIN complexity is an optional feature of YubiKeys with firmware 5.7 or later. A YubiKey either enforces it or
not; the SDK has no setting that turns it on or off. On a YubiKey with the policy, the YubiKey checks
every new value when it is set or changed and refuses trivial values, such as `11111111`, `12345678` or
`password`. Organizations that order YubiKeys from Yubico can also have specific values of their own refused. The
YubiKey Technical Manual lists the [complete rules and blocklist](https://docs.yubico.com/hardware/yubikey/yk-tech-manual/yk5-firmware-5.7.html#pin-complexity).
The policy follows NIST SP 800-63B.

The policy applies to:

| Application | Values checked | Operations that can be refused |
| --- | --- | --- |
| PIV | The PIN and the PUK | `ChangePinAsync`, `ChangePukAsync`, `UnblockPinAsync` (for the new PIN) |
| FIDO2 | The PIN | `ClientPin.SetPinAsync`, `ClientPin.ChangePinAsync` (namespace `Yubico.YubiKit.Ctap2.Pin`) |

## Telling in advance

The device information reports the policy in `DeviceInfo.HasPinComplexity`. It is `true` when the YubiKey enforces
it and `false` when it does not, including on firmware that predates the feature. You can read it without
contacting the YubiKey from `device.CachedDeviceInfo`, or live with `device.GetDeviceInfoAsync()` from
`Yubico.YubiKit.Management`.

On firmware 5.x the product name shows it too: `IYubiKey.Name` for such a YubiKey ends in "- Enhanced PIN", for
example "YubiKey 5C NFC - Enhanced PIN". Use the name only for display; test `HasPinComplexity` in code.

A FIDO2 authenticator that implements CTAP 2.3 also reports the policy itself, in
`AuthenticatorInfo.PinComplexityPolicy` from `Ctap2Session.GetInfoAsync`, with a link to a description of it in
`PinComplexityPolicyUrl`. Both are `null` when the authenticator does not report them.

When you know the policy is on, say so where the person chooses a PIN, before they type it. A short hint such as
"Avoid repeated or sequential digits and common words" saves a rejected attempt.

## When a value is refused

Each application reports a refused value in its own way, distinct from a wrong current PIN:

- **PIV** throws `ApduException` with `StatusWord` set to `SWConstants.ConditionsNotSatisfied` (`0x6985`). A wrong PIN
  or PUK still throws `PivAuthenticationException`.
- **FIDO2** throws `CtapException` whose `Status` is `CtapStatus.PinPolicyViolation`. The same status is also used
  for a new PIN shorter than the authenticator's minimum length, which `AuthenticatorInfo.MinPinLength` reports.

In both cases the YubiKey keeps the old value. Ask for a different new value; resending the same one fails the same
way.

This fragment changes a PIV PIN and tells the two failures apart. Supply an open `IPivSession session`,
`currentPin` and `newPin` as `ReadOnlyMemory<byte>`, and a cancellation token `ct`. You own the session and clear
both PIN buffers after the call.

```csharp
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Piv;

try
{
    await session.ChangePinAsync(currentPin, newPin, ct);
    Console.WriteLine("PIN changed.");
}
catch (ApduException ex) when (ex.StatusWord == SWConstants.ConditionsNotSatisfied)
{
    Console.WriteLine("Choose a less predictable new PIN.");
}
catch (PivAuthenticationException ex)
{
    Console.WriteLine($"Wrong current PIN. {ex.RetriesRemaining} attempts left.");
}
```

## Related

- [PIV: PIN, PUK and management key](../applications/piv/pin-puk-management-key.md): the PIV credentials and their
  attempt counters.
- [Asking the user for PINs, keys and touch](user-prompts.md): collecting a new PIN from a person.
- [YubiKey Technical Manual: PIN complexity](https://docs.yubico.com/hardware/yubikey/yk-tech-manual/yk5-firmware-5.7.html#pin-complexity).
