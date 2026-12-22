# Security Domain: Keys

Every secure channel to a YubiKey starts from a key stored in its Security Domain. This matters to you before
you rely on a secure channel in production: a new YubiKey's SCP03 keys are published, so a channel set up with
them protects nothing until you replace them. It matters again whenever you add SCP11, rotate keys, or retire a
key your systems no longer trust. This page explains how keys are addressed, how SCP03 key sets behave, and how to
replace the factory keys, generate SCP11 keys and delete keys.

## Key references

The Security Domain addresses every key by a `KeyReference`, a pair of bytes:

- The **key identifier (KID)** says what the key is for. `ScpKid` names the protocol values:

  | KID | Key |
  | --- | --- |
  | `ScpKid.SCP03` (0x01) | The whole SCP03 key set, or its encryption key (ENC) when listing individual keys. |
  | `ScpKid.SCP03Mac` (0x02) | The SCP03 message authentication key (MAC). |
  | `ScpKid.SCP03Dek` (0x03) | The SCP03 data encryption key (DEK). |
  | `ScpKid.CaKloc` (0x10) | The public key of the certificate authority (CA) that issues your application's certificates for SCP11a and SCP11c; see [SCP11 certificates and trust](certificates.md). |
  | `ScpKid.SCP11a` (0x11) | An SCP11a key pair. |
  | `ScpKid.SCP11b` (0x13) | An SCP11b key pair. |
  | `ScpKid.SCP11c` (0x15) | An SCP11c key pair. |

- The **key version number (KVN)** tells several keys with the same KID apart. You choose it when you install a
  key, from 0x01 to 0xFE. 0xFF is reserved for the factory SCP03 key set, which `KeyReference.Default` names.

A session over a secure channel names the key it uses with the same reference, in `Scp03KeyParameters` or
`Scp11KeyParameters`. Keep a record of which references you installed on which YubiKey, by serial number. The
YubiKey reports which references exist but nothing about where the keys came from.

## Listing the installed keys

`ListKeyInformationAsync` returns one `SecurityDomainKeyInfo` per installed key, with its `KeyReference` and the
type and length components the YubiKey reports for it. It needs no secure channel, so it works on any YubiKey, and
`device.ListKeyInformationAsync()` does the same in one call. An SCP03 key set appears as three entries with the
same KVN, one for each of its keys. A YubiKey that still lists `KeyReference.Default` still has its factory SCP03
keys.

## SCP03 key sets

An SCP03 key set is three AES-128 keys: ENC and MAC, from which each session derives its encryption and MAC keys,
and DEK, which encrypts new keys while they are sent to the YubiKey. The YubiKey treats a set as one unit: you
install, replace or delete all three keys together.

- **Up to three sets.** The YubiKey holds at most three SCP03 key sets at a time, each under its own KVN.
- **The factory set.** A new YubiKey has one set, KVN 0xFF, whose three keys are the published bytes `40 41 42 …
  4F`. YubiKeys can also be ordered from Yubico with custom sets already installed. Installing your first set
  replaces the factory set; the two cannot exist side by side.
- **Adding or replacing.** `PutKeyAsync` takes the new set's reference and a `KeyReplacement`.
  `KeyReplacement.New` adds the set as a new version. `KeyReplacement.Of(existingKvn)` replaces the set with that
  version; the reference you pass names the version that takes its place, so reference KVN 0x03 with
  `KeyReplacement.Of(0x02)` replaces version 2 with version 3.
- **Overwritten keys are gone.** The YubiKey never returns a key. Before you install a set, store a copy wherever
  your systems will need it, and keep the old set until a session with the new one has succeeded.
- **Too many failed attempts.** After a run of failed authentication attempts with a key set, the YubiKey deletes
  that set. When the last set is deleted, the Security Domain installs the factory set again.

Installing an SCP03 set needs a session over a secure channel, because the new keys travel encrypted under the
channel's DEK. Without one, `PutKeyAsync` throws `InvalidOperationException` before sending anything. The YubiKey
answers with a check value for each new key, and the SDK compares them with the keys it sent; a mismatch also
throws `InvalidOperationException`.

## Sample: replace the factory SCP03 keys

This method replaces the factory key set of a new YubiKey with a random set of your own, then proves that the new
set works. It hands the new keys to a callback before it sends them; implement the callback with your key store,
so that it persists the 48 bytes (ENC, MAC and DEK, in that order) for this YubiKey and returns only when they are
stored. The method assumes a discovered `device` that still has its factory keys, and the default implicit usings.

```csharp
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Protocols.SmartCard.Scp;
using Yubico.YubiKit.Core.Sessions;
using Yubico.YubiKit.SecurityDomain;

static async Task ReplaceFactoryKeysAsync(
    IYubiKey device,
    byte newKvn,
    Func<byte, ReadOnlyMemory<byte>, CancellationToken, Task> storeKeysAsync,
    CancellationToken ct)
{
    byte[] material = RandomNumberGenerator.GetBytes(48);

    try
    {
        await storeKeysAsync(newKvn, material, ct);

        var reference = new KeyReference(ScpKid.SCP03, newKvn);
        using var replacement = new Scp03KeyParameters(
            reference,
            new StaticKeys(
                material.AsSpan(0, 16),
                material.AsSpan(16, 16),
                material.AsSpan(32, 16)));

        using (var factory = Scp03KeyParameters.Default)
        {
            await using var session = await device.CreateSecurityDomainSessionAsync(
                new SessionCreationOptions { ScpKeyParameters = factory }, ct);

            await session.PutKeyAsync(
                reference, replacement.Keys, KeyReplacement.New, ct);
        }

        await using var check = await device.CreateSecurityDomainSessionAsync(
            new SessionCreationOptions { ScpKeyParameters = replacement }, ct);

        var installed = await check.ListKeyInformationAsync(ct);
        if (installed.Any(key => key.KeyReference == KeyReference.Default))
            throw new InvalidOperationException("The factory key set is still installed.");
    }
    finally
    {
        CryptographicOperations.ZeroMemory(material);
    }
}
```

