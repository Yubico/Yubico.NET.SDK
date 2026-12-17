// Part of toolchain.cs, pulled in through #:include. See TOOLCHAIN.md.

using System.IO.Compression;
using System.Xml.Linq;

static class BetaTests
{
    const string Name = "Yubico.YubiKit.Core";
    const string Version = "2.0.0-beta.1";
    const string Library = "lib/net10.0/" + Name;
    const string AssemblyPath = "src/Core/src/bin/Release/net10.0/" + Name + ".dll";

    public static void Run()
    {
        Action[] tests = [NumberedBetasOnly, ManifestInventory, StageCopiesSelectedAssembly,
            PackageSetMustMatch, PackageMustMatchSelectedBuild, PublicRestoreUsesOnlyNugetOrg];
        foreach (var test in tests)
        {
            test();
            Output.PrintInfo($"Passed {test.Method.Name}");
        }

        Output.PrintInfo($"Beta checks: {tests.Length} passed");
    }

    static void NumberedBetasOnly()
    {
        Expect(BetaManifest.RequireVersion(Version) == Version, "Accept a numbered beta.");
        foreach (var invalid in new[] { null, "2.0.0", "2.0.0-alpha.1", "2.0.0-beta.0", "2.0.0-beta.01",
                     "2.0.0-beta.1/other", "2.0.0-beta.1\n" })
        {
            Reject(() => BetaManifest.RequireVersion(invalid), "2.0.0-beta.N");
        }
    }

    static void ManifestInventory() => InTemp(root =>
    {
        var manifest = Path.Combine(root, ".github", "scribe", "sdk-assemblies.yaml");
        Directory.CreateDirectory(Path.GetDirectoryName(manifest) ?? throw new InvalidOperationException());
        File.WriteAllText(manifest, $"files:\n  - {AssemblyPath}\n");
        var assemblies = BetaManifest.Read(root);
        BetaManifest.WriteInventory(root, "packages.txt", assemblies.Keys);
        BetaManifest.WriteInventory(root, "assemblies.txt", assemblies.Values);
        Expect(File.ReadAllLines(Path.Combine(root, "packages.txt")).SequenceEqual([Name]),
            "Write package names for preflight.");
        Expect(File.ReadAllLines(Path.Combine(root, "assemblies.txt")).SequenceEqual([AssemblyPath]),
            "Write the exact relative signing paths.");

        File.AppendAllText(manifest, $"  - {AssemblyPath}\n");
        Reject(() => BetaManifest.Read(root), "distinct assemblies");
    });

    static void StageCopiesSelectedAssembly() => InTemp(root =>
    {
        var assembly = Path.Combine(root, AssemblyPath);
        var intermediate = Path.Combine(root, "src/Core/src/obj/Release/net10.0");
        var stage = Path.Combine(root, "beta");
        Directory.CreateDirectory(Path.GetDirectoryName(assembly) ?? throw new InvalidOperationException());
        Directory.CreateDirectory(intermediate);
        var intermediateFile = Path.Combine(intermediate, Name + ".dll");
        File.WriteAllText(assembly, "signed");
        File.WriteAllText(intermediateFile, "unsigned");

        BetaPackages.Stage(root, stage, [AssemblyPath]);

        Expect(File.ReadAllText(assembly) == "signed", "Leave the signing output unchanged.");
        Expect(File.ReadAllText(intermediateFile) == "signed", "Replace the unsigned packing input.");
        Expect(File.ReadAllText(Path.Combine(stage, Name + ".dll")) == "signed", "Keep an exact staged copy.");
    });

    static void PackageSetMustMatch() => InTemp(root =>
    {
        var prefix = Path.Combine(root, $"{Name}.{Version}");
        File.WriteAllText(prefix + ".nupkg", "");
        Reject(() => BetaPackages.CheckSet(root, [Name], Version), ".snupkg");
        File.WriteAllText(prefix + ".snupkg", "");
        BetaPackages.CheckSet(root, [Name], Version);
        File.WriteAllText(Path.Combine(root, "Other.nupkg"), "");
        Reject(() => BetaPackages.CheckSet(root, [Name], Version), "Other.nupkg");
    });

