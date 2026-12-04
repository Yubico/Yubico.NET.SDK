// Part of toolchain.cs, pulled in through #:include. See TOOLCHAIN.md.

using System.Text.RegularExpressions;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;
using static Output;

static class DocsTargets
{
    const string MigrationIdPattern = "[a-z0-9]+(?:-[a-z0-9]+)+";
    const string MigrationReferencePrefix = "map:";
    static readonly MarkdownPipeline MigrationMarkdown = new MarkdownPipelineBuilder().UsePreciseSourceLocation().Build();

    public static void Register(ToolchainContext ctx)
    {
        TargetRegistry.Define("docs-qa", "Validate active documentation, migration mappings, and package readmes", () =>
        {
            PrintHeader("Validating active documentation");

            var failures = ValidateActiveDocumentation(ctx, ctx.ActiveDocumentationFiles);
            ValidateMigrationMap(ctx.RepoRoot, failures);
            failures.AddRange(ValidatePackageReadmes(ctx, ctx.PackableProjects));

            failures.AddRange(ValidateShippingSourceComments(ctx, ctx.ShippingSourceFiles));
            failures.AddRange(ValidateAgentGuidance(ctx));

            Gates.FailIfAny(failures, "Documentation validation");

            PrintInfo($"Validated {ctx.ActiveDocumentationFiles.Length} active documentation file(s)");
            PrintInfo("Validated the migration map and its ID references");
            PrintInfo($"Validated {ctx.PackableProjects.Length} package readme(s)");
            PrintInfo($"Validated comments in {ctx.ShippingSourceFiles.Length} shipping source file(s)");
            PrintInfo($"Validated {ctx.AgentGuidanceFiles.Length} agent guidance file(s) and {ctx.SkillIds.Length} skill(s)");
        });

        TargetRegistry.Define("docs-inventory", "Generate the report-only active documentation inventory (requires Bash)", () =>
        {
            PrintHeader("Generating active documentation inventory");

            Bash.RunScript(ctx.RepoRoot, "scripts/docs/build-docs-inventory.sh");
            PrintInfo("Active documentation inventory generated");
        });

        TargetRegistry.Define("docs-architecture", "Validate the architecture diagram evidence map and image freshness (requires Bash)", () =>
        {
            PrintHeader("Validating architecture diagrams (evidence map + image freshness)");

            // 1. Diagram-to-source evidence map resolves (types/projects/edges present).
            // 2. Rendered images exist and are fresh vs their source Mermaid blocks.
            // Both scripts are bash 3.2-portable and exit non-zero on any drift.
            Bash.RunScript(ctx.RepoRoot, "scripts/architecture/check-architecture-map.sh");
            Bash.RunScript(ctx.RepoRoot, "scripts/architecture/check-architecture-images.sh");

            PrintInfo("Architecture diagrams validated (map resolves; images present and fresh)");
        });
    }

    static List<string> ValidateActiveDocumentation(ToolchainContext ctx, string[] documentationFiles)
    {
        var failures = new List<string>();

        foreach (var relativePath in documentationFiles)
        {
            var fullPath = Path.Combine(ctx.RepoRoot, relativePath);
            var lines = File.ReadAllLines(fullPath);

            ValidateCodeFences(relativePath, lines, failures);
            ValidateKnownStaleDocPatterns(relativePath, lines, failures);
            ValidateNoAgentDocReferences(relativePath, lines, failures);
            ValidateLocalMarkdownLinks(relativePath, fullPath, lines, failures);

            if (IsPackageFacingDoc(relativePath))
                ValidateNoInternalProvenance(ctx, relativePath, fullPath, lines, failures);
        }

        return failures;
    }

    static void ValidateMigrationMap(string repoRoot, List<string> failures)
    {
        const string relativePath = "docs/migration/v1-to-v2-map.yml";
        var path = Path.Combine(repoRoot, relativePath);
        if (!File.Exists(path))
        {
            failures.Add($"{relativePath}: missing migration map");
            return;
        }

        var yaml = new YamlStream();
        try
        {
            using var reader = File.OpenText(path);
            yaml.Load(reader);
        }
        catch (YamlException exception)
        {
            failures.Add($"{relativePath}:{exception.Start.Line}:{exception.Start.Column}: invalid YAML: {exception.Message}");
            return;
        }

        if (yaml.Documents is not [{ RootNode: YamlMappingNode map }] ||
            !map.Children.TryGetValue(new YamlScalarNode("mappings"), out var entries) ||
            entries is not YamlSequenceNode { Children.Count: > 0 } mappings)
        {
            failures.Add($"{relativePath}: expected one YAML document with a non-empty 'mappings' sequence");
            return;
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in mappings.Children)
        {
            if (entry is not YamlMappingNode mapping ||
                !mapping.Children.TryGetValue(new YamlScalarNode("id"), out var node) ||
                node is not YamlScalarNode { Value: string id } || !Regex.IsMatch(id, $"\\A{MigrationIdPattern}\\z"))
            {
                failures.Add($"{relativePath}:{entry.Start.Line}: expected a non-empty lowercase kebab-case mapping ID");
                continue;
            }

            if (!ids.Add(id))
                failures.Add($"{relativePath}:{node.Start.Line}: duplicate mapping ID '{id}'");
        }

        var promptsDirectory = Path.Combine(repoRoot, ".github", "prompts");
        var prompts = Directory.Exists(promptsDirectory)
            ? Directory.GetFiles(promptsDirectory, "migration-docs-*.md")
            : [];
        foreach (var document in prompts.Prepend(Path.Combine(repoRoot, "docs", "migration", "v1-to-v2.md")))
        {
            ValidateMigrationIdReferences(repoRoot, document, ids, failures);
        }
    }

