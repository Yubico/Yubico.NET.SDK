<!-- Copyright 2025 Yubico AB

Licensed under the Apache License, Version 2.0 (the "License");
you may not use this file except in compliance with the License.
You may obtain a copy of the License at

    http://www.apache.org/licenses/LICENSE-2.0

Unless required by applicable law or agreed to in writing, software
distributed under the License is distributed on an "AS IS" BASIS,
WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
See the License for the specific language governing permissions and
limitations under the License. -->

# Building the combined V1 and V2 documentation

The .NET YubiKey SDK documentation site contains the V1 manual and API references, plus the V2 YubiKit API
reference. Paths relative to the site root are:

- V1 user's manual: `users-manual/`
- V1 YubiKey API reference: `yubikey-api/`
- V1 Core API reference: `core-api/`
- V2 YubiKit API reference: `v2-api/`

The published site adds the `/yesdk/` prefix to these paths. For example,
`/yesdk/yubikey-api/`.

When we build the documentation, DocFX generates API metadata from the source code and its XML documentation comments. It then combines that metadata with our Markdown documentation (including the user’s manual and landing pages) and templates to produce the HTML website.

Adding the V2 API reference has made the build more complex because the two SDK versions currently live on separate branches. V1 source and the shared documentation are maintained on develop and main, while V2 source is maintained on yubikit. The build generates metadata from separate V1 and V2 checkouts, then renders both API references and the Markdown content into one site.

To support this process, we’ve created a helper script for local documentation builds. The documentation preview workflow also runs this helper for qualifying pull requests, and the main build workflow uses it to generate the documentation for publishing.

Local builds require separate V1 and V2 checkouts. You can reuse existing checkouts or create a separate V2 checkout specifically for documentation builds. The helper uses their current contents, including feature-branch changes and uncommitted edits; it does not update the checkouts automatically.

## Prerequisites

Install Python 3.9 or newer and Git. If you haven't already, clone the .NET YubiKey SDK repository from 
the develop or main branch.

Next, install the .NET SDK versions specified in the V1 and V2 `global.json` files (currently .NET 9 and .NET 10, respectively). 
Both SDK versions can be installed side by side in the standard location. The `dotnet` executable selects the appropriate SDK 
version based on each checkout’s `global.json` file. Run `dotnet --list-sdks` to check which SDK versions are available.

> [!NOTE]
> If you have separate installations—for example, .NET 9 is installed normally but .NET 10 is in a different folder— you will be 
> able to pass the paths to the different dotnet executable installations when running the build helper.

The build helper installs DocFX 2.81.0 into `.docbuild/tools`; a global DocFX install is unnecessary.

### Preparing your V1 and V2 checkouts

A Git checkout is a local working copy of a repository’s files at a particular branch or commit, where you can view, edit, and build the code.
When you cloned the .NET YubiKey SDK repository from the develop or main branch, you created a V1 checkout. Creating a V2 checkout means
creating a separate local copy of the repo from the yubikit branch in a separate folder.

The helper runs from your V1 checkout, where it reads the V1 source code, shared documentation, and build configuration. It also reads the V2 source code from your separate V2 checkout to build one documentation site covering both versions. Your V1 branch must therefore include build/build-docs.py and the accompanying documentation configuration. If your V1 branch is missing these files, merge the latest changes from develop into your V1 branch.

If you already have a V2 checkout for development, you can reuse it; you do not need another
clone. When you run the build helper, you will simply pass it the filepath of your existing V2 checkout, which can be in any folder.

If you do not already have a V2 checkout, create one from the V1 repository root (using the HTTPS method):

```shell
git clone --depth 1 --branch yubikit https://github.com/Yubico/Yubico.NET.SDK.git .docbuild/yubikit
```

> [!NOTE]
> If you would prefer to clone via SSH (requires an SSH key configured for GitHub), use the following instead:
>
> ```shell
> git clone --depth 1 --branch yubikit git@github.com:Yubico/Yubico.NET.SDK.git .docbuild/yubikit
> ```

This nested checkout is a convenience for the combined docs build, not a required layout for contributing to V2.

## Editing documentation in your V1 and V2 checkouts

If you wish to edit the V1 API documentation or the user's manual (including all landing pages), you must work from a V1 feature branch 
within your V1 checkout. To edit the V2 API documentation (XML code comments only), you must work from a V2 feature branch within your V2 checkout.
When building the docs locally later on, the helper will use whichever branches are currently active in your V1 and V2 
checkouts, including any uncommitted changes.

In practice, if you are working on a V2 checkout branch, you must switch to the root of a V1 checkout branch prior to running the build
helper, as the build files only exist in the V1 checkout.

Switching from one checkout to the other is a process of *changing folders* (remember, each checkout is a separate clone of the repo).

| Checkout destination                  | Command                   |
|---------------------------------------|---------------------------|
| V1 checkout, from anywhere            | `cd /path/to/v1-checkout` |
| Default V2 checkout, from the V1 root | `cd .docbuild/yubikit`    |
| V1 root, from the default V2 root     | `cd ../..`                |
| Custom V2 checkout, from anywhere     | `cd /path/to/v2-checkout` |

Once inside either checkout, you can check its active branch with:

```shell
git branch --show-current
```

### Tips

If you are exclusively working on documentation updates in the V1 checkout, but you want to build the docs using the latest
version of your V2 checkout branch without having to change directories, run the following command to pull the latest
changes from the remote branch into the local V2 checkout:

