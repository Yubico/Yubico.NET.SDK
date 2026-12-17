# Publish a v2 beta

Use `Yubico/Yubico.NET.SDK` throughout. Run commands from an isolated worktree of the remote `yubikit`
commit. Never switch the caller's checkout. Use `gh` with `-R Yubico/Yubico.NET.SDK` for repository
commands. On resume start at **Resume**, not **Prepare**.

## Prepare

1. Check GitHub access and resolve `refs/heads/yubikit` with `git ls-remote origin`. Check open pull
   requests targeting `yubikit`. Show the commit and ask whether any changes need to land first.
2. Run `dotnet toolchain.cs -- beta-next` and confirm the version in `artifacts/release/next-beta.txt`.
   Run `dotnet toolchain.cs -- beta-prepare --package-version "$version"`
   and show the packages from `artifacts/release/manifest.json`. If any already have this version on
   nuget.org, or the tag exists, stop and offer resume.
3. Confirm the hardware test status and
   rendered notes in `artifacts/release/release-notes.md` with the operator. If edits are needed,
   update `PACKAGE_README.md`, submit the changes to `yubikit`
   and wait for merge before refreshing the commit. Confirm the NuGet owner can create the package
   names. Get explicit approval to sign and publish this version from this commit.
4. Save scope `v2`, version, commit, packages, worktree, phase and dispatch time in
   `~/Releases/<version>/.state.json`. Never overwrite an unfinished run. Set `commit` to the approved
   full hash and recheck the remote tip. If it moved, stop and reconfirm the selection.

## Dispatch once

```bash
gh api --method POST repos/Yubico/Yubico.NET.SDK/actions/workflows/build.yml/dispatches \
  -f ref=yubikit -f "inputs[version]=$version" -f "inputs[expected_commit]=$commit" \
  -f 'inputs[operation]=beta-release' -F return_run_details=true
```

Immediately save `workflow_run_id` and `html_url` to the state and give the operator the link.
Check the run's `headSha` against the saved commit immediately and before each approval request.
On mismatch stop and warn the operator. The workflow independently rejects a different commit.
If the response is uncertain, recover the run as below. Never repeat the dispatch to obtain a run number.
Only after a definite rejection and no matching run since the request, mark the state `dispatch-failed`.
Keep it for diagnosis. A new preparation may replace that state once the operator confirms a fresh
attempt. A timeout or missing response alone is not a rejection.

## Resume

Read `~/Releases/<version>/.state.json`.
For `dispatch-failed`, explain how to start a new preparation and stop. If state is missing,
incomplete or on another computer, look up manual `build.yml`
runs on `yubikit` by exact title `YubiKit <version> (release)`.
If the run is ambiguous, ask for the run link. Check the repository, workflow path,
event, branch, title and commit against the selection. Recover the manifest from the run commit.
If they disagree, stop and alert the operator before any signing approval. Record the identified run
and continue at its actual phase. Never dispatch on resume.

## Monitor

Use `gh run view "$run" --json status,conclusion,jobs,url,headSha` and the run's `pending_deployments`
endpoint. Watch changes, save each phase and report each approval request once with the run link.
The operator approves both Scribe rounds (assemblies, then packages) and the `nuget-org` deployment.
Wait for Windows verification before requesting deployment approval. Never approve on the operator's behalf.

On failure, show the failed step and logs. If only `announce-beta` failed, verify publication and
check Announcements for the version before retrying. If GitHub denied permission to post, ask a
maintainer to post the missing announcement with a title ending in `(<version>)`. Verify the link,
then request approval to retry only `announce-beta`. It recognizes an existing announcement by
title. Never republish for a missing discussion.
Stop on signature or integrity errors. If publication stopped
partway through, request approval to rerun only the failed jobs of the same run with
`gh run rerun "$run" --failed`. Never rebuild a partially published version. A failed signing round
requires fresh approvals. If artifacts expired, stop and report what reached nuget.org.

## Verify

- Require successful signing, verification and publishing jobs. Check that the tag resolves
  to the run commit and `gh release view "$version" --json isDraft,isPrerelease,assets,url` shows a
  published prerelease with one `.nupkg` and `.snupkg` per manifest entry. Verify the stable release
  remains latest. At the release commit, run
  `dotnet toolchain.cs -- beta-consume-public --package-version "$version"`. If the release commit
  predates that target (for example, `2.0.0-beta.1`), use the verifier from that commit:
  `python3 -B scripts/beta/consume.py "$version" --public`. If verification fails, resume verification
  only. Never dispatch another release to repair it.
- Verify the Announcements discussion for this version and save its link. After successful public
  installs and announcement verification, mark the state complete and print a Slack draft for `#ask-tla`:
  version, evaluation status, release link, highlights and an exact-version install command. Do not post
  it automatically. There is no v1 documentation deployment or merge-back for a beta.