    static void ValidateMigrationIdReferences(string repoRoot, string document, HashSet<string> ids, List<string> failures)
    {
        MarkdownObject markdown = Markdown.Parse(File.ReadAllText(document), MigrationMarkdown);
        var relativePath = ProjectDiscovery.RepoRelative(repoRoot, document);
        foreach (var span in markdown.Descendants<CodeInline>())
        {
            var reference = span.Content;
            if (!reference.StartsWith(MigrationReferencePrefix, StringComparison.Ordinal))
                continue;

            var id = reference[MigrationReferencePrefix.Length..];
            if (!Regex.IsMatch(id, $"\\A{MigrationIdPattern}\\z"))
                failures.Add($"{relativePath}:{span.Line + 1}: malformed migration map reference '{reference}'; expected map:<id> in lowercase kebab-case");
            else if (!ids.Contains(id))
                failures.Add($"{relativePath}:{span.Line + 1}: unknown migration mapping ID '{id}'");
        }
    }

    // Agent guidance outside the active set (.claude/, .github/ and .agent/) gets the fence and local link
    // checks here; the active set already had them. Every agent guidance file and active doc gets the
    // skill reference checks, and every skill gets the frontmatter check.
    static List<string> ValidateAgentGuidance(ToolchainContext ctx)
    {
        var failures = new List<string>();
        var activeDocs = new HashSet<string>(ctx.ActiveDocumentationFiles, StringComparer.OrdinalIgnoreCase);

        // A backticked `docs-qa` names a toolchain target, and `domain-build` a skill.
        var knownNames = new HashSet<string>(ctx.SkillIds.Concat(TargetRegistry.All.Select(t => t.Name)), StringComparer.Ordinal);

        foreach (var relativePath in ctx.ActiveDocumentationFiles.Union(ctx.AgentGuidanceFiles, StringComparer.OrdinalIgnoreCase))
        {
            var fullPath = Path.Combine(ctx.RepoRoot, relativePath);
            var lines = File.ReadAllLines(fullPath);

            if (!activeDocs.Contains(relativePath))
            {
                ValidateCodeFences(relativePath, lines, failures);
                ValidateLocalMarkdownLinks(relativePath, fullPath, lines, failures);
            }

            ValidateSkillReferences(ctx.RepoRoot, relativePath, lines, knownNames, failures);
        }

        foreach (var skillId in ctx.SkillIds)
        {
            var relativePath = $".claude/skills/{skillId}/SKILL.md";
            ValidateSkillFrontmatter(relativePath, skillId, File.ReadAllLines(Path.Combine(ctx.RepoRoot, relativePath)), failures);
        }

        return failures;
    }

    static void ValidateSkillFrontmatter(string relativePath, string skillId, string[] lines, List<string> failures)
    {
        var fields = ReadFrontmatter(lines);
        if (fields is null)
        {
            failures.Add($"{relativePath}:1: skill frontmatter has no closing '---'; end the header block before the skill text");
            return;
        }

        if (!fields.TryGetValue("name", out var name))
            failures.Add($"{relativePath}:1: skill frontmatter has no name; add 'name: {skillId}' (see docs/AI-DOCS-GUIDE.md)");
        else if (!string.Equals(name.Value, skillId, StringComparison.Ordinal))
            failures.Add($"{relativePath}:{name.Line}: skill name '{name.Value}' differs from its folder '{skillId}'; make them match and update references to the old name");

        if (!fields.TryGetValue("description", out var description))
            failures.Add($"{relativePath}:1: skill frontmatter has no description; add one that starts with \"Use when\" (see docs/AI-DOCS-GUIDE.md)");
        else if (!description.Value.StartsWith("Use when", StringComparison.Ordinal))
            failures.Add($"{relativePath}:{description.Line}: skill description must start with \"Use when\"; state when an agent should load the skill");
    }

