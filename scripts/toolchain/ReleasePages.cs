// Part of toolchain.cs, pulled in through #:include. See TOOLCHAIN.md.

using System.Text.RegularExpressions;

static class ReleasePages
{
    const string NoticeSection = "release-notice";
    const string InstallSection = "install-command";
    static string RepositoryUrl => ReleaseSettings.RepositoryUrl;
    static string NightlySource => $"dotnet nuget add source {ReleaseSettings.Pages}nightly/index.json -n yubikit-nightly";
    public const string ReadmeName = "PACKAGE_README.md";
    public const string RootPackageId = "Yubico.YubiKit.Core";

    static readonly Regex s_markdownLink = new(
        @"(?:\]\(\s*<?|^\s*\[[^\]]+\]:\s*<?|<(?=(?:https?|ftp)://))(?<target>[^\s)<>]+)");

    public readonly record struct Edition(string? Version, string? Revision, string Notice, bool IsNightly = false);

    public static void WriteReleaseNotes(ToolchainContext ctx, string version, string destination)
    {
        version = ReleaseVersion.RequireBeta(version);
        var source = File.ReadAllText(Path.Combine(ctx.RepoRoot, ReadmeName));
        var edition = new Edition(version, version, ReadNotice(ReadmeName, source));
        var docsBranch = ctx.Inventory.DocsBranch;
        File.WriteAllText(destination, Render(ReadmeName, source, RootPackageId, docsBranch, edition));
    }

    public static string ModuleReadmePath(string repoRoot, string project)
    {
        // src/<Module>/src/<PackageId>.csproj -> src/<Module>/PACKAGE_README.md
        var module = new FileInfo(Path.Combine(repoRoot, project)).Directory?.Parent
            ?? throw new ToolchainException($"Cannot locate the module directory for {project}");
        return Path.Combine(module.FullName, ReadmeName);
    }

    public static string ReadBetaNotice(string repoRoot) =>
        ReadNotice(ReadmeName, File.ReadAllText(Path.Combine(repoRoot, ReadmeName)));

    public static string ReadNotice(string path, string source) => NoticeBlock(path, source, null);

    public static string NoticeBlock(string path, string source, string? replacement)
    {
        var lines = SplitLines(source);
        var failures = new List<string>();
        var notice = FindSection(lines, NoticeSection, path, failures);
        if (notice is not Range range)
            throw new ToolchainException(string.Join("\n", failures));
        return replacement is null ? string.Join('\n', lines[range])
            : string.Join('\n', lines[..range.Start].Append(replacement).Concat(lines[range.End..]));
    }

    public static string DevelopmentNotice(bool isNightly) =>
        $"> ## {(isNightly ? "Nightly" : "Development build")} - not for production\n>\n" +
        "> Unsigned development build for evaluation only.";

    public static string Render(string path, string source, string packageId, string docsBranch, Edition edition)
    {
        var lines = SplitLines(source);
        var failures = new List<string>();
        var sections = FindSections(lines, path, failures)
            ?? throw new ToolchainException(string.Join("\n", failures));
        var command = InstallCommand(packageId, edition.Version);
        var install = edition.IsNightly ? $"```bash\n{NightlySource}\n{command}\n```" : $"```bash\n{command}\n```";

        (Range Section, string Content)[] replacements = [(sections.Notice, edition.Notice), (sections.Install, install)];
        List<string> rendered = [.. lines];
        // Replace from the end so the source offsets stay valid whichever section comes first.
        foreach (var (section, content) in replacements.OrderByDescending(item => item.Section.Start.Value))
        {
            var (offset, length) = section.GetOffsetAndLength(lines.Length);
            rendered.RemoveRange(offset, length);
            rendered.InsertRange(offset, SplitLines(content));
        }

        string[] result = [.. rendered];
        ProcessLinks(result, path, docsBranch, edition.Revision, failures);
        if (failures.Count > 0)
            throw new ToolchainException(string.Join("\n", failures));
        return string.Join('\n', result);
    }

    public static List<string> ValidateSource(string path, string source, string packageId, string docsBranch)
    {
        var lines = SplitLines(source);
        var failures = new List<string>();
        var sections = FindSections(lines, path, failures);
        if (MentionsDevelopmentFeed(source))
            failures.Add($"{path}: remove development feed instructions from the package page");
        var expected = InstallCommand(packageId, version: null);
        if (sections is { } page && !lines[page.Install].Any(line => line.Trim() == expected))
            failures.Add($"{path}: put '{expected}' inside the install command markers");
        ProcessLinks(lines, path, docsBranch, revision: null, failures);
        return failures;
    }

