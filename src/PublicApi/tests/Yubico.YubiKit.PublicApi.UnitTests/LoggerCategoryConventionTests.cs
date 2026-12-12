using System.Text.RegularExpressions;

namespace Yubico.YubiKit.PublicApi.UnitTests;

/// <summary>
/// Scans non-test source under <c>src/</c> so that every SDK logger category is a full type name, which a
/// filter on the <c>Yubico.YubiKit</c> prefix matches.
/// </summary>
public sealed class LoggerCategoryConventionTests
{
    [Theory]
    [InlineData("Logger = YubiKitLogging.CreateLogger(nameof(KeyProtocol));")]
    [InlineData("_logger = YubiKitLogging.LoggerFactory.CreateLogger(nameof(HidBackend));")]
    [InlineData("Logger = YubiKitLogging.CreateLogger(\"KeyProtocol\");")]
    [InlineData("Logger = YubiKitLogging.CreateLogger($\"{Prefix}.KeyProtocol\");")]
    [InlineData("Logger = YubiKitLogging.LoggerFactory.CreateLogger(typeof(KeyProtocol).Name);")]
    [InlineData("Logger = YubiKitLogging.CreateLogger(\n        nameof(KeyProtocol));")]
    public void Scanner_WithBareOrLiteralCategory_ReportsFinding(string source) =>
        Assert.Single(LoggerCategoryScanner.Scan("Sample.cs", source));

    [Theory]
    [InlineData("Logger = YubiKitLogging.CreateLogger<PivSession>();")]
    [InlineData("_logger = YubiKitLogging.LoggerFactory.CreateLogger<HidBackend>();")]
    [InlineData("Logger => YubiKitLogging.LoggerFactory.CreateLogger(typeof(KeyProtocol));")]
    [InlineData("Logger = YubiKitLogging.CreateLogger(GetType().FullName ?? GetType().Name);")]
    [InlineData("internal static ILogger CreateLogger(string categoryName) => LoggerFactory.CreateLogger(categoryName);")]
    public void Scanner_WithTypeDerivedCategory_ReportsNothing(string source) =>
        Assert.Empty(LoggerCategoryScanner.Scan("Sample.cs", source));

    [Fact]
    public void CurrentSource_WhenScanned_CreatesLoggersWithFullTypeNameCategories()
    {
        var repositoryRoot = FindRepositoryRoot();
        var sourceRoot = Path.Combine(repositoryRoot.FullName, "src");
        var sourceFiles = Directory.EnumerateFiles(sourceRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path => !Path.GetRelativePath(sourceRoot, path)
                .Split(Path.DirectorySeparatorChar)
                .Any(static part => part is "tests" or "bin" or "obj"))
            .ToArray();

        Assert.True(sourceFiles.Length > 0, "Current-source scan must cover at least one source file.");

        var findings = sourceFiles
            .SelectMany(file => LoggerCategoryScanner.Scan(
                Path.GetRelativePath(repositoryRoot.FullName, file),
                File.ReadAllText(file)))
            .ToArray();

        Assert.True(findings.Length == 0, string.Join(Environment.NewLine, findings));
    }

    private static DirectoryInfo FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null && !File.Exists(Path.Combine(current.FullName, "toolchain.cs")))
        {
            current = current.Parent;
        }

        return current ?? throw new DirectoryNotFoundException("Could not locate repository root from test output path.");
    }

    private static class LoggerCategoryScanner
    {
        // A nameof, a string literal or typeof(X).Name gives a bare or hand-written category.
        private static readonly Regex BareCategory = new(
            @"\.CreateLogger\s*\(\s*(?:nameof\s*\(|\$?@?""|typeof\s*\([^)]*\)\s*\.Name\b)",
            RegexOptions.Compiled);

        public static IReadOnlyList<string> Scan(string path, string source) =>
            [.. BareCategory.Matches(source).Select(match =>
                $"{path}:{LineNumber(source, match.Index)}: create the logger with CreateLogger<T>() " +
                "or, for a static class, LoggerFactory.CreateLogger(typeof(T)), so the category is the full type name")];

        private static int LineNumber(string source, int index) =>
            source.AsSpan(0, index).Count('\n') + 1;
    }
}
