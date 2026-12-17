# PIV: Data objects

Besides keys and certificates, the PIV application stores data objects: small records, each identified by a
number, that describe the card and its cardholder. Some are defined by the PIV standard, some by Yubico, and the
rest are free for your own use. This matters to you in three situations: when smart-card software expects to find
standard objects such as the CHUID on the YubiKey, when you want to record what you provisioned so you can manage
the YubiKey later, and when you store data of your own and must not overwrite an object the YubiKey or another
program relies on.

## The defined objects

`DataObject` names the objects the SDK knows. The certificate objects for each slot are covered in
[Certificates](certificates.md); the others are:

| `DataObject` | Number | Holds | PIN needed to read |
| --- | --- | --- | --- |
| `Chuid` | `5FC102` | Card Holder Unique Identifier (CHUID): a GUID that identifies the card | No |
| `Capability` | `5FC107` | Card Capability Container (CCC): a card identifier and version information | No |
| `KeyHistory` | `5FC10C` | How many retired Key Management keys exist, and where their certificates are | No |
| `SecurityObject` | `5FC106` | A signature over other objects, issued by a card management system | No |
| `Fingerprints` | `5FC103` | Cardholder fingerprint templates | Yes |
| `FacialImage` | `5FC108` | Cardholder photograph | Yes |
| `PrintedInformation` | `5FC109` | PRINTED. On a YubiKey, holds the PIN-protected management key | Yes |
| `Discovery` | `7E` | The PIV application identifier and PIN usage policy, set by the YubiKey | No |
| `AdminData` | `5FFF00` | ADMIN DATA (Yubico): the PIN-only mode record | No |
| `Attestation` | `5FFF01` | The attestation certificate for slot F9 (Yubico) | No |

Writing any object needs the management key. A YubiKey leaves the factory with the Discovery object and the
attestation certificate; the other objects exist only once someone writes them.

Two objects belong to the YubiKey's own features. PRINTED and ADMIN DATA hold the [PIN-protected management
key](pin-protected-management-key.md) and its mode record. Use `EnablePinProtectedModeAsync` and
`DisablePinOnlyModeAsync` to manage them. Writing them directly can leave you dependent on the backup
management key. Yubico's smart card minidriver keeps its own data in objects `5FFF10` to `5FFF15`; leave those
alone too.

## The YubiKey checks the wrapper, not the content

Every object is stored inside an outer `53` TLV wrapper; [TLV](../../support/tlv.md) explains the encoding. The
YubiKey checks that wrapper and the object's size, but not what is inside it, so it accepts any bytes under any
defined number. The SDK reads and writes the content for you in two ways:

- **Typed objects.** `GetCardholderUniqueIdAsync`, `GetCardCapabilityContainerAsync`, `GetKeyHistoryAsync` and
  `GetAdminDataAsync` read the SDK's own layout of each object. Their matching setters write that layout. The readers
  return `CardholderUniqueId.Empty` and the like when the object does not exist; check `IsEmpty`. When the object
  exists but was written in a different layout, for example by another tool, they throw `ApduException`.
- **Raw objects.** `GetObjectAsync` and `PutObjectAsync` work with the content as bytes, for any number.

## The typed objects

**CHUID.** `CardholderUniqueId.CreateWithRandomGuid()` creates a CHUID with a random 16-byte GUID, or
`CardholderUniqueId.Create(guid)` with one you supply. The SDK's layout fixes the other fields: a fixed FASC-N,
an expiration date of 1 January 2030, and an empty signature. If the smart-card software your cardholders use
expects a CHUID, write a fresh one when you provision each YubiKey, so that no two YubiKeys share a GUID. Other
tools may write other CHUID layouts; read those with `GetObjectAsync`.

**CCC.** `CardCapabilityContainer.CreateWithRandomCardId()` creates a Card Capability Container with a random
card identifier; the SDK fixes the version fields.