    // The single-line `key: value` fields of a leading --- block, with their 1-based line numbers.
    // Surrounding quotes are removed. An empty dictionary means the file has no frontmatter; null means
    // the block is never closed.
    static Dictionary<string, (int Line, string Value)>? ReadFrontmatter(string[] lines)
    {
        var fields = new Dictionary<string, (int Line, string Value)>(StringComparer.Ordinal);
        if (lines.Length == 0 || lines[0].Trim() != "---")
            return fields;

        string? lastKey = null;
        for (var i = 1; i < lines.Length; i++)
        {
            if (lines[i].Trim() == "---")
                return fields;

            // YAML folds an indented line into the value above it, so "name: a" then "  b" names "a b".
            if (lastKey is not null && IsContinuationLine(lines[i]))
            {
                var (line, value) = fields[lastKey];
                fields[lastKey] = (line, $"{value} {lines[i].Trim()}");
                continue;
            }

            var match = Regex.Match(lines[i], @"^(?<key>[A-Za-z][\w-]*):\s*(?<value>.*)$");
            lastKey = match.Success ? match.Groups["key"].Value : null;
            if (match.Success)
                fields[lastKey!] = (i + 1, Unquote(match.Groups["value"].Value.Trim()));
        }

        return null;
    }

    static bool IsContinuationLine(string line) =>
        line.Length > 0 && char.IsWhiteSpace(line[0]) && line.Trim().Length > 0;

    // Removes one matching pair of surrounding quotes; an unmatched quote stays so the field checks see it.
    static string Unquote(string value) =>
        value.Length >= 2 && value[0] is ('"' or '\'') && value[^1] == value[0] ? value[1..^1] : value;

    // Outside fenced code, so a template can show a made-up name.
    static void ValidateSkillReferences(
        string repoRoot,
        string relativePath,
        string[] lines,
        HashSet<string> knownNames,
        List<string> failures)
    {
        string? openFence = null;
        for (var i = 0; i < lines.Length; i++)
        {
            if (IsInCodeFence(lines[i], ref openFence))
                continue;

            ValidateSkillAndAgentPaths(repoRoot, relativePath, i + 1, lines[i], failures);
            ValidateSkillNames(relativePath, i + 1, lines[i], knownNames, failures);
        }
    }

    // A .claude/skills/, .claude/agents/ or .github/agents/ path, bare or inside a relative link, must exist.
    // Placeholders such as .claude/skills/<id>/SKILL.md, globs and paths inside http(s) URLs are skipped.
    static void ValidateSkillAndAgentPaths(string repoRoot, string relativePath, int lineNumber, string text, List<string> failures)
    {
        var localText = Regex.Replace(text, @"https?://[^\s)>\]]+", " ");
        foreach (Match match in Regex.Matches(localText, @"(?<![\w.-])(?<!~/)\.(?:claude/skills|claude/agents|github/agents)/[^\s`'""()\[\]]+"))
        {
            var token = match.Value.TrimEnd('.', ',', ';', ':');
            if (token.IndexOfAny(['<', '*']) >= 0)
                continue;

            var path = Path.Combine(repoRoot, token.Split('#', 2)[0]);
            if (!File.Exists(path) && !Directory.Exists(path))
                failures.Add($"{relativePath}:{lineNumber}: '{token}' does not exist; point at an existing skill or agent file, or remove the reference");
        }
    }

    // A backticked name in skill form, such as `domain-build`, must be a skill folder or a toolchain target.
    static void ValidateSkillNames(string relativePath, int lineNumber, string text, HashSet<string> knownNames, List<string> failures)
    {
        foreach (Match match in Regex.Matches(text, @"`(?<name>(?:domain|workflow|tool|docs|git|review|agent)-[a-z0-9-]+)`"))
        {
            var name = match.Groups["name"].Value;
            if (!knownNames.Contains(name))
                failures.Add($"{relativePath}:{lineNumber}: '{name}' is neither a skill folder in .claude/skills/ nor a toolchain target; use an existing skill's folder name, or remove the reference");
        }
    }