    static void PackageMustMatchSelectedBuild() => InTemp(root =>
    {
        var dll = Path.Combine(root, Name + ".dll");
        File.WriteAllText(dll, "assembly");
        File.WriteAllText(Path.ChangeExtension(dll, ".pdb"), "symbols");
        var spec = $"""
            <package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
              <metadata>
                <id>{Name}</id><version>{Version}</version><authors>Yubico</authors>
                <license>Apache-2.0</license><readme>README.md</readme>
                <projectUrl>https://github.com/Yubico/Yubico.NET.SDK/tree/{Version}</projectUrl>
                <repository commit="selected"/><releaseNotes>Beta</releaseNotes>
                <dependencies><group targetFramework="net10.0">
                  <dependency id="Yubico.YubiKit.Management" version="{Version}" />
                  <dependency id="External" version="1.0.0" />
                </group></dependencies>
              </metadata>
            </package>
            """;
        var page = $"Beta - not for production\ndotnet add package {Name} --version {Version}\n/blob/{Version}/";
        var entries = new Dictionary<string, string>
        {
            [Name + ".nuspec"] = spec,
            ["README.md"] = page,
            [Library + ".dll"] = "assembly",
            [Library + ".xml"] = "docs",
            [Library + ".pdb"] = "symbols",
            ["[Content_Types].xml"] = "",
            ["_rels/.rels"] = "",
            ["package/services/metadata/core-properties/abc-123.psmdcp"] = "",
        };

        void Verify(string? path = null, string? content = null)
        {
            var payload = new Dictionary<string, string>(entries);
            if (path is not null && content is not null)
                payload[path] = content;
            var prefix = Path.Combine(root, $"{Name}.{Version}");
            WriteArchive(prefix + ".nupkg", payload.Where(e => e.Key != Library + ".pdb"));
            WriteArchive(prefix + ".snupkg", payload.Where(e => e.Key == Library + ".pdb" || e.Key == Name + ".nuspec"));
            BetaPackages.CheckPackage(root, root, Name, dll, Version, "selected");
        }

        Verify();
        (string Path, string Content, string Reason)[] changes =
        [
            (Name + ".nuspec", spec.Replace("selected", "other", StringComparison.Ordinal), "revision"),
            (Name + ".nuspec", spec.Replace("Apache-2.0", "MIT", StringComparison.Ordinal), "license"),
            (Name + ".nuspec", spec.Replace($"version=\"{Version}\"", "version=\"2.0.0-alpha.2\"", StringComparison.Ordinal), "Management"),
            ("README.md", page.Replace("Beta", "Alpha", StringComparison.Ordinal), "disclaimer"),
            (Library + ".dll", "rebuilt!", "assembly"),
            (Library + ".pdb", "another", "symbols"),
            ("build/Other.targets", "extra", "unexpected package contents"),
        ];
        foreach (var change in changes)
            Reject(() => Verify(change.Path, change.Content), change.Reason);
    });

    static void PublicRestoreUsesOnlyNugetOrg() => InTemp(root =>
    {
        var localFeed = Path.Combine(root, "local & beta");
        var config = BetaConsumer.Sources(localFeed, usePublicFeed: true);
        Expect(Values(config, "packageSources", "add", "value").SequenceEqual(["https://api.nuget.org/v3/index.json"]),
            "Public consumption must not fall back to staged packages.");
        Expect(Values(config, "packageSourceMapping", "packageSource", "key").SequenceEqual(["nuget.org"]),
            "Public consumption maps only to NuGet.org.");

        config = BetaConsumer.Sources(localFeed, usePublicFeed: false);
        Expect(Values(config, "packageSources", "add", "value").Contains(localFeed),
            "Local consumption restores from the staged package directory.");
        Expect(config.Descendants("packageSource").Single(e => (string?)e.Attribute("key") == "beta")
            .Elements("package").Any(e => (string?)e.Attribute("pattern") == "Yubico.YubiKit.*"),
            "Local consumption must use the staged feed for YubiKit packages.");

        var project = BetaConsumer.Project(Path.Combine(root, "NuGet.Config"), [Name], Version);
        Expect(Values(project, "ItemGroup", "PackageReference", "Version").SequenceEqual([$"[{Version}]"]),
            "Consumers must restore the exact beta version.");
    });

    static IEnumerable<string?> Values(XElement element, string section, string item, string attribute) =>
        element.Elements(section).Elements(item).Select(e => (string?)e.Attribute(attribute));

    static void WriteArchive(string path, IEnumerable<KeyValuePair<string, string>> entries)
    {
        File.Delete(path);
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, content) in entries)
        {
            using var writer = new StreamWriter(archive.CreateEntry(name).Open());
            writer.Write(content);
        }
    }

    static void InTemp(Action<string> action)
    {
        var directory = Directory.CreateTempSubdirectory("yubikit-beta-test-");
        try
        {
            action(directory.FullName);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    static void Expect(bool isExpected, string message)
    {
        if (!isExpected)
            throw new ToolchainException(message);
    }

    static void Reject(Action action, string reason)
    {
        try
        {
            action();
        }
        catch (ToolchainException ex) when (ex.Message.Contains(reason, StringComparison.Ordinal))
        {
            return;
        }

        throw new ToolchainException($"Expected beta validation to reject: {reason}");
    }
}
