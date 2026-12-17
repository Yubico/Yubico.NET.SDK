#:include FeedBuilder.cs
#:include Pages.cs
#:include ../toolchain/ReleaseVersion.cs
#:property PublishAot=false

var pages = ReleaseSettings.Pages;
const string InventoryFolder = "artifacts/release";
using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(8));
try
{
    if (args is ["prepare", var packages, var output, var version, var commit])
        await Feed.BuildAsync(pages, packages, output, version, commit, Feed.Inventory.Read(InventoryFolder, version, commit), timeout.Token);
    else
    {
        Console.Error.WriteLine("Usage: publish-feed.cs prepare PACKAGES OUTPUT VERSION COMMIT");
        return 2;
    }
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
