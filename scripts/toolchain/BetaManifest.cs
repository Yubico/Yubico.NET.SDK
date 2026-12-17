// Part of toolchain.cs, pulled in through #:include. See TOOLCHAIN.md.

using System.Text.RegularExpressions;

static class BetaManifest
{
    static readonly Regex s_version = new(@"\A2\.0\.0-beta\.[1-9][0-9]*\z", RegexOptions.CultureInvariant);
    static readonly Regex s_assemblyPath = new(@"^[ \t]*- (src/\S+\.dll)\r?$", RegexOptions.Multiline);

    public static string RequireVersion(string? version) => version is not null && s_version.IsMatch(version)
        ? version
        : throw new ToolchainException("Pass --package-version 2.0.0-beta.N with a positive integer N.");

    public static IReadOnlyDictionary<string, string> Read(string repoRoot)
    {
        var manifest = File.ReadAllText(Path.Combine(repoRoot, ".github", "scribe", "sdk-assemblies.yaml"));
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match match in s_assemblyPath.Matches(manifest))
        {
            var path = match.Groups[1].Value;
            if (!result.TryAdd(Path.GetFileNameWithoutExtension(path), path))
                throw new ToolchainException("Expected distinct assemblies in sdk-assemblies.yaml.");
        }

        return result.Count > 0 ? result
            : throw new ToolchainException("Expected at least one assembly in sdk-assemblies.yaml.");
    }

    public static void WriteInventory(string directory, string fileName, IEnumerable<string> entries)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllLines(Path.Combine(directory, fileName), entries);
    }
}
