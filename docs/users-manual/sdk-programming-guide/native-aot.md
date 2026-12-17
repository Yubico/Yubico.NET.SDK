# Native AOT and trimming

Native AOT compiles your application and the SDK ahead of time into one native executable: it starts fast, needs
no .NET runtime on the target computer, and is often required for command-line tools and small services.
Trimming, which Native AOT always performs, removes code the compiler cannot see being used. This page says how far
the SDK supports both, which project settings you need, which native libraries each operating system must provide,
and what to test before you ship.

## What is supported

Every SDK package is marked compatible with Native AOT and trimming, and is built with the .NET AOT, trimming and
single-file analyzers, with their warnings treated as errors. Publishing your application with Native AOT should
therefore produce no AOT or trimming warnings from SDK assemblies. A warning that does appear comes from your own
code or another dependency.

Beyond the analyzers, the SDK repository has a test program that references every SDK package, and that program is
published with Native AOT and run. The depth of what has been run differs by platform and package:

| | macOS on Apple silicon (`osx-arm64`) | Windows x64 (`win-x64`) | Linux x64 (`linux-x64`) |
| --- | --- | --- | --- |
| All SDK packages compile and link into one native executable | Yes | Yes | Yes |
| Discovery runs with no YubiKey attached, on every change to the SDK | Yes | Yes | Yes |
| Discovery has run against a physical YubiKey | Yes | Yes | Yes |
| Device information, a PIV session and device monitoring have run against a physical YubiKey | Yes | No | No |

The CTAP2, WebAuthn, OATH, OpenPGP, Security Domain, YubiOTP and YubiHSM Auth packages link under Native AOT on all
three platforms, but their operations have not been run there. Other runtime identifiers, such as `linux-arm64` or
`win-arm64`, have no recorded results. Test the operations you use, on each platform you ship to, as described
under [What to verify](#what-to-verify).

## Project settings

Set Native AOT in your application project, not in a library:

```xml
<PropertyGroup>
  <PublishAot>true</PublishAot>
</PropertyGroup>
```

Then publish once for each platform:

```bash
dotnet publish MyApplication.csproj -c Release -r osx-arm64 --self-contained
```

Deploy the complete publish output. Copying the output of `dotnet build` instead is not a substitute: it lacks the
native code and, without Native AOT, the layout the runtime uses to find native libraries.

The SDK needs no other setting. `InvariantGlobalization` is your choice; the SDK does not set it, so enable it only
if your application needs no culture data.

## Native dependencies

The SDK uses a small native helper library, `Yubico.NativeShims`, which comes with the `Yubico.YubiKit.Core`
package. When you publish with Native AOT, it is linked into your executable, so there is no separate helper library
to deploy. Without Native AOT, it is a separate file in the publish output and must stay where the runtime expects
it.

Everything else comes from the operating system, and Native AOT does not change that: your executable still loads
these libraries when it runs.

| Operating system | What the SDK loads | What you must provide |
| --- | --- | --- |
| Windows | `winscard.dll` for smart cards; `hid.dll`, `cfgmgr32.dll` and `kernel32.dll` for HID and device listing | Nothing beyond Windows itself. The Smart Card service must be running for the smart card interface. |
| macOS | The PC/SC, IOKit and CoreFoundation system frameworks | Nothing beyond macOS itself. |
| Linux | The PC/SC client library from pcsc-lite, through the native helper; `libudev.so` for HID; `libc.so.6` | The `pcscd` service and a CCID driver, and udev rules that give your account access to the YubiKey's HID devices. See [Linux setup](../../linux-setup.md). |

On Linux, the SDK asks for `libudev.so` by that exact name. Many runtime-only images, including slim container
images, ship only `libudev.so.1`, and the unversioned name comes from a development package such as `libudev-dev`.
Check the name in your deployment image; if it is missing, HID discovery finds nothing.

## What to verify

Before you ship an application published with Native AOT:

1. **Publish without warnings** for every runtime identifier you target. Treat AOT and trimming warnings
   (`IL2xxx`, `IL3xxx`) as errors in your own project, as the SDK does.
2. **Run discovery on each target with a YubiKey attached**, and check that it reports the interfaces you expect.
   Discovery carries on when one transport cannot load, so an empty or smart-card-only result can mean that a
   native library is missing rather than that nothing is attached.
3. **Run every operation your application uses** on each target, especially in the packages whose operations have
   not been run under Native AOT. A link that succeeds proves only that the code compiled.
4. **Exercise device monitoring** on Windows and Linux if you use it, since it has run under Native AOT only on
   macOS.
5. **Check the deployment image**, not your development machine, for the Linux libraries above.

## Related

- [Native AOT support](../../NATIVE-AOT.md): the evidence behind the support statement and how the SDK checks
  itself.
- [Linux setup](../../linux-setup.md): PC/SC packages, libudev and udev rules.