    static List<string> ValidatePackageReadmes(ToolchainContext ctx, string[] packableProjectPaths)
    {
        // The canonical alpha banner. Every package readme must carry this block verbatim so a single
        // edit here is the only thing needed to find every copy when the SDK exits alpha.
        const string alphaBanner = """
            > ## Alpha - not for production
            >
            > This is a pre-release alpha. It is subject to change and has **not yet completed Yubico's formal
            > security audit**. No security guarantees are made until that audit is complete. Packages are
            > unsigned, and package names and namespaces may change. Provided for evaluation only.
            """;

        var failures = new List<string>();
        if (packableProjectPaths.Length == 0)
            return failures;

        var docsBranch = ReadDocsBranch(ctx, packableProjectPaths[0]);

        foreach (var projectPath in packableProjectPaths)
        {
            // src/<Module>/src/<PackageId>.csproj -> src/<Module>/PACKAGE_README.md
            var packageId = Path.GetFileNameWithoutExtension(projectPath);
            var projectDir = Path.GetDirectoryName(Path.Combine(ctx.RepoRoot, projectPath))!;
            var readmePath = Path.Combine(Path.GetDirectoryName(projectDir)!, "PACKAGE_README.md");
            var relativePath = ProjectDiscovery.RepoRelative(ctx.RepoRoot, readmePath);

            if (!File.Exists(readmePath))
            {
                failures.Add($"{relativePath}: missing package readme for {packageId}; see the per-package readme block in Directory.Build.props");
                continue;
            }

            var text = File.ReadAllText(readmePath).Replace("\r\n", "\n", StringComparison.Ordinal);

            var installCommand = $"dotnet add package {packageId} --prerelease";
            if (!text.Contains(installCommand, StringComparison.Ordinal))
                failures.Add($"{relativePath}: install command must read '{installCommand}'");

            if (!text.Contains(alphaBanner, StringComparison.Ordinal))
                failures.Add($"{relativePath}: alpha banner is missing or altered; it must match ValidatePackageReadmes in scripts/toolchain/DocsTargets.cs verbatim");

            ValidatePackageReadmeLinks(relativePath, text, docsBranch, failures);

            // Module package readmes are outside the active set, so they get the provenance check here.
            // The root PACKAGE_README.md is in the active set and is checked there.
            ValidateNoInternalProvenance(ctx, relativePath, readmePath, text.Split('\n'), failures);
        }

        // The root readme is packed by any packable project that has no module readme of its own
        // (see the per-package readme block in Directory.Build.props), so its links reach nuget.org too.
        var rootReadmePath = Path.Combine(ctx.RepoRoot, "PACKAGE_README.md");
        if (File.Exists(rootReadmePath))
        {
            var rootText = File.ReadAllText(rootReadmePath).Replace("\r\n", "\n", StringComparison.Ordinal);
            ValidatePackageReadmeLinks("PACKAGE_README.md", rootText, docsBranch, failures);
        }

        return failures;
    }

    // The v2 branch name, read from the single place that owns it. PackageProjectUrl is derived from
    // this property in MSBuild; the package readmes cannot be, because they are packed verbatim.
    static string ReadDocsBranch(ToolchainContext ctx, string anyPackableProjectPath)
    {
        // Ask MSBuild for the evaluated value rather than regexing Directory.Build.props. Pack uses the
        // evaluated value, so this is the only reading that cannot drift from it if the property is ever
        // moved behind a Condition, overridden in Directory.Build.targets, or passed on the command line.
        // Evaluating one project is enough: the property is defined once, repo-wide.
        var (exitCode, output) = Dotnet.Capture(
        [
            "msbuild", Path.Combine(ctx.RepoRoot, anyPackableProjectPath),
            "-getProperty:YubiKitDocsBranch",
            "-getProperty:PackageProjectUrl",
            "-nologo"
        ]);
        if (exitCode != 0)
            throw new ToolchainException($"MSBuild evaluation of {anyPackableProjectPath} failed; cannot read YubiKitDocsBranch:\n{output}");

        using var json = System.Text.Json.JsonDocument.Parse(output);
        var properties = json.RootElement.GetProperty("Properties");
        var branch = properties.GetProperty("YubiKitDocsBranch").GetString()?.Trim();
        var projectUrl = properties.GetProperty("PackageProjectUrl").GetString()?.Trim();

        if (string.IsNullOrEmpty(branch))
            throw new ToolchainException("YubiKitDocsBranch evaluates to empty; package readme links cannot be checked against it");

        // The same property must have produced the project URL nuget.org shows, or the two can disagree.
        var expectedProjectUrl = $"https://github.com/Yubico/Yubico.NET.SDK/tree/{branch}";
        if (projectUrl != expectedProjectUrl)
            throw new ToolchainException($"PackageProjectUrl evaluates to '{projectUrl}' but YubiKitDocsBranch is '{branch}'; expected '{expectedProjectUrl}'. Derive PackageProjectUrl from the property.");

        return branch;
    }

