# Overview of the SDK

The .NET YubiKey SDK is a set of libraries for .NET applications that talk to a YubiKey directly: tools that
provision PIV smart cards, desktop authenticators, services that sign with a key on a YubiKey, and programs that
read or change a YubiKey's configuration. Read this page before you install anything. It explains how the SDK is
divided into packages, the four steps that every program follows whichever application it uses, and which parts
of the work stay with your application, such as collecting PINs, so that the rest of the manual reads as
variations on one pattern.

## What the SDK provides

The SDK finds the YubiKeys connected to the computer, over USB or through an NFC reader, and gives your code a
typed API for each application on them. It talks to the YubiKey through the operating system's own smart card
service (PC/SC) and HID drivers, so it installs no driver or background service of its own. It runs on .NET 10
on Windows, macOS and Linux.

Every package is marked compatible with Native AOT and trimming, so you can publish your application as a
native executable that needs no .NET runtime on the target machine. How thoroughly each package has been run
that way differs by platform; see the [Native AOT support statement](../../NATIVE-AOT.md#support-statement)
before you rely on it.

## One package per application

The SDK is split into one NuGet package for each YubiKey application, all built on a shared core. Install the
packages for the applications you use; you do not need the others.

| Package | Use it for |
| --- | --- |
| `Yubico.YubiKit.Core` | Finding YubiKeys, connections, sessions, and the types the other packages share. Every other package installs it for you. |
| `Yubico.YubiKit.Management` | Reading a YubiKey's serial number, firmware version and form factor; enabling and disabling applications. |
| `Yubico.YubiKit.Piv` | Smart card keys and certificates: signing, decryption, key agreement, attestation. |
| `Yubico.YubiKit.WebAuthn` | Registering and signing in with passkeys, as a WebAuthn client for a relying party. |
| `Yubico.YubiKit.Ctap2` | Working with the FIDO2 authenticator directly: its PIN, stored passkeys, fingerprints and settings. |
| `Yubico.YubiKit.Oath` | TOTP and HOTP accounts for authenticator apps. |
| `Yubico.YubiKit.YubiOtp` | The two programmable OTP slots, including HMAC-SHA1 challenge-response. |
| `Yubico.YubiKit.OpenPgp` | OpenPGP card keys, PINs and signatures. |
| `Yubico.YubiKit.SecurityDomain` | Secure Channel Protocol (SCP03 and SCP11) keys and certificates. |
| `Yubico.YubiKit.YubiHsm` | Credentials that authenticate to a YubiHSM 2. |

Two pairs are easy to confuse. For FIDO2, use WebAuthn when your application performs registrations and
sign-ins, and Ctap2 when it manages the authenticator itself; WebAuthn installs Ctap2. OATH and OTP are separate
applications on the YubiKey: authenticator-app accounts live in OATH, and the two slots that type a code when
touched belong to OTP. [How to install](how-to-install.md) lists which package to install for common tasks.

Core alone can find YubiKeys and report what discovery last read about them in `IYubiKey.CachedDeviceInfo`,
without opening a connection. To read the YubiKey's information live or change its configuration, install
Management.

## The shape of every program

Every program does the same four things, whichever application it uses.

### 1. Find a YubiKey

`YubiKeyManager.FindFirstOrDefaultAsync` and `YubiKeyManager.FindAllAsync` look once at what is connected and
return what they find; they do not wait for someone to insert a YubiKey. Each result is an `IYubiKey`, which
represents one physical YubiKey and the interfaces discovery found on it (`AvailableConnections`). Use its
`SerialNumber` to tell YubiKeys apart and its `Name` to show one to a person. The Security Key Series reports no
serial number, so `SerialNumber` can be `null`.

To react when YubiKeys are inserted and removed, use `YubiKeyManager.WatchAsync`, which reports each change as
it happens. [Device discovery](../../usage/device-discovery.md) covers both approaches, including how to let a
person choose between several YubiKeys.

### 2. Open a session

Each application package adds a method to `IYubiKey` that opens a session for its application:
`CreatePivSessionAsync`, `CreateOathSessionAsync`, `CreateManagementSessionAsync` and so on. The method picks
an interface the application supports, opens a connection, selects the application on the YubiKey and reads its
firmware version. If that fails, it throws and does not try another interface. WebAuthn is the one exception
to the naming: `CreateWebAuthnClientAsync` returns a `WebAuthnClient`, which opens a CTAP2 session underneath.

Each of these methods takes an optional `SessionCreationOptions`. Use it to choose the interface
(`PreferredConnectionType`), to encrypt the session with a secure channel (`ScpKeyParameters`), and to tell the
session how to notify the person when the YubiKey is waiting for a touch (`UserPresencePrompt`).

### 3. Call operations

Every operation that talks to the YubiKey is asynchronous and accepts a `CancellationToken`. Await each one
before starting the next on the same session: a session runs one command exchange at a time and throws
`InvalidOperationException` if you start another while one is in progress. Cancelling stops the SDK before it
sends a command, but a command the YubiKey has already received over the smart card interface runs to
completion.

The session checks the firmware version before an operation that needs a later one. To check in advance, for
example to hide a menu item, pass the feature to the session's `IsSupported` method:
`session.IsSupported(PivSession.Features.MoveKey)`. Each session lists its features in a nested `Features`
class.

### 4. Dispose the session

Declare the session with `await using`. Disposing it closes the connection it opened. While the session is
open, your process holds that YubiKey: a second connection to the same YubiKey in your process throws
`ConnectionInUseException`, and by default other programs cannot use its smart card interface either. Open a
session when you need it and dispose it when the task is done.

### A first program

This program reads the device information of the first YubiKey it finds. It needs the
`Yubico.YubiKit.Management` package and is a complete `Program.cs` for a project created with
`dotnet new console`, which turns on implicit `using` directives. It works with any YubiKey on firmware 5.0
or later, because Management can use any of the three interfaces.

```csharp
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Management;

// 1. Find a YubiKey.
IYubiKey? device = await YubiKeyManager.FindFirstOrDefaultAsync();
if (device is null)
{
    Console.WriteLine("No YubiKey found. Insert one and try again.");
    return;
}

// 2. Open a session for the Management application.
await using ManagementSession session = await device.CreateManagementSessionAsync();

// 3. Call an operation.
DeviceInfo info = await session.GetDeviceInfoAsync();

Console.WriteLine(device.Name ?? "YubiKey");
Console.WriteLine($"Serial number: {info.SerialNumber?.ToString() ?? "not reported"}");
Console.WriteLine($"Firmware:      {info.FirmwareVersion}");
Console.WriteLine($"Form factor:   {info.FormFactor}");
Console.WriteLine($"Enabled over USB: {info.UsbEnabled}");

// 4. `await using` disposes the session, and with it the connection, when the program ends.
```

If the program prints "No YubiKey found" while a YubiKey is plugged in, the operating system is probably not
exposing it to your account. On Linux, work through [Running on Linux](running-on-linux.md). If
`CreateManagementSessionAsync` throws `ConnectionInUseException`, another program is holding the YubiKey; close
it and try again.

## Secrets are arguments

Pass PINs, PUKs, passwords, access codes and management keys to the session methods that need them.
PIV's `VerifyPinAsync`, for example, takes the PIN as a
`ReadOnlyMemory<byte>`. Your application decides when to ask, how to ask, and what to do when the YubiKey
rejects a value. The session reports a rejection by throwing; PIV throws `PivAuthenticationException`, whose
`RetriesRemaining` says how many attempts are left.

You own those buffers. A method that takes a secret borrows it for the duration of the call and does not clear
it, so clear it yourself once the awaited call completes, including when it fails. Secrets the SDK returns,
such as the access key from OATH's `DeriveKey`, are yours to clear too.

Touch works the other way round: the session knows when the YubiKey is waiting, so it calls the
`IUserPresencePrompt` you supplied in `SessionCreationOptions`, and your prompt shows a message. The
`WebAuthnClient` can also call an `ICredentialPrompt` you supply. When it needs to verify the person, it
offers an enrolled fingerprint before prompting for a PIN. [Asking the user for PINs, keys and
touch](../sdk-programming-guide/user-prompts.md) explains both contracts.

## When you need more control

Most programs use only application sessions. For commands the SDK does not model, Core also offers raw
sessions, such as `RawSmartCardSession`, which send your own commands while keeping the SDK's connection
handling. [Send raw APDUs](../../../src/Core/README.md#send-raw-apdus) describes them and what they leave to you.

## Related

- [How to install](how-to-install.md): the package feed and which packages to install.
- [SDK programming guide](../sdk-programming-guide/overview.md): discovery, sessions, prompts and secure
  channels in depth.
- [Core package README](../../../src/Core/README.md): discovery, connections and sessions at the API level.
- [Migrating from v1](migrating-from-v1.md), if you have an application built on the earlier SDK.
