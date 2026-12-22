# YubiKit for .NET: User's Manual

This manual explains how the YubiKey works, how the SDK models it, and how to complete common tasks with
each YubiKey application. It is written for an application developer who may be new to the YubiKey.

The manual is organized in five sections:

- [Getting started](getting-started/overview.md): what a YubiKey is, what the SDK provides, how to install
  it, and what each operating system needs.
- [SDK programming guide](sdk-programming-guide/overview.md): the parts that every application shares.
  Finding YubiKeys, opening sessions, asking for a PIN or a touch, handling secrets, and using a
  secure channel.
- [YubiKey reference](yubikey-reference/overview.md): the physical interfaces, the APDU command format, and
  the device information a YubiKey reports about itself.
- [YubiKey applications](applications/overview.md): one section per application. Each starts with an
  overview, explains the application's concepts, and then walks through tasks with complete samples.
- [Supporting routines](support/overview.md): encodings and data formats the applications share.

Each package also has a README under `src/<Module>/` with installation, requirements, and a reference of
common operations. The manual links to those where a task needs more detail than it gives. If you are moving
an application from the v1 SDK, read [Migrating from v1](getting-started/migrating-from-v1.md) first.

The SDK is open source and available on [GitHub](https://github.com/Yubico/Yubico.NET.SDK/tree/yubikit).