    static void ValidatePackageReadmeLinks(string relativePath, string text, string docsBranch, List<string> failures)
    {
        var lines = text.Split('\n');
        string? openFence = null;
        for (var i = 0; i < lines.Length; i++)
        {
            // Code fences are not prose; `handlers[i](arg)` is not a broken link.
            if (IsInCodeFence(lines[i], ref openFence))
                continue;

            // Inline links, reference definitions, and autolinks all reach the package page.
            var targets = Regex.Matches(lines[i], @"\]\(([^)\s]+)")
                .Concat(Regex.Matches(lines[i], @"^\s*\[[^\]]+\]:\s*(\S+)"))
                .Concat(Regex.Matches(lines[i], @"<((?:https?|ftp)://[^>\s]+)>"))
                .Select(match => match.Groups[1].Value);

            foreach (var target in targets)
            {
                if (!target.StartsWith("https://", StringComparison.Ordinal))
                {
                    failures.Add($"{relativePath}:{i + 1}: package readme links must be absolute https, because nuget.org does not resolve '{target}'");
                    continue;
                }

                if (!Regex.IsMatch(target, @"^https://github\.com/Yubico/Yubico\.NET\.SDK(/|$)"))
                    continue;

                // The repository default branch is v1. An unqualified repository link silently lands
                // a v2 package-page reader on the wrong SDK, which is worse than a broken link.
                var branchMatch = Regex.Match(target, @"^https://github\.com/Yubico/Yubico\.NET\.SDK/(?:tree|blob)/([^/#?]+)");
                if (!branchMatch.Success)
                {
                    failures.Add($"{relativePath}:{i + 1}: repository link '{target}' must name the v2 branch (/tree/<branch> or /blob/<branch>/...); the default branch is v1");
                    continue;
                }

                // Every readme link must name the same branch as $(YubiKitDocsBranch), so flipping the
                // branch is one property edit plus whatever this check reports.
                var linkBranch = branchMatch.Groups[1].Value;
                if (!string.Equals(linkBranch, docsBranch, StringComparison.Ordinal))
                {
                    failures.Add($"{relativePath}:{i + 1}: repository link '{target}' names branch '{linkBranch}', expected '{docsBranch}' (YubiKitDocsBranch in Directory.Build.props)");
                }
            }
        }
    }

    static void ValidateCodeFences(string relativePath, string[] lines, List<string> failures)
    {
        string? openFence = null;
        var openFenceLine = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            var wasOpen = openFence is not null;
            IsInCodeFence(lines[i], ref openFence);
            if (!wasOpen && openFence is not null)
                openFenceLine = i + 1;
        }