```shell
git -C .docbuild/yubikit pull --ff-only
```

The `-C .docbuild/yubikit` option runs Git in the V2 checkout. The `--ff-only`
option updates the V2 checkout branch without creating a merge commit; if local and remote changes
have diverged, Git stops instead.

If you are using a V2 checkout from a folder other than `.docbuild/yubikit`, replace `.docbuild/yubikit` in the command with its
path.

## Building the docs locally

Once you have installed the necessary software and prepared your V1 and V2 checkouts, run the
helper from the V1 repository root to build the docs locally.

> [!NOTE]
> On Windows, use `python` instead of `python3` when running the commands below.

If you already had an existing V2 checkout, pass the V2 checkout filepath to the helper:

```shell
python3 build/build-docs.py --v2-source /path/to/existing-v2-checkout
```

Otherwise, for the default `.docbuild/yubikit` checkout, run:

```shell
python3 build/build-docs.py
```

> [!NOTE]
> `.docbuild/yubikit` is the helper's default source location, so this option does not need `--v2-source`.

By default, the helper uses the dotnet executable on your PATH for both V1 and V2. That installation must include the SDK versions specified in each checkout’s `global.json`.

If the required SDKs are in separate installations, use `--dotnet /path/to/dotnet` to select the executable for V1 and `--v2-dotnet /path/to/dotnet` to select a different executable for V2 when running the helper.

If you specify `--dotnet` but omit `--v2-dotnet`, the helper uses the executable specified by `--dotnet` for both V1 and V2, with each checkout’s `global.json` selecting its SDK version.

## Preview locally

After a successful build, run this from the repository root:

```shell
.docbuild/tools/docfx serve docs/_site --hostname localhost --port 8080 --open-browser
```

Open http://localhost:8080/ to view the documentation site home page. This serves the generated site locally.

`docfx serve` serves existing output; it does not build the documentation or watch
source files for changes. To view new local documentation changes, leave the server running, rebuild in another terminal, and
then refresh your browser. The helper deletes and recreates `docs/_site/`, so pages
may be temporarily unavailable while a build is running.

### Stop the preview server

Press **Ctrl+C** in the terminal running the server when you finish previewing, or
before starting another preview on the same port. Closing the browser tab does not
stop the server.

You do not normally need to stop the server before rebuilding. If you want to run
two previews at once, give the second server a different port, such as `--port 8081`,
and open `http://localhost:8081/`.

### Missing styling on macOS

On macOS, DocFX can copy hidden-file flags from installed templates to generated
assets. Its preview server returns 404 for hidden files, which can leave pages
without styling or JavaScript. The helper clears these flags in `docs/_site/public`
after rendering. This changes only filesystem flags, not file contents, and is
skipped on Windows and Linux.

If you build directly with DocFX on macOS and encounter this issue, run the following from
the repository root, then refresh the preview:

```shell
chflags -R nohidden docs/_site/public
```

## Troubleshooting logs

When a documentation build fails, start with the error in the terminal or GitHub
Actions step output. The helper also saves logs in `.docbuild/logs/` for inspection
or sharing with someone investigating the failure.

| Log file | What to use it for |
| --- | --- |
| `restore-v1-<project>.log` | V1 dependency-restore failures, such as missing packages, feed authentication errors, or incompatible dependency versions. |
| `restore-v2-<project>.log` | The same dependency-restore diagnostics for a V2 project. |
| `v1-metadata-console.log` | V1 API metadata-generation failures, including output from DocFX's internal dependency restores. |
| `v2-metadata-console.log` | V2 API metadata-generation failures, including output from DocFX's internal dependency restores. |
| `site-console.log` | Failures while rendering the combined website from API metadata and Markdown. |
| `v1-metadata.log`, `v2-metadata.log`, `site.log` | DocFX's own diagnostic logs for each stage. Consult these alongside the console logs; they may not include dependency-restore console output. |

`<project>` is the project filename without `.csproj`, for example
`restore-v2-Yubico.YubiKit.Core.log`. Restore and console logs include the command,
working directory, standard output, error output, and exit code when the command
finishes. Output still appears in the terminal, and a failed command stops the build.

Previous `*.log` files are cleared at the start of each helper run. Copy any logs
you want to keep before rebuilding. These local files are ignored by Git.

## CI and publishing

The documentation job in `build.yml` builds the combined V1 and V2 site and uploads it as the Documentation artifact. Deployment is handled separately; uploading the artifact does not publish the website (which is handled by `deploy-docs.yml`).

`build-docs-preview.yml` generates a downloadable Documentation preview artifact for PRs targeting main, develop**, or release** when they change files covered by the workflow’s path filters. It does not currently generate previews for PRs targeting yubikit.

Both build workflows retain available diagnostic logs when a build fails and upload the site artifact only after a successful build. In GitHub Actions, open the run’s **Summary** page and find the **Artifacts** section. Download **Documentation log** from a full build or **Documentation preview logs** from a PR preview build. Logs are available only for stages that ran. If an early setup failure prevents log files from being created, check the failed step’s console output in GitHub Actions.

Both build workflows check out the latest yubikit commit when their V2 checkout step runs. Consequently, CI previews include V2 changes only after they have been merged into yubikit; use a local build to preview unmerged V2 changes.