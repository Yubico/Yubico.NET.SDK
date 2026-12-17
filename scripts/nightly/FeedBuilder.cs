using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

internal static partial class Feed
{
    private const int RetainedBuilds = 14;
    private const long PagesSizeLimit = 900 * 1024 * 1024;
    private const string PackageIndexType = "http://schema.emgarten.com/sleet#PackageIndex/1.0.0";
    private const string BuildManifest = "nightly/builds.json";
    private static readonly Comparer<string> VersionOrder = Comparer<string>.Create(ReleaseVersion.Compare);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static async Task BuildAsync(Uri site, string packages, string output, string version, string commit, Inventory inventory,
        CancellationToken token, long sizeLimit = PagesSizeLimit)
    {
        CheckBuild(version, commit);
        var inputs = CheckPackages(packages, version, commit, inventory);
        output = Path.GetFullPath(output);
        if (Path.Exists(output))
            throw new IOException($"Output already exists: {output}. Choose a new staging path.");

        using var client = CreateClient(site);
        var history = await ReadHistoryAsync(client, token);
        var newest = history.Builds[0].Version;
        if (ReleaseVersion.Compare(version, newest) <= 0)
            throw new InvalidDataException($"Build {version} must be newer than {newest}.");

        var parent = Path.GetDirectoryName(output) ?? throw new IOException("Choose a staging path below the filesystem root.");
        Directory.CreateDirectory(parent);
        var stage = Directory.CreateDirectory(Path.Combine(parent, $".nightly-{Guid.NewGuid():N}")).FullName;
        try
        {
            var incoming = Directory.CreateDirectory(Path.Combine(stage, "packages")).FullName;
            var retained = history.Builds.Take(RetainedBuilds - 1).ToArray();
            await StagePackagesAsync(client, history.Channel, retained, inputs, incoming, sizeLimit, token);
            var pages = Path.Combine(stage, "pages");
            Build[] builds = [new(version, inventory.PackageIds), ..retained];
            await GenerateFeedAsync(site, stage, pages, incoming, builds, token);
            await WritePagesAsync(site, pages, builds, commit, history.AliasStartedOn, token);
            var bytes = Directory.EnumerateFiles(pages, "*", SearchOption.AllDirectories).Sum(path => new FileInfo(path).Length);
            if (bytes > sizeLimit)
                throw SizeError(sizeLimit);

            Directory.Move(pages, output);
            Console.WriteLine($"Staged {1 + retained.Length} complete builds ({bytes.ToString("N0", CultureInfo.InvariantCulture)} bytes) in {output}.");
        }
        finally
        {
            Directory.Delete(stage, recursive: true);
        }
    }

    private static async Task<History> ReadHistoryAsync(HttpClient client, CancellationToken token)
    {
        var latest = await ReadOptionalAsync(client, "nightly/latest.json", token);
        var index = await ReadOptionalAsync(client, "nightly/index.json", token);
        if (latest is null && index is null)
            return await ReadLegacyHistoryAsync(client, token);
        if (latest is null || index is null || !HasPackageIndex(index, new Uri(BaseUri(client), "nightly/sleet.packageindex.json")))
            throw new InvalidDataException("The live nightly feed is incomplete. Check Pages before retrying.");
        var live = ReadLatest(latest, BaseUri(client));
        var manifest = await ReadRequiredAsync(client, BuildManifest, token);
        var recorded = JsonSerializer.Deserialize<Build[]>(manifest, Json)
            ?? throw new InvalidDataException("Missing build inventories in builds.json.");
        var json = await ReadRequiredAsync(client, "nightly/sleet.packageindex.json", token);
        var builds = ReadBuilds(json);
        CheckBuilds(builds, recorded);
        var newest = builds.FirstOrDefault();
        if (newest is null || newest.Version != live.Version || !SamePackages(newest.Packages, live.Packages))
            throw new InvalidDataException("The newest live build disagrees with latest.json. Retry after Pages has settled.");
        var aliasDate = await ReadRequiredAsync(client, "nightly/alias-started-on.txt", token);
        return new History("nightly", [..recorded.OrderByDescending(build => build.Version, VersionOrder)],
            DateOnly.ParseExact(aliasDate, "yyyy-MM-dd", CultureInfo.InvariantCulture));
    }

