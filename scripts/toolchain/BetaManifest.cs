// Part of toolchain.cs, pulled in through #:include. See TOOLCHAIN.md.

using System.Text.RegularExpressions;

static class BetaManifest
{
    static readonly Regex s_assemblyPath = new(@"^[ \t]*- (lib/[\w.-]+/[\w.-]+\.dll)\r?$", RegexOptions.Multiline);

    public static string RequireVersion(string? version)
    {
        try
        {
            return ReleaseVersion.RequireBeta(version);
        }
        catch (FormatException ex)
        {
            throw new ToolchainException(ex.Message);
        }
    }

    static IReadOnlyList<string> Read(string repoRoot)
    {
        var manifest = File.ReadAllLines(Path.Combine(repoRoot, ".github", "scribe", "sdk-packages.yaml"));
        var headers = Enumerable.Range(0, manifest.Length)
            .Where(index => Regex.IsMatch(manifest[index], "^ *innerFiles[ \\t]*:"))
            .ToArray();
        if (headers.Length != 1 || manifest[headers[0]].Trim() != "innerFiles:")
            throw new ToolchainException("Use one block-style innerFiles list in sdk-packages.yaml.");

        var header = headers[0];
        var indentation = manifest[header].Length - manifest[header].TrimStart().Length;
        var entries = manifest.Skip(header + 1)
            .Where(line => !string.IsNullOrWhiteSpace(line) && !line.TrimStart().StartsWith('#'))
            .TakeWhile(line => line.Length - line.TrimStart().Length > indentation);
        var paths = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            var match = s_assemblyPath.Match(entry.TrimEnd());
            if (!match.Success)
                throw new ToolchainException($"Expected a relative assembly path in sdk-packages.yaml: {entry.Trim()}.");

            var path = match.Groups[1].Value;
            if (!seen.Add(path))
                throw new ToolchainException("Expected distinct assemblies in sdk-packages.yaml.");
            paths.Add(path);
        }

        return paths.Count > 0 ? paths
            : throw new ToolchainException("Expected at least one assembly in sdk-packages.yaml.");
    }

    public static void Validate(string repoRoot, ReleaseInventory inventory)
    {
        var paths = Read(repoRoot);
        var expected = inventory.Assemblies.Values.Select(inventory.BinaryPath).ToArray();
        var missing = expected.Except(paths, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var unexpected = paths.Except(expected, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (missing.Length > 0 || unexpected.Length > 0)
            throw new ToolchainException($"Update sdk-packages.yaml. Missing signing paths: [{string.Join(", ", missing)}]; unexpected signing paths: [{string.Join(", ", unexpected)}].");
    }
}
