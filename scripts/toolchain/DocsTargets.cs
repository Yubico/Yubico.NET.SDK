// Part of toolchain.cs, pulled in through #:include. See TOOLCHAIN.md.

using System.Text.RegularExpressions;
using static Output;

static class DocsTargets
{
    public static void Register(ToolchainContext ctx)
    {
        TargetRegistry.Define("docs-qa", "Validate active documentation hygiene and package readmes", () =>
        {
            PrintHeader("Validating active documentation");

            var failures = ValidateActiveDocumentation(ctx, ctx.ActiveDocumentationFiles);
            failures.AddRange(ValidatePackageReadmes(ctx, ctx.PackableProjects));

            failures.AddRange(ValidateShippingSourceComments(ctx, ctx.ShippingSourceFiles));

            Gates.FailIfAny(failures, "Documentation validation");

            PrintInfo($"Validated {ctx.ActiveDocumentationFiles.Length} active documentation file(s)");
            PrintInfo($"Validated {ctx.PackableProjects.Length} package readme(s)");
            PrintInfo($"Validated comments in {ctx.ShippingSourceFiles.Length} shipping source file(s)");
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
        var inFence = false;
        for (var i = 0; i < lines.Length; i++)
        {
            // Code fences are not prose; `handlers[i](arg)` is not a broken link.
            if (IsCodeFenceLine(lines[i]))
            {
                inFence = !inFence;
                continue;
            }

            if (inFence)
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
        var openFenceLine = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            if (!IsCodeFenceLine(lines[i]))
                continue;

            if (openFenceLine == 0)
            {
                openFenceLine = i + 1;
            }
            else
            {
                openFenceLine = 0;
            }
        }

        if (openFenceLine != 0)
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

        var inCodeFence = false;
        for (var i = 0; i < lines.Length; i++)
        {
            if (IsCodeFenceLine(lines[i]))
            {
                inCodeFence = !inCodeFence;
                continue;
            }

            if (inCodeFence)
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
                    ValidateNoProvenanceText(relativePath, i + 1, comment, "shipping code comments", failures);
            }
        }

        return failures;
    }

    // The // or /// comment on a line, whole-line or trailing. "://" in a URL is not a comment start.
    static string? LineComment(string line)
    {
        var index = 0;
        while ((index = line.IndexOf("//", index, StringComparison.Ordinal)) >= 0)
        {
            if (index == 0 || line[index - 1] != ':')
                return line[index..];

            index += 2;
        }

        return null;
    }

    static void ValidateLocalMarkdownLinks(
        string relativePath,
        string fullPath,
        string[] lines,
        List<string> failures)
    {
        var inCodeFence = false;
        for (var i = 0; i < lines.Length; i++)
        {
            if (IsCodeFenceLine(lines[i]))
            {
                inCodeFence = !inCodeFence;
                continue;
            }

            if (inCodeFence)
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

    static bool IsCodeFenceLine(string line) => Regex.IsMatch(line, @"^\s*```");
}
