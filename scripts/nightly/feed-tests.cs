#:include FeedBuilder.cs
#:include Restore.cs
#:include Pages.cs
#:include ../toolchain/ReleaseVersion.cs
#:include ../toolchain/ConsumerProject.cs
#:property DebugType=embedded
#:property PublishAot=false

using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

const string Commit = "0123456789abcdef0123456789abcdef01234567";
const string AlphaVersion = "2.0.0-alpha.149";
const string FirstVersion = "2.0.0-nightly.22.10";
const string NewVersion = "2.1.0-nightly.2.1";
await using var fixture = new FeedFixture();
using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
var token = timeout.Token;

var old = new Feed.Inventory([..Enumerable.Range(1, 10).Select(i => $"Fixture.Module{i}")], "net10.0");
var current = new Feed.Inventory(["Fixture.Renamed", ..old.PackageIds.Skip(2), "Fixture.NewA", "Fixture.NewB"], "net10.0-windows");
File.WriteAllText(Path.Combine(fixture.Root, "manifest.json"), JsonSerializer.Serialize(new
{
    version = FirstVersion, commit = Commit, framework = current.Framework,
    packages = current.PackageIds.Select(id => new { id })
}));
var discovered = Feed.Inventory.Read(fixture.Root, FirstVersion, Commit);
await RejectAsync(() => Task.FromResult(Feed.Inventory.Read(fixture.Root, NewVersion, Commit)), "does not match");
await RejectAsync(() => Task.FromResult(Feed.Inventory.Read(fixture.Root, FirstVersion, "another commit")), "does not match");
Expect(discovered.Framework == current.Framework && discovered.PackageIds.SequenceEqual(current.PackageIds),
    "Read the framework and package IDs from the release manifest.");
await fixture.SeedAsync("alpha", [new(AlphaVersion, old)], token);
var firstInput = fixture.Pack(FirstVersion, current);
var first = Path.Combine(fixture.Root, "first");
await Feed.BuildAsync(fixture.Site, firstInput, first, FirstVersion, Commit, current, token);
Expect(fixture.Versions(first).SetEquals([AlphaVersion, FirstVersion]), "Migration dropped the legacy alpha build.");
Expect(fixture.PackagesFor(first, AlphaVersion).SetEquals(old.PackageIds), "Migration changed the alpha package inventory.");
Expect(fixture.PackagesFor(first, FirstVersion).SetEquals(current.PackageIds), "The new build does not have its own inventory.");
Expect(File.ReadAllBytes(Path.Combine(first, "alpha/index.json"))
    .SequenceEqual(File.ReadAllBytes(Path.Combine(first, "nightly/index.json"))), "The alias differs from the canonical index.");
Directory.Move(fixture.Live, Path.Combine(fixture.Root, "legacy"));
Directory.Move(first, fixture.Live);
await Feed.VerifyAsync(fixture.Site, firstInput, FirstVersion, Commit, current, token);
Console.WriteLine("PASS: Migrates a ten-package alpha build to an eleven-package nightly build and restores the exact new packages from each address.");

var previousVersion = "2.0.0-nightly.22.1";
SeedBuild[] previous = [..Enumerable.Range(9, 14).Select(i => new SeedBuild($"2.0.0-nightly.{i}.1", old)),
    new(FirstVersion, current)];
Directory.Delete(fixture.Live, recursive: true);
await fixture.SeedAsync("nightly", previous, token);
var input = fixture.Pack(NewVersion, current);
var next = Path.Combine(fixture.Root, "next");
await Feed.BuildAsync(fixture.Site, input, next, NewVersion, Commit, current, token);
Expect(fixture.Versions(next).SetEquals(previous.Skip(2).Select(build => build.Version).Append(NewVersion)),
    "Retention did not keep the newest 14 complete builds across version prefixes.");
Expect(fixture.PackagesFor(next, previousVersion).SetEquals(old.PackageIds), "Retention lost a removed or renamed package.");
Expect(fixture.PackagesFor(next, FirstVersion).SetEquals(current.PackageIds), "Retention changed the inventory of a previous nightly build.");
Expect(File.ReadAllText(Path.Combine(next, "nightly/alias-started-on.txt")) == "2026-01-31", "The review clock reset.");
Expect(File.ReadAllText(Path.Combine(next, "alpha/index.html")).Contains("2026-07-31", StringComparison.Ordinal), "The review date is not six months after migration.");
Console.WriteLine("PASS: Retains each build's inventory in numeric version/run/attempt order across 2.0.0 and 2.1.0 without resetting the alias review clock.");

var failed = Path.Combine(fixture.Root, "failed");
Task PrepareAsync() => Feed.BuildAsync(fixture.Site, input, failed, NewVersion, Commit, current, token);

await RejectAsync(() => Feed.BuildAsync(fixture.Site, input, failed, NewVersion, Commit, current, token, sizeLimit: 1), "size");
var liveIndex = Path.Combine(fixture.Live, "nightly/sleet.packageindex.json");
var indexJson = await File.ReadAllTextAsync(liveIndex, token);
var altered = JsonNode.Parse(indexJson) ?? throw new InvalidDataException();
altered["packages"]?.AsObject().Remove(old.PackageIds[0]);
await File.WriteAllTextAsync(liveIndex, altered.ToJsonString(), token);
await RejectAsync(PrepareAsync, "disagrees with builds.json");
await File.WriteAllTextAsync(liveIndex, indexJson, token);

var missing = Feed.PackagePath(Path.Combine(fixture.Live, "nightly"), old.PackageIds[0], previousVersion);
var preserved = File.ReadAllBytes(missing);
File.Delete(missing);
await RejectAsync(PrepareAsync, "404");
File.Copy(Feed.PackagePath(Path.Combine(fixture.Live, "nightly"), old.PackageIds[1], previousVersion), missing);
await RejectAsync(PrepareAsync, $"Expected {old.PackageIds[0]} {previousVersion}");
await File.WriteAllBytesAsync(missing, preserved, token);
await RejectAsync(() => Feed.BuildAsync(fixture.Site, fixture.Pack(NewVersion, old), failed, NewVersion, Commit, current, token), "listed package ID");
await RejectAsync(() => Feed.BuildAsync(fixture.Site, fixture.Pack(NewVersion, current, embedSymbols: false), failed, NewVersion, Commit, current, token), "PDB");
await RejectAsync(() => Feed.BuildAsync(fixture.Site, input, failed, NewVersion, new string('a', 40), current, token), "commit");
await RejectAsync(() => Feed.BuildAsync(fixture.Site, input, failed, NewVersion, Commit, current with { Framework = old.Framework }, token), "library assembly");
await RejectAsync(() => Feed.BuildAsync(fixture.Site, firstInput, failed, FirstVersion, Commit, current, token), "newer");
var liveManifest = Path.Combine(fixture.Live, "nightly/builds.json");
File.Move(liveManifest, liveManifest + ".bak");
await RejectAsync(PrepareAsync, "404 for nightly/builds.json");
File.Move(liveManifest + ".bak", liveManifest);
File.Delete(Path.Combine(fixture.Live, "nightly/latest.json"));
File.Delete(Path.Combine(fixture.Live, "nightly/index.json"));
await RejectAsync(PrepareAsync, "legacy");
Expect(!Directory.Exists(failed), "A failed build left a publishable output directory.");
Expect(fixture.Versions(fixture.Live).SetEquals(previous.Select(build => build.Version)), "A failed build changed the current package index.");
Console.WriteLine("PASS: Failed size, history, package, stale-run and partial-site checks leave the live feed unchanged.");
Console.WriteLine("3 passed, 0 failed");

static void Expect(bool isTrue, string message)
{
    if (!isTrue)
        throw new InvalidOperationException(message);
}

static async Task RejectAsync(Func<Task> action, string message)
{
    try
    {
        await action();
    }
    catch (Exception e) when (e.Message.Contains(message, StringComparison.OrdinalIgnoreCase))
    {
        return;
    }
    throw new InvalidOperationException($"Expected the build to fail with a message containing '{message}'.");
}

sealed record SeedBuild(string Version, Feed.Inventory Inventory);

sealed class FeedFixture : IAsyncDisposable
{
    private readonly HttpListener _listener = new();
    private readonly Task _server;
    private int _packageSet;
    public string Root { get; } = Directory.CreateTempSubdirectory("nightly-tests-").FullName;
    public string Live => Path.Combine(Root, "live");
    public Uri Site { get; }

    public FeedFixture()
    {
        using var socket = new TcpListener(IPAddress.Loopback, 0);
        socket.Start();
        Site = new Uri($"http://127.0.0.1:{((IPEndPoint)socket.LocalEndpoint).Port}/sdk/");
        socket.Stop();
        _listener.Prefixes.Add(Site.AbsoluteUri);
        _listener.Start();
        _server = ServeAsync();
    }

