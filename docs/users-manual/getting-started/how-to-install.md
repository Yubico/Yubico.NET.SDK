# How to install the SDK

This page adds the SDK packages your application needs to a .NET project. The SDK is split into one NuGet package
per YubiKey application, so you install only the packages for the applications you use. The packages are
published on nuget.org as prerelease versions, so NuGet installs them only when you ask for prereleases.

## Before you start

You need:

- The .NET 10 SDK, and a project that targets `net10.0` or later. The packages do not support earlier versions
  of .NET or .NET Framework.
- Windows, macOS or Linux. On Linux, also set up the smart card service and device permissions described in
  [Running on Linux](running-on-linux.md); without them the SDK finds no YubiKeys, or only part of one.
- For running your program, a YubiKey with firmware 5.0 or later. Some applications and features need later
  firmware; each package README lists what it needs.
- Access to nuget.org, where the SDK packages and the packages they depend on, such as `Yubico.NativeShims` and
  `Microsoft.Extensions.Logging`, are published.

## Choose your packages

Install the package for the task, and NuGet installs `Yubico.YubiKit.Core` with it. You can install several.

| To do this | Install |
| --- | --- |
| Find YubiKeys and watch them come and go, with no application work | `Yubico.YubiKit.Core` |
| Read the serial number, firmware and form factor live; enable or disable applications; lock the configuration | `Yubico.YubiKit.Management` |
| Sign, decrypt or provision certificates with a PIV smart card | `Yubico.YubiKit.Piv` |
| Register and sign in with passkeys from your application | `Yubico.YubiKit.WebAuthn` (installs Ctap2) |
| Manage the FIDO2 authenticator: set its PIN, list or delete passkeys, enroll fingerprints | `Yubico.YubiKit.Ctap2` |
| Show TOTP or HOTP codes, or add authenticator accounts | `Yubico.YubiKit.Oath` |
| Program the OTP slots, or use HMAC-SHA1 challenge-response | `Yubico.YubiKit.YubiOtp` |
| Use OpenPGP card keys | `Yubico.YubiKit.OpenPgp` |
| Manage the YubiKey's secure channel keys (SCP03, SCP11) | `Yubico.YubiKit.SecurityDomain` |
| Store credentials for a YubiHSM 2 | `Yubico.YubiKit.YubiHsm` |

You do not need Security Domain to use a secure channel: a session that opens over the smart card interface
accepts secure channel keys in its `SessionCreationOptions`. Install Security Domain only to change the keys on
the YubiKey.

[Overview of the SDK](overview-of-sdk.md#one-package-per-application) explains how the packages relate.

## Install with the .NET CLI

1. In the directory of your project, add each package you chose, with `--prerelease`:

   ```bash
   dotnet add package Yubico.YubiKit.Piv --prerelease
   ```

2. Build the project. To check that everything works, replace `Program.cs` with the
   [first program](overview-of-sdk.md#a-first-program), add `Yubico.YubiKit.Management`, insert a YubiKey and
   run it.

## Install in Visual Studio

In **Manage NuGet Packages** for your project, check **Include prerelease**, search nuget.org for the package you
chose, for example `Yubico.YubiKit.Piv`, and install it. Repeat for each package.

## When it fails

| Situation | What you see | What to do |
| --- | --- | --- |
| `--prerelease` is missing | NuGet reports that it finds no stable version of the package | Add `--prerelease`, or check **Include prerelease** in Visual Studio. |
| nuget.org is disabled or cleared from your configuration | `dotnet add package` or restore cannot find the package or its dependencies, such as `Yubico.NativeShims` | Keep nuget.org as a package source. |
| The project targets an earlier framework | Restore reports that the package is not compatible with your target framework | Target `net10.0`. |
| The program builds but finds no YubiKey on Linux | `FindFirstOrDefaultAsync` returns `null`, or the YubiKey lacks some interfaces | Follow [Running on Linux](running-on-linux.md). |

## Related

- [Overview of the SDK](overview-of-sdk.md): what each package is for and the shape of a program.
- [Running on Linux](running-on-linux.md) and [Running on macOS and Windows](running-on-macos-and-windows.md):
  what each operating system needs.
- [YubiKey applications](../applications/overview.md): each application's overview lists the firmware and
  credentials it needs. The package READMEs, such as [PIV](../../../src/Piv/README.md) and
  [OATH](../../../src/Oath/README.md), list every firmware gate.
