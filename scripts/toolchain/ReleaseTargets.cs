// Part of toolchain.cs, pulled in through #:include. See TOOLCHAIN.md.

static class ReleaseTargets
{
    public static void Register(ToolchainContext ctx)
    {
        var directory = Path.Combine(ctx.ArtifactsDir, "release");
        TargetRegistry.Define("release-inventory", "Write package names, framework and build versions to artifacts/release", () =>
        {
            ctx.Inventory.Write(directory);
            var run = Environment.GetEnvironmentVariable("GITHUB_RUN_ID");
            var attempt = Environment.GetEnvironmentVariable("GITHUB_RUN_ATTEMPT");
            if (run is not null && attempt is not null)
            {
                Write("dev-version.txt", ReleaseVersion.DevelopmentBuild(false, run, attempt));
                Write("nightly-version.txt", ReleaseVersion.DevelopmentBuild(true, run, attempt));
            }
        });

        TargetRegistry.Define("beta-next", "Suggest the next beta from published tags on origin", () =>
        {
            var result = Exec.RunOrFail("git", $"ls-remote --tags --refs origin refs/tags/{ReleaseVersion.Prefix}-beta.*",
                Exec.Display.ErrorsOnly, "beta-tags", ctx.RepoRoot);
            var tags = result.Output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line[(line.LastIndexOf('/') + 1)..]);
            Write("next-beta.txt", ReleaseVersion.NextBeta(tags));
        });

        TargetRegistry.Define("beta-notes", "Render the selected beta's release notes in artifacts/release", () =>
        {
            var version = BetaManifest.RequireVersion(ctx.PackageVersion);
            Write("prefix.txt", ReleaseVersion.Prefix);
            ReleasePages.WriteReleaseNotes(ctx, version, Path.Combine(directory, "release-notes.md"));
        });

        void Write(string name, string value)
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, name), value + "\n");
            Output.PrintInfo($"{name}: {value}");
        }
    }
}
