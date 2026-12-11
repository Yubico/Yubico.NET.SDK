# PIV: Slots

Every PIV key lives in a slot, and every key operation in the SDK names one. The slot you choose decides the
key's default PIN policy, which certificate goes with the key, and where other smart-card software expects to
find a key for a given purpose. This matters as soon as you generate a key or store a certificate: put a key in a
slot that does not match its purpose and it still works with your application, but the cardholder's operating
system or mail client may ask for the PIN at the wrong moments or not use the key at all. This page lists the
slots, what each one is for, and how to find out what a YubiKey holds.

## The slots

Slots are known by a hexadecimal number, written without `0x`: "slot 9A" is the slot numbered `0x9A`. In the
SDK, the `Slot` enum names each slot, and its numeric value is the slot number, so
`((byte)Slot.Authentication).ToString("X2")` gives `9A`.

| `Slot` | Number | Name in the PIV standard | Typical use | Default PIN policy |
| --- | --- | --- | --- | --- |
| `Authentication` | 9A | PIV Authentication | Logging in to a computer or network; TLS client authentication | Once |
| `Signature` | 9C | Digital Signature | Signing documents, email and code | Always |
| `KeyManagement` | 9D | Key Management | Decrypting mail and files; key agreement | Once |
| `CardAuthentication` | 9E | Card Authentication | Showing that the card is present, for example at a door reader, without a PIN | Never |
| `Retired1` to `Retired20` | 82 to 95 | Retired Key Management | Earlier Key Management keys, kept so old messages can still be decrypted | Once |
| `Attestation` | F9 | (Yubico extension) | Signing attestation statements for keys generated on the YubiKey | |

The default PIN policy applies when you generate or import a key without choosing one; [PIN and touch
policies](pin-and-touch-policies.md) explains the policies and how to choose your own. Digital Signature asks for
the PIN before every signature because the standard requires it for that slot, and Card Authentication never asks
because a door reader has no keypad. On a YubiKey FIPS Series key with firmware 5.7.1 or later, slot 9E defaults
to Once instead, and the YubiKey refuses the Never policy in any slot.

The names are conventions, not restrictions. Any key in 9A, 9C, 9D, 9E or 82 to 95 can do whatever its algorithm
allows: an ECC P-256 key in slot 9C can still perform key agreement, and an RSA key in 9D can still sign. Follow
the conventions anyway, because the cardholder's other software relies on them: system login, for example,
usually uses the key in slot 9A.

Three other references hold credentials rather than keys: the management key (9B), the PIN (80) and the PUK (81).
They are not values of `Slot`. The session reaches them through its credential methods, such as
`AuthenticateAsync` and `VerifyPinAsync`; see [PIN, PUK and management key](pin-puk-management-key.md).

## The attestation slot

Slot F9 is the only slot that is not empty when a YubiKey leaves the factory. It holds a key and certificate that
Yubico installs, and the YubiKey uses that key to sign attestation statements: certificates that prove a key in
another slot was generated on this YubiKey. The key in F9 does not perform general-purpose signing. Resetting
PIV leaves it in place.

You can replace the attestation key and certificate, but the Yubico key cannot be put back afterwards, and the
YubiKey can then no longer prove to anyone who trusts Yubico that its keys were generated on a YubiKey.
[Attestation](attestation.md) explains when replacing it makes sense.

## Keys and certificates are stored separately

Each slot has a place for a private key and, separately, a data object for its certificate. The YubiKey does not
link the two. Generating, importing, moving or deleting a key leaves the certificate where it is, and storing or
deleting a certificate leaves the key where it is. After you replace a key, the old certificate stays in the slot
until you replace or delete it, and software that reads the certificate will offer a public key that no longer
matches the private key.

The certificate objects for each slot are listed in `DataObject`, for example `DataObject.Authentication` for
slot 9A and `DataObject.Retired1` for slot 82. You rarely need them directly: `StoreCertificateAsync` and
`GetCertificateAsync` take a `Slot`. All certificates share one storage area on the YubiKey, so a YubiKey cannot
hold a large certificate in every slot; [Certificates](certificates.md#how-large-a-certificate-can-be) gives the
limits.

## Finding out what a YubiKey holds

On firmware 5.3 and later, `GetSlotMetadataAsync` reports what a slot holds without needing a PIN or the
management key. It returns `null` for an empty slot, and otherwise a `SlotMetadata` with the key type, the PIN
and touch policies, whether the key was generated on the YubiKey or imported (`IsGenerated`), and the public key.
`GetCertificateAsync` returns the slot's certificate, or `null` when there is none. Neither result says anything
about the other, so check both.

This fragment lists the slots that hold a key or a certificate. It skips F9, which always holds the attestation
key. It assumes an open PIV session on firmware 5.3 or later, owned by its caller.

```csharp
using System.Security.Cryptography.X509Certificates;
using Yubico.YubiKit.Piv;

static async Task ListSlotsAsync(IPivSession session, CancellationToken cancellationToken)
{
    foreach (Slot slot in Enum.GetValues<Slot>())
    {
        if (slot == Slot.Attestation)
            continue;

        SlotMetadata? key = await session.GetSlotMetadataAsync(slot, cancellationToken);
        using X509Certificate2? certificate = await session.GetCertificateAsync(slot, cancellationToken);
        if (key is null && certificate is null)
            continue;

        Console.WriteLine($"{(byte)slot:X2}: key {key?.KeyType.ToString() ?? "none"}, " +
            $"certificate {certificate?.Subject ?? "none"}");
    }
}
```

On firmware before 5.3, the YubiKey cannot report what a slot holds. Your application must keep its own record of
each key's slot, algorithm and policies, and keep the public key that `GenerateKeyAsync` returns, because the
YubiKey does not hand it out again. A certificate in the slot is then the only on-device record of the public key.

## Related

- [Keys](keys.md): generating, importing, moving and deleting keys.
- [PIV package README](../../../../src/Piv/README.md): slot and certificate samples.
- [PivTool example](../../../../src/Piv/examples/PivTool/README.md): `slot-info` lists what each slot holds.
