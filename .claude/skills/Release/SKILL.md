---
name: Release
description: Use when preparing, rehearsing, publishing or resuming a YubiKit v2 beta, a v1 SDK or NativeShims release to nuget.org, including /Release and /Release resume.
---

# Release

Choose the product from the request, never from the current checkout. For `/Release` alone ask once:
**v2 beta, v1 stable, NativeShims, or NativeShims then v1?** Preserve an explicit selection.

| Request | Route |
|---|---|
| `/Release v2`, next beta | [Beta workflow](Workflows/DropBetaRelease.md). Ask whether to rehearse or publish. Default to rehearsal. |
| `/Release v2 --dry-run` | Beta workflow, rehearsal only. Never upgrade this request to publication. |
| `/Release v1`, NativeShims or both | Use the v1 procedure below. |
| `/Release resume <version>` | `2.0.0-beta.N` resumes the beta workflow. `1.x.y` and `nativeshims-<version>` resume v1. Ask for the run link if the version alone is ambiguous. |

Stop on a conflicting version, an unsupported mode or a stable v2 request. Never interpret a dry run as a v1 release.

## V1 procedure

Use a dedicated local clone of `Yubico/Yubico.NET.SDK` on `develop` for v1 so its branch switches and
merge-back cannot move another session's checkout. Record the clone location with the release state and
reuse it on resume. Read the clone's `CLAUDE.md` and [v1 workflow](https://github.com/Yubico/Yubico.NET.SDK/blob/develop/.claude/skills/Release/Workflows/DropRelease.md)
directly, including its template. Pass through the selected scope and resume version. For the previous
stable SDK version consider only exact `1.x.y` tags. The SDK releases from `main`, never `yubikit`.

## Verification

Report the selected product, version, source commit, run link and outcome. A successful rehearsal creates
unsigned artifacts only. For publication, follow the selected workflow's verification and closing steps.
