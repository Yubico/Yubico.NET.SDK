// Part of toolchain.cs, pulled in through #:include. See TOOLCHAIN.md.

using System.Xml.Linq;

static class BetaConsumer
{
    public static void Run(ToolchainContext ctx, bool usePublicFeed)
    {
        var version = BetaManifest.RequireVersion(ctx.PackageVersion);
        var modules = BetaManifest.Read(ctx.RepoRoot).Keys.ToArray();
        var root = Directory.CreateDirectory(Path.Combine(ctx.ArtifactsDir, $"beta-consumer-{Guid.NewGuid():N}"));
        try
        {
            // Keep the consumer independent of the repository's build settings.
            foreach (var file in new[] { "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props" })
                File.WriteAllText(Path.Combine(root.FullName, file), "<Project />");

            var config = Path.Combine(root.FullName, "NuGet.Config");
            Sources(ctx.PackagesDir, usePublicFeed).Save(config);
            var cache = Path.Combine(root.FullName, "cache");
            foreach (var module in modules)
                RunProject(Path.Combine(root.FullName, module), config, cache, [module], version);

            RunProject(Path.Combine(root.FullName, "all"), config, cache, modules, version);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    public static XElement Sources(string packagesDir, bool usePublicFeed)
    {
        var sources = new XElement("packageSources", new XElement("clear"));
        var mapping = new XElement("packageSourceMapping", new XElement("clear"));
        if (!usePublicFeed)
        {
            sources.Add(new XElement("add", new XAttribute("key", "beta"), new XAttribute("value", packagesDir)));
            mapping.Add(Map("beta", "Yubico.YubiKit.*"));
        }

        sources.Add(new XElement("add", new XAttribute("key", "nuget.org"),
            new XAttribute("value", "https://api.nuget.org/v3/index.json")));
        mapping.Add(Map("nuget.org", "*"));
        return new XElement("configuration", sources, mapping, new XElement("fallbackPackageFolders", new XElement("clear")));
    }

    static XElement Map(string source, string pattern) =>
        new("packageSource", new XAttribute("key", source), new XElement("package", new XAttribute("pattern", pattern)));

    public static XElement Project(string config, string[] modules, string version) =>
        new("Project", new XAttribute("Sdk", "Microsoft.NET.Sdk"),
            new XElement("PropertyGroup",
                new XElement("OutputType", "Exe"),
                new XElement("TargetFramework", "net10.0"),
                new XElement("TreatWarningsAsErrors", "true"),
                new XElement("RestoreConfigFile", config)),
            new XElement("ItemGroup", modules.Select(module =>
                new XElement("PackageReference", new XAttribute("Include", module), new XAttribute("Version", $"[{version}]")))));

    static void RunProject(string directory, string config, string cache, string[] modules, string version)
    {
        Directory.CreateDirectory(directory);
        Project(config, modules, version).Save(Path.Combine(directory, "Consumer.csproj"));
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
        BetaTargets.RunDotnet(directory, "NUGET_PACKAGES", cache, ["run", "--", .. modules]);
    }
}
