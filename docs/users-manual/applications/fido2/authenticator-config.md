# Configure the authenticator

An organization that hands out YubiKeys often wants the FIDO2 authenticator set up to its own policy: PINs no shorter
than a certain length, verification on every sign-in, or attestation that identifies each YubiKey to its own
services. This page shows how to raise the minimum PIN length, require verification on every sign-in and enable
enterprise attestation. It works at the CTAP2 layer, with `Ctap2Session` and
the `AuthenticatorConfig` helper; the WebAuthn client cannot change configuration.

## Before you start

You need:

- .NET 10 and the `Yubico.YubiKit.Ctap2` package, which brings `Yubico.YubiKit.Core` with it:

  ```bash
  dotnet add package Yubico.YubiKit.Ctap2 --prerelease
  ```

  On Linux, also set up [udev rules for HID access](../../../linux-setup.md#udev-rules-for-hid-device-access).
- A YubiKey with firmware 5.4 or later that reports the `authnrCfg` option as `true`, and, for each setting, the
  option that advertises it: `setMinPINLength`, `alwaysUv` or `ep`. A YubiKey can support configuration in general
  but not every setting, so check the specific option.
- A FIDO2 PIN set on the YubiKey, and the person who knows it. Every change needs a PIN/UV auth token with the
  `AuthenticatorConfig` permission. A fingerprint can authorize it only if the YubiKey reports `uvAcfg` as `true`.
- No other open session on the YubiKey.

Every setting on this page persists on the YubiKey until it is changed again or the authenticator is reset, and
some can only be undone by a reset. Decide on them as part of provisioning, not as options a person toggles later.

## What the YubiKey does

**Minimum PIN length.** The YubiKey refuses to set or accept as a new PIN anything shorter than its minimum, counted in
Unicode code points. The factory minimum is 4 on most YubiKeys. The minimum can be raised, from 4 up to 63, but never
lowered, except by a reset, which returns it to the factory value. The same command can do two more things: force the
person to choose a new PIN, and name the relying parties allowed to learn the minimum through the
[`minPinLength` extension](extensions.md#minpinlength).

If the new minimum is longer than the current PIN, or you ask for it explicitly, the YubiKey sets its forced-PIN-change
flag. Until the person changes the PIN, it refuses to issue PIN/UV auth tokens, so every operation that needs
verification fails; [PIN and user verification](pin-and-user-verification.md#minimum-pin-length-and-forced-pin-change)
explains what that means for your application.

**Always require user verification.** With `alwaysUv` on, every registration and sign-in requires the PIN or a
fingerprint, whatever the relying party asked for. Some deployments, and some certification regimes, require this.

**Enterprise attestation.** Normal attestation identifies the model of a YubiKey; enterprise attestation can
identify the individual YubiKey, so an organization can tell its own keys apart. Only YubiKeys provisioned for it,
typically through an enterprise order, report the `ep` option, and they offer it only to the relying parties they were
provisioned with. The option is `false` while the feature is off and `true` once it is enabled.

None of these settings can be read back except through the YubiKey's capabilities: `MinPinLength`,
`ForcePinChange`, and the `alwaysUv` and `ep` options of `AuthenticatorInfo`. Read them again after each change.

## Raise the minimum PIN length

Supply an open `Ctap2Session session`, its `ClientPin clientPin`, the PIN in a `System.Buffers.IMemoryOwner<byte> pin`,
the requested `int newMinimum` and a cancellation token `ct`. Create and dispose the session, `ClientPin` and
PIN owner as in [Manage stored credentials](credential-management.md#the-complete-program). Use the fragment
inside the PIN owner's `using` block in place of the credential management token request. It obtains and clears
its own configuration token. `AuthenticatorConfig` borrows the token and the protocol until the operation ends.

```csharp
using System.Security.Cryptography;
using Yubico.YubiKit.Ctap2;
using Yubico.YubiKit.Ctap2.Config;
using Yubico.YubiKit.Ctap2.Pin;

var info = await session.GetInfoAsync(ct);

if (!info.Options.GetValueOrDefault("authnrCfg") || !info.Options.GetValueOrDefault("setMinPINLength"))
    throw new NotSupportedException("This YubiKey cannot change its minimum PIN length.");

if (!info.Options.GetValueOrDefault("clientPin"))
    throw new InvalidOperationException("Set a FIDO2 PIN first.");

if (newMinimum is < 4 or > 63 || newMinimum < (info.MinPinLength ?? 4))
    throw new ArgumentOutOfRangeException(nameof(newMinimum));

byte[] token = await clientPin.GetPinUvAuthTokenUsingPinAsync(
    pin.Memory,
    PinUvAuthTokenPermissions.AuthenticatorConfig,
    cancellationToken: ct);

try
{
    var config = new AuthenticatorConfig(session, clientPin.Protocol, token);
    await config.SetMinPinLengthAsync(newMinimum, cancellationToken: ct);
}
finally
{
    CryptographicOperations.ZeroMemory(token);
}

var updated = await session.GetInfoAsync(ct);
Console.WriteLine($"Minimum PIN length: {updated.MinPinLength}");

if (updated.ForcePinChange is true)
    Console.WriteLine("Change the current PIN before using the YubiKey.");
```

## After changing the minimum

**What the person must do next.** If `ForcePinChange` is `true` afterwards, nothing that needs verification works
until the PIN is changed. Lead the person straight to changing it, with `ClientPin.ChangePinAsync` as in
[PIN and user verification](pin-and-user-verification.md#retries-and-blocking), rather than leaving the YubiKey in
that state. To make every person choose a new PIN even when theirs is long enough, for example when you hand out
YubiKeys with a known initial PIN, pass `forceChangePin: true`. Passing `false` does not clear a flag that is already
set.

**Which relying parties may learn the minimum.** Pass `rpIds` to replace the list of relying parties allowed to read
the minimum through the `minPinLength` extension. A new list replaces the previous one; it does not add to it. The
YubiKey cannot report the list, holds at most `AuthenticatorInfo.MaxRpidsForSetMinPinLength` entries, and keeps any
list Yubico preconfigured separately, even through a reset. An empty list does not clear the previous one. Because
another application can replace the list at any time, set it immediately before a registration that needs it.

## Require user verification always

`SetAlwaysUvAsync` takes the state you want. It reads the YubiKey's current state first and changes it only if it
differs, so calling it twice with the same value is harmless. It throws `NotSupportedException` if the YubiKey does
not report the `alwaysUv` option. Use the same imports and the `AuthenticatorConfig config` helper inside the
token's `try` block. Supply a `CancellationToken` named `cancellationToken`.

```csharp
await config.SetAlwaysUvAsync(true, cancellationToken);
```

Some YubiKeys may refuse to turn `alwaysUv` off again, with `CtapStatus.OperationDenied`; plan as if enabling it were
permanent until a reset. Once it is on, relying parties that discourage verification still get it, so a person signs
in with a PIN or fingerprint every time, and the YubiKey can no longer create credentials without verification.

## Enable enterprise attestation

`EnableEnterpriseAttestationAsync` turns the feature on. Enabling it again has no effect, and there is no method to
turn it off: only a reset does. Enabling it does not by itself change any attestation. A registration must also ask
for it, with `AttestationPreference.Enterprise` in the WebAuthn client or `MakeCredentialOptions.EnterpriseAttestation`
at the CTAP2 layer, and the YubiKey decides, from the relying parties it was provisioned with, whether to provide it.
The WebAuthn client asks only when `ep` is `true`. Use `config` inside the token's `try` block with the same
imports and `cancellationToken` as above. Supply the `AuthenticatorInfo info` returned by `GetInfoAsync`.

```csharp
if (info.Options.TryGetValue("ep", out bool isEnabled) && !isEnabled)
{
    await config.EnableEnterpriseAttestationAsync(cancellationToken);
}
```

## When it fails

| Situation | What your code sees | What to do |
| --- | --- | --- |
| The YubiKey does not support a setting | The option (`setMinPINLength`, `alwaysUv`, `ep`) is missing. The minimum-length example and `SetAlwaysUvAsync` report `NotSupportedException`. | Check the option before offering the setting. |
| The new minimum is lower than the current one | The example throws `ArgumentOutOfRangeException`. If sent, the request typically fails with `CtapStatus.PinPolicyViolation`. | Keep the current minimum, or reset the authenticator. |
| A minimum outside 4 to 63 | `ArgumentOutOfRangeException` before the setting is sent | Validate the input. |
| More relying parties than the YubiKey can hold | `CtapException` | Send at most `MaxRpidsForSetMinPinLength` entries. |
| Wrong PIN, PIN locked or blocked | `CtapException` with `CtapStatus.PinInvalid`, `PinAuthBlocked` or `PinBlocked` | As described in [Retries and blocking](pin-and-user-verification.md#retries-and-blocking). |
| A PIN change is already required | `CtapStatus.PinPolicyViolation` from the token request | Change the PIN first, then configure. |
| The YubiKey refuses to turn `alwaysUv` off | `CtapException` with `CtapStatus.OperationDenied` | Leave it on, or reset. |

A failed or canceled call does not prove that the setting is unchanged. Read `AuthenticatorInfo` again before you
decide what to do next.

## Related

- [PIN and user verification](pin-and-user-verification.md): what a higher minimum and a forced change mean for the
  person.
- [Extensions: minPinLength](extensions.md#minpinlength): how a relying party reads the minimum.
- [FidoTool](../../../../src/Ctap2/examples/FidoTool/README.md#config): `config toggle-always-uv` and
  `config enable-ep-attestation`.
- [Yubico.YubiKit.Ctap2 README](../../../../src/Ctap2/README.md): configuration at package level.