        if (openFence is not null)
            failures.Add($"{relativePath}:{openFenceLine}: unclosed fenced code block");
    }

    static void ValidateKnownStaleDocPatterns(string relativePath, string[] lines, List<string> failures)
    {
        var stalePatterns = new[]
        {
            "RequiresUserPresence!=true",
            "RequiresUserPresence=true",
            "Trait(\"RequiresUserPresence\""
        };

        for (var i = 0; i < lines.Length; i++)
        {
            foreach (var pattern in stalePatterns)
            {
                if (lines[i].Contains(pattern, StringComparison.Ordinal))
                    failures.Add($"{relativePath}:{i + 1}: stale FIDO2 user-presence doc pattern '{pattern}'");
            }
        }
    }

    static void ValidateNoAgentDocReferences(string relativePath, string[] lines, List<string> failures)
    {
        // CLAUDE.md and AGENTS.md are instructions for coding agents, not documentation for humans.
        // Human-facing docs must not point readers at them; the developer guide is the contributor entry point.
        var fileName = Path.GetFileName(relativePath);
        if (fileName is "CLAUDE.md" or "AGENTS.md")
            return;

        var isHumanFacing = fileName is "README.md" or "PACKAGE_README.md" ||
                            relativePath.StartsWith("docs/usage/", StringComparison.OrdinalIgnoreCase);
        if (!isHumanFacing)
            return;

        for (var i = 0; i < lines.Length; i++)
        {
            if (Regex.IsMatch(lines[i], @"\b(CLAUDE|AGENTS)\.md\b"))
                failures.Add($"{relativePath}:{i + 1}: human-facing docs must not reference agent instruction files; link docs/DEV-GUIDE.md instead");
        }
    }

    // Package-facing docs: the files a package consumer reads, on nuget.org or next to the code.
    static bool IsPackageFacingDoc(string relativePath)
    {
        var normalized = relativePath.Replace('\\', '/');
        if (normalized is ("README.md" or "PACKAGE_README.md") ||
            normalized.StartsWith("docs/usage/", StringComparison.OrdinalIgnoreCase))
            return true;

        // src/<Module>/README.md only; test, example and nested readmes are contributor material.
        var parts = normalized.Split('/');
        return parts.Length == 3 && parts[0] == "src" && parts[2] is ("README.md" or "PACKAGE_README.md");
    }

    // Mechanical provenance backstop for docs/WRITING-STYLE.md: internal research, pinned commits,
    // ticket keys, machine paths and other-SDK line citations belong in PRs and commits, not in docs.
    // Only fenced code blocks are skipped. Inline code spans are checked like prose: a ticket key or
    // a commit SHA in backticks is still provenance.
    static void ValidateNoInternalProvenance(
        ToolchainContext ctx,
        string relativePath,
        string fullPath,
        string[] lines,
        List<string> failures)
    {
        const string where = "package docs";

        string? openFence = null;
        for (var i = 0; i < lines.Length; i++)
        {
            if (IsInCodeFence(lines[i], ref openFence))
                continue;

            var targets = Regex.Matches(lines[i], @"\]\(([^)\s]+)")
                .Concat(Regex.Matches(lines[i], @"^\s*\[[^\]]+\]:\s*(\S+)"))
                .Concat(Regex.Matches(lines[i], @"<((?:https?|ftp)://[^>\s]+)>"))
                .Concat(Regex.Matches(lines[i], @"(https?://[^\s)<>\]]+)"))
                .Select(match => match.Groups[1].Value)
                .Distinct(StringComparer.Ordinal);

            foreach (var target in targets)
            {
                if (LinksIntoResearch(ctx.RepoRoot, fullPath, target))
                    failures.Add($"{relativePath}:{i + 1}: link '{target}' points into internal docs/research/ material; state the fact a caller needs in the doc itself; see docs/WRITING-STYLE.md");
            }

            // A bare full SHA in prose. Markdown only: in C# comments 40 hex digits can be a SHA-1 test vector.
            // The lookbehind leaves SHAs inside URL paths to the pinned-link check.
            foreach (Match match in Regex.Matches(lines[i], @"(?<![0-9A-Za-z/])[0-9a-fA-F]{40}(?![0-9A-Za-z])"))
                failures.Add($"{relativePath}:{i + 1}: commit SHA '{match.Value}' belongs in the PR or commit, not in {where}; see docs/WRITING-STYLE.md");

            ValidateNoProvenanceText(relativePath, i + 1, lines[i], where, failures);
        }
    }

    static bool LinksIntoResearch(string repoRoot, string fullPath, string target)
    {
        if (Regex.IsMatch(target, @"^[a-zA-Z][a-zA-Z0-9+.-]*:"))
            return target.Contains("/docs/research/", StringComparison.OrdinalIgnoreCase);

        if (target.StartsWith('#'))
            return false;

        var pathOnly = Uri.UnescapeDataString(target.Split('#', 2)[0]);
        var containingDirectory = Path.GetDirectoryName(fullPath) ?? repoRoot;
        var resolved = ProjectDiscovery.RepoRelative(repoRoot, Path.GetFullPath(Path.Combine(containingDirectory, pathOnly)));
        return resolved.Equals("docs/research", StringComparison.OrdinalIgnoreCase) ||
               resolved.StartsWith("docs/research/", StringComparison.OrdinalIgnoreCase);
    }

    // Shared by package-facing docs and shipping code comments. SHA-256, CTAP 2.1 and hex
    // constants do not match; naming ykman or yubikey-manager is an allowed interoperability statement.
    static void ValidateNoProvenanceText(string relativePath, int lineNumber, string text, string where, List<string> failures)
    {
        // GitHub blob/tree/commit links and raw.githubusercontent.com links whose ref is a commit SHA.
        // Branch and tag refs (yubikit, develop, v1.2.3) are not all-hex and pass.
        foreach (Match match in Regex.Matches(
                     text,
                     @"https?://(?:github\.com/[^/\s]+/[^/\s]+/(?:blob|tree|commits?)|raw\.githubusercontent\.com/[^/\s]+/[^/\s]+)/[0-9a-fA-F]{7,40}(?![\w-])[^\s)<>\]""']*"))
            failures.Add($"{relativePath}:{lineNumber}: GitHub link '{match.Value}' is pinned to a commit; link a branch or tag, and keep the commit in the PR or commit message; see docs/WRITING-STYLE.md");

        foreach (Match match in Regex.Matches(text, @"\bYESDK-\d+\b"))
            failures.Add($"{relativePath}:{lineNumber}: ticket key '{match.Value}' belongs in the PR or commit, not in {where}; see docs/WRITING-STYLE.md");

        foreach (Match match in Regex.Matches(text, @"(?<![\w.~/-])/(?:tmp|home|Users)/|\b[A-Za-z]:\\(?i:users)\\"))
            failures.Add($"{relativePath}:{lineNumber}: local machine path '{match.Value}' must not appear in {where}; use a repository-relative path or a placeholder; see docs/WRITING-STYLE.md");

        foreach (Match match in Regex.Matches(text, @"\b[\w-]+\.(?:rs|py|java|kt|swift)(?::\d+|#L\d+)"))
            failures.Add($"{relativePath}:{lineNumber}: source-line citation '{match.Value}' belongs in the PR or commit, not in {where}; state the behavior instead; see docs/WRITING-STYLE.md");
    }

    static List<string> ValidateShippingSourceComments(ToolchainContext ctx, string[] sourceFiles)
    {
        var failures = new List<string>();

        foreach (var relativePath in sourceFiles)
        {
            var lines = File.ReadAllLines(Path.Combine(ctx.RepoRoot, relativePath));
            for (var i = 0; i < lines.Length; i++)
            {
                var comment = LineComment(lines[i]);
                if (comment is not null)
                    ValidateShippingComment(relativePath, i + 1, comment, failures);
            }
        }

        return failures;
    }

    static void ValidateShippingComment(string relativePath, int lineNumber, string comment, List<string> failures)
    {
        const string where = "shipping code comments";

        // URLs, XML href attributes and relative paths alike: any docs/research/ path segment.
        foreach (Match match in Regex.Matches(comment, @"[^\s""'<>()\[\]]*(?<![\w.-])docs/research/[^\s""'<>()\[\]]*"))
            failures.Add($"{relativePath}:{lineNumber}: reference '{match.Value.TrimEnd('.', ',', ';', ':')}' points into internal docs/research/ material, which does not belong in {where}; state the fact the reader needs instead; see docs/WRITING-STYLE.md");

        ValidateNoProvenanceText(relativePath, lineNumber, comment, where, failures);
    }

    // The // or /// comment on a line, whole-line or trailing. A small line-local lexer skips string
    // and char literals and one-line /* */ comments first, so "// YESDK-1" inside a string is not a
    // comment, and "://" is never a comment start. Interpolation holes are lexed as code, so string
    // and char literals nested in them are skipped too. Verbatim (@"") and raw (""") strings, and
    // interpolation holes, that span lines are not tracked: their continuation lines are lexed as code,
    // and a // there reads as a comment.
    static string? LineComment(string line)
    {
        var i = 0;
        while (i < line.Length)
        {
            if (line[i] != '/' || i + 1 == line.Length)
            {
                i = SkipLiteral(line, i);
                continue;
            }

            if (line[i + 1] == '*')
            {
                // An unclosed /* runs past this line; block comments are out of scope.
                var end = line.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (end < 0)
                    return null;

                i = end + 2;
                continue;
            }

            if (line[i + 1] == '/' && (i == 0 || line[i - 1] != ':'))
                return line[i..];

            i += line[i + 1] == '/' ? 2 : 1;
        }

        return null;
    }

    // The index just past the string or char literal starting at start, or start + 1 when none starts
    // there. An unterminated literal runs to the end of the line.
    static int SkipLiteral(string line, int start)
    {
        if (line[start] == '\'')
            return SkipEscaped(line, start + 1, '\'');

        var quote = start;
        while (quote < line.Length && line[quote] is ('$' or '@'))
            quote++;

        if (quote == line.Length || line[quote] != '"')
            return start + 1;

        var prefix = line.AsSpan(start, quote - start);
        return prefix.IsEmpty
            ? SkipRegularOrRaw(line, quote)
            : SkipPrefixedString(line, quote, prefix.Count('$'), prefix.Contains('@'));
    }

    // @"…", or an interpolated string: $"…", $@"…", @$"…", or raw $"""…""" whose $ count is the
    // number of braces that open a hole.
    static int SkipPrefixedString(string line, int quote, int dollars, bool verbatim)
    {
        if (dollars == 0)
            return SkipVerbatim(line, quote + 1);

        var rawQuotes = verbatim ? 0 : CountQuotes(line, quote);
        if (rawQuotes < 3)
            rawQuotes = 0;

        return SkipInterpolated(line, quote + Math.Max(rawQuotes, 1), new InterpolatedString(verbatim, rawQuotes, dollars));
    }

    // Three or more quotes open a raw string, closed by the same run; fewer is a regular string.
    static int SkipRegularOrRaw(string line, int quote)
    {
        var quoteRun = CountQuotes(line, quote);
        if (quoteRun < 3)
            return SkipEscaped(line, quote + 1, '"');

        var close = line.IndexOf(new string('"', quoteRun), quote + quoteRun, StringComparison.Ordinal);
        return close < 0 ? line.Length : close + quoteRun;
    }

    static int CountQuotes(string line, int index)
    {
        var count = 0;
        while (index + count < line.Length && line[index + count] == '"')
            count++;

        return count;
    }

    // RawQuotes is 0 for a regular or verbatim interpolated string.
    readonly record struct InterpolatedString(bool Verbatim, int RawQuotes, int HoleBraces);

    // An interpolated string body from index: string parts follow the regular, verbatim or raw rules,
    // and each interpolation hole is skipped as code.
    static int SkipInterpolated(string line, int index, InterpolatedString shape)
    {
        while (index < line.Length)
        {
            var end = InterpolatedStringEnd(line, index, shape);
            if (end > 0)
                return end;

            index = line[index] == '{' ? SkipBraces(line, index, shape) : NextInterpolatedIndex(line, index, shape);
        }

        return line.Length;
    }

    // The index just past the closing quote(s) when the string ends at index; otherwise 0.
    static int InterpolatedStringEnd(string line, int index, InterpolatedString shape)
    {
        if (shape.RawQuotes > 0)
            return line.AsSpan(index).StartsWith(new string('"', shape.RawQuotes)) ? index + shape.RawQuotes : 0;

        if (line[index] != '"')
            return 0;

        var escapedQuote = shape.Verbatim && index + 1 < line.Length && line[index + 1] == '"';
        return escapedQuote ? 0 : index + 1;
    }

    // Steps over one string-part character, or a two-character escape (\x, or "" in a verbatim string).
    static int NextInterpolatedIndex(string line, int index, InterpolatedString shape)
    {
        var escape = shape.Verbatim ? '"' : '\\';
        return shape.RawQuotes == 0 && line[index] == escape ? index + 2 : index + 1;
    }

    // In a regular or verbatim interpolated string {{ is a literal brace and { opens a hole. In a raw
    // one a run of at least HoleBraces braces opens a hole; a shorter run is content.
    static int SkipBraces(string line, int index, InterpolatedString shape)
    {
        var run = 0;
        while (index + run < line.Length && line[index + run] == '{')
            run++;

        if (shape.RawQuotes == 0)
            return run >= 2 ? index + 2 : SkipHole(line, index + 1);

        return run >= shape.HoleBraces ? SkipHole(line, index + run) : index + run;
    }

    // An interpolation hole body is code: nested braces are counted and nested literals, including
    // interpolated strings, are skipped. Returns the index just past the hole's closing }.
    static int SkipHole(string line, int index)
    {
        var depth = 0;
        while (index < line.Length)
        {
            switch (line[index])
            {
                case '{':
                    depth++;
                    index++;
                    break;
                case '}' when depth == 0:
                    return index + 1;
                case '}':
                    depth--;
                    index++;
                    break;
                default:
                    index = SkipLiteral(line, index);
                    break;
            }
        }

        return line.Length;
    }

    // A regular string or char literal body: backslash escapes the next character.
    static int SkipEscaped(string line, int index, char terminator)
    {
        while (index < line.Length)
        {
            if (line[index] == '\\')
                index += 2;
            else if (line[index] == terminator)
                return index + 1;
            else
                index++;
        }

        return line.Length;
    }

    // A verbatim string body: "" is an escaped quote.
    static int SkipVerbatim(string line, int index)
    {
        while (index < line.Length)
        {
            if (line[index] != '"')
                index++;
            else if (index + 1 < line.Length && line[index + 1] == '"')
                index += 2;
            else
                return index + 1;
        }

        return line.Length;
    }

    static void ValidateLocalMarkdownLinks(
        string relativePath,
        string fullPath,
        string[] lines,
        List<string> failures)
    {
        string? openFence = null;
        for (var i = 0; i < lines.Length; i++)
        {
            if (IsInCodeFence(lines[i], ref openFence))
                continue;

            foreach (Match match in Regex.Matches(lines[i], @"(?<!!)\[[^\]]+\]\((?<target>[^)]+)\)"))
            {
                var target = match.Groups["target"].Value.Trim();
                if (ShouldSkipMarkdownLink(target))
                    continue;

                var pathOnly = target.Split('#', 2)[0];
                var decodedPath = Uri.UnescapeDataString(pathOnly);
                var containingDirectory = Path.GetDirectoryName(fullPath) ?? Directory.GetCurrentDirectory();
                var resolvedPath = Path.GetFullPath(Path.Combine(containingDirectory, decodedPath));

                if (!File.Exists(resolvedPath) && !Directory.Exists(resolvedPath))
                    failures.Add($"{relativePath}:{i + 1}: local markdown link target not found: {target}");
            }
        }
    }

    static bool ShouldSkipMarkdownLink(string target)
    {
        if (string.IsNullOrWhiteSpace(target) || target.StartsWith('#'))
            return true;

        if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            target.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            target.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
            return true;

        if (target.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            return true;

        return false;
    }

    // CommonMark fenced code blocks: a run of three or more ` or ~. A closing fence uses the opening
    // character, is at least as long and has only whitespace after it, so ``` inside a ~~~ block is
    // content. Returns true when the line is a fence or inside a fenced block (not prose); openFence
    // holds the open fence's run, or null outside a block.
    static bool IsInCodeFence(string line, ref string? openFence)
    {
        var match = Regex.Match(line, @"^\s*(`{3,}|~{3,})(.*)$");
        if (openFence is null)
        {
            if (match.Success)
                openFence = match.Groups[1].Value;

            return match.Success;
        }

        var fence = match.Groups[1].Value;
        if (match.Success &&
            fence[0] == openFence[0] &&
            fence.Length >= openFence.Length &&
            string.IsNullOrWhiteSpace(match.Groups[2].Value))
            openFence = null;

        return true;
    }
}
