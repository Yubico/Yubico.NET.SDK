// Part of toolchain.cs, pulled in through #:include. See TOOLCHAIN.md.

using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;

static class BetaPackages
{
    static readonly Regex s_coreProperties = new(@"\Apackage/services/metadata/core-properties/[a-zA-Z0-9-]+\.psmdcp\z");

    public static void Stage(string repoRoot, string stageDir, IEnumerable<string> assemblies)
    {
        Directory.CreateDirectory(stageDir);
        foreach (var path in assemblies)
        {
            var assembly = new FileInfo(Path.Combine(repoRoot, path));
            var project = assembly.Directory?.Parent?.Parent?.Parent
                ?? throw new ToolchainException($"Cannot locate the project directory for {path}.");
            // Pack can read either build output. Keep a separate copy for the later byte comparison.
            assembly.CopyTo(Path.Combine(project.FullName, "obj", "Release", "net10.0", assembly.Name), overwrite: true);
            assembly.CopyTo(Path.Combine(stageDir, assembly.Name), overwrite: true);
        }
    }

    public static void CheckSet(string packagesDir, IEnumerable<string> names, string version)
    {
        var expected = names.SelectMany(name => new[] { $"{name}.{version}.nupkg", $"{name}.{version}.snupkg" });
        var actual = Directory.EnumerateFileSystemEntries(packagesDir).Select(Path.GetFileName).ToArray();
        var missing = expected.Except(actual, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var unexpected = actual.Except(expected, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (missing.Length > 0 || unexpected.Length > 0)
            throw new ToolchainException($"Missing packages: [{string.Join(", ", missing)}]; unexpected packages: [{string.Join(", ", unexpected)}].");
    }

    public static void CheckPackage(string packagesDir, string stageDir, string name, string assemblyPath, string version, string commit)
    {
        var prefix = Path.Combine(packagesDir, $"{name}.{version}");
        var spec = name + ".nuspec";
        var library = $"lib/net10.0/{name}";
        using (var package = ZipFile.OpenRead(prefix + ".nupkg"))
        {
            CheckContents(package, prefix + ".nupkg", [spec, "README.md", library + ".dll", library + ".xml"]);
            using var manifest = OpenEntry(package, spec);
            CheckMetadata(XDocument.Load(manifest), name, version, commit);
            using var readme = new StreamReader(OpenEntry(package, "README.md"));
            CheckReadme(readme.ReadToEnd(), name, version);

            var assembly = Path.Combine(stageDir, Path.GetFileName(assemblyPath));
            if (!MatchesFile(package, library + ".dll", assembly))
                throw new ToolchainException($"{name}: packing changed the assembly.");
        }

        using var symbols = ZipFile.OpenRead(prefix + ".snupkg");
        CheckContents(symbols, prefix + ".snupkg", [spec, library + ".pdb"]);
        if (!MatchesFile(symbols, library + ".pdb", Path.ChangeExtension(assemblyPath, ".pdb")))
            throw new ToolchainException($"{name}: unexpected debug symbols.");
    }

    static void CheckContents(ZipArchive archive, string path, string[] expected)
    {
        var payload = archive.Entries.Select(entry => entry.FullName)
            .Where(name => name is not ("[Content_Types].xml" or "_rels/.rels") && !s_coreProperties.IsMatch(name))
            .Order(StringComparer.Ordinal).ToArray();
        if (!payload.SequenceEqual(expected.Order(StringComparer.Ordinal)))
            throw new ToolchainException($"{path}: unexpected package contents: {string.Join(", ", payload)}.");
    }

    static void CheckMetadata(XDocument document, string name, string version, string commit)
    {
        var metadata = document.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "metadata")
            ?? throw new ToolchainException($"{name}: missing package metadata.");
        XElement? Element(string key) => metadata.Elements().FirstOrDefault(e => e.Name.LocalName == key);

        (string Key, string Value)[] expected =
        [
            ("id", name), ("version", version), ("authors", "Yubico"), ("license", "Apache-2.0"),
            ("projectUrl", $"https://github.com/Yubico/Yubico.NET.SDK/tree/{version}"), ("readme", "README.md"),
        ];
        foreach (var (key, value) in expected)
        {
            var actual = Element(key)?.Value;
            if (actual != value)
                throw new ToolchainException($"{name}: expected {key}={value}, found {actual ?? "no value"}.");
        }

        if ((string?)Element("repository")?.Attribute("commit") != commit ||
            Element("releaseNotes")?.Value.Contains("Beta", StringComparison.Ordinal) != true)
            throw new ToolchainException($"{name}: incorrect source revision or release notes.");

        foreach (var dependency in metadata.Descendants().Where(e => e.Name.LocalName == "dependency"))
            CheckDependency(dependency, version);
    }

    static void CheckDependency(XElement dependency, string version)
    {
        var id = (string?)dependency.Attribute("id") ?? throw new ToolchainException("A dependency has no package ID.");
        var actual = (string?)dependency.Attribute("version") ?? throw new ToolchainException($"{id}: missing dependency version.");
        if (id.StartsWith("Yubico.YubiKit.", StringComparison.Ordinal) && actual != version)
            throw new ToolchainException($"{id} requires {actual}, expected {version}.");
    }

    static void CheckReadme(string page, string name, string version)
    {
        if (page.Contains("alpha", StringComparison.OrdinalIgnoreCase) ||
            !page.Contains($"package {name} --version {version}", StringComparison.Ordinal) ||
            !page.Contains($"/blob/{version}/", StringComparison.Ordinal) ||
            !page.Contains("Beta - not for production", StringComparison.Ordinal))
            throw new ToolchainException($"{name}: check the beta disclaimer, links and install command.");
    }

    static ZipArchiveEntry Entry(ZipArchive archive, string name) =>
        archive.GetEntry(name) ?? throw new ToolchainException($"Missing package entry: {name}.");

    static Stream OpenEntry(ZipArchive archive, string name) => Entry(archive, name).Open();

    static bool MatchesFile(ZipArchive archive, string entryName, string filePath)
    {
        var entry = Entry(archive, entryName);
        using var file = File.OpenRead(filePath);
        if (entry.Length != file.Length)
            return false;

        using var content = entry.Open();
        Span<byte> expected = stackalloc byte[512];
        Span<byte> actual = stackalloc byte[512];
        int count;
        while ((count = file.Read(expected)) > 0)
        {
            content.ReadExactly(actual[..count]);
            if (!actual[..count].SequenceEqual(expected[..count]))
                return false;
        }

        return content.ReadByte() == -1;
    }
}
