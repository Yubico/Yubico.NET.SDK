# PIV

PIV (Personal Identity Verification) turns a YubiKey into a smart card. It holds private keys that never leave
the YubiKey, each in a numbered slot next to an X.509 certificate, and uses them to sign, decrypt and agree on
keys when the cardholder proves they are present. The US government standards FIPS 201 and NIST SP 800-73
define the application; the YubiKey adds a few extensions of its own, such as attestation, touch policies and
slot metadata. This page explains when PIV is the right application, what you need before the other pages make
sense, and in which order to read them.

## When to use PIV

Use PIV when your application works with X.509 certificates and asymmetric keys: smart-card logon, signing
documents or code, decrypting mail encrypted to a certificate, TLS client authentication, or any protocol that
expects a key held in a smart card. Because PIV is a published standard, operating systems and smart-card
middleware can use the keys on a YubiKey without your application, for example through PKCS#11 or the
operating system's own smart-card support. Your application uses the SDK when it provisions YubiKeys (generates
keys, stores certificates, sets credentials) or when it uses the keys itself.

Two other applications overlap with PIV:

- For keys used by GnuPG and other OpenPGP software, use the [OpenPGP application](../openpgp/overview.md). It
  has its own keys and credentials, separate from PIV.
- For signing in to websites and services with passkeys, use FIDO2. Its credentials are bound to a website and
  are not general-purpose keys.

## What you need

- .NET 10 and the `Yubico.YubiKit.Piv` package, which brings `Yubico.YubiKit.Core` with it:

  ```bash
  dotnet add package Yubico.YubiKit.Piv --prerelease
  ```

  On Linux, also set up [PC/SC and reader support](../../../linux-setup.md#pcsc-for-smartcard-access).
- A YubiKey with firmware 5.0 or later and the PIV application enabled. The SDK reaches PIV only through the
  YubiKey's smart card interface, over USB or an NFC reader.
- The credentials the operation needs: the PIN to use a private key, and the management key to change what the
  YubiKey holds. A new YubiKey has publicly known values for both; [PIN, PUK and management
  key](pin-puk-management-key.md) explains them and why you change them first.

Some features need later firmware. The SDK checks the firmware version before it sends a command and throws
`NotSupportedException` when the YubiKey is too old, so nothing is sent:

| Feature | Firmware | Check with |
| --- | --- | --- |
| PIN, PUK, management-key and slot metadata; reading a key's public key and policies at any time | 5.3 | `PivSession.Features.Metadata` |
| AES management keys | 5.4 (released YubiKeys from 5.4.2) | `PivSession.Features.AesKey` |
| Moving and deleting keys; Ed25519 and X25519 keys; RSA 3072 and 4096 keys | 5.7 | `PivSession.Features.MoveKey`, `Cv25519`, `Rsa3072Rsa4096` |

Pass a value from the table to `session.IsSupported` when you want to hide a feature in your interface instead of
catching the exception. A passing check means the firmware is new enough, not that the YubiKey will accept every
request; product variants such as FIPS YubiKeys can refuse some keys or policies.

## The PIV session

Everything in PIV goes through a `PivSession`. `device.CreatePivSessionAsync` opens the smart card interface,
selects PIV and returns a session that owns the connection; dispose it with `await using`. Keep one session open
for operations that belong together: the session forgets the authenticated management key when it closes, and a
later session cannot count on a PIN verified in an earlier one. Finding a YubiKey, the one-connection rule and
cancellation work the same way for every application; see [Sessions and
connections](../../sdk-programming-guide/sessions-and-connections.md).

This fragment opens a session and reports what the YubiKey holds in the PIV Authentication slot. It assumes a
discovered `device` and a `cancellationToken`.

```csharp
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Piv;

static async Task ShowPivStatusAsync(IYubiKey device, CancellationToken cancellationToken)
{
    await using PivSession session = await device.CreatePivSessionAsync(cancellationToken: cancellationToken);

    Console.WriteLine($"Firmware {session.FirmwareVersion}, management key {session.ManagementKeyType}");
    Console.WriteLine($"PIN attempts left: {await session.GetPinAttemptsAsync(cancellationToken)}");

    if (session.IsSupported(PivSession.Features.Metadata))
    {
        SlotMetadata? slot = await session.GetSlotMetadataAsync(Slot.Authentication, cancellationToken);
        Console.WriteLine(slot is { } key
            ? $"Slot 9A: {key.KeyType}, {(key.IsGenerated ? "generated" : "imported")}"
            : "Slot 9A: empty");
    }
}
```

None of these calls needs a PIN or the management key. The session never asks for a credential by itself:
operations that need one fail until your code has supplied it, as [Access control](access-control.md) explains.

## Reading order

1. [Slots](slots.md): where keys and certificates live, and what each slot is for.
2. [Access control](access-control.md): which operations need the PIN, the management key or a touch.
3. [PIN, PUK and management key](pin-puk-management-key.md): the three credentials, attempt counters and
   recovery.
4. [PIN-protected management key](pin-protected-management-key.md): administering a YubiKey with only the PIN.
5. [PIN and touch policies](pin-and-touch-policies.md): how each key decides when to ask for the PIN or a touch.
6. [Keys](keys.md): generating, importing, moving and deleting keys, and reading public keys.
7. [Signing](signing.md): signing with a PIV key and checking the signature on the computer.
8. [Decryption and key agreement](decryption-and-key-agreement.md): RSA decryption and ECDH.
9. [Certificates](certificates.md): certificate requests, storing certificates and size limits.
10. [Attestation](attestation.md): proving that a key was generated on a YubiKey.
11. [Data objects](data-objects.md): CHUID, CCC, Key History and your own data.
12. [Reset](reset.md): returning PIV to its factory state.

## Related

- [PIV package README](../../../../src/Piv/README.md): task-level samples and the full list of constraints.
- [PivTool example](../../../../src/Piv/examples/PivTool/README.md): an interactive tool for every task in this
  section.
- [Migrating from v1: PIV](../../../migration/v1-to-v2.md#piv): what changes for a v1 PIV application.
