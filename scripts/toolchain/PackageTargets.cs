// Part of toolchain.cs, pulled in through #:include. See TOOLCHAIN.md.

using static Output;

static class PackageTargets
{
    public static void Register(ToolchainContext ctx)
    {
        TargetRegistry.Define("pack", "Create NuGet packages in artifacts/packages", ["build"], Pack);
        TargetRegistry.Define("pack-existing", "Pack existing release assemblies without rebuilding", () =>
        {
            if (ctx.EmbedSymbols)
                throw new ToolchainException("Embedding symbols requires a rebuild. Use pack instead.");
            Pack();
        });

        void Pack()
        {
            PrintHeader("Creating NuGet packages");

            Directory.CreateDirectory(ctx.PackagesDir);

            var beta = Environment.GetEnvironmentVariable("YubiKitBetaVersion");
            var isBeta = !string.IsNullOrEmpty(beta);
            var isNightly = ReleaseVersion.IsNightly(ctx.PackageVersion);
            var inventory = ctx.Inventory;
            var revision = isNightly
                ? Exec.RunOrFail("git", "rev-parse HEAD", Exec.Display.ErrorsOnly, "nightly-commit", workingDirectory: ctx.RepoRoot).Output.Trim()
                : isBeta ? beta : null;
            var docsArg = isNightly ? $"-p:YubiKitDocsBranch={revision}" : ctx.IncludeDocs ? "" : "-p:GenerateDocumentationFile=false";
            var edition = new ReleasePages.Edition(isBeta ? beta : ctx.PackageVersion, revision,
                isBeta ? ReleasePages.ReadBetaNotice(ctx.RepoRoot) : ReleasePages.DevelopmentNotice(isNightly),
                IsNightly: isNightly && !isBeta);

            // Sleet has no symbol server. Embedding debug symbols requires recompilation.
            var symbolsArg = ctx.EmbedSymbols ? "/p:DebugType=embedded /p:IncludeSymbols=false" : "";

            foreach (var (project, packageId) in inventory.Projects)
            {
                StageReadme(ctx, project, packageId, edition);
                Dotnet.Run($"pack {project} -c {Conventions.Configuration} --no-build -o {ctx.PackagesDir}{ctx.VersionArgument} {docsArg} {symbolsArg}", $"pack-{ProjectDiscovery.ShortName(project)}");
                PrintInfo($"Packed {ProjectDiscovery.ShortName(project)}");
            }

            var packages = Directory.GetFiles(ctx.PackagesDir, "*.nupkg");
            PrintInfo($"Created {packages.Length} package(s) in {ctx.PackagesDir}");
        }

        TargetRegistry.Define("setup-feed", "Register the local NuGet feed as a package source", () =>
        {
            PrintHeader("Setting up local NuGet feed");

            Directory.CreateDirectory(ctx.NugetFeedPath);

            var (exitCode, sources) = Dotnet.Capture(["nuget", "list", "source"]);
            if (exitCode != 0)
                PrintWarn($"Could not list NuGet sources (exit code {exitCode}); adding the source anyway");

            if (exitCode == 0 && sources.Contains(ctx.NugetFeedName))
            {
                PrintInfo($"NuGet source already exists: {ctx.NugetFeedName}");
                return;
            }

            Dotnet.Run($"nuget add source {ctx.NugetFeedPath} -n {ctx.NugetFeedName}", "nuget-add-source");
            PrintInfo($"Added NuGet source: {ctx.NugetFeedName}");
        });

        TargetRegistry.Define("publish", "Push packages to the local feed", ["pack", "setup-feed"], () =>
        {
            PrintHeader(ctx.DryRun ? "Dry run - packages to publish" : "Publishing packages");

            var packages = Directory.GetFiles(ctx.PackagesDir, "*.nupkg");
            PublishPackages(packages, ctx.DryRun, ctx.NugetFeedName, package =>
            {
                Dotnet.Run($"nuget push {package} -s {ctx.NugetFeedName} --skip-duplicate", $"push-{Path.GetFileNameWithoutExtension(package)}");
            });
        });
    }

    static void StageReadme(ToolchainContext ctx, string project, string packageId, ReleasePages.Edition edition)
    {
        var source = ReleasePages.ModuleReadmePath(ctx.RepoRoot, project);
        var page = ReleasePages.Render(ProjectDiscovery.RepoRelative(ctx.RepoRoot, source), File.ReadAllText(source), packageId, ctx.Inventory.DocsBranch, edition);
        var directory = Directory.CreateDirectory(Path.Combine(ctx.ArtifactsDir, "package-pages"));
        File.WriteAllText(Path.Combine(directory.FullName, Path.GetFileNameWithoutExtension(project) + ".md"), page);
    }

    static void PublishPackages(string[] packages, bool dryRun, string feedLabel, Action<string> pushAction)
    {
        if (packages.Length == 0)
        {
            Console.WriteLine("No packages found to publish");
            return;
        }

        foreach (var package in packages)
        {
            var packageName = Path.GetFileName(package);
            if (dryRun)
            {
                Console.WriteLine($"  Would publish to {feedLabel}: {packageName}");
            }
            else
            {
                Console.WriteLine($"\nPublishing: {packageName}");
                pushAction(package);
                PrintInfo($"Published {packageName}");
            }
        }

        if (dryRun)
            Console.WriteLine($"\n(Dry run - no packages were actually published)");
    }
}
