#:include FeedBuilder.cs
#:include Restore.cs
#:include Pages.cs
#:include ../toolchain/ReleaseVersion.cs
#:include ../toolchain/ConsumerProject.cs
#:property PublishAot=false

var pages = ReleaseSettings.Pages;
const string InventoryFolder = "artifacts/release";
using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(8));
try
{
    if (args is ["prepare", var packages, var output, var version, var commit])
        await Feed.BuildAsync(pages, packages, output, version, commit, Feed.Inventory.Read(InventoryFolder, version, commit), timeout.Token);
    else if (args is ["verify", var publishedPackages, var publishedVersion, var publishedCommit])
        await Feed.VerifyAsync(pages, publishedPackages, publishedVersion, publishedCommit,
            Feed.Inventory.Read(InventoryFolder, publishedVersion, publishedCommit), timeout.Token);
    else
    {
        Console.Error.WriteLine("Usage: publish-feed.cs prepare PACKAGES OUTPUT VERSION COMMIT | verify PACKAGES VERSION COMMIT");
        return 2;
    }
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