    private static async Task<History> ReadLegacyHistoryAsync(HttpClient client, CancellationToken token)
    {
        var legacy = await ReadOptionalAsync(client, "alpha/index.json", token);
        if (legacy is null || !HasPackageIndex(legacy, new Uri(BaseUri(client), "alpha/sleet.packageindex.json")))
            throw new InvalidDataException("Cannot bootstrap without the legacy alpha feed. Check Pages before retrying.");
        var json = await ReadRequiredAsync(client, "alpha/sleet.packageindex.json", token);
        var migrated = ReadBuilds(json);
        if (migrated.Length == 0 || migrated.Any(build => ReleaseVersion.IsHistoricalNightly(build.Version) ||
            !SamePackages(build.Packages, migrated[0].Packages)))
            throw new InvalidDataException("The legacy alpha feed must list complete alpha builds before migration.");
        return new History("alpha", migrated, DateOnly.FromDateTime(DateTime.UtcNow));
    }

    private static Build[] ReadBuilds(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var packages = doc.RootElement.GetProperty("packages").EnumerateObject().ToArray();
        CheckPackageIds([..packages.Select(p => p.Name)]);
        var builds = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var package in packages)
        {
            var versions = package.Value.EnumerateArray().Select(value => value.GetString()).ToArray();
            if (versions.Length == 0 || versions.Distinct(StringComparer.Ordinal).Count() != versions.Length)
                throw new InvalidDataException($"Missing or duplicate versions for {package.Name} in the feed index.");
            foreach (var version in versions)
            {
                if (version is null || !ReleaseVersion.IsFeedVersion(version))
                    throw new InvalidDataException($"Unexpected feed version: {version}.");
                if (!builds.TryGetValue(version, out var ids))
                    builds.Add(version, ids = []);
                ids.Add(package.Name);
            }
        }
        return [..builds.OrderByDescending(pair => pair.Key, VersionOrder).Select(pair => new Build(pair.Key, [..pair.Value]))];
    }

    private static void CheckBuilds(Build[] indexed, Build[] recorded)
    {
        var expected = recorded.ToDictionary(build => build.Version, build => build.Packages, StringComparer.Ordinal);
        if (indexed.Length != expected.Count)
            throw new InvalidDataException("The package index and builds.json list different versions.");
        foreach (var build in indexed)
        {
            if (!expected.TryGetValue(build.Version, out var ids) || !SamePackages(build.Packages, ids))
                throw new InvalidDataException($"The package index disagrees with builds.json for {build.Version}.");
        }
    }

    private static async Task StagePackagesAsync(HttpClient client, string channel, Build[] retained, string[] inputs,
        string incoming, long sizeLimit, CancellationToken token)
    {
        var remaining = sizeLimit - inputs.Sum(path => new FileInfo(path).Length);
        if (remaining < 0)
            throw SizeError(sizeLimit);
        foreach (var path in inputs)
            File.Copy(path, Path.Combine(incoming, Path.GetFileName(path)));
        foreach (var build in retained)
        foreach (var id in build.Packages)
        {
            var path = Path.Combine(incoming, $"{id}.{build.Version}.nupkg");
            var remotePath = $"{channel}/{PackagePath("", id, build.Version).Replace('\\', '/')}";
            remaining -= await DownloadAsync(client, remotePath, path, remaining, sizeLimit, token);
            CheckPackage(path, id, build.Version);
        }
    }

    private static async Task<long> DownloadAsync(HttpClient client, string relative, string destination,
        long remaining, long sizeLimit, CancellationToken token)
    {
        using var response = await client.GetAsync(relative, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > remaining)
            throw SizeError(sizeLimit);
        await using var source = await response.Content.ReadAsStreamAsync(token);
        await using var output = File.Create(destination);
        var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            long size = 0;
            while (await source.ReadAsync(buffer.AsMemory(), token) is var count && count != 0)
            {
                size += count;
                if (size > remaining)
                    throw SizeError(sizeLimit);
                await output.WriteAsync(buffer.AsMemory(0, count), token);
            }
            return size;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static async Task GenerateFeedAsync(Uri site, string stage, string pages, string incoming, Build[] builds,
        CancellationToken token)
    {
        var feed = Path.Combine(pages, "nightly");
        var config = Path.Combine(stage, "sleet.json");
        var settings = new { sources = new[] { new { name = "nightly", type = "local", path = feed,
            baseURI = new Uri(site, "nightly/").AbsoluteUri } } };
        await File.WriteAllTextAsync(config, JsonSerializer.Serialize(settings, Json), token);
        await DotnetAsync(["sleet", "init", "--config", config, "--source", "nightly"], token);
        await DotnetAsync(["sleet", "push", incoming, "--config", config, "--source", "nightly"], token);
        await DotnetAsync(["sleet", "validate", "--config", config, "--source", "nightly"], token);
        var generated = await File.ReadAllTextAsync(Path.Combine(feed, "sleet.packageindex.json"), token);
        CheckBuilds(ReadBuilds(generated), builds);
    }

    private static async Task WritePagesAsync(Uri site, string pages, Build[] builds, string commit, DateOnly aliasStartedOn,
        CancellationToken token)
    {
        var feed = Path.Combine(pages, "nightly");
        var alias = Directory.CreateDirectory(Path.Combine(pages, "alpha")).FullName;
        File.Copy(Path.Combine(feed, "index.json"), Path.Combine(alias, "index.json"));
        var current = builds[0];
        var latest = new Latest(current.Version, commit, DateTimeOffset.UtcNow, new Uri(site, "nightly/index.json"), current.Packages);
        await File.WriteAllTextAsync(Path.Combine(feed, "latest.json"), JsonSerializer.Serialize(latest, Json), token);
        await File.WriteAllTextAsync(Path.Combine(pages, BuildManifest), JsonSerializer.Serialize(builds, Json), token);
        await File.WriteAllTextAsync(Path.Combine(feed, "alias-started-on.txt"), IsoDate(aliasStartedOn), token);
        var landing = Pages.Landing(site, latest.FeedUrl, current.Version, commit, current.Packages, IsoDate(aliasStartedOn.AddMonths(6)));
        await File.WriteAllTextAsync(Path.Combine(pages, "index.html"), landing, token);
        await File.WriteAllTextAsync(Path.Combine(feed, "index.html"), landing, token);
        await File.WriteAllTextAsync(Path.Combine(alias, "index.html"), Pages.Redirect(site, IsoDate(aliasStartedOn.AddMonths(6))), token);
        await File.WriteAllTextAsync(Path.Combine(pages, "404.html"), Pages.NotFound(site), token);
    }

    private static string[] CheckPackages(string folder, string version, string commit, Inventory inventory)
    {
        CheckPackageIds(inventory.PackageIds);
        if (!FrameworkPattern().IsMatch(inventory.Framework))
            throw new InvalidDataException("Expected one target framework in the release manifest.");
        var inputs = Directory.GetFiles(folder, "*.nupkg");
        if (inputs.Length != inventory.PackageIds.Length || Directory.EnumerateFiles(folder, "*.snupkg").Any())
            throw new InvalidDataException("Pack one .nupkg per listed package ID, with embedded symbols and no .snupkg files.");
        return [..inventory.PackageIds.Select(id =>
        {
            var path = Path.Combine(folder, $"{id}.{version}.nupkg");
            CheckPackage(path, id, version, commit, inventory.Framework);
            return path;
        })];
    }

    private static void CheckPackage(string path, string id, string version, string? expectedCommit = null, string? framework = null)
    {
        using var package = ZipFile.OpenRead(path);
        var nuspec = package.Entries.Single(e => e.Name.EndsWith(".nuspec", StringComparison.Ordinal));
        using var spec = nuspec.Open();
        var root = XDocument.Load(spec).Root ?? throw new InvalidDataException($"Missing nuspec root in {path}.");
        var ns = root.Name.Namespace;
        var metadata = root.Element(ns + "metadata");
        if (!string.Equals((string?)metadata?.Element(ns + "id"), id, StringComparison.OrdinalIgnoreCase) ||
            (string?)metadata?.Element(ns + "version") != version)
            throw new InvalidDataException($"Expected {id} {version} in {path}.");
        if (expectedCommit is not null && (string?)metadata?.Element(ns + "repository")?.Attribute("commit") != expectedCommit)
            throw new InvalidDataException($"Expected repository commit {expectedCommit} in {path}.");
        if (framework is not null)
            CheckSymbols(package, id, framework);
    }

    private static void CheckSymbols(ZipArchive package, string id, string framework)
    {
        var entries = package.Entries.Where(entry => entry.FullName.StartsWith("lib/", StringComparison.Ordinal) &&
            entry.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (!entries.Any(entry => entry.FullName == $"lib/{framework}/{entry.Name}"))
            throw new InvalidDataException($"Cannot check embedded PDB: {id} has no library assembly for {framework}.");
        foreach (var entry in entries)
        {
            using var source = entry.Open();
            using var dll = new MemoryStream();
            source.CopyTo(dll);
            dll.Position = 0;
            using var reader = new PEReader(dll);
            if (!reader.ReadDebugDirectory().Any(e => e.Type == DebugDirectoryEntryType.EmbeddedPortablePdb))
                throw new InvalidDataException($"Missing embedded PDB in {entry.FullName}. Pack with --embed-symbols.");
        }
    }

    private static Latest ReadLatest(string json, Uri site)
    {
        var latest = JsonSerializer.Deserialize<Latest>(json, Json) ?? throw new InvalidDataException("Missing latest.json metadata.");
        CheckBuild(latest.Version, latest.Commit);
        if (latest.PublishedAt == default || latest.FeedUrl != new Uri(site, "nightly/index.json"))
            throw new InvalidDataException("latest.json has an unexpected publish time or feed URL.");
        CheckPackageIds(latest.Packages);
        return latest;
    }

    private static bool HasPackageIndex(string json, Uri expected)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("resources").EnumerateArray().Any(resource =>
            resource.GetProperty("@type").GetString() == PackageIndexType && resource.GetProperty("@id").GetString() == expected.AbsoluteUri);
    }

    private static void CheckBuild(string? version, string? commit)
    {
        if (version is null || !ReleaseVersion.IsHistoricalNightly(version) || commit is null || !CommitPattern().IsMatch(commit))
            throw new InvalidDataException("Expected a nightly version and a full lowercase commit hash.");
    }

    private static void CheckPackageIds(string[]? ids)
    {
        if (ids is null || ids.Length == 0 || ids.Any(id => id is null || !PackageIdPattern().IsMatch(id)) ||
            ids.Distinct(StringComparer.OrdinalIgnoreCase).Count() != ids.Length)
            throw new InvalidDataException("Expected a nonempty list of unique package IDs.");
    }

    private static bool SamePackages(string[] left, string[]? right) => right is not null && left.Length == right.Length &&
        new HashSet<string>(left, StringComparer.OrdinalIgnoreCase).SetEquals(right);

    public static string PackagePath(string folder, string id, string version)
    {
        id = id.ToLowerInvariant();
        return Path.Combine(folder, "flatcontainer", id, version, $"{id}.{version}.nupkg");
    }

    private static HttpClient CreateClient(Uri site)
    {
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = site };
        client.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue { NoCache = true };
        return client;
    }

    private static Uri BaseUri(HttpClient client) => client.BaseAddress ?? throw new InvalidOperationException("Missing Pages base URL.");

    private static async Task<string?> ReadOptionalAsync(HttpClient client, string path, CancellationToken token)
    {
        using var response = await client.GetAsync($"{path}?probe={Guid.NewGuid():N}", token);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(token);
    }

    private static async Task<string> ReadRequiredAsync(HttpClient client, string path, CancellationToken token) =>
        await ReadOptionalAsync(client, path, token) ?? throw new InvalidDataException($"Pages returned 404 for {path}.");

    private static async Task DotnetAsync(string[] arguments, CancellationToken token, string? workingDirectory = null)
    {
        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false };
        if (workingDirectory is not null)
            start.WorkingDirectory = workingDirectory;
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Cannot start dotnet.");
        try { await process.WaitForExitAsync(token); }
        catch (OperationCanceledException) { process.Kill(entireProcessTree: true); throw; }
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"dotnet {string.Join(' ', arguments[..Math.Min(arguments.Length, 2)])} exited with {process.ExitCode}.");
    }

    private static Exception SizeError(long limit) => new InvalidDataException(
        $"The Pages site exceeds the {limit.ToString("N0", CultureInfo.InvariantCulture)}-byte size limit. No site was staged.");
    private static string IsoDate(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public sealed record Inventory(string[] PackageIds, string Framework)
    {
        public static Inventory Read(string folder, string version, string commit)
        {
            using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "manifest.json")));
            var manifest = document.RootElement;
            if (manifest.GetProperty("version").GetString() != version || manifest.GetProperty("commit").GetString() != commit)
                throw new InvalidDataException("The release manifest does not match the nightly version and commit.");
            var ids = manifest.GetProperty("packages").EnumerateArray().Select(p => p.GetProperty("id").GetString() ?? "");
            return new Inventory([..ids], manifest.GetProperty("framework").GetString() ?? "");
        }
    }

    private sealed record Latest(string Version, string Commit, DateTimeOffset PublishedAt, Uri FeedUrl, string[] Packages);
    private sealed record Build(string Version, string[] Packages);
    private sealed record History(string Channel, Build[] Builds, DateOnly AliasStartedOn);

    [GeneratedRegex(@"\A[A-Za-z0-9_-]+(?:\.[A-Za-z0-9_-]+)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex PackageIdPattern();

    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9.-]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex FrameworkPattern();

    [GeneratedRegex(@"\A[0-9a-f]{40}\z", RegexOptions.CultureInvariant)]
    private static partial Regex CommitPattern();
}
