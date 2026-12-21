# What's new in this SDK

This SDK is a new major version of the .NET YubiKey SDK, written again from the start. If you know the earlier
SDK, these are the differences you will notice first. Each links to the page that explains it;
[What's new in YubiKit .NET v2](../../v2-highlights.md) has the longer account, including what moving costs.

- **One package per application.** You install `Yubico.YubiKit.Piv`, `Yubico.YubiKit.Oath` and so on,
  and get only the applications you use. See [Install only what you
  use](../../v2-highlights.md#install-only-what-you-use) and [How to install](how-to-install.md).
- **Two new applications.** OpenPGP has its own package, and a WebAuthn client performs passkey registration
  and sign-in over FIDO2. See [New applet support](../../v2-highlights.md#new-applet-support).
- **Asynchronous operations.** Every operation that talks to a YubiKey is awaitable and takes a cancellation
  token. See [Async applet operations](../../v2-highlights.md#async-applet-operations).
- **One way to open every application.** `device.Create<Application>SessionAsync` opens a session, and
  `await using` closes it. See [The shape of every
  program](overview-of-sdk.md#the-shape-of-every-program).
- **One key, several interfaces.** Discovery groups USB interfaces into one `IYubiKey` when it can tell
  they belong to the same key. Use one connection at a time per key. See
  [One physical key, safely owned](../../v2-highlights.md#one-physical-key-safely-owned).
- **Device changes as an async stream.** `YubiKeyManager.WatchAsync` reports insertions and removals with
  `await foreach`, without a Reactive Extensions dependency. See [Device
  discovery](../../usage/device-discovery.md).
- **Secrets and touch prompts.** Pass PINs and keys to the session methods that need them. For WebAuthn,
  `ICredentialPrompt` lets you offer a fingerprint and collect a PIN if needed. Sessions report touch requests
  through `IUserPresencePrompt`. See
  [Asking the user for PINs, keys and touch](../sdk-programming-guide/user-prompts.md).
- **Native AOT.** Every package can be published as part of a native executable. See [Native
  AOT](../../v2-highlights.md#native-aot).
- **A smaller public surface.** Most low-level command and utility types are internal. Where applications need
  a primitive, a smaller one is public, such as `TlvReader` and `TlvWriter` for TLV data. See [Why v2 breaks
  so much, on purpose](../../v2-highlights.md#why-v2-breaks-so-much-on-purpose).
- **.NET 10 and firmware 5.0.** The packages target .NET 10, and the SDK works with YubiKeys that have firmware
  5.0 or later. See [How to install](how-to-install.md#before-you-start).

To move an existing application, read [Migrating from v1](migrating-from-v1.md).