    static string[] SplitLines(string text) => text.ReplaceLineEndings("\n").Split('\n');

    public static bool MentionsDevelopmentFeed(string source) =>
        source.Contains("yubikit-alpha", StringComparison.OrdinalIgnoreCase) ||
        source.Contains("yubikit-nightly", StringComparison.OrdinalIgnoreCase) ||
        source.Contains("/alpha/index.json", StringComparison.OrdinalIgnoreCase) ||
        source.Contains("/nightly/index.json", StringComparison.OrdinalIgnoreCase);

    public static string InstallCommand(string packageId, string? version) =>
        $"dotnet add package {packageId} {(string.IsNullOrEmpty(version) ? "--prerelease" : $"--version {version}")}";

    static (Range Notice, Range Install)? FindSections(string[] lines, string path, List<string> failures)
    {
        var notice = FindSection(lines, NoticeSection, path, failures);
        var install = FindSection(lines, InstallSection, path, failures);
        if (notice is not Range n || install is not Range i)
            return null;
        if (n.End.Value < i.Start.Value || i.End.Value < n.Start.Value)
            return (n, i);

        failures.Add($"{path}: keep the release notice and install command markers in separate blocks");
        return null;
    }

    static Range? FindSection(string[] lines, string section, string path, List<string> failures)
    {
        var startMarker = $"<!-- {section}:start -->";
        var endMarker = $"<!-- {section}:end -->";
        var start = FindMarker(lines, startMarker);
        var end = FindMarker(lines, endMarker);
        if (start < 0 || end <= start)
        {
            failures.Add($"{path}: use one '{startMarker}' followed by one '{endMarker}' outside fenced code");
            return null;
        }

        var range = (start + 1)..end;
        if (lines[range].All(string.IsNullOrWhiteSpace))
        {
            failures.Add($"{path}: add readable Markdown between the '{section}' markers");
            return null;
        }

        return range;
    }

    static int FindMarker(string[] lines, string marker)
    {
        var index = -1;
        string? openFence = null;
        for (var i = 0; i < lines.Length; i++)
        {
            if (DocsTargets.IsInCodeFence(lines[i], ref openFence) || lines[i].TrimEnd() != marker)
                continue;
            if (index >= 0)
                return -1;
            index = i;
        }

        return index;
    }

    static void ProcessLinks(string[] lines, string path, string docsBranch, string? revision, List<string> failures)
    {
        string? openFence = null;
        for (var i = 0; i < lines.Length; i++)
        {
            if (DocsTargets.IsInCodeFence(lines[i], ref openFence))
                continue;

            var location = $"{path}:{i + 1}";
            lines[i] = s_markdownLink.Replace(lines[i], match =>
            {
                var url = match.Groups["target"];
                return match.Value[..(url.Index - match.Index)] + ResolveLink(url.Value, location, docsBranch, revision, failures);
            });
        }
    }

    static string ResolveLink(string url, string location, string docsBranch, string? revision, List<string> failures)
    {
        if (!url.StartsWith("https://", StringComparison.Ordinal))
            failures.Add($"{location}: package readme links must be absolute https, because nuget.org does not resolve '{url}'");
        if (!StartsAtPathBoundary(url, RepositoryUrl))
            return url;

        var path = url[RepositoryUrl.Length..];
        var kind = path.StartsWith("/tree/", StringComparison.Ordinal) ? "/tree/" : "/blob/";
        var source = kind + docsBranch;
        if (!StartsAtPathBoundary(path, source))
        {
            failures.Add($"{location}: repository link '{url}' must use /tree/{docsBranch} or /blob/{docsBranch}/...; expected '{docsBranch}' (YubiKitDocsBranch)");
            return url;
        }

        return revision is null ? url : $"{RepositoryUrl}{kind}{revision}{path[source.Length..]}";
    }

    static bool StartsAtPathBoundary(string text, string prefix) =>
        text.StartsWith(prefix, StringComparison.Ordinal) &&
        (text.Length == prefix.Length || text[prefix.Length] is '/' or '#' or '?');
}
