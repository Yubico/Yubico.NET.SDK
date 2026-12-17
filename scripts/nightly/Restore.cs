using System.Security.Cryptography;

internal static partial class Feed
{
    public static async Task VerifyAsync(Uri site, string packages, string version, string commit, Inventory inventory, CancellationToken token)
    {
        CheckBuild(version, commit);
        var inputs = CheckPackages(packages, version, commit, inventory);
        using var client = CreateClient(site);
        var latest = ReadLatest(await ReadRequiredAsync(client, "nightly/latest.json", token), site);
        if (latest.Version != version || latest.Commit != commit)
            throw new InvalidDataException($"Pages is serving {latest.Version} ({latest.Commit}), expected {version} ({commit}).");
        if (!SamePackages(inventory.PackageIds, latest.Packages))
            throw new InvalidDataException("The deployed latest.json disagrees with the release package inventory.");

        var canonical = await client.GetByteArrayAsync($"nightly/index.json?version={version}", token);
        var alias = await client.GetByteArrayAsync($"alpha/index.json?version={version}", token);
        if (!canonical.AsSpan().SequenceEqual(alias))
            throw new InvalidDataException("The deployed canonical and alias indexes differ.");

        foreach (var channel in new[] { "nightly", "alpha" })
            await RestoreAsync(new Uri(site, $"{channel}/index.json"), inputs, version, inventory, token);
    }

    private static async Task RestoreAsync(Uri source, string[] inputs, string version, Inventory inventory, CancellationToken token)
    {
        var folder = Directory.CreateTempSubdirectory("nightly-restore-");
        try
        {
            var config = Path.Combine(folder.FullName, "NuGet.Config");
            var project = Path.Combine(folder.FullName, "Probe.csproj");
            var cache = Path.Combine(folder.FullName, "packages");
            ConsumerProject.Sources(source.AbsoluteUri, inventory.PackageIds).Save(config);
            ConsumerProject.Create(config, inventory.PackageIds, version, inventory.Framework).Save(project);
            // This post-deployment probe compares downloaded bytes. Auditing runs during the build.
            await DotnetAsync(["restore", project, "--configfile", config, "--packages", cache, "--no-http-cache", "-p:NuGetAudit=false"], token, folder.FullName);

            for (var i = 0; i < inventory.PackageIds.Length; i++)
            {
                var id = inventory.PackageIds[i];
                var lowerId = id.ToLowerInvariant();
                using var restored = File.OpenRead(Path.Combine(cache, lowerId, version, $"{lowerId}.{version}.nupkg"));
                using var packed = File.OpenRead(inputs[i]);
                if (!SHA256.HashData(restored).AsSpan().SequenceEqual(SHA256.HashData(packed)))
                    throw new InvalidDataException($"{source} restored bytes different from the attested {id} package.");
            }
            Console.WriteLine($"Verified clean restore of {inventory.PackageIds.Length} packages from {source}.");
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

}
