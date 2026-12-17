# YubiKey Bio Multi-protocol Edition

The YubiKey Bio Multi-protocol Edition has a fingerprint sensor and runs both FIDO2 and PIV. It behaves differently
from other YubiKeys in three ways that change your code: FIDO2 and PIV share one PIN, PIV has no PUK, and the two
applications can only be reset together. If your application supports this YubiKey, or simply might meet one, read
this page before you design PIN recovery or reset. It also explains how to use a fingerprint for WebAuthn and PIV.

## Recognizing one

`IYubiKey.CachedDeviceInfo`, or a live read with `device.GetDeviceInfoAsync()` from `Yubico.YubiKit.Management`,
tells you what you are dealing with:

- `FormFactor` is `FormFactor.UsbABiometricKeychain` or `FormFactor.UsbCBiometricKeychain` for every YubiKey Bio.
- `UsbSupported` includes `DeviceCapabilities.Piv` only on the Multi-protocol Edition. The FIDO Edition has FIDO
  applications only.

`IYubiKey.Name` for this YubiKey ends in "Multi-protocol Edition". Use it for display; test the two properties in
code.

## One PIN, no PUK

On other YubiKeys, the FIDO2 PIN and the PIV PIN are independent. On the Multi-protocol Edition they are one PIN:
setting or changing it through either application changes it for both.

PIV has no PUK on this YubiKey, so `ChangePukAsync` and `UnblockPinAsync` fail. The consequence for your design
is that a blocked PIN cannot be unblocked:
the only way back is the device-wide reset described below, which erases every FIDO2 credential, every fingerprint
and every PIV key. Make that clear to the people who use the YubiKey before their PIN is at risk.

## Resetting

On other YubiKeys each application is reset on its own: PIV with `PivSession.ResetAsync`, FIDO2 with
`Ctap2Session.ResetAsync`. On the Multi-protocol Edition, reset both together with the Management application:

| Reset | What it does on this YubiKey |
| --- | --- |
| `ManagementSession.ResetDeviceAsync` | Resets FIDO2 and PIV together: removes FIDO2 credentials, fingerprints and the shared PIN, and deletes PIV keys, certificates and data, except the Yubico attestation key in slot F9. Needs firmware 5.6 or later and a session over the smart card interface. |
| `PivSession.ResetAsync` | Do not use it on this YubiKey. While fingerprints are enrolled, the SDK refuses with `InvalidOperationException` before sending anything. |
| `Ctap2Session.ResetAsync` | Resets FIDO2 alone, and only while the YubiKey does not block it. `DeviceInfo.ResetBlocked` includes `DeviceCapabilities.Fido2` when it is blocked. |

`ResetDeviceAsync` cannot be undone, needs no PIN, and anyone holding the YubiKey can run it. Ask for explicit
confirmation first. Open the Management session over the smart card interface explicitly, with
`PreferredConnectionType = ConnectionType.SmartCard` in `SessionCreationOptions`; a session over a HID interface
refuses the reset without sending it.

## Using the fingerprint for WebAuthn

