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
            ctx.Inventory.Write(directory, version, Commit(ctx));
        });

        TargetRegistry.Define("beta-next", "Suggest the next beta from published tags on origin", () =>
        {
            var result = Exec.RunOrFail("git", $"ls-remote --tags --refs origin refs/tags/{ReleaseVersion.Prefix}-beta.*",
                Exec.Display.ErrorsOnly, "beta-tags", ctx.RepoRoot);
            var tags = result.Output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line[(line.LastIndexOf('/') + 1)..]);
            var next = ReleaseVersion.NextBeta(tags);
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "next-beta.txt"), next + "\n");
            Output.PrintInfo($"next-beta.txt: {next}");
        });

        TargetRegistry.Define("beta-prepare", "Check Scribe paths and write the beta manifest and release notes", () =>
        {
            var version = BetaManifest.RequireVersion(ctx.PackageVersion);
            BetaManifest.Validate(ctx.RepoRoot, ctx.Inventory);
            ctx.Inventory.Write(directory, version, Commit(ctx));
            ReleasePages.WriteReleaseNotes(ctx, version, Path.Combine(directory, "release-notes.md"));
        });

        TargetRegistry.Define("beta-pack", "Pack and check the staged beta binaries without rebuilding", () => PackBeta(ctx));
        TargetRegistry.Define("beta-test", "Check version parsing, beta selection and feed ordering", BetaTests.Run);
    }

    static string Commit(ToolchainContext ctx) =>
        Exec.RunOrFail("git", "rev-parse HEAD", Exec.Display.ErrorsOnly, "release-commit", ctx.RepoRoot).Output.Trim();

    static void PackBeta(ToolchainContext ctx)
    {
        var version = BetaManifest.RequireVersion(ctx.PackageVersion);
        var inventory = ctx.Inventory;
        var stage = Path.Combine(ctx.ArtifactsDir, "beta");
        BetaPackages.Stage(ctx.RepoRoot, stage, inventory.PackInputs);
        var notice = ReleasePages.ReadBetaNotice(ctx.RepoRoot);
        PackageTargets.Pack(ctx, new(version, version, notice), $"-p:YubiKitBetaVersion={version}");
        BetaPackages.CheckSet(ctx.PackagesDir, inventory.Assemblies.Keys, version);

        var commit = Commit(ctx);
        foreach (var (name, path) in inventory.Assemblies)
        {
            BetaPackages.CheckPackage(ctx.PackagesDir, stage, name, Path.Combine(ctx.RepoRoot, path), version, commit, inventory.Framework, notice);
            Output.PrintInfo($"Checked {name}.{version} and symbols");
        }
    }
}
