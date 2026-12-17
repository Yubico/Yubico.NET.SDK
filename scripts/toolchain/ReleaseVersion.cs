using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

static partial class ReleaseVersion
{
    const string Positive = "[1-9][0-9]*";
    const string Component = "(?:0|" + Positive + ")";
    const string Product = $@"(?<major>{Component})\.(?<minor>{Component})\.(?<patch>{Component})";

    static readonly Lazy<string> s_prefix = new(ReadPrefix);
    static readonly string[] s_productParts = ["major", "minor", "patch"];

    public static string Prefix => s_prefix.Value;

    public static bool IsNightly(string? version) => IsCurrent(version, "nightly");

    public static string NextBeta(IEnumerable<string> tags)
    {
        var numbers = tags.Where(tag => IsCurrent(tag, "beta"))
            .Select(tag => int.Parse(tag.AsSpan(tag.LastIndexOf('.') + 1), System.Globalization.CultureInfo.InvariantCulture));
        return $"{Prefix}-beta.{checked(numbers.DefaultIfEmpty().Max() + 1)}";
    }

    public static string DevelopmentBuild(bool isNightly, string run, string attempt)
    {
        var channel = isNightly ? "nightly" : "dev";
        var version = $"{Prefix}-{channel}.{run}.{attempt}";
        if (!VersionPattern().IsMatch(version))
            throw new FormatException("Expected positive numeric run and attempt identifiers.");
        return version;
    }

    public static string RequireBeta(string? version) => version is not null && IsCurrent(version, "beta")
        ? version
        : throw new FormatException($"Pass --package-version {Prefix}-beta.N with a positive integer N.");

    public static bool IsFeedVersion(string version) => IsFeedMatch(VersionPattern().Match(version));

    public static bool IsHistoricalNightly(string version) => VersionPattern().Match(version).Groups["nightly"].Success;

    public static int Compare(string left, string right)
    {
        var a = RequireFeedVersion(left).Groups;
        var b = RequireFeedVersion(right).Groups;
        foreach (var part in s_productParts)
        {
            var productOrder = CompareNumber(a[part], b[part]);
            if (productOrder != 0)
                return productOrder;
        }

        // Nightlies supersede legacy alphas for the same product version, regardless of build number.
        var channelOrder = a["nightly"].Success.CompareTo(b["nightly"].Success);
        if (channelOrder != 0)
            return channelOrder;

        var buildOrder = CompareNumber(a["build"], b["build"]);
        return buildOrder != 0 ? buildOrder : CompareNumber(a["attempt"], b["attempt"]);
    }

    static bool IsCurrent(string? version, string channel)
    {
        if (version is null)
            return false;
        var match = VersionPattern().Match(version);
        return match.Groups[channel].Success && match.Groups["prefix"].Value == Prefix;
    }

    static bool IsFeedMatch(Match match) => match.Groups["alpha"].Success || match.Groups["nightly"].Success;

    static Match RequireFeedVersion(string version)
    {
        var match = VersionPattern().Match(version);
        return IsFeedMatch(match) ? match : throw new InvalidDataException($"Unexpected feed version: {version}.");
    }

    static int CompareNumber(Group left, Group right)
    {
        // Canonical decimal components sort numerically by length, then ordinal value, without integer limits.
        var lengthOrder = left.Length.CompareTo(right.Length);
        return lengthOrder != 0 ? lengthOrder : string.CompareOrdinal(left.Value, right.Value);
    }

    static string ReadPrefix()
    {
        var prefix = ReleaseSettings.Read("Directory.Packages.props", "YubiKitVersionPrefix");
        return PrefixPattern().IsMatch(prefix) ? prefix
            : throw new InvalidDataException("Set YubiKitVersionPrefix to a major.minor.patch version in Directory.Packages.props.");
    }

    [GeneratedRegex($@"\A{Product}\z", RegexOptions.CultureInvariant)]
    private static partial Regex PrefixPattern();

    [GeneratedRegex($@"\A(?<prefix>{Product})-(?:" +
        $@"(?:(?<nightly>nightly)|dev)\.(?<build>{Positive})\.(?<attempt>{Positive})|" +
        $@"(?<alpha>alpha)\.(?<build>{Positive})|(?<beta>beta)\.{Positive}|dev)\z", RegexOptions.CultureInvariant)]
    private static partial Regex VersionPattern();
}

static class ReleaseSettings
{
    public static string RepositoryUrl { get; } = Read("Directory.Build.props", "RepositoryUrl");
    public static Uri Pages { get; } = new(Read("Directory.Build.props", "YubiKitPagesUrl"));

    // These release inputs are literal values. Evaluate project-specific properties through MSBuild instead.
    internal static string Read(string file, string property)
    {
        for (DirectoryInfo? directory = new(Directory.GetCurrentDirectory()); directory is not null; directory = directory.Parent)
        {
            var path = Path.Combine(directory.FullName, file);
            if (File.Exists(path))
                return (string?)XDocument.Load(path).Descendants(property).SingleOrDefault()
                    ?? throw new InvalidDataException($"Set {property} in {path}.");
        }
        throw new FileNotFoundException($"Run from the repository to read {file}.");
    }
}
