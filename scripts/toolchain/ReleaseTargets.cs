// Part of toolchain.cs, pulled in through #:include. See TOOLCHAIN.md.

static class ReleaseTargets
{
    public static void Register(ToolchainContext ctx)
    {
        var directory = Path.Combine(ctx.ArtifactsDir, "release");
        TargetRegistry.Define("release-inventory", "Write the shipping manifest to artifacts/release", () =>
        {
            var channel = Environment.GetEnvironmentVariable("YUBIKIT_BUILD_CHANNEL");
            if (channel is not (null or "dev" or "nightly"))
                throw new ToolchainException("Set YUBIKIT_BUILD_CHANNEL to dev or nightly.");
            var version = channel is null ? null : ReleaseVersion.DevelopmentBuild(channel == "nightly",
                Environment.GetEnvironmentVariable("GITHUB_RUN_ID") ?? "", Environment.GetEnvironmentVariable("GITHUB_RUN_ATTEMPT") ?? "");
            WriteManifest(version);
        });

        TargetRegistry.Define("beta-next", "Suggest the next beta from published tags on origin", () =>
        {
            var result = Exec.RunOrFail("git", $"ls-remote --tags --refs origin refs/tags/{ReleaseVersion.Prefix}-beta.*",
                Exec.Display.ErrorsOnly, "beta-tags", ctx.RepoRoot);
            var tags = result.Output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line[(line.LastIndexOf('/') + 1)..]);
            Write("next-beta.txt", ReleaseVersion.NextBeta(tags));
        });

        TargetRegistry.Define("beta-prepare", "Check Scribe paths and write the beta manifest and release notes", () =>
        {
            var version = BetaManifest.RequireVersion(ctx.PackageVersion);
            BetaManifest.Validate(ctx.RepoRoot, ctx.Inventory);
            WriteManifest(version);
            ReleasePages.WriteReleaseNotes(ctx, version, Path.Combine(directory, "release-notes.md"));
        });

        void WriteManifest(string? version)
        {
            var commit = Exec.RunOrFail("git", "rev-parse HEAD", Exec.Display.ErrorsOnly, "release-commit", ctx.RepoRoot).Output.Trim();
            ctx.Inventory.Write(directory, version, commit);
        }

        void Write(string name, string value)
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, name), value + "\n");
            Output.PrintInfo($"{name}: {value}");
        }
    }
}
