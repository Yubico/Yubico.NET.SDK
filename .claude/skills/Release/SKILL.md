---
name: Release
description: Use when preparing, publishing or resuming a YubiKit v2 beta, a v1 SDK or NativeShims release to nuget.org, including /Release and /Release resume.
---

# Release

Choose the product from the request, never from the current checkout. For `/Release` alone ask once:
**v2 beta, v1 stable, NativeShims, or NativeShims then v1?** Preserve an explicit selection.

| Request | Route |
|---|---|
| `/Release v2`, next beta | [Beta workflow](Workflows/DropBetaRelease.md). Confirm the version and commit before publication. |
| `/Release v1`, NativeShims or both | Use the v1 procedure below. |
| `/Release resume <version>` | A numbered v2 beta resumes the beta workflow. `1.x.y` and `nativeshims-<version>` resume v1. Ask for the run link if the version alone is ambiguous. |

Stop on a conflicting version, a dry run, an unsupported mode or a stable v2 request.

## V1 procedure

Use a dedicated local clone of `Yubico/Yubico.NET.SDK` on `develop` for v1 so its branch switches and
merge-back cannot move another session's checkout. Record the clone location with the release state and
reuse it on resume. In that clone, read `CLAUDE.md` and open the Release skill's local
`Workflows/DropRelease.md` and template. Pass through the selected scope and resume version. For the previous
stable SDK version consider only exact `1.x.y` tags. The SDK releases from `main`, never `yubikit`.

## Verification

Follow the selected workflow's verification and closing steps. Report the product, version, source commit, run link and outcome.
