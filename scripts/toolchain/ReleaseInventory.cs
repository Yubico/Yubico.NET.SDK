// Part of toolchain.cs, pulled in through #:include. See TOOLCHAIN.md.

using System.Text.Json;
using System.Xml.Linq;

sealed class ReleaseInventory
{
    const string ProjectTarget = "ReadYubiKitReleaseProject";
    const string InventoryTarget = "ReadYubiKitReleaseInventory";

    public string Framework { get; }
    public string DocsBranch { get; }
    public IReadOnlyDictionary<string, string> Assemblies { get; }
    public IReadOnlyDictionary<string, string> Projects { get; }
    internal IReadOnlyList<(string Assembly, string IntermediateAssembly)> PackInputs { get; }

    sealed record Project(string Path, string Package, string Assembly, string IntermediateAssembly, string Framework, string DocsBranch);

    ReleaseInventory(Project[] entries)
    {
        Framework = CommonValue(entries.Select(project => project.Framework), "TargetFramework");
        DocsBranch = CommonValue(entries.Select(project => project.DocsBranch), "YubiKitDocsBranch");
        Assemblies = entries.ToDictionary(p => p.Package, p => p.Assembly, StringComparer.OrdinalIgnoreCase);
        Projects = entries.ToDictionary(p => p.Path, p => p.Package);
        PackInputs = entries.Select(p => (p.Assembly, p.IntermediateAssembly)).ToArray();
    }

    internal static ReleaseInventory Discover(string repoRoot, IReadOnlyList<string> projects)
    {
        var temp = Directory.CreateTempSubdirectory("yubikit-release-inventory-");
        try
        {
            var targets = Path.Combine(temp.FullName, "ReleaseInventory.targets");
            var driver = Path.Combine(temp.FullName, "ReleaseInventory.proj");
            var results = Path.Combine(temp.FullName, "inventory.json");
            File.WriteAllText(targets, $$"""
                <Project>
                  <Target Name="{{ProjectTarget}}" Returns="@(ReleaseProject)" Condition="'$(IsPackable)' == 'true'">
                    <ItemGroup>
                      <ReleaseProject Include="$(MSBuildProjectFullPath)">
                        <Framework>$(TargetFramework)</Framework>
                        <DocsBranch>$(YubiKitDocsBranch)</DocsBranch>
                        <Package>$(PackageId)</Package>
                        <Assembly>$(TargetPath)</Assembly>
                        <IntermediateAssembly>@(IntermediateAssembly)</IntermediateAssembly>
                      </ReleaseProject>
                    </ItemGroup>
                  </Target>
                </Project>
                """);
            WriteDriver(driver, repoRoot, projects);

            var (exitCode, output) = Dotnet.Capture([
                "msbuild", driver, "-nologo", "-verbosity:quiet", $"-target:{InventoryTarget}", "-getItem:ReleaseProjects",
                $"-getResultOutputFile:{results}",
                $"-property:Configuration={Conventions.Configuration}", $"-property:CustomAfterMicrosoftCommonTargets={targets}",
                $"-property:CustomAfterMicrosoftCommonCrossTargetingTargets={targets}",
            ]);
            if (exitCode != 0)
                throw new ToolchainException($"Could not evaluate the release inventory:\n{output}");

            using var json = JsonDocument.Parse(File.ReadAllText(results));
            return ReadProjects(repoRoot, json.RootElement.GetProperty("Items").GetProperty("ReleaseProjects"));
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    public void Write(string directory, string? version, string commit)
    {
        Directory.CreateDirectory(directory);
        var manifest = new
        {
            version, commit, prefix = ReleaseVersion.Prefix, framework = Framework,
            assemblyCount = Assemblies.Count,
            packageFileCount = ReleaseVersion.IsNightly(version) ? Assemblies.Count : Assemblies.Count * 2,
            packages = Assemblies.Select(pair => new { id = pair.Key, assembly = pair.Value })
        };
        File.WriteAllText(Path.Combine(directory, "manifest.json"), JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
    }

    static void WriteDriver(string driver, string repoRoot, IReadOnlyList<string> projects) =>
        new XElement("Project",
            new XElement("ItemGroup", projects.Select(project =>
                new XElement("Candidate", new XAttribute("Include", Path.GetFullPath(project, repoRoot))))),
            new XElement("Target", new XAttribute("Name", InventoryTarget),
                new XElement("MSBuild", new XAttribute("Projects", "@(Candidate)"),
                    new XAttribute("Targets", ProjectTarget),
                    new XElement("Output", new XAttribute("TaskParameter", "TargetOutputs"),
                        new XAttribute("ItemName", "ReleaseProjects")))))
        .Save(driver);

    static ReleaseInventory ReadProjects(string repoRoot, JsonElement projects)
    {
        var entries = projects.EnumerateArray().Select(project => ReadProject(repoRoot, project))
            .OrderBy(project => project.Package, StringComparer.Ordinal).ToArray();
        var packages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var project in entries)
        {
            if (!packages.Add(project.Package))
                throw new ToolchainException($"Multiple packable projects use the package ID {project.Package}.");
            if (!names.Add(Path.GetFileName(project.Assembly)))
                throw new ToolchainException($"Multiple packable projects produce an assembly named {Path.GetFileName(project.Assembly)}.");
        }

        return new ReleaseInventory(entries);
    }

    static string CommonValue(IEnumerable<string> values, string property)
    {
        var distinct = values.Distinct(StringComparer.Ordinal).ToArray();
        return distinct.Length == 1 ? distinct[0]
            : throw new ToolchainException($"Expected one {property} across all packable projects, found [{string.Join(", ", distinct)}].");
    }

    static Project ReadProject(string repoRoot, JsonElement project)
    {
        var projectPath = project.GetProperty("Identity").GetString() ?? throw new ToolchainException("A release project has no path.");
        var directory = Path.GetDirectoryName(projectPath) ?? repoRoot;
        var framework = Require("Framework");
        var assembly = RepositoryPath(repoRoot, directory, Require("Assembly"));
        var intermediate = RepositoryPath(repoRoot, directory, Require("IntermediateAssembly"));
        return new Project(RepositoryPath(repoRoot, directory, projectPath), Require("Package"), assembly, intermediate, framework, Require("DocsBranch"));

        string Require(string property) => project.TryGetProperty(property, out var value) && value.GetString() is { Length: > 0 } text
            ? text : throw new ToolchainException($"{projectPath}: release inventory needs a value for {property}.");
    }

    static string RepositoryPath(string repoRoot, string projectDirectory, string outputPath)
    {
        var fullPath = Path.GetFullPath(outputPath.Replace('\\', Path.DirectorySeparatorChar), projectDirectory);
        var path = Path.GetRelativePath(repoRoot, fullPath).Replace(Path.DirectorySeparatorChar, '/');
        return Path.IsPathRooted(path) || path == ".." || path.StartsWith("../", StringComparison.Ordinal)
            ? throw new ToolchainException($"Release output must be inside the repository: {outputPath}.") : path;
    }
}