    public async Task SeedAsync(string channel, SeedBuild[] builds, CancellationToken token)
    {
        var folder = Directory.CreateDirectory(Path.Combine(Live, channel)).FullName;
        var index = JsonSerializer.Serialize(new { resources = new[]
        {
            new Dictionary<string, string> { ["@type"] = "http://schema.emgarten.com/sleet#PackageIndex/1.0.0",
                ["@id"] = new Uri(Site, $"{channel}/sleet.packageindex.json").AbsoluteUri }
        }});
        await File.WriteAllTextAsync(Path.Combine(folder, "index.json"), index, token);
        var packages = builds.SelectMany(build => build.Inventory.PackageIds.Select(id => (id, build.Version)))
            .GroupBy(package => package.id).ToDictionary(group => group.Key, group => group.Select(package => package.Version));
        await File.WriteAllTextAsync(Path.Combine(folder, "sleet.packageindex.json"), JsonSerializer.Serialize(new { packages }), token);
        foreach (var build in builds)
            foreach (var id in build.Inventory.PackageIds)
                CreatePackage(Feed.PackagePath(folder, id, build.Version), id, build.Version, build.Inventory.Framework, embedSymbols: true);
        if (channel == "nightly")
        {
            await File.WriteAllTextAsync(Path.Combine(folder, "builds.json"), JsonSerializer.Serialize(builds.Select(build => new
            {
                version = build.Version, packages = build.Inventory.PackageIds
            })), token);
            Directory.CreateDirectory(Path.Combine(Live, "alpha"));
            await File.WriteAllTextAsync(Path.Combine(Live, "alpha/index.json"), index, token);
            await File.WriteAllTextAsync(Path.Combine(folder, "alias-started-on.txt"), "2026-01-31", token);
            await File.WriteAllTextAsync(Path.Combine(folder, "latest.json"), JsonSerializer.Serialize(new
            {
                version = builds[^1].Version, commit = "0123456789abcdef0123456789abcdef01234567",
                publishedAt = "2026-01-31T00:00:00Z", feedUrl = new Uri(Site, "nightly/index.json"), packages = builds[^1].Inventory.PackageIds
            }), token);
        }
    }

    public string Pack(string version, Feed.Inventory inventory, bool embedSymbols = true)
    {
        var folder = Directory.CreateDirectory(Path.Combine(Root, $"input-{++_packageSet}")).FullName;
        foreach (var id in inventory.PackageIds)
            CreatePackage(Path.Combine(folder, $"{id}.{version}.nupkg"), id, version, inventory.Framework, embedSymbols);
        return folder;
    }

    public HashSet<string> Versions(string root) => ReadIndex(root).Values.SelectMany(versions => versions).ToHashSet(StringComparer.Ordinal);

    public HashSet<string> PackagesFor(string root, string version) => ReadIndex(root)
        .Where(package => package.Value.Contains(version, StringComparer.Ordinal)).Select(package => package.Key)
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static Dictionary<string, string[]> ReadIndex(string root)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "nightly/sleet.packageindex.json")));
        return doc.RootElement.GetProperty("packages").Deserialize<Dictionary<string, string[]>>() ?? throw new InvalidDataException();
    }

    private static void CreatePackage(string path, string id, string version, string framework, bool embedSymbols)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? throw new InvalidDataException());
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        using (var writer = new StreamWriter(zip.CreateEntry($"{id}.nuspec").Open()))
            writer.Write($"""
                <package><metadata><id>{id}</id><version>{version}</version><authors>Fixture</authors>
                <description>Feed fixture</description><repository type="git" commit="0123456789abcdef0123456789abcdef01234567" />
                </metadata></package>
                """);
        if (embedSymbols)
            zip.CreateEntryFromFile(Assembly.GetExecutingAssembly().Location, $"lib/{framework}/Fixture.Library.dll");
    }

    private async Task ServeAsync()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext request;
            try { request = await _listener.GetContextAsync(); }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException && !_listener.IsListening) { return; }
            using var response = request.Response;
            response.KeepAlive = false;
            var url = request.Request.Url ?? throw new InvalidDataException();
            var path = Path.Combine(Live, url.AbsolutePath[Site.AbsolutePath.Length..]);
            if (!File.Exists(path))
            {
                response.StatusCode = 404;
                continue;
            }
            using var input = File.OpenRead(path);
            response.ContentLength64 = input.Length;
            await input.CopyToAsync(response.OutputStream);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _listener.Close();
        await _server;
        Directory.Delete(Root, recursive: true);
    }
}
