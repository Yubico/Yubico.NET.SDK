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

The publisher stages a replacement site without changing the live site. It
rebuilds the Sleet feed from the new build and the newest 13 complete versions
on Pages. The first run reads the legacy alpha feed. Later runs stop if the
live index, metadata or any package needed for retention is missing or invalid.
The publisher rejects a staged site over 900 MiB rather than removing extra
builds to make it fit. After deployment, the workflow restores every module
from each public address using a separate empty package cache and compares the
bytes to the packages it attested.

Review the `/alpha/` browser redirect and `/alpha/index.json` package-source
alias six calendar months after the first nightly deployment. The migration run
records its date in `/nightly/alias-started-on.txt`, and the redirect page shows
the review date. Confirm whether consumers still use the alias before removing
it. The workflow does not remove it automatically.
