# Maintain the nightly package feed

The build workflow calls `publish-nightly.yml` after checks pass on `yubikit`.
Use the build workflow for a manual run. Keep the Pages source set to GitHub
Actions and the `github-pages` environment restricted to `yubikit`.

Before changing the feed, run the isolated integration fixtures from the
repository root:

```sh
dotnet tool restore
dotnet scripts/nightly/feed-tests.cs
```

Run the publisher from the repository root. Both `prepare` and `verify` read
`artifacts/release/packages.txt` (one package ID per line) and
`artifacts/release/framework.txt` (one target framework). The fixtures supply
their own inventory instead of reading these files.

The publisher stages a replacement site with the new build and the newest 13
complete builds on Pages. Each build keeps the package IDs it shipped, even
if a module is renamed or removed. The first run uses the legacy alpha index
and requires all alpha versions to list the same packages. After migration,
`/nightly/builds.json` records the inventory for each retained version. The
publisher checks it against the live package index and checks the identity and
version of each retained package it downloads. Fix missing or inconsistent live
files before retrying. A failed staging step leaves the live site unchanged.

The publisher rejects a staged site over 900 MiB rather than removing extra
builds to make it fit. After deployment, the workflow restores the new build's
packages for its target framework from each public address, using separate
empty caches, and compares them byte for byte with the attested packages.

Review the `/alpha/` browser redirect and `/alpha/index.json` package-source
alias six calendar months after the first nightly deployment. The migration run
records its date in `/nightly/alias-started-on.txt`, and the redirect page shows
the review date. Confirm whether consumers still use the alias before removing
it. The workflow does not remove it automatically.
