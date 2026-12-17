// Part of toolchain.cs, pulled in through #:include. See TOOLCHAIN.md.

static class BetaConsumer
{
    public static void Run(ToolchainContext ctx, bool usePublicFeed)
    {
        var version = BetaManifest.RequireVersion(ctx.PackageVersion);
        var inventory = ctx.Inventory;
        var root = Directory.CreateDirectory(Path.Combine(ctx.ArtifactsDir, $"beta-consumer-{Guid.NewGuid():N}"));
        try
        {
            // Keep the consumer independent of the repository's build settings.
            foreach (var file in new[] { "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props" })
                File.WriteAllText(Path.Combine(root.FullName, file), "<Project />");

            var config = Path.Combine(root.FullName, "NuGet.Config");
            ConsumerProject.Sources(usePublicFeed ? null : ctx.PackagesDir, inventory.Assemblies.Keys).Save(config);
            var cache = Path.Combine(root.FullName, "cache");
            foreach (var module in inventory.Assemblies)
                RunProject(Path.Combine(root.FullName, module.Key), config, cache, [module], version, inventory.Framework);

            RunProject(Path.Combine(root.FullName, "all"), config, cache, [.. inventory.Assemblies], version, inventory.Framework);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    static void RunProject(string directory, string config, string cache, KeyValuePair<string, string>[] modules, string version, string framework)
    {
        Directory.CreateDirectory(directory);
        ConsumerProject.Create(config, modules.Select(module => module.Key), version, framework).Save(Path.Combine(directory, "Consumer.csproj"));
        File.WriteAllText(Path.Combine(directory, "Program.cs"), $$"""
            using System.Reflection;
            foreach (var name in args)
            {
                var assembly = Assembly.Load(name);
                var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
                if (version?.Split('+')[0] != "{{version}}" || assembly.GetExportedTypes().Length == 0)
                    throw new System.InvalidOperationException($"Unexpected assembly: {name} {version}");
                System.Console.WriteLine($"Loaded {name} {version}");
            }
            """);
        BetaTargets.RunDotnet(directory, "NUGET_PACKAGES", cache,
            ["run", "--", .. modules.Select(module => Path.GetFileNameWithoutExtension(module.Value))]);
    }
}
