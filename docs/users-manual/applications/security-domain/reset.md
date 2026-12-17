# Security Domain: Reset

Use a Security Domain reset when your secure-channel keys are lost or no longer trusted, or before you provision
a YubiKey that someone else has used. This page shows how to request a reset and check which keys are installed
afterward. A successful return alone does not tell you whether the YubiKey is back in its factory state.

## Before you start

You need:

- The `Yubico.YubiKit.SecurityDomain` package and a YubiKey with firmware 5.3 or later, reached through its smart
  card interface over USB or NFC. See [Security Domain](overview.md#what-you-need).
- Nothing secret. A reset needs no key, PIN or secure channel.
- A plan to provision replacement keys. Systems that rely on a key you remove can no longer open a secure
  channel with it.

## What the reset does

The Security Domain has no reset command. Instead, a YubiKey deletes a key after a run of failed authentication
attempts, and when the last SCP03 key set is gone it restores the factory state. `ResetAsync` uses that: it lists
the installed keys and, for each one, sends deliberately failing authentication attempts until the YubiKey reports
the key blocked, up to 65 attempts per key. This takes noticeably longer than other operations.

If the YubiKey reports no keys to process, `ResetAsync` returns without changing the session or its channel.
Otherwise, check the result against the expected factory state:

- **Erased:** every SCP03 key set you installed, every SCP11 key, every CA public key, and the certificates, CA
  identifiers and allowlists stored with them.
- **Restored:** the factory SCP03 key set, KVN 0xFF, with its published keys. On firmware 5.7.2 and later, the
  Security Domain also has an SCP11b key at KVN 0x01 with a certificate chain. Treat that key as new: read and
  check its chain again rather than reusing a public key you stored before the reset.
- **Untouched:** every other application. PIV keys, FIDO2 credentials, OATH accounts and the rest stay as they
  are, and so does the Management configuration.

Because a reset needs no secret, anyone who holds the YubiKey can run it. Custom keys protect the secure channel;
they do not stop someone from wiping the Security Domain. If your systems depend on a YubiKey's custom keys, treat
a YubiKey that lists `KeyReference.Default` again as unprovisioned.

After processing the keys, the session reselects the Security Domain and opens a new SCP03 channel with the
factory keys. That proves only that the YubiKey accepted those keys. Before provisioning replacements, list the
keys and check that the expected factory keys are present and your custom keys are gone.

## Sample: reset the Security Domain

This method asks the person to confirm by typing `RESET`, resets the Security Domain, and prints the keys that are
installed afterwards. It assumes a discovered `device` and the default implicit usings; replace the console
confirmation with your own user interface.

```csharp
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.SecurityDomain;

static async Task ResetSecurityDomainAsync(IYubiKey device, CancellationToken cancellationToken)
{
    Console.WriteLine("A reset can permanently delete your secure-channel keys and certificates.");
    Console.WriteLine("Type RESET to continue:");
    if (Console.ReadLine() != "RESET")
    {
        return;
    }

    // No secure channel is needed to reset.
    await using SecurityDomainSession session = await device.CreateSecurityDomainSessionAsync(
        cancellationToken: cancellationToken);
    await session.ResetAsync(cancellationToken);

    // Check the inventory even if the YubiKey reported no keys to reset.
    foreach (var key in await session.ListKeyInformationAsync(cancellationToken))
    {
        Console.WriteLine($"KID 0x{key.KeyReference.Kid:X2}, KVN 0x{key.KeyReference.Kvn:X2}");
    }
}
```

## When it fails

| Situation | What your code sees | What to do |
| --- | --- | --- |
| Another program holds the smart card, or your program has another session on the YubiKey | `CreateSecurityDomainSessionAsync` throws `ConnectionInUseException`. | Close the other program or session and try again. |
| The YubiKey lists no keys to process | `ResetAsync` returns without resetting, and the session is unchanged. | Check the inventory before assuming the factory keys are available. |
| A key did not reach the blocked state | `ResetAsync` throws `AggregateException` after trying every other key. Each inner exception names a key that was not blocked. | The session has ended. Open a new one, list the keys, and run the reset again if keys you installed remain. |
| The reset completed, but the new channel with the factory keys could not be set up | `ResetAsync` throws `SecureChannelException`, and the session has ended. | Open a new session and list the keys before deciding what to do next. |
| You cancel during the reset | `OperationCanceledException`. Once the attempts have started, the session has ended, and keys processed before the cancellation stay blocked or deleted. | Open a new session, list the keys, and run the reset again to finish. |

A failed or cancelled reset cannot be rolled back, and it can leave some keys deleted and others in place. In
every case, the way forward is a new session, a fresh key listing, and if needed another reset.

## Related

- [Keys](keys.md): installing new keys once the reset has finished.
- [Reset a YubiKey](../management/reset.md): the resets of the other applications.
- [Yubico.YubiKit.SecurityDomain README](../../../../src/SecurityDomain/README.md#factory-reset): the reset
  contract in brief.
