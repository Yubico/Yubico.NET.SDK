using System.Security.Cryptography;
using System.Xml.Linq;

internal static partial class Feed
{
    public static async Task VerifyAsync(Uri site, string packages, string version, string commit, CancellationToken token)
    {
        CheckBuild(version, commit);
        var inputs = CheckPackages(packages, version, commit);
        using var client = CreateClient(site);
        var latest = ReadLatest(await ReadRequiredAsync(client, "nightly/latest.json", token), site);
        if (latest.Version != version || latest.Commit != commit)
            throw new InvalidDataException($"Pages is serving {latest.Version} ({latest.Commit}), expected {version} ({commit}).");

        var canonical = await client.GetByteArrayAsync($"nightly/index.json?version={version}", token);
        var alias = await client.GetByteArrayAsync($"alpha/index.json?version={version}", token);
        if (!canonical.AsSpan().SequenceEqual(alias))
            throw new InvalidDataException("The deployed canonical and alias indexes differ.");

        foreach (var channel in new[] { "nightly", "alpha" })
            await RestoreAsync(new Uri(site, $"{channel}/index.json"), inputs, version, token);
    }

    private static async Task RestoreAsync(Uri source, string[] inputs, string version, CancellationToken token)
    {
        var folder = Directory.CreateTempSubdirectory("nightly-restore-");
        try
        {
            var config = Path.Combine(folder.FullName, "NuGet.Config");
            var project = Path.Combine(folder.FullName, "Probe.csproj");
            var cache = Path.Combine(folder.FullName, "packages");
            await WriteProbeAsync(project, config, source, version, token);
            await DotnetAsync(["restore", project, "--configfile", config, "--packages", cache, "--no-http-cache"], token, folder.FullName);

            for (var i = 0; i < PackageIds.Length; i++)
            {
                var id = PackageIds[i].ToLowerInvariant();
                using var restored = File.OpenRead(Path.Combine(cache, id, version, $"{id}.{version}.nupkg"));
                using var packed = File.OpenRead(inputs[i]);
                if (!SHA256.HashData(restored).AsSpan().SequenceEqual(SHA256.HashData(packed)))
                    throw new InvalidDataException($"{source} restored bytes different from the attested {PackageIds[i]} package.");
            }
            Console.WriteLine($"Verified clean restore of {PackageIds.Length} packages from {source}.");
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static async Task WriteProbeAsync(string project, string config, Uri source, string version, CancellationToken token)
    {
        var feed = new XElement("add", new XAttribute("key", "nightly"), new XAttribute("value", source.AbsoluteUri));
        if (source.IsLoopback && source.Scheme == Uri.UriSchemeHttp)
            feed.SetAttributeValue("allowInsecureConnections", "true");
        var settings = new XElement("configuration",
            new XElement("packageSources", new XElement("clear"), feed,
                new XElement("add", new XAttribute("key", "nuget.org"), new XAttribute("value", "https://api.nuget.org/v3/index.json"))),
            new XElement("fallbackPackageFolders", new XElement("clear")),
            new XElement("packageSourceMapping", new XElement("clear"),
                new XElement("packageSource", new XAttribute("key", "nightly"),
                    PackageIds.Select(id => new XElement("package", new XAttribute("pattern", id)))),
                new XElement("packageSource", new XAttribute("key", "nuget.org"),
                    new XElement("package", new XAttribute("pattern", "*")))));
        var probe = new XElement("Project", new XAttribute("Sdk", "Microsoft.NET.Sdk"),
            new XElement("PropertyGroup", new XElement("TargetFramework", "net10.0"),
                new XElement("TreatWarningsAsErrors", "true"), new XElement("NuGetAudit", "false")),
            new XElement("ItemGroup", PackageIds.Select(id => new XElement("PackageReference",
                new XAttribute("Include", id), new XAttribute("Version", $"[{version}]")))));
        await File.WriteAllTextAsync(config, settings.ToString(), token);
        await File.WriteAllTextAsync(project, probe.ToString(), token);
    }
}
