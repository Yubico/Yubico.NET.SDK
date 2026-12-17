# OpenPGP: Touch and signature policies

Two settings decide how much the cardholder has to do for each OpenPGP operation. The touch policy of each key
decides whether someone must touch the YubiKey before the key is used. The signature PIN policy decides whether
one User PIN verification covers many signatures or only one. This matters when you provision YubiKeys: touch is
the only protection against malware that has learned the PIN, and some touch policies cannot be turned off again
without deleting the key.

## Touch policies

The OpenPGP card calls a touch policy a user interaction flag (UIF). Each key slot has its own, including the
attestation slot, whose policy applies when the YubiKey creates an attestation statement. `Uif` has five values:

| `Uif` | Touch required | Can be changed later |
| --- | --- | --- |
| `Off` | No | Yes. This is the factory setting. |
| `On` | For every operation | Yes |
| `Fixed` | For every operation | Only by deleting or replacing the key, or resetting the application |
| `Cached` | Unless the YubiKey was touched in the last 15 seconds | Yes |
| `CachedFixed` | Unless the YubiKey was touched in the last 15 seconds | Only by deleting or replacing the key, or resetting the application |

`IsFixed()` and `IsCached()` on a `Uif` value tell you which group it belongs to.

A fixed policy exists so that someone who learns the Admin PIN later cannot quietly turn touch off: they would have
to destroy the key to do it. For the attestation slot, a fixed policy goes further. The attestation key survives an
OpenPGP reset, so a fixed policy there can only be removed by replacing the attestation key, which loses Yubico's
key for good. Set a fixed policy on the attestation slot only if you are prepared to keep it forever.

`SetUifAsync(slot, uif)` sets a policy and needs the Admin PIN verified first. The cached policies, and any policy
for the attestation slot, need firmware 5.2.1 or later. `GetUifAsync(slot)` reads a policy without a PIN.

## How the session announces a touch

The YubiKey waits for the touch itself, usually with its light flashing, and gives the computer no signal. To tell
the person, pass an `IUserPresencePrompt` in `SessionCreationOptions.UserPresencePrompt` when you create the
session. Before signing, decrypting, authenticating or attesting, the session looks up the key's touch policy.
`SignDigestAsync` and `AuthenticateDigestAsync` follow the same policy as `SignAsync` and `AuthenticateAsync`.
The session calls the prompt with a basis that says how sure it is:

| Touch policy | `UserPresenceContext.Basis` |
| --- | --- |
| `On`, `Fixed` | `PolicyRequires`: show the message at once. |
| `Cached`, `CachedFixed` | `PolicyMayRequire`: the YubiKey does not report whether a recent touch still counts, so wait briefly and show the message only if the operation is still running. |
| The policy could not be read | `PolicyMayRequire` |
| `Off` | No call. |

When the operation ends, the session reports `Completed`, `Cancelled` or `Failed` to the prompt; a touch that never
came shows up as `Failed`. [Asking the user for PINs, keys and
touch](../../sdk-programming-guide/user-prompts.md#writing-a-touch-prompt) explains how to write the prompt.

## The signature PIN policy

The signature PIN policy applies to the Signature key only:

| `PinPolicy` | Effect |
| --- | --- |
| `Always` | Each signature uses up the User PIN verification. Verify again before the next signature. |
| `Once` | One verification covers every signature for as long as the application stays selected. |

`PwStatus.SignaturePinPolicy`, from `GetPinStatusAsync`, reports the current policy without a PIN.
`SetSignaturePinPolicyAsync` changes it and needs the Admin PIN verified first. The Decryption and Authentication
keys have no such policy; one verification in the other mode covers them until the application is deselected.

`Always` makes each signature a deliberate act, which suits a key that signs contracts or releases. `Once` suits a
key that signs many commits in a row. Either way, a touch policy is the stronger guard against signatures the
cardholder did not intend.

## Setting both

This fragment sets the Signature key to require a touch for every signature and the PIN before each one, then
reads both back. It assumes an open OpenPGP session on firmware 5.2 or later, owned by its caller, and the Admin
PIN in a buffer the caller clears.

```csharp
using Yubico.YubiKit.OpenPgp;

static async Task RequireTouchAndPinForSigningAsync(
    IOpenPgpSession session, ReadOnlyMemory<byte> adminPin, CancellationToken cancellationToken)
{
    await session.VerifyAdminAsync(adminPin, cancellationToken);
    await session.SetUifAsync(KeyRef.Sig, Uif.On, cancellationToken);
    await session.SetSignaturePinPolicyAsync(PinPolicy.Always, cancellationToken);

    Uif touch = await session.GetUifAsync(KeyRef.Sig, cancellationToken);
    PwStatus status = await session.GetPinStatusAsync(cancellationToken);
    Console.WriteLine($"Signature key: touch {touch}, PIN {status.SignaturePinPolicy}");
}
```

## Related

- [Signing and decryption](signing-and-decryption.md): the operations these policies govern.
- [PINs and Reset Code](pins-and-reset-code.md#the-user-pin-and-its-two-modes): the two User PIN modes.
- [OpenPGP package README](../../../../src/OpenPgp/README.md#configure-touch-and-signature-policy).
- [OpenPgpTool example](../../../../src/OpenPgp/examples/OpenPgpTool/README.md): `keys set-touch`.
