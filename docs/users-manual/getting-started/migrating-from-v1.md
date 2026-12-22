# Migrating from v1

Read this page if you have an application built on the v1 .NET YubiKey SDK and want to move it to this SDK.
The move is a rewrite of the code that talks to the YubiKey rather than a package upgrade: names, packages and
the way sessions are opened and closed all change. The
[migration guide](../../migration/v1-to-v2.md) maps v1 APIs to their replacements; this page tells you how it
is organized and which ideas to learn first.

## How the migration guide is organized

- [Package and namespace split](../../migration/v1-to-v2.md#package-and-namespace-split): which package
  replaces each part of v1.
- [Device discovery and connections](../../migration/v1-to-v2.md#device-discovery-and-connections) and
  [Session lifecycle](../../migration/v1-to-v2.md#session-lifecycle): the shared mechanics every application
  uses.
- [Common migration recipes](../../migration/v1-to-v2.md#common-migration-recipes): v1 and v2 code side by side
  for common tasks, such as reading device information, generating a PIV key and calculating OATH codes.
- [Application sections](../../migration/v1-to-v2.md#application-sections): the differences in each
  application.
- [Manual low-level command cases](../../migration/v1-to-v2.md#manual-low-level-command-cases): what to do
  if your code builds commands itself.
- [TLV data](../../migration/v1-to-v2.md#tlv-data): how v1's TLV reader and writer map to `TlvReader` and
  `TlvWriter`.

[v1 to v2: what changed, and why](../../v1-to-v2-comparison.md) lists every difference with its status:
deliberate, still being decided, missing, or already restored.

## What to relearn

**Packages and namespaces.** Each YubiKey application has its own `Yubico.YubiKit.*` package, built on
`Yubico.YubiKit.Core`. Replace the v1 package references with the packages for the applications you use.

**Finding a YubiKey.** `YubiKeyManager` groups interfaces it can identify as belonging to the same key
into one `IYubiKey`. Use `FindAllAsync` for a single lookup or `WatchAsync` to follow insertions and removals. See
[Device discovery](../../usage/device-discovery.md).

**Sessions.** You open a session with `device.Create<Application>SessionAsync`, await its operations, and
dispose it with `await using`, which closes the connection. Your process holds one connection to a YubiKey at a
time, so dispose each session before you open the next. See [Overview of the
SDK](overview-of-sdk.md#the-shape-of-every-program).

**Secrets.** Sessions take PINs, passwords and keys as method arguments, and you clear the buffers. If your v1
code supplies them through a callback, start with the recipes for
[PIV PIN-only mode](../../migration/v1-to-v2.md#piv-enable-pin-only-management-key-mode) and
[OATH password protection](../../migration/v1-to-v2.md#oath-check-password-protection-and-retry-a-locked-operation),
then read [Asking the user for PINs, keys and touch](../sdk-programming-guide/user-prompts.md). For WebAuthn,
implement `ICredentialPrompt.RequestSecretAsync` for PIN entry and `RequestUserVerificationAsync` to offer
built-in verification such as a fingerprint.
