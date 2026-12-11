# OpenPGP: KDF

Without a KDF, the computer sends each OpenPGP PIN to the YubiKey exactly as typed, and the YubiKey compares it
with the PIN it stores. With a key derivation function (KDF) set up, the computer first turns the PIN into a salted,
iterated hash, and the YubiKey stores and compares only hashes; the PIN itself never crosses the USB or NFC
interface. This matters before you provision a YubiKey, because setting up the KDF puts the PINs back to their
initial values and removes the Reset Code. Set it up first, on an empty OpenPGP application, then set the PINs and
create the keys. This page explains what the KDF changes and how to set it up in that order.

## What changes with a KDF

The KDF the OpenPGP card uses is the iterated and salted S2K function from the OpenPGP standard, with SHA-256 or
SHA-512. Its configuration lives on the YubiKey in a data object that anyone can read: the hash algorithm, an
iteration count (the total number of bytes fed to the hash) and a separate random salt for each of the User PIN,
the Reset Code and the Admin PIN.

The SDK does the hashing. Before every method that sends a credential, the session reads the configuration from
the YubiKey and, if a KDF is set up, hashes the credential with the right salt. Your code passes the PIN as typed,
with or without a KDF. If the session cannot read the configuration, the method fails rather than send the PIN
unhashed.

Every other program that uses the YubiKey's OpenPGP application must do the same hashing, or its PINs will be
rejected. GnuPG supports the KDF; check any other OpenPGP software your cardholders use before you set one up.

Not every YubiKey offers a KDF. Check `ExtendedCapabilityFlags.Kdf` in the application data, as the fragment below
does; `SetKdfAsync` throws `NotSupportedException` when the flag is missing.

## Why the KDF comes first

When a KDF is written, the YubiKey sets the User PIN and Admin PIN back to their initial values, `123456` and
`12345678`, and removes the Reset Code. The new configuration tells the YubiKey what those initial values hash to.
Whatever PINs the cardholder had are gone.

That gives the order for provisioning a YubiKey:

1. Set up the KDF, on an OpenPGP application with no keys, using the current Admin PIN.
2. In a new session, check that the default PINs work under the new KDF.
3. Change the User PIN and Admin PIN, and set a Reset Code if you use one.
4. Generate or import the keys.

Done the other way round, every key on the YubiKey is protected only by the public default PINs from the moment
the KDF is written until someone changes them. The YubiKey can also refuse a KDF change, depending on its state;
`SetKdfAsync` then throws `ApduException`. Inspect the YubiKey rather than retrying, and if you must start over,
reset the OpenPGP application and provision it in the order above.

Changing the parameters of a KDF that is already set up, or turning it off with `KdfNone`, is the same kind of
change. Plan it the same way, and verify the PINs in a new session afterwards.

## Setting up the KDF

`KdfIterSaltedS2k` describes the configuration. Besides the hash algorithm, the iteration count and the three
salts, it carries `InitialHashUser` and `InitialHashAdmin`: the default PINs hashed under the new configuration,
which the YubiKey installs as the new PINs. Compute them with `Process` on a configuration that has the same
algorithm, count and salts. The configuration object holds the salts and hashes in arrays it owns; dispose it when
you are done.

This fragment sets up a SHA-256 KDF with random 8-byte salts. It assumes an open OpenPGP session on a YubiKey with
no keys in the OpenPGP application, owned by its caller, and the current Admin PIN in a buffer the caller clears.

```csharp
using System.Security.Cryptography;
using Yubico.YubiKit.OpenPgp;

static async Task SetUpKdfAsync(IOpenPgpSession session, ReadOnlyMemory<byte> adminPin, CancellationToken cancellationToken)
{
    ApplicationRelatedData data = await session.GetApplicationRelatedDataAsync(cancellationToken);
    if (!data.Discretionary.ExtendedCapabilities.Flags.HasFlag(ExtendedCapabilityFlags.Kdf))
        throw new NotSupportedException("This YubiKey does not offer a KDF for OpenPGP PINs.");

    byte[] saltUser = RandomNumberGenerator.GetBytes(8);
    byte[] saltReset = RandomNumberGenerator.GetBytes(8);
    byte[] saltAdmin = RandomNumberGenerator.GetBytes(8);
    using var parameters = new KdfIterSaltedS2k
    {
        HashAlgorithm = KdfHashAlgorithm.Sha256, IterationCount = 100_000,
        SaltUser = saltUser, SaltReset = saltReset, SaltAdmin = saltAdmin
    };
    byte[] initialUser = parameters.Process(Pw.User, "123456"u8);
    byte[] initialAdmin = parameters.Process(Pw.Admin, "12345678"u8);
    try
    {
        using var kdf = new KdfIterSaltedS2k
        {
            HashAlgorithm = KdfHashAlgorithm.Sha256, IterationCount = 100_000,
            SaltUser = saltUser, SaltReset = saltReset, SaltAdmin = saltAdmin,
            InitialHashUser = initialUser, InitialHashAdmin = initialAdmin
        };
        await session.VerifyAdminAsync(adminPin, cancellationToken);
        await session.SetKdfAsync(kdf, cancellationToken);
    }
    finally
    {
        CryptographicOperations.ZeroMemory(initialUser);
        CryptographicOperations.ZeroMemory(initialAdmin);
    }
}
```

`VerifyAdminAsync` runs before `SetKdfAsync`, so it still sends the Admin PIN under the old configuration. Once
the call returns, dispose the session and open a new one: `GetKdfAsync` there should report the configuration you
wrote, and `VerifyAdminAsync` and `VerifyPinAsync` with the default PINs should succeed. Only then change the PINs.
The [OpenPGP package README](../../../../src/OpenPgp/README.md#configure-kdf-before-provisioning-keys) has a method
that performs those checks too.

## Related

- [PINs and Reset Code](pins-and-reset-code.md): the credentials the KDF hashes.
- [Reset](reset.md): starting over when a KDF change goes wrong.
- [OpenPGP package README](../../../../src/OpenPgp/README.md#configure-kdf-before-provisioning-keys).
