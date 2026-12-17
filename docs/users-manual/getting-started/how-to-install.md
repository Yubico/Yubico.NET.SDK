# How to install the SDK

Install the NuGet packages for the YubiKey applications you use. This manual follows the `yubikit` branch,
so an example can use an API that isn't in the latest package on nuget.org yet.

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

## Choose a version

Use the same version for every `Yubico.YubiKit.*` package in your project.

- **For the signed packages from nuget.org**, disable any YubiKit nightly or alpha feed before using
  `--prerelease`. Otherwise NuGet can select an unsigned nightly build instead.
- **For a newer API**, follow the [nightly build instructions](../../../README.md#nightly-development-builds).
  Use the exact `version` from [latest.json](https://yubico.github.io/Yubico.NET.SDK/nightly/latest.json).
  The `commit` field tells you which revision the build contains. If the change you need came later, wait for
  a build that includes it. Nightly packages are unsigned and intended for development and evaluation.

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
accepts secure channel keys in its `SessionCreationOptions`. Install Security Domain to inspect or manage
the YubiKey's secure-channel keys and certificates.

[Overview of the SDK](overview-of-sdk.md#one-package-per-application) explains how the packages relate.

## Install with the .NET CLI

1. In your project directory, add each package you chose. For example, to install PIV from nuget.org:

   ```bash
   dotnet add package Yubico.YubiKit.Piv --prerelease
   ```

   For a specific build, replace `--prerelease` with `--version VERSION`, substituting the exact version number.

2. Build the project. To check that everything works, replace `Program.cs` with the
   [first program](overview-of-sdk.md#a-first-program), add `Yubico.YubiKit.Management`, insert a YubiKey and
   run it.

## Install in Visual Studio

In **Manage NuGet Packages** for your project, check **Include prerelease**, search nuget.org for the package you
chose, for example `Yubico.YubiKit.Piv`, and select the version to install. Repeat for each package.

## When it fails

| Situation | What you see | What to do |
| --- | --- | --- |
| An example uses a type or method the compiler cannot find | The package is installed, but the API is missing | Check the package and namespace, then [compare your version with the example](#choose-a-version). |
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
