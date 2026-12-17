#:include FeedBuilder.cs
#:include Restore.cs
#:include Pages.cs
#:property DebugType=embedded
#:property PublishAot=false

using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text.Json;

const string Commit = "0123456789abcdef0123456789abcdef01234567";
const string NewVersion = "2.0.0-nightly.90000000015.2";
await using var fixture = new FeedFixture();
using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
var token = timeout.Token;

await fixture.SeedAsync("alpha", ["2.0.0-alpha.149"], token);
var input = fixture.Pack(NewVersion);
var first = Path.Combine(fixture.Root, "first");
await Feed.BuildAsync(fixture.Site, input, first, NewVersion, Commit, token);
Expect(fixture.Versions(first).SetEquals(["2.0.0-alpha.149", NewVersion]), "Migration dropped the legacy alpha build.");
Expect(File.ReadAllBytes(Path.Combine(first, "alpha/index.json"))
    .SequenceEqual(File.ReadAllBytes(Path.Combine(first, "nightly/index.json"))), "The alias differs from the canonical index.");
Directory.Move(fixture.Live, Path.Combine(fixture.Root, "legacy"));
Directory.Move(first, fixture.Live);
await Feed.VerifyAsync(fixture.Site, input, NewVersion, Commit, token);
Console.WriteLine("PASS: Migrates legacy alpha packages and restores all ten exact packages from each address.");

var previousVersion = "2.0.0-nightly.90000000015.1";
var previous = Enumerable.Range(1, 14).Select(i => $"2.0.0-nightly.{90000000000L + i}.1")
    .Append(previousVersion).ToArray();
await fixture.SeedAsync("nightly", previous, token);
var next = Path.Combine(fixture.Root, "next");
await Feed.BuildAsync(fixture.Site, input, next, NewVersion, Commit, token);
Expect(fixture.Versions(next).SetEquals(previous.Skip(2).Append(NewVersion)), "Retention did not keep the newest 14 complete builds.");
Expect(File.ReadAllText(Path.Combine(next, "nightly/alias-started-on.txt")) == "2026-01-31", "The review clock reset.");
Expect(File.ReadAllText(Path.Combine(next, "alpha/index.html")).Contains("2026-07-31", StringComparison.Ordinal), "The review date is not six months after migration.");
Console.WriteLine("PASS: Retains 14 complete builds in numeric run/attempt order without resetting the alias review clock.");

var failed = Path.Combine(fixture.Root, "failed");
await RejectAsync(() => Feed.BuildAsync(fixture.Site, input, failed, NewVersion, Commit, token, sizeLimit: 1), "size");
var missing = Feed.PackagePath(Path.Combine(fixture.Live, "nightly"), fixture.Ids[0], previousVersion);
var preserved = File.ReadAllBytes(missing);
File.Delete(missing);
await RejectAsync(() => Feed.BuildAsync(fixture.Site, input, failed, NewVersion, Commit, token), "404");
await File.WriteAllBytesAsync(missing, preserved, token);
await RejectAsync(() => Feed.BuildAsync(fixture.Site, fixture.Pack(NewVersion, count: 9), failed, NewVersion, Commit, token), "10");
await RejectAsync(() => Feed.BuildAsync(fixture.Site, fixture.Pack(NewVersion, embedSymbols: false), failed, NewVersion, Commit, token), "PDB");
await RejectAsync(() => Feed.BuildAsync(fixture.Site, input, failed, NewVersion, new string('a', 40), token), "commit");
await RejectAsync(() => Feed.BuildAsync(fixture.Site, fixture.Pack(previousVersion), failed, previousVersion, Commit, token), "newer");
File.Delete(Path.Combine(fixture.Live, "nightly/latest.json"));
File.Delete(Path.Combine(fixture.Live, "nightly/index.json"));
await RejectAsync(() => Feed.BuildAsync(fixture.Site, input, failed, NewVersion, Commit, token), "legacy");
Expect(!Directory.Exists(failed), "A failed build left a publishable output directory.");
Expect(fixture.Versions(fixture.Live).SetEquals(previous), "A failed build changed the current package index.");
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

sealed class FeedFixture : IAsyncDisposable
{
    private readonly HttpListener _listener = new();
    private readonly Task _server;
    private int _packageSet;
    public string Root { get; } = Directory.CreateTempSubdirectory("nightly-tests-").FullName;
    public string Live => Path.Combine(Root, "live");
    public Uri Site { get; }
    public string[] Ids { get; } = new[] { "Core", "Ctap2", "Management", "Oath", "OpenPgp", "Piv",
        "SecurityDomain", "WebAuthn", "YubiHsm", "YubiOtp" }.Select(x => $"Yubico.YubiKit.{x}").ToArray();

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

    public async Task SeedAsync(string channel, string[] versions, CancellationToken token)
    {
        var folder = Directory.CreateDirectory(Path.Combine(Live, channel)).FullName;
        var index = JsonSerializer.Serialize(new { resources = new[]
        {
            new Dictionary<string, string> { ["@type"] = "http://schema.emgarten.com/sleet#PackageIndex/1.0.0",
                ["@id"] = new Uri(Site, $"{channel}/sleet.packageindex.json").AbsoluteUri }
        }});
        await File.WriteAllTextAsync(Path.Combine(folder, "index.json"), index, token);
        await File.WriteAllTextAsync(Path.Combine(folder, "sleet.packageindex.json"),
            JsonSerializer.Serialize(new { packages = Ids.ToDictionary(id => id, _ => versions) }), token);
        foreach (var version in versions)
            foreach (var id in Ids)
                CreatePackage(Feed.PackagePath(folder, id, version), id, version, embedSymbols: true);
        if (channel == "nightly")
        {
            await File.WriteAllTextAsync(Path.Combine(Live, "alpha/index.json"), index, token);
            await File.WriteAllTextAsync(Path.Combine(folder, "alias-started-on.txt"), "2026-01-31", token);
            await File.WriteAllTextAsync(Path.Combine(folder, "latest.json"), JsonSerializer.Serialize(new
            {
                version = versions[^1], commit = "0123456789abcdef0123456789abcdef01234567",
                publishedAt = "2026-01-31T00:00:00Z", feedUrl = new Uri(Site, "nightly/index.json"), packages = Ids
            }), token);
        }
    }

    public string Pack(string version, int count = 10, bool embedSymbols = true)
    {
        var folder = Directory.CreateDirectory(Path.Combine(Root, $"input-{++_packageSet}")).FullName;
        foreach (var id in Ids.Take(count))
            CreatePackage(Path.Combine(folder, $"{id}.{version}.nupkg"), id, version, embedSymbols);
        return folder;
    }

    public HashSet<string> Versions(string root)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "nightly/sleet.packageindex.json")));
        return doc.RootElement.GetProperty("packages").GetProperty(Ids[0]).EnumerateArray()
            .Select(x => x.GetString() ?? throw new InvalidDataException()).ToHashSet(StringComparer.Ordinal);
    }

    private static void CreatePackage(string path, string id, string version, bool embedSymbols)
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
            zip.CreateEntryFromFile(Assembly.GetExecutingAssembly().Location, $"lib/net10.0/{id}.dll");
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
