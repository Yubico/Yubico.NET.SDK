# Enroll and manage fingerprints

A YubiKey Bio verifies the person by fingerprint, so they can sign in without typing the FIDO2 PIN. Before it can,
the person's fingerprints must be enrolled: the YubiKey reads the same finger several times and builds a template
from the samples. This page builds a console program that enrolls one fingerprint and names it, and then shows how to
list and remove enrolled fingerprints. It works at the CTAP2 layer, with `Ctap2Session` and the
`FingerprintBioEnrollment` helper. The WebAuthn client uses enrolled fingerprints, as described in
[PIN and user verification](pin-and-user-verification.md#verifying-with-a-fingerprint), but cannot enroll them.

## Before you start

You need:

- .NET 10 and the `Yubico.YubiKit.Ctap2` package. See [How to install](../../getting-started/how-to-install.md).
  On Linux, also set up [udev rules for HID access](../../../linux-setup.md#udev-rules-for-hid-device-access).
- A YubiKey Bio. The YubiKey reports a fingerprint sensor in its capabilities with the `bioEnroll` option: present
  means it can enroll fingerprints, `true` means at least one is already enrolled, and `false` means none is.
- A FIDO2 PIN set on the YubiKey, and the person who knows it. Enrollment needs a PIN/UV auth token with the
  `BioEnrollment` permission, and the first fingerprint can only be authorized with the PIN. Later enrollments can be
  authorized with an enrolled fingerprint if the YubiKey reports the `uvBioEnroll` option as `true`.
- The person at the YubiKey, ready to touch the sensor several times.

The program uses the standard command, the default for `FingerprintBioEnrollment`. Use it whenever `bioEnroll`
is present, even when its value is `false`. If `bioEnroll` is absent and `GetInfoAsync` reports `FIDO_2_1_PRE`
and `userVerificationMgmtPreview`, pass `usePreviewCommand: true` for the CTAP 2.1 pre-release command. That
command uses different authorization rules. The helper takes an `ICtap2Session` and leaves command selection
and token acquisition to you.

On the YubiKey Bio Multi-protocol Edition, fingerprints enrolled here also serve PIV; see
[YubiKey Bio Multi-protocol Edition](../../sdk-programming-guide/yubikey-bio-mpe.md).

## What the YubiKey does

Enrollment is a conversation of several commands:

1. **Begin.** The YubiKey creates a new template, waits for the first sample, and returns the template's ID together
   with feedback on that sample and the number of samples it still needs.
2. **Capture.** For each further sample, the client sends the template ID back; the YubiKey waits for the finger and
   reports again. A sample that was too short, off-center or badly placed does not count, so the remaining number
   only goes down for good samples.
3. **Done.** When the remaining number reaches zero, the template is stored.

`FingerprintSensorInfo.MaxCaptureSamplesRequiredForEnroll` gives an upper bound on the number of good samples, not
the exact number: the YubiKey can finish sooner. Starting a new enrollment cancels one that was left unfinished, and
`EnrollCancelAsync` cancels one explicitly. Canceling your `CancellationToken` stops your code waiting, but does not
tell the YubiKey to abandon the enrollment; call `EnrollCancelAsync` for that.

Each template has an ID and an optional friendly name, which is what lets the person tell their fingerprints apart
when listing or removing them. The YubiKey stores a small number of fingerprints; when it is full, enrollment fails.

The SDK sends no touch notification during enrollment. Your program must tell the person when to place a finger on
the sensor and when to lift it.

## The complete program

This `Program.cs` enrolls one fingerprint over USB and names it "Right index". Press Ctrl+C to stop. If you
cancel a capture or it fails, the program calls `EnrollCancelAsync` with a separate token that expires after
five seconds. This includes the first capture: the YubiKey may have started enrollment even if `EnrollBeginAsync`
never returned a template ID.

```csharp
using System.Security.Cryptography;
using System.Text;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Ctap2;
using Yubico.YubiKit.Ctap2.BioEnrollment;
using Yubico.YubiKit.Ctap2.Credentials;
using Yubico.YubiKit.Ctap2.Pin;

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stop.Cancel();
};
var ct = stop.Token;

var device = await YubiKeyManager.FindFirstAsync(
    interfaces: ConnectionType.HidFido, cancellationToken: ct);

await using var session = await device.CreateCtap2SessionAsync(cancellationToken: ct);
var info = await session.GetInfoAsync(ct);

if (!info.Options.ContainsKey("bioEnroll") ||
    !info.Options.GetValueOrDefault("clientPin"))
{
    Console.WriteLine("Use a YubiKey with a fingerprint sensor and a FIDO2 PIN.");
    return;
}

using var clientPin = new ClientPin(session,
    info.PinUvAuthProtocols.Contains(2)
        ? new PinUvAuthProtocolV2()
        : new PinUvAuthProtocolV1());

byte[] token;
using (var pin = new ConsoleCredentialReader().ReadCredential(
           Ctap2CredentialOptions.ForCtap2Pin(), ct))
{
    if (pin is null)
        return;

    token = await clientPin.GetPinUvAuthTokenUsingPinAsync(
        pin.Memory, PinUvAuthTokenPermissions.BioEnrollment, cancellationToken: ct);
}

try
{
    var bio = new FingerprintBioEnrollment(session, clientPin.Protocol, token);
    const string name = "Right index";
    var sensor = await bio.GetFingerprintSensorInfoAsync(ct);
    int maxBytes = Math.Min(64, sensor.MaxTemplateFriendlyNameBytes ?? 64);
    if (Encoding.UTF8.GetByteCount(name) > maxBytes)
    {
        Console.WriteLine($"Choose a name of at most {maxBytes} UTF-8 bytes.");
        return;
    }

    Console.WriteLine("Place your finger on the sensor.");
    EnrollmentBeginResult first;
    try
    {
        first = await bio.EnrollBeginAsync(cancellationToken: ct);
        EnrollmentSampleResult sample = first;

        while (!sample.IsComplete)
        {
            Console.WriteLine($"{sample.LastSampleStatus}. {sample.RemainingSamples} more needed.");
            Console.WriteLine("Lift your finger, then place it again.");

            sample = await bio.EnrollCaptureNextSampleAsync(
                first.TemplateId, cancellationToken: ct);
        }
    }
    catch
    {
        using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            await bio.EnrollCancelAsync(cleanup.Token);
        }
        catch (Exception)
        {
            // Preserve the original enrollment failure.
        }

        throw;
    }

    await bio.SetFriendlyNameAsync(first.TemplateId, name, ct);
    Console.WriteLine("Fingerprint enrolled.");
}
finally
{
    CryptographicOperations.ZeroMemory(token);
}
```

## What the program leaves to you

**Guiding the person.** The YubiKey reports why a sample did not count in `LastSampleStatus`, from too far left to
already enrolled. Translate the status into an instruction such as "Move your finger to the left" or "Hold it a
little longer". Show `RemainingSamples` for progress. If you need the maximum sample count before you start, call
`GetFingerprintSensorInfoAsync` and read `MaxCaptureSamplesRequiredForEnroll`.

Bad samples do not count. The YubiKey may accept any number of them, so give the person a way to stop. On
stopping, call `EnrollCancelAsync`.

**How long the YubiKey waits.** Each begin or capture call waits for a finger for as long as the YubiKey allows. Both
methods take an optional `timeout` in milliseconds to suggest another limit, which the YubiKey may ignore. If you need
a firm limit, cancel the enrollment yourself after it.

**Naming.** Ask for a name that tells fingers apart, such as "Right index". Check its length in UTF-8 bytes
before calling `SetFriendlyNameAsync`, which checks only that the name is not blank. Use at most 64 bytes or
the sensor's limit, whichever is smaller. Read `FingerprintSensorInfo.MaxTemplateFriendlyNameBytes` from
`GetFingerprintSensorInfoAsync`. A `null` value means the sensor did not report a limit.

**The token and PIN.** The program owns both and clears them, as in
[Manage stored credentials](credential-management.md#what-the-program-leaves-to-you).
A token with the `BioEnrollment` permission is not used up by enrollment, so one token covers the whole program.

## List enrolled fingerprints

Listing needs a token with the `BioEnrollment` permission, but no finger on the sensor. The fragment assumes the
program's imports, its `FingerprintBioEnrollment bio` helper with a valid token and a `CancellationToken`
named `cancellationToken`.

```csharp
IReadOnlyList<TemplateInfo> templates = await bio.EnumerateEnrollmentsAsync(cancellationToken);
foreach (TemplateInfo template in templates)
{
    Console.WriteLine($"{template.FriendlyName ?? "(no name)"}  {Convert.ToHexString(template.TemplateId.Span)}");
}
```

An empty list means no fingerprints are enrolled. To rename a fingerprint, call `SetFriendlyNameAsync` with its
`TemplateId` and the new name.

## Remove a fingerprint

Removing a fingerprint takes effect at once and cannot be undone; the person can enroll the finger again later. It
needs no finger on the sensor. The fragment makes the same assumptions as the one above, plus a `template` from the
list.

```csharp
await bio.RemoveEnrollmentAsync(template.TemplateId, cancellationToken);
```

After you remove the last fingerprint, use the PIN for FIDO2 user verification. On the Multi-protocol Edition,
[PIV keys with `MatchOnce` or `MatchAlways`](../piv/pin-and-touch-policies.md#pin-policies) need an enrolled
fingerprint. Enroll one before using those keys again.

## When it fails

| Situation | What your code sees | What to do |
| --- | --- | --- |
| The standard command is unavailable | `bioEnroll` is missing from `info.Options` | Check for the CTAP 2.1 pre-release command before ruling out enrollment. |
| No PIN is set | `clientPin` is `false` | Set a PIN first; see [PIN and user verification](pin-and-user-verification.md). |
| Wrong PIN, PIN locked or blocked | `CtapException` with `CtapStatus.PinInvalid`, `PinAuthBlocked` or `PinBlocked` | As described in [Retries and blocking](pin-and-user-verification.md#retries-and-blocking). |
| Nobody places a finger in time | `CtapException`, typically with `CtapStatus.UserActionTimeout` | Cancel the enrollment and offer to start again. |
| The YubiKey has no room for another fingerprint | `CtapException` with `CtapStatus.FpDatabaseFull`, or a sample status of `DatabaseFull` | Remove a fingerprint the person no longer needs. |
| The template ID to name or remove does not exist | `CtapException` with `CtapStatus.InvalidOption` | List the fingerprints again. |
| The token has expired | `CtapException` with `CtapStatus.PinAuthInvalid` | Get a new token. |

Cancellation or failure does not roll anything back. A fingerprint whose enrollment completed stays enrolled even if
naming it then fails; list the fingerprints to see where things stand.

## Related

- [YubiKey Bio Multi-protocol Edition](../../sdk-programming-guide/yubikey-bio-mpe.md): one PIN and one set of
  fingerprints for FIDO2 and PIV.
- [FidoTool](../../../../src/Ctap2/examples/FidoTool/README.md#fingerprints): `fingerprints list`, `add`, `delete`
  and `rename`.
- [Yubico.YubiKit.Ctap2 README](../../../../src/Ctap2/README.md): fingerprint enrollment at package level.
