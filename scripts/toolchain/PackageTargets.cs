// Part of toolchain.cs, pulled in through #:include. See TOOLCHAIN.md.

using static Output;

static class PackageTargets
{
    public static void Register(ToolchainContext ctx)
    {
        TargetRegistry.Define("pack", "Create NuGet packages in artifacts/packages", ["build"], PackConfigured);
        TargetRegistry.Define("pack-existing", "Pack existing release assemblies without rebuilding", () =>
        {
            if (ctx.EmbedSymbols)
                throw new ToolchainException("Embedding symbols requires a rebuild. Use pack instead.");
            PackConfigured();
        });

        void PackConfigured()
        {
            var beta = Environment.GetEnvironmentVariable("YubiKitBetaVersion");
            var isBeta = !string.IsNullOrEmpty(beta);
            var isNightly = ReleaseVersion.IsNightly(ctx.PackageVersion);
            var revision = isNightly
                ? Exec.RunOrFail("git", "rev-parse HEAD", Exec.Display.ErrorsOnly, "nightly-commit", workingDirectory: ctx.RepoRoot).Output.Trim()
                : isBeta ? beta : null;
            var docsArg = isNightly ? $"-p:YubiKitDocsBranch={revision}" : ctx.IncludeDocs ? "" : "-p:GenerateDocumentationFile=false";
            var edition = new ReleasePages.Edition(isBeta ? beta : ctx.PackageVersion, revision,
                isBeta ? ReleasePages.ReadBetaNotice(ctx.RepoRoot) : ReleasePages.DevelopmentNotice(isNightly),
                IsNightly: isNightly && !isBeta);

            // Sleet has no symbol server. Embedding debug symbols requires recompilation.
            var symbolsArg = ctx.EmbedSymbols ? "/p:DebugType=embedded /p:IncludeSymbols=false" : "";

            Pack(ctx, edition, $"{ctx.VersionArgument} {docsArg} {symbolsArg}");
        }
    }

    public static void Pack(ToolchainContext ctx, ReleasePages.Edition edition, string properties)
    {
        PrintHeader("Creating NuGet packages");
        Directory.CreateDirectory(ctx.PackagesDir);
        foreach (var (project, packageId) in ctx.Inventory.Projects)
        {
            StageReadme(ctx, project, packageId, edition);
            Dotnet.Run($"pack {project} -c {Conventions.Configuration} --no-build -o {ctx.PackagesDir} {properties}", $"pack-{ProjectDiscovery.ShortName(project)}");
            PrintInfo($"Packed {ProjectDiscovery.ShortName(project)}");
        }
        PrintInfo($"Created {ctx.Inventory.Projects.Count} package(s) in {ctx.PackagesDir}");
    }

    static void StageReadme(ToolchainContext ctx, string project, string packageId, ReleasePages.Edition edition)
    {
        var source = ReleasePages.ModuleReadmePath(ctx.RepoRoot, project);
        var page = ReleasePages.Render(ProjectDiscovery.RepoRelative(ctx.RepoRoot, source), File.ReadAllText(source), packageId, ctx.Inventory.DocsBranch, edition);
        var directory = Directory.CreateDirectory(Path.Combine(ctx.ArtifactsDir, "package-pages"));
        File.WriteAllText(Path.Combine(directory.FullName, Path.GetFileNameWithoutExtension(project) + ".md"), page);
    }
}
