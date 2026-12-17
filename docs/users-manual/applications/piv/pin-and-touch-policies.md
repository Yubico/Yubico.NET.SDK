# PIV: PIN and touch policies

Each PIV key carries two policies that decide what the YubiKey demands before it uses the key: a PIN policy
(whether and how often to verify a PIN or fingerprint) and a touch policy (whether someone must touch the YubiKey). You
choose both when you generate or import the key, and they cannot be changed afterwards. This matters before you
generate the first key: a policy that asks too rarely weakens the key, one that asks too often makes your
application tiresome to use, and correcting either means replacing the key and its certificate.

## PIN policies

| `PinPolicy` | What the YubiKey requires before using the key |
| --- | --- |
| `Never` | Nothing. Anyone holding the YubiKey can use the key. |
| `Once` | A verified PIN. Check [`IsPinVerifiedAsync`](access-control.md#how-long-a-verified-pin-lasts) before asking again. Verification lasts until PIV is deselected. |
| `Always` | A PIN verified immediately before each use. Each operation uses up the verification. |
| `MatchOnce` | A verified fingerprint. The YubiKey reuses the match while it remains valid. |
| `MatchAlways` | A fingerprint verified immediately before each use. |
| `Default` | Not a policy of its own: the YubiKey applies the slot's default. |

The slot defaults are `Always` for Digital Signature (9C), `Never` for Card Authentication (9E) and `Once` for
every other slot. On a YubiKey FIPS Series key with firmware 5.7.1 or later, 9E defaults to `Once` and the
YubiKey refuses `Never` in every slot.

`Never` removes the PIN's protection entirely: whoever holds the YubiKey can sign or decrypt with the key. Use it
only where nobody can enter a PIN and the key protects little, such as the Card Authentication key read by a door.

`MatchOnce` and `MatchAlways` need a YubiKey Bio Multi-protocol Edition with firmware 5.7 or later. Before it
generates or imports a key with either policy, the SDK checks for biometric support and throws
`NotSupportedException` if the YubiKey lacks it. The check can pass even when no fingerprints are enrolled.
[Enroll a fingerprint](../fido2/bio-enrollment.md) before using the key. If you want the person to enter a PIN
instead, choose `Once` or `Always` when you create the key.

## Touch policies

| `TouchPolicy` | What the YubiKey requires before using the key |
| --- | --- |
| `Never` | No touch. |
| `Always` | A touch for every operation. |
| `Cached` | A touch, unless the YubiKey was touched in the last 15 seconds. |
| `Default` | The YubiKey's default, which is `Never`. |

A touch proves that someone is physically at the YubiKey. Malware on the computer can learn the PIN and replay it,
but it cannot press the YubiKey. Require touch for keys whose misuse would hurt, and expect the cardholder to touch
the YubiKey once per operation. Touch is not part of the PIV standard, so smart-card middleware does not know to
tell the person to touch; when another program uses a key with a touch policy, the YubiKey waits, usually
with its light flashing.

When your application uses such a key, tell the person yourself. Pass an `IUserPresencePrompt` in
`SessionCreationOptions` when you create the session; before each private-key operation, the session reads the
slot's touch policy and calls the prompt with a `Basis` that says how sure it is:

| Touch policy | `UserPresenceContext.Basis` |
| --- | --- |
| `Always` | `PolicyRequires`: show the message at once. |
| `Cached` | `PolicyMayRequire`: the YubiKey does not report whether a recent touch is still cached, so wait briefly and show the message only if the operation is still running. |
| Policy cannot be read (firmware before 5.3) | `PolicyMayRequire` |
| `Never` | No call. |

[Asking the user for PINs, keys and touch](../../sdk-programming-guide/user-prompts.md#writing-a-touch-prompt)
shows a prompt that handles both cases.

## Setting and reading the policies

Pass the policies in a `KeyCreationOptions` to `GenerateKeyAsync` or `PutKeyAsync`; leave either one out to
get the slot default. [Keys](keys.md) shows the full call. The policies belong to the key, not to the slot: moving
a key with `MoveKeyAsync` takes its policies along. To change a policy, generate or import a new key, then replace
its certificate.

On firmware 5.3 and later, `GetSlotMetadataAsync` reports a key's policies in `SlotMetadata.PinPolicy` and
`SlotMetadata.TouchPolicy`. The YubiKey reports the effective policy, so a key created with `Default` shows the
policy the slot applied. Use the tables above to decide what to tell the person before an operation.

To read the policies, supply an open `IPivSession session`, a `Slot slot` and a cancellation token `ct`.
You own the session. See [Generate a key](keys.md#the-complete-program) for setup.

```csharp
using Yubico.YubiKit.Piv;

var metadata = await session.GetSlotMetadataAsync(slot, ct);

Console.WriteLine(metadata is { } key
    ? $"PIN: {key.PinPolicy}; touch: {key.TouchPolicy}"
    : "This slot has no key.");
```

On firmware before 5.3, the YubiKey cannot report a key's policies, and a certificate does not record them. Keep
your own record of the policies you chose when you generated or imported each key.

## Choosing policies

There is no single right answer, but these combinations suit the common cases:

| Key | PIN policy | Touch policy | Why |
| --- | --- | --- | --- |
| Login or client authentication (9A) | `Once` | `Never` or `Cached` | The person enters the PIN once per session; a cached touch adds presence without a touch per request. |
| Document or code signing (9C) | `Always` | `Always` or `Never` | Each signature is a deliberate act. Add touch when malware signing in the background is a concern. |
| Decryption (9D and the retired slots) | `Once` | `Never` | A mail client may decrypt many messages in a row. |
| Door or presence check (9E) | `Never` | `Never` | The reader has no keypad. |

## The management key's touch policy

The management key has a touch policy but no PIN policy. Set it with `requireTouch: true` when you call
`SetManagementKeyAsync`, and read it in `ManagementKeyMetadata.TouchPolicy` from
`GetManagementKeyMetadataAsync`. With touch required, every `AuthenticateAsync` waits for a touch, and the session
does not call your touch prompt for it; show your own message first.

## Related

- [Keys](keys.md): generating and importing keys with policies.
- [Access control](access-control.md): how long a verified PIN lasts.
- [YubiKey Bio Multi-protocol Edition](../../sdk-programming-guide/yubikey-bio-mpe.md): verifying a fingerprint
  for keys with `MatchOnce` or `MatchAlways`.
