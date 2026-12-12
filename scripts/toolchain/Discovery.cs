// Part of toolchain.cs, pulled in through #:include. See TOOLCHAIN.md.

using System.Text.RegularExpressions;

/// <summary>A test project path and which runner it uses (xUnit v3 on MTP, or xUnit v2 on VSTest).</summary>
sealed record TestProject(string Path, bool UsesTestingPlatformRunner);

static class ProjectDiscovery
{
    public static string[] DiscoverProjects(string repoRoot, string subdirectory, string nameFilter, string? additionalFilter = null) =>
        Directory.GetFiles(repoRoot, "*.csproj", SearchOption.AllDirectories)
            .Where(p => p.Contains($"{Path.DirectorySeparatorChar}{subdirectory}{Path.DirectorySeparatorChar}") &&
                        p.Contains(nameFilter) &&
                        (additionalFilter is null || p.Contains(additionalFilter)) &&
                        !p.Contains($"{Path.DirectorySeparatorChar}.claude{Path.DirectorySeparatorChar}"))
            .Select(p => Path.GetRelativePath(repoRoot, p))
            .OrderBy(p => p)
            .ToArray();

    public static bool IsPackableProject(string repoRoot, string projectPath)
    {
        var projectXml = File.ReadAllText(Path.Combine(repoRoot, projectPath));
        return !Regex.IsMatch(
            projectXml,
            @"<IsPackable(?:\s+[^>]*)?>\s*false\s*</IsPackable>",
            RegexOptions.IgnoreCase);
    }

    public static TestProject[] ToTestProjects(string repoRoot, IEnumerable<string> projectPaths) =>
        projectPaths
            .Select(p => new TestProject(p, UsesMicrosoftTestingPlatformRunner(repoRoot, p)))
            .ToArray();

    static bool UsesMicrosoftTestingPlatformRunner(string repoRoot, string projectPath) =>
        File.ReadAllText(Path.Combine(repoRoot, projectPath))
            .Contains(Conventions.MtpRunnerOptIn, StringComparison.OrdinalIgnoreCase);

    /// <summary>"src/Piv/tests/Yubico.YubiKit.Piv.UnitTests/Yubico.YubiKit.Piv.UnitTests.csproj" -> "Piv.UnitTests".</summary>
    public static string ShortName(string projectPath)
    {
        var name = Path.GetFileNameWithoutExtension(projectPath);
        return name.StartsWith(Conventions.ProjectPrefix, StringComparison.Ordinal) && name.Length > Conventions.ProjectPrefix.Length
            ? name[Conventions.ProjectPrefix.Length..]
            : name;
    }

    /// <summary>Repo-relative path with forward slashes, e.g. "src/Piv/src/Yubico.YubiKit.Piv.csproj".</summary>
    public static string RepoRelative(string repoRoot, string path) =>
        Path.GetRelativePath(repoRoot, path).Replace(Path.DirectorySeparatorChar, '/');

