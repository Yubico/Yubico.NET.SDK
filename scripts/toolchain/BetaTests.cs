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
        ReleaseInventoryTests.Run();
        ReleasePageTests.Run();
        Action[] tests = [NumberedBetasOnly, NextBetaUsesOnlyCurrentTags, CurrentNightliesOnly, HistoricalFeedVersions, NumericFeedOrder,
            ManifestInventory, StageCopiesSelectedAssembly,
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
        var prefix = ReleaseVersion.Prefix;
        var beta = $"{prefix}-beta.1";
        Expect(BetaManifest.RequireVersion(beta) == beta, "Accept a numbered beta for the current prefix.");
        foreach (var invalid in new[] { null, prefix, $"{prefix}-dev", $"{prefix}-alpha.1", $"{prefix}-nightly.1.1",
                     $"{prefix}-beta.0", $"{prefix}-beta.01", $"{beta}/other", $"{beta}\n", $"{OtherPrefix}-beta.1" })
        {
            Reject(() => BetaManifest.RequireVersion(invalid), $"{prefix}-beta.N");
        }
    }

    static string OtherPrefix => ReleaseVersion.Prefix == "1.2.3" ? "1.2.4" : "1.2.3";

    static void NextBetaUsesOnlyCurrentTags()
    {
        var prefix = ReleaseVersion.Prefix;
        Expect(ReleaseVersion.NextBeta([]) == $"{prefix}-beta.1", "Start each product version at beta.1.");
        string[] tags = [$"{prefix}-beta.9", $"{prefix}-beta.10", $"{OtherPrefix}-beta.99", $"{prefix}-beta.012", $"{prefix}-rc.20"];
        Expect(ReleaseVersion.NextBeta(tags) == $"{prefix}-beta.11", "Select the next numbered beta numerically.");
    }

    static void CurrentNightliesOnly()
    {
        var prefix = ReleaseVersion.Prefix;
        Expect(ReleaseVersion.IsNightly($"{prefix}-nightly.90000000015.2"), "Accept a current nightly.");
        foreach (var invalid in new[] { null, $"{prefix}-nightly.1", $"{prefix}-nightly.1.0",
                     $"{prefix}-nightly.01.1", $"{prefix}-nightly.1.1\n", $"{OtherPrefix}-nightly.1.1" })
            Expect(!ReleaseVersion.IsNightly(invalid), $"Reject {invalid} as a current nightly.");
    }

    static void HistoricalFeedVersions()
    {
        var alpha = $"{OtherPrefix}-alpha.149";
        var nightly = $"{OtherPrefix}-nightly.90000000015.1";
        Expect(ReleaseVersion.IsFeedVersion(alpha) && !ReleaseVersion.IsHistoricalNightly(alpha),
            "Keep historical alpha packages distinct from nightlies.");
        Expect(ReleaseVersion.IsFeedVersion(nightly) && ReleaseVersion.IsHistoricalNightly(nightly),
            "Keep nightly packages after the product prefix changes.");
        foreach (var invalid in new[] { "01.2.3-alpha.1", "1.2-alpha.1", "1.2.3.4-alpha.1", "1.2.3-alpha.1.1",
                     "1.2.3-nightly.1.01", "1.2.3-nightly.1.1+meta", "1.2.3-beta.1", "1.2.3-dev" })
            Expect(!ReleaseVersion.IsFeedVersion(invalid) && !ReleaseVersion.IsHistoricalNightly(invalid),
                $"Reject {invalid} from feed history.");
    }

    static void NumericFeedOrder()
    {
        string[] ordered = ["1.2.99-nightly.99.1", "1.10.0-alpha.9", "1.10.0-alpha.10", "1.10.0-nightly.9.1",
            "1.10.0-nightly.10.2", "1.10.0-nightly.10.10", "1.10.0-nightly.9223372036854775807.1",
            "1.10.0-nightly.9223372036854775808.1", "9.0.0-nightly.1.1", "10.0.0-alpha.1"];
        for (var i = 1; i < ordered.Length; i++)
        {
            Expect(ReleaseVersion.Compare(ordered[i - 1], ordered[i]) < 0 &&
                ReleaseVersion.Compare(ordered[i], ordered[i - 1]) > 0,
                $"Order {ordered[i - 1]} before {ordered[i]}.");
        }

        Expect(ReleaseVersion.Compare(ordered[^1], ordered[^1]) == 0, "Equal feed versions compare equal.");
    }

    static void ManifestInventory() => InTemp(root =>
    {
        var manifest = Path.Combine(root, ".github", "scribe", "sdk-assemblies.yaml");
        Directory.CreateDirectory(Path.GetDirectoryName(manifest) ?? throw new InvalidOperationException());
        File.WriteAllText(manifest, $"files:\n  - {AssemblyPath}\n");
        Expect(BetaManifest.Read(root).SequenceEqual([AssemblyPath]), "Read the exact relative signing paths.");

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

        BetaPackages.Stage(root, stage, [(AssemblyPath, Path.GetRelativePath(root, intermediateFile))]);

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
        const string notice = "Beta - evaluation only";
        var page = $"<!-- release-notice:start -->\n{notice}\n<!-- release-notice:end -->\ndotnet add package {Name} --version {Version}\n/blob/{Version}/";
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
            BetaPackages.CheckPackage(root, root, Name, dll, Version, "selected", "net10.0", notice);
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
        var config = ConsumerProject.Sources(null, [Name]);
        Expect(Values(config, "packageSources", "add", "value").SequenceEqual(["https://api.nuget.org/v3/index.json"]),
            "Public consumption must not fall back to staged packages.");
        Expect(Values(config, "packageSourceMapping", "packageSource", "key").SequenceEqual(["nuget.org"]),
            "Public consumption maps only to NuGet.org.");

        config = ConsumerProject.Sources(localFeed, [Name]);
        Expect(Values(config, "packageSources", "add", "value").Contains(localFeed),
            "Local consumption restores from the staged package directory.");
        Expect(config.Descendants("packageSource").Single(e => (string?)e.Attribute("key") == "candidate")
            .Elements("package").Any(e => (string?)e.Attribute("pattern") == Name),
            "Local consumption must use the staged feed for YubiKit packages.");

        var project = ConsumerProject.Create(Path.Combine(root, "NuGet.Config"), [Name], Version, "net10.0");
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
