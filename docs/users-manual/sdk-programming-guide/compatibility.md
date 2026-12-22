# Maintaining compatibility across firmware versions

Your application will meet YubiKeys of many ages. A YubiKey's firmware cannot be updated, so a key bought years
ago keeps the features it was made with, and a key bought next year may report things this version of the SDK has
never seen. This matters to you as soon as you use a feature that not every YubiKey has, or show anything the
YubiKey reports about itself. This page explains how the SDK decides whether an operation is available, how you can
check before offering it, where the firmware version comes from, and what the SDK does with data it does not
recognize.

## What decides whether an operation works

The SDK supports YubiKeys with firmware 5.0 or later. Within that range, whether an operation works depends on
several things, and the firmware version is only the first:

| Question | Where the answer comes from |
| --- | --- |
| Is the firmware new enough? | The session's feature checks, described below. |
| Does this model have the application at all? | `DeviceInfo.UsbSupported` and `NfcSupported`. A Security Key, for example, has no PIV. |
| Is the application turned on? | `DeviceInfo.UsbEnabled` and `NfcEnabled`. Applications can be disabled per interface with the Management application. |
| Is the configuration locked, or NFC restricted? | `DeviceInfo.IsLocked` and `IsNfcRestricted`. |
| Is the operation allowed right now? | The application: a verified PIN, an authenticated management key, an unlocked OATH application, a touch. |
| Does this YubiKey accept the specific input? | Only the YubiKey: a key type, a PIN that passes [PIN complexity](pin-complexity.md), a slot that is not empty. |

Some examples of features and the firmware they need, as the SDK checks them:

| Feature | Gate | Minimum firmware |
| --- | --- | --- |
| PIV metadata for PINs, keys and slots | `PivSession.Features.Metadata` | 5.3.0 |
| PIV moving and deleting keys | `PivSession.Features.MoveKey` | 5.7.0 |
| PIV Curve25519 keys | `PivSession.Features.Cv25519` | 5.7.0 |
| PIV RSA 3072 and 4096 keys | `PivSession.Features.Rsa3072Rsa4096` | 5.7.0 |
| OATH renaming credentials | `OathSession.Features.RenameCredential` | 5.3.1 |
| OATH over a secure channel | `OathSession.Features.Scp03` | 5.6.3 |
| FIDO2 credential management | `Ctap2Session.Features.CredentialManagement` | 5.2.0 |
| Device-wide reset (YubiKey Bio Multi-protocol Edition) | `ManagementSession.Features.DeviceReset` | 5.6.0 |
| SCP11 secure channels | `SecurityDomainSession.Features.Scp11` | 5.7.2 |

Each application session lists all of its gates as properties of a nested `Features` class, such as
`PivSession.Features` or `OathSession.Features`. Each is a `Feature` with a `Name` and a minimum `Version`.

## How the SDK checks, and how you can

When an operation enforces a minimum firmware version, the SDK throws `NotSupportedException` before sending
the command if the version is too old. For CTAP2, the version thresholds are a guide. Check the versions,
options and extensions the authenticator reports through `GetInfoAsync` before offering a feature.

Check first when you want to adapt what you offer: hide a menu item, disable a button, or explain why an option is
missing. `IsSupported` on any session answers from the firmware alone, without contacting the YubiKey. This fragment
builds a menu for an open PIV session that its caller owns:

```csharp
using Yubico.YubiKit.Piv;

static List<string> AvailablePivActions(IPivSession session)
{
    var actions = new List<string> { "Generate a key", "Import a key" };

    // Firmware checks only: they decide what to offer, not whether the operation will succeed.
    if (session.IsSupported(PivSession.Features.MoveKey))
    {
        actions.Add("Move or delete a key");
    }

    if (session.IsSupported(PivSession.Features.Metadata))
    {
        actions.Add("Show slot details");
    }

    return actions;
}
```

A `true` answer means the version check did not rule out the feature. If the session has no version information
and reports `0.0.0`, the check also returns `true` and lets the YubiKey decide. Handle failures when you call
the operation, even if you checked first.

## Where the firmware version comes from

A session reads the firmware version when it is created and reports it in `FirmwareVersion`. Before you open a
session, `device.CachedDeviceInfo?.FirmwareVersion` gives the version discovery read, or `null` when it read none.

`FirmwareVersion` has `Major`, `Minor` and `Patch`, comparison operators, and `IsAtLeast`:

```csharp
bool hasNewPivAlgorithms = device.CachedDeviceInfo?.FirmwareVersion.IsAtLeast(5, 7, 0) == true;
```

Prefer `IsSupported` with the SDK's gates where one exists, so your check and the SDK's agree.

**Overriding the version.** `FirmwareVersionOverride` in `SessionCreationOptions` makes a session assume a version
for its feature checks instead of the one it reads. Use it for testing, or when you know better than the session.
The Security Domain application cannot report its own version, so a Security Domain session takes it from the
device information discovery read; when there is none, it assumes nothing about features and lets the YubiKey
decide. An override changes only what the SDK attempts. It never makes a YubiKey support a feature, and setting it
higher than the real version just moves the failure from the SDK's check to the YubiKey.

## Data the SDK does not recognize

Newer firmware can report values that did not exist when this version of the SDK was written: a new key algorithm,
a new form factor, a new field in a response. The SDK preserves that data and passes it on, rather than rejecting
the whole response:

| Where | What you get for something new |
| --- | --- |
| PIV `SlotMetadata` and `ManagementKeyMetadata` | `KeyType` is `null`, `RawAlgorithmId` holds the algorithm byte the YubiKey reported, and `RawData` holds the complete response, including fields the SDK does not model. A `null` `KeyType` means an algorithm the SDK does not know, not an empty slot. |
| `DeviceInfo` | `FormFactor` keeps values that have no name in the enumeration, and `RawFormFactor` holds the complete byte, including flags the SDK does not model. Device-information fields the SDK does not know are skipped, and the rest of the response is still read. |
| CTAP2 `AuthenticatorInfo` | `RawData` holds the complete response, including fields the SDK does not model. |
| CTAP2 attestation | A format the SDK does not know arrives as `UnknownAttestationStatement`, with its encoded form in `RawCbor`. |
| OpenPGP `ApplicationRelatedData` | `Raw` holds the complete data, including objects the SDK does not model. |

Write your code to expect this:

- **Keep a default branch** in every `switch` over an SDK enumeration or set of constants, such as `FormFactor`,
  `CredentialKind` or `UserPresenceOperations`, and treat an unknown value as "something newer", not as an error.
- **Do not read `null` as "absent" without checking what it means.** PIV `GetSlotMetadataAsync` returns `null`
  for an empty slot; metadata whose `KeyType` is `null` describes a key the SDK cannot name.
- **Keep the raw bytes if you need to store or forward the data**, rather than the typed view, which can lose
  what the SDK did not recognize.

## The SDK's own versions

Rebuild and test your application against each new SDK version, and read the release notes for changes that
affect you.

## Related

- [Finding and watching YubiKeys](finding-yubikeys.md): `CachedDeviceInfo` and when it is current.
- [Sessions and connections](sessions-and-connections.md): `FirmwareVersionOverride` and the other session options.
- [Core README: open an application session](../../../src/Core/README.md#open-an-application-session).