    public static string[] DiscoverActiveDocumentationFiles(string repoRoot)
    {
        var rootDocs = Directory.GetFiles(repoRoot, "*.md", SearchOption.TopDirectoryOnly);
        var docsRoot = Directory.Exists(Path.Combine(repoRoot, "docs"))
            ? Directory.GetFiles(Path.Combine(repoRoot, "docs"), "*.md", SearchOption.TopDirectoryOnly)
            : [];
        var docsUsage = GetMarkdownFilesUnder(repoRoot, "docs", "usage");
        var docsTroubleshooting = GetMarkdownFilesUnder(repoRoot, "docs", "troubleshooting");
        var docsArchitecture = GetMarkdownFilesUnder(repoRoot, "docs", "architecture");
        var migrationDirectory = Path.Combine(repoRoot, "docs", "migration");
        var docsMigration = Directory.Exists(migrationDirectory)
            ? Directory.GetFiles(migrationDirectory, "*.md", SearchOption.TopDirectoryOnly)
            : [];
        var srcReadmes = Directory.GetFiles(Path.Combine(repoRoot, "src"), "README.md", SearchOption.AllDirectories);
        var srcClaudeDocs = Directory.GetFiles(Path.Combine(repoRoot, "src"), "CLAUDE.md", SearchOption.AllDirectories);

        return [..rootDocs
            .Concat(docsRoot)
            .Concat(docsUsage)
            .Concat(docsTroubleshooting)
            .Concat(docsArchitecture)
            .Concat(docsMigration)
            .Concat(srcReadmes)
            .Concat(srcClaudeDocs)
            .Select(p => Path.GetRelativePath(repoRoot, p))
            .Where(p => !IsArchivedOrPlanningDoc(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// Instructions for coding agents: root CLAUDE.md and AGENTS.md, src/**/CLAUDE.md, .claude/**/*.md,
    /// .github/*.md, .github/prompts/*.md and .agent/rules/*.md.
    /// </summary>
    public static string[] DiscoverAgentGuidanceFiles(string repoRoot)
    {
        var rootFiles = new[] { "CLAUDE.md", "AGENTS.md" }
            .Select(name => Path.Combine(repoRoot, name))
            .Where(File.Exists);
        var srcRoot = Path.Combine(repoRoot, "src");
        var moduleFiles = Directory.Exists(srcRoot)
            ? Directory.GetFiles(srcRoot, "CLAUDE.md", SearchOption.AllDirectories)
            : [];

        return [..rootFiles
            .Concat(moduleFiles)
            .Concat(GetMarkdownFilesUnder(repoRoot, ".claude"))
            .Concat(GetMarkdownFilesIn(repoRoot, ".github"))
            .Concat(GetMarkdownFilesIn(repoRoot, ".github", "prompts"))
            .Concat(GetMarkdownFilesIn(repoRoot, ".agent", "rules"))
            .Select(p => Path.GetRelativePath(repoRoot, p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>The folder names under .claude/skills/ that hold a SKILL.md; a skill's id is its folder name.</summary>
    public static string[] DiscoverSkillIds(string repoRoot)
    {
        var skillsRoot = Path.Combine(repoRoot, ".claude", "skills");
        if (!Directory.Exists(skillsRoot))
            return [];

        return [.. Directory.GetDirectories(skillsRoot)
            .Where(directory => File.Exists(Path.Combine(directory, "SKILL.md")))
            .Select(directory => Path.GetFileName(directory))
            .OrderBy(id => id, StringComparer.Ordinal)];
    }

    /// <summary>src/&lt;Module&gt;/src/**/*.cs: code that ships. Tests, examples, build output and generated files are excluded.</summary>
    public static string[] DiscoverShippingSourceFiles(string repoRoot)
    {
        var srcRoot = Path.Combine(repoRoot, "src");
        if (!Directory.Exists(srcRoot))
            return [];

        return [.. Directory.GetDirectories(srcRoot)
            .Select(moduleDirectory => Path.Combine(moduleDirectory, "src"))
            .Where(Directory.Exists)
            .SelectMany(sourceDirectory => Directory.GetFiles(sourceDirectory, "*.cs", SearchOption.AllDirectories))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") &&
                           !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") &&
                           !path.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase) &&
                           !path.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase))
            .Select(path => RepoRelative(repoRoot, path))
            .OrderBy(path => path, StringComparer.Ordinal)];
    }

    static string[] GetMarkdownFilesUnder(string repoRoot, params string[] pathParts)
    {
        var path = Path.Combine([repoRoot, .. pathParts]);
        return Directory.Exists(path)
            ? Directory.GetFiles(path, "*.md", SearchOption.AllDirectories)
            : [];
    }

    static string[] GetMarkdownFilesIn(string repoRoot, params string[] pathParts)
    {
        var path = Path.Combine([repoRoot, .. pathParts]);
        return Directory.Exists(path)
            ? Directory.GetFiles(path, "*.md", SearchOption.TopDirectoryOnly)
            : [];
    }

    static bool IsArchivedOrPlanningDoc(string relativePath)
    {
        string[] excludedPrefixes =
            ["docs/archive/", "docs/completed/", "docs/plans/", "docs/research/", "docs/reviews/", "docs/specs/", "docs/templates/"];

        var normalized = relativePath.Replace(Path.DirectorySeparatorChar, '/');
        return excludedPrefixes.Any(prefix => normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The projects whose file name contains <paramref name="filter"/> (all of them when there is no filter).
    /// A filter that matches nothing fails the target and lists the valid names: silently doing nothing
    /// would read as success.
    /// </summary>
    public static string[] MatchProjects(string[] projectPaths, string? filter, string kind)
    {
        if (string.IsNullOrEmpty(filter)) return projectPaths;

        var matched = projectPaths
            .Where(p => Path.GetFileNameWithoutExtension(p).Contains(filter, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        if (matched.Length > 0) return matched;

        throw new ToolchainException(
            $"No {kind} project matches --project '{filter}'. Available: {string.Join(", ", projectPaths.Select(ShortName))}");
    }

    /// <inheritdoc cref="MatchProjects(string[], string?, string)"/>
    public static TestProject[] MatchTestProjects(TestProject[] projects, string? filter)
    {
        var matched = MatchProjects([.. projects.Select(p => p.Path)], filter, "test");

        var matchedSet = new HashSet<string>(matched, StringComparer.Ordinal);
        return [.. projects.Where(p => matchedSet.Contains(p.Path))];
    }
}
