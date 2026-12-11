# OpenPGP

The OpenPGP application turns a YubiKey into an OpenPGP card: a smart card that holds up to three private keys,
one each for signing, decryption and authentication, and performs operations with them without ever releasing
them. GnuPG and other OpenPGP software use it to keep a person's OpenPGP keys off the computer. The application
follows the OpenPGP Card specification (version 3.4), with a few Yubico extensions such as touch policies and
attestation. This page explains what the SDK does with it, what you need, and in which order to read the other
pages.

## When to use OpenPGP

Use the OpenPGP application when the keys serve OpenPGP: signed and encrypted mail, signed Git commits and
releases, or SSH authentication through GnuPG's agent. Your application uses the SDK to provision YubiKeys for
those tools (set the PINs, generate or import keys, set touch policies) or to perform card operations itself.

The SDK works at the card level. It signs a digest, deciphers a block or computes an ECDH secret, and returns the
raw result. It does not build OpenPGP packets, compute OpenPGP key fingerprints, or encrypt and decrypt OpenPGP
messages; for that, your application needs an OpenPGP library, with the YubiKey as the place its private-key
operations happen.

Two other applications overlap:

- For X.509 certificates, smart-card logon and PKCS#11, use [PIV](../piv/overview.md). PIV and OpenPGP have
  separate keys and separate PINs; changing one does not affect the other.
- For signing in to websites with passkeys, use FIDO2.

## What you need

- .NET 10 and the `Yubico.YubiKit.OpenPgp` package, which brings `Yubico.YubiKit.Core` with it:

  ```bash
  dotnet add package Yubico.YubiKit.OpenPgp --prerelease
  ```

  On Linux, also set up [PC/SC and reader support](../../../linux-setup.md#pcsc-for-smartcard-access).
- A YubiKey with firmware 5.0 or later and the OpenPGP application enabled. The SDK reaches it only through the
  YubiKey's smart card interface, over USB or an NFC reader.
- The credentials the operation needs: the User PIN to use a key, and the Admin PIN to change what the
  application holds. Both start at publicly known values; [PINs and Reset Code](pins-and-reset-code.md) explains
  them.

Some features need later firmware. For each, the SDK checks the version and throws `NotSupportedException` before
sending anything when the YubiKey is too old; the one exception is the list of supported algorithms, for which
older YubiKeys get a built-in list of RSA sizes:

| Feature | Firmware | Check with |
| --- | --- | --- |
| Elliptic-curve keys, certificates for each key, attestation, the list of supported algorithms | 5.2 | `OpenPgpSession.Features.Ec`, `Certificates`, `Attestation`, `AlgorithmInfo` |
| Cached touch policies, and touch policies for the attestation key | 5.2.1 | `OpenPgpSession.Features.CachedAndAttestationUif` |
| Clearing a verified User PIN | 5.6 | `OpenPgpSession.Features.Unverify` |

Pass a value from the table to `session.IsSupported` to check before calling. Which algorithms a particular
YubiKey accepts is reported by the YubiKey itself; [Keys](keys.md#choose-an-algorithm) shows how to ask.

## The OpenPGP session

Everything goes through an `OpenPgpSession`. `device.CreateOpenPgpSessionAsync` opens the smart card interface,
selects the application, reads its state and returns a session that owns the connection; dispose it with
`await using`. Finding a YubiKey, the one-connection rule and cancellation work the same way for every
application; see [Sessions and connections](../../sdk-programming-guide/sessions-and-connections.md).

GnuPG's smart-card daemon, `scdaemon`, keeps the YubiKey's smart card interface open while it runs. Your session
then fails to open with `ConnectionInUseException`. Ask the person to stop it, for example with
`gpgconf --kill scdaemon`, or see [Sharing the smart card with other
programs](../../sdk-programming-guide/sessions-and-connections.md#sharing-the-smart-card-with-other-programs).

One call to `GetApplicationRelatedDataAsync` gives you the card identity, PIN attempt counters and key status
without a PIN. This fragment assumes a discovered `IYubiKey device` and a cancellation token `ct`. See
[Generate a key](keys.md#the-complete-program) for discovery and session setup.

```csharp
using Yubico.YubiKit.OpenPgp;

await using var session = await device.CreateOpenPgpSessionAsync(cancellationToken: ct);
var data = await session.GetApplicationRelatedDataAsync(ct);

var version = data.Aid.Version;
Console.WriteLine($"OpenPGP {version.Major}.{version.Minor}, serial {data.Aid.Serial}");

var pins = data.Discretionary.PwStatus;
Console.WriteLine($"User PIN: {pins.AttemptsUser}; Reset Code: {pins.AttemptsReset}; " +
                  $"Admin PIN: {pins.AttemptsAdmin}");

foreach (var (slot, status) in data.Discretionary.KeyInformation)
    Console.WriteLine($"{slot}: {status}");
```

`Aid.Version` is the version of the OpenPGP Card specification, not the YubiKey's firmware; the session's
`FirmwareVersion` gives the firmware. To refresh just the counters or key status, call `GetPinStatusAsync` or
`ListKeyInformationAsync`, respectively.

## Reading order

1. [PINs and Reset Code](pins-and-reset-code.md): the User PIN, Admin PIN and Reset Code, attempt counters and
   recovery.
2. [KDF](kdf.md): hashing PINs on the computer, and why to set it up before anything else.
3. [Keys](keys.md): the key slots, generating and importing keys, and key metadata.
4. [Signing and decryption](signing-and-decryption.md): signing, deciphering, ECDH and authentication.
5. [Touch and signature policy](touch-and-signature-policy.md): when a key needs a touch or a fresh PIN.
6. [Certificates and attestation](certificates-and-attestation.md): storing certificates and proving that a key
   was generated on the YubiKey.
7. [Reset](reset.md): returning the application to its factory state.

## Related

- [OpenPGP package README](../../../../src/OpenPgp/README.md): task-level samples and constraints.
- [OpenPgpTool example](../../../../src/OpenPgp/examples/OpenPgpTool/README.md): a command-line tool for PINs,
  keys, certificates and reset.
- [Migrating from v1: OpenPGP](../../../migration/v1-to-v2.md#openpgp).