The replacement parameters own one copy of the three keys. Use `replacement.Keys` for installation and the
same parameters for verification. Dispose the verification session before disposing the parameters and clear
the original `material` buffer separately.

If the second session fails to open with `SecureChannelException`, keep the factory keys in your records until
you have read the key list and know which set is installed.

To rotate later, open the session with your current set instead of the factory one, and install the next set
with `KeyReplacement.Of(currentKvn)` to replace it, or with `KeyReplacement.New` to add it alongside and delete
the old one once the new one is proven.

## Generating an SCP11 key

For SCP11, the YubiKey holds an elliptic-curve P-256 key pair. `GenerateKeyAsync` creates one on the YubiKey and
returns the public key; the private key never leaves the device. `PutKeyAsync` with an `ECPrivateKey` imports one
instead. Both need firmware 5.7.2 or later and a session with authority over the Security Domain. YubiKeys with
firmware 5.7.2 and later already have an SCP11b key at KVN 0x01 with a certificate chain; generating at another
KVN leaves it in place.

This fragment generates an SCP11b key at KVN 0x02. It assumes an open `session` over SCP03 with your keys, a
`cancellationToken`, the `using` directives above, and `Yubico.YubiKit.Core.Cryptography` for `ECPublicKey`:

```csharp
var scp11bReference = new KeyReference(ScpKid.SCP11b, 0x02);
ECPublicKey yubiKeyPublicKey = await session.GenerateKeyAsync(
    scp11bReference, KeyReplacement.New, cancellationToken);
```

The public key arrived over a channel set up with your SCP03 keys, so you can trust it as this YubiKey's. Store
it with the YubiKey's serial number; later sessions pass it to `Scp11KeyParameters` to open an SCP11b channel, as
in [Secure channels](../../sdk-programming-guide/secure-channel.md#sample-trusting-a-yubikeys-scp11b-key). If
hosts that never saw the provisioning session must trust the key, issue a certificate for it and store the chain
on the YubiKey, as described in [SCP11 certificates and trust](certificates.md).

## Deleting keys

`DeleteKeyAsync` deletes every key that matches a reference used as a filter. A zero KID or a zero KVN matches
any value, so `new KeyReference(0, 0x02)` deletes every key with KVN 0x02, whatever its protocol. For the SCP03
KIDs 0x01, 0x02 and 0x03, the SDK uses only the KVN, because a key set is deleted as a whole; that filter also
matches any SCP11 or CA key that happens to have the same KVN. Give keys of different kinds different KVNs, list
the keys before you delete, and always pass a nonzero KVN. The SDK rejects a filter that would match everything
with `ArgumentException` before sending anything.

This fragment deletes the SCP03 set with KVN 0x02, under the same assumptions as the previous one:

```csharp
await session.DeleteKeyAsync(new KeyReference(ScpKid.SCP03, 0x02), cancellationToken: cancellationToken);
```

The YubiKey refuses to delete its last SCP03 key set unless you pass `deleteLastKey: true`. Deleting the last set
on purpose returns the Security Domain to its factory SCP03 keys, which is a reset, not a way to leave the YubiKey
without keys; see [Reset](reset.md).

Make key changes over SCP03 or SCP11a. SCP11b gives your application no authority, and SCP11c is not meant for
installing or deleting keys.

## What happens if…

- **…the session has no secure channel, or one without authority.** Reading works. A change is refused by the
  YubiKey and throws `ApduException`, except an SCP03 import, which throws `InvalidOperationException` before
  sending anything.
- **…the firmware is older than 5.7.2 and you generate an SCP11 key.** `GenerateKeyAsync` throws
  `NotSupportedException` before sending anything.
- **…the key is not P-256, or the reference is not an SCP11 KID for generation.** The call throws
  `ArgumentException` before sending anything.
- **…all three SCP03 key sets are in use and you add one with `KeyReplacement.New`.** The YubiKey refuses it and
  the call fails. Replace a set with `KeyReplacement.Of` instead, or delete one first.
- **…the call fails or is canceled after the YubiKey received it.** Cancellation does not undo a change the
  YubiKey has already made. Open a new session and list the keys to see what is installed.

## Related

- [Secure channels (SCP03 and SCP11)](../../sdk-programming-guide/secure-channel.md): using these keys to open
  sessions.
- [Yubico.YubiKit.SecurityDomain README](../../../../src/SecurityDomain/README.md#rotate-the-scp03-keys): key
  rotation and deletion rules in brief.
- [Migrating from v1: Security Domain](../../../migration/v1-to-v2.md#security-domain): replacing v1 `replaceKvn`
  arguments with `KeyReplacement`.
