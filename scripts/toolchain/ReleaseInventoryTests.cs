// Part of toolchain.cs, pulled in through #:include. See TOOLCHAIN.md.

static class ReleaseInventoryTests
{
    const string Framework = "net9.0";
    const string Package = "Yubico.YubiKit.Sample";
    const string Assembly = "src/Sample/src/bin/Release/net9.0/SampleAssembly.dll";

    public static void Run()
    {
        Action[] tests = [EvaluatedInventoryUsesAlternateFramework, SigningManifestMustIncludeEveryAssembly];
        foreach (var test in tests)
        {
            test();
            Output.PrintInfo($"Passed {test.Method.Name}");
        }

        Output.PrintInfo($"Release inventory checks: {tests.Length} passed");
    }

    static void EvaluatedInventoryUsesAlternateFramework() => WithProjects((root, projects) =>
    {
        var inventory = ReleaseInventory.Discover(root, projects);
        var stage = Path.Combine(root, "release");
        var version = $"{ReleaseVersion.Prefix}-beta.1";
        inventory.Write(stage, version, "fixture-commit");

        Expect(inventory.Framework == Framework && inventory.DocsBranch == "docs-test",
            "Use the evaluated target framework and documentation branch.");
        Expect(inventory.Assemblies.Count == 1 && inventory.Assemblies[Package] == Assembly,
            "Keep only packable projects and use evaluated package IDs and assembly paths.");
        using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(stage, "manifest.json")));
        var manifest = document.RootElement;
        Expect(manifest.GetProperty("version").GetString() == version && manifest.GetProperty("commit").GetString() == "fixture-commit",
            "Bind the release inventory to the selected version and commit.");
        var package = manifest.GetProperty("packages").EnumerateArray().Single();
        Expect(package.GetProperty("id").GetString() == Package && package.GetProperty("assembly").GetString() == Assembly &&
            manifest.GetProperty("framework").GetString() == Framework, "Include only evaluated shipping outputs in the manifest.");
        Expect(manifest.GetProperty("assemblyCount").GetInt32() == 1 && manifest.GetProperty("packageFileCount").GetInt32() == 2,
            "Count one assembly and both the package and its symbols for beta signing.");

        var binary = Path.Combine(root, Assembly);
        var intermediate = Path.Combine(root, "src/Sample/src/intermediate/Release/net9.0");
        Directory.CreateDirectory(Path.GetDirectoryName(binary) ?? throw new InvalidOperationException());
        Directory.CreateDirectory(intermediate);
        File.WriteAllText(binary, "selected assembly");
        BetaPackages.Stage(root, stage, inventory.PackInputs);
        Expect(File.ReadAllText(Path.Combine(intermediate, "SampleAssembly.dll")) == "selected assembly",
            "Use the evaluated intermediate output directory when staging.");

        var consumer = ConsumerProject.Create(Path.Combine(root, "NuGet.Config"), [Package], $"{ReleaseVersion.Prefix}-beta.1", inventory.Framework);
        Expect(consumer.Element("PropertyGroup")?.Element("TargetFramework")?.Value == Framework,
            "Use the release framework for the package consumer.");
    });

    static void SigningManifestMustIncludeEveryAssembly() => WithProjects((root, projects) =>
    {
        const string secondProject = "src/Second/src/Yubico.YubiKit.Second.csproj";
        const string secondAssembly = "src/Second/src/bin/Release/net9.0/Yubico.YubiKit.Second.dll";
        WriteProject(root, secondProject, "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        var inventory = ReleaseInventory.Discover(root, [.. projects, secondProject]);
        var manifestDir = Directory.CreateDirectory(Path.Combine(root, ".github", "scribe"));
        var manifest = Path.Combine(manifestDir.FullName, "sdk-assemblies.yaml");
        File.WriteAllText(manifest, $"files:\n  - {Assembly}\n");

        try
        {
            BetaManifest.Validate(root, inventory);
            throw new InvalidOperationException("Signing accepted a manifest that omits a packable assembly.");
        }
        catch (ToolchainException ex) when (ex.Message.Contains($"Missing signing paths: [{secondAssembly}]", StringComparison.Ordinal))
        {
            File.AppendAllText(manifest, $"  - {secondAssembly}\n");
            BetaManifest.Validate(root, inventory);
        }
    });

    static void WithProjects(Action<string, string[]> test)
    {
        var directory = Directory.CreateTempSubdirectory("yubikit-release-test-");
        try
        {
            var root = directory.FullName;
            File.WriteAllText(Path.Combine(root, "Directory.Build.props"), $"""
                <Project>
                  <PropertyGroup>
                    <TargetFramework>{Framework}</TargetFramework>
                    <YubiKitDocsBranch>docs-test</YubiKitDocsBranch>
                    <BaseIntermediateOutputPath>intermediate/</BaseIntermediateOutputPath>
                    <IsPackable Condition="'$(MSBuildProjectName)' == 'Yubico.YubiKit.Excluded'">false</IsPackable>
                  </PropertyGroup>
                </Project>
                """);
            File.WriteAllText(Path.Combine(root, "Directory.Build.targets"), "<Project />");
            const string project = "src/Sample/src/Yubico.YubiKit.SampleProject.csproj";
            const string excluded = "src/Excluded/src/Yubico.YubiKit.Excluded.csproj";
            WriteProject(root, project, $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <PackageId>{Package}</PackageId>
                    <AssemblyName>SampleAssembly</AssemblyName>
                  </PropertyGroup>
                </Project>
                """);
            WriteProject(root, excluded, "<Project Sdk=\"Microsoft.NET.Sdk\" />");
            test(root, [project, excluded]);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    static void WriteProject(string root, string relativePath, string project)
    {
        var path = Path.Combine(root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? throw new InvalidOperationException());
        File.WriteAllText(path, project);
    }

    static void Expect(bool isExpected, string message)
    {
        if (!isExpected)
            throw new ToolchainException(message);
    }
}