**Key History.** `KeyHistory.Create(onCardCertificates, offCardCertificates, offCardCertificateUrl)` records how
many retired Key Management keys have their certificates on the YubiKey and how many elsewhere, and the URL where
the others can be found. The SDK enforces the standard's rules: at most 20 keys in total, a URL whenever any
certificate is off the card, no URL when both counts are zero, and a URL in the standard's format (an `http` URL
with a DNS name, ending in the hexadecimal SHA-256 hash of the certificate file). The YubiKey does not compare the
counts with what the retired slots actually hold; keeping them true is your job.

**ADMIN DATA.** `AdminData` exposes the PIN-only mode record: `IsPinProtected`, `IsPukBlocked`, the legacy
`Salt` and `PinLastUpdated`. Read it if you need to; to change it, use the PIN-only methods.

This fragment gives a newly provisioned YubiKey a fresh CHUID and CCC. It assumes an open PIV session whose
management key is authenticated, owned by its caller.

```csharp
using Yubico.YubiKit.Piv;
using Yubico.YubiKit.Piv.DataObjects;

static async Task WriteCardIdentifiersAsync(IPivSession session, CancellationToken cancellationToken)
{
    CardholderUniqueId chuid = CardholderUniqueId.CreateWithRandomGuid();
    await session.SetCardholderUniqueIdAsync(chuid, cancellationToken);
    await session.SetCardCapabilityContainerAsync(CardCapabilityContainer.CreateWithRandomCardId(), cancellationToken);

    Console.WriteLine($"CHUID GUID: {Convert.ToHexString(chuid.GuidValue.Span)}");
}
```

## Reading and writing raw objects

`GetObjectAsync(objectId)` returns the content of an object without the `53` wrapper, or an empty buffer when the
object does not exist. The buffer is a new copy that belongs to you; clear it if the object holds anything
sensitive. `PutObjectAsync(objectId, data)` wraps your bytes and writes them, and `PutObjectAsync(objectId, null)`
deletes the object. Object numbers range from 0 to `0xFFFFFF`; use the `DataObject` constants for the defined
objects, because a wrong number is not caught.

To keep data of your own on the YubiKey, use a number in one of the ranges no standard or Yubico feature uses:
`5F0000` to `5FC100`, `5FC124` to `5FFEFF`, `5FFF02` to `5FFF0F`, and `5FFF16` to `5FFFFF`. Each object can hold
roughly 3,000 bytes, and all objects and certificates share about 51,000 bytes. Anyone holding the YubiKey can read
these objects without a PIN, so store nothing secret in them.

## Keeping track of a provisioned YubiKey

When you manage many YubiKeys, keep your own record of each one, keyed by its serial number from
`GetSerialNumberAsync`. The YubiKey can tell you a lot about itself, but not everything you will want later:

| What you want to know | Where it comes from |
| --- | --- |
| Which slots hold a key, of which type, and with which policies | `GetSlotMetadataAsync` (firmware 5.3 and later); your own record on older firmware |
| Whether a key was generated on the YubiKey | `SlotMetadata.IsGenerated`, or an [attestation](attestation.md) |
| Which certificate goes with each key | `GetCertificateAsync`; compare its public key with the slot's |
| Whether the credentials are still the factory values | `IsDefault` in `GetPinMetadataAsync`, `GetPukMetadataAsync` and `GetManagementKeyMetadataAsync` |
| Retired keys and their certificates | `GetKeyHistoryAsync`, if your provisioning keeps it current |
| The management key | Only your own records; the YubiKey never reveals it, except through PIN-protected mode |

[Slots](slots.md#finding-out-what-a-yubikey-holds) lists the slots in code.

## Related

- [PIN-protected management key](pin-protected-management-key.md): what PRINTED and ADMIN DATA hold.
- [TLV](../../support/tlv.md): the encoding inside every object.
- [PIV package README](../../../../src/Piv/README.md#read-provisioning-objects-and-attest-keys).