For registration and sign-in, let `WebAuthnClient` choose how to verify the person. It checks the YubiKey's
capabilities on each call and prefers an enrolled fingerprint to prompting for a PIN. Supplying a usable PIN
as `pinBytes` selects the PIN instead. Show the fingerprint instruction in
[`RequestUserVerificationAsync`](user-prompts.md#offering-a-fingerprint). The client can ask for the PIN if
the fingerprint token request reports a mismatch or a blocked sensor, but not if the person refused the
operation. See
[PIN and user verification](../applications/fido2/pin-and-user-verification.md#verifying-with-a-fingerprint).

## Using the fingerprint for PIV

Check the private key's [PIN policy](../applications/piv/pin-and-touch-policies.md#pin-policies) before you
prompt the person. For `Once` and `Always`, verify the shared PIN with `VerifyPinAsync`. For `MatchOnce` and
`MatchAlways`, verify an enrolled fingerprint with `VerifyUvAsync`. `MatchOnce` lets you reuse a match while
it remains valid. `MatchAlways` requires verification immediately before each use of the key.

| Method | What it does |
| --- | --- |
| `GetBioMetadataAsync` | Returns `BioMetadata`: `IsConfigured` (at least one fingerprint is enrolled), `RetriesRemaining` (fingerprint attempts left), and `HasTemporaryPin`. Throws `NotSupportedException` on a YubiKey without a sensor. |
| `VerifyUvAsync` | Waits for a fingerprint and verifies it. With `UserVerification.VerifyAndRequestTemporaryPin`, it also returns a 16-byte temporary PIN. With `UserVerification.CheckOnly`, it checks the verification status without waiting for a finger. |
| `VerifyTemporaryPinAsync` | Verifies with a temporary PIN from an earlier `VerifyUvAsync`, so the person need not touch the sensor again. |

The temporary PIN comes from a successful fingerprint match. It is separate from the shared PIN. Clear the
temporary PIN after use as described in [Handling sensitive data](sensitive-data.md).

The session does not call your touch prompt while it waits for a fingerprint. Tell the person to place their
finger on the YubiKey before you call `VerifyUvAsync`.

If a match fails, check `PivAuthenticationException.RetriesRemaining`. If it is zero, stop asking for a
fingerprint. For `MatchOnce` and `MatchAlways`, do not rely on the shared PIN as a substitute for a match.

This fragment assumes an open PIV session on a YubiKey Bio Multi-protocol Edition, owned by its caller.
Proceed with the private-key operation only if `VerifyFingerprintAsync` returns `true`.

```csharp
using Yubico.YubiKit.Piv;

static async Task<bool> VerifyFingerprintAsync(IPivSession session, CancellationToken cancellationToken)
{
    BioMetadata bio = await session.GetBioMetadataAsync(cancellationToken);
    if (!bio.IsConfigured || bio.RetriesRemaining == 0)
    {
        return false;
    }

    // No touch prompt is called for this: tell the person yourself.
    Console.WriteLine("Place your finger on the YubiKey.");
    try
    {
        await session.VerifyUvAsync(UserVerification.Verify, cancellationToken);
        return true;
    }
    catch (PivAuthenticationException ex)
    {
        Console.WriteLine($"Fingerprint not recognized. {ex.RetriesRemaining} attempt(s) left.");
        return false;
    }
}
```

## Enrolling fingerprints

Fingerprints are enrolled through FIDO2, not PIV, and the enrolled fingerprints then serve both. Use
`FingerprintBioEnrollment` from `Yubico.YubiKit.Ctap2.BioEnrollment` on a CTAP2 session, with a PIN/UV auth token
that has the `PinUvAuthTokenPermissions.BioEnrollment` permission; enrollment therefore needs the PIN to be set
first. `Ctap2Session.Features.BioEnrollment` tells you whether the firmware supports it. The person touches the
sensor several times; `FingerprintSensorInfo.MaxCaptureSamplesRequiredForEnroll` tells you how many samples to
expect, and each `EnrollmentSampleResult` reports the samples still needed and the quality of the last one.
When naming a fingerprint, check `FingerprintSensorInfo.MaxTemplateFriendlyNameBytes` for the sensor's limit
in UTF-8 bytes, if reported.

## Related

- [PIV: PIN, PUK and management key](../applications/piv/pin-puk-management-key.md): how the PIN behaves on other
  YubiKeys, and PIV reset.
- [FIDO2: Fingerprint enrollment](../applications/fido2/bio-enrollment.md): enrolling, listing and removing
  fingerprints.
- [PIV README](../../../src/Piv/README.md): biometric verification in PIV at package level.
- [Management README](../../../src/Management/README.md): device information and device-wide reset.
- [Reset a YubiKey](../applications/management/reset.md): the device-wide reset step by step, and which reset to
  use for each application.
