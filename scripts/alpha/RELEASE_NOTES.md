# YubiKit for .NET 2.0 development builds

Use this feed to test development builds. For beta releases, install the same package names
from nuget.org and use the same beta version for all modules.

> ## ⚠️ ALPHA — NOT FOR PRODUCTION
>
> This is a **pre-release alpha** of the Yubico .NET SDK v2. It is **subject to
> change** and has **not yet completed Yubico's formal security audit**.
>
> - **No security guarantees** are made until that audit is complete.
> - Packages are **unsigned**.
> - **Package names and namespaces may change** before the stable release.
> - Provided for **evaluation and hackathon use only**.

## Install (anonymous public feed — no authentication)

Add the alpha feed (keep nuget.org enabled so transitive dependencies such as
`Yubico.NativeShims` resolve):

```bash
dotnet nuget add source https://yubico.github.io/Yubico.NET.SDK/alpha/index.json -n yubikit-alpha
dotnet add package Yubico.YubiKit.Core --version <alpha-version>
```

Replace `<alpha-version>` with the exact version on the
[feed website](https://yubico.github.io/Yubico.NET.SDK/). Using `--prerelease` can select a beta
from nuget.org instead.

## Packages (10)

`Yubico.YubiKit.Core`, `.Management`, `.Piv`, `.Ctap2`, `.WebAuthn`, `.Oath`,
`.YubiOtp`, `.OpenPgp`, `.SecurityDomain`, `.YubiHsm`.

## Updates

To update, repeat the install command with the new alpha version for each module.

## Troubleshooting

- **Unsigned packages:** consumable under default NuGet configuration. Environments
  that enforce package signature validation (`signatureValidationMode=require`) will
  reject these alpha packages.
- **Package source mapping:** if you use source mapping, map `Yubico.NativeShims`
  (and any other transitive `Yubico.*` deps you don't get from this feed) to
  `nuget.org`, and the `Yubico.YubiKit.*` packages to this alpha feed.
- **Build provenance:** each package is attested via GitHub build provenance. Verify
  with `gh attestation verify <pkg>.nupkg --repo Yubico/Yubico.NET.SDK`.

## Teardown

```bash
dotnet nuget remove source yubikit-alpha
```
