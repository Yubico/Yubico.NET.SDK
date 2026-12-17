internal static class Pages
{
    public static string Landing(Uri site, Uri feed, string version, string commit, string[] packages, string reviewDate) => Page("YubiKit for .NET nightly builds", $"""
        <p><code>{version}</code> · <a href="{ReleaseSettings.RepositoryUrl}/tree/{commit}">Source and documentation at {commit[..8]}</a></p>
        <p>Use nightly builds to evaluate YubiKit for .NET. The packages are unsigned and are not for production.</p>
        <p>For signed betas, use <a href="https://www.nuget.org/packages?q=Yubico.YubiKit">nuget.org</a>.
        Disable the nightly and alpha sources first so <code>--prerelease</code> doesn't select a nightly.</p>
        <h2>Install the latest build</h2>
        <p>Keep nuget.org enabled for dependencies. Pin the same version for every YubiKit module:</p>
        <pre><code>dotnet nuget add source {feed.AbsoluteUri} --name yubikit-nightly
        dotnet add package {packages[0]} --version {version}</code></pre>
        <p>Already using the alpha feed? Update your source before the alias review on {reviewDate}.
        Switch pinned alpha packages to the nightly version above. The alias keeps the address working,
        but older builds leave the feed as new ones arrive.</p>
        <pre><code>dotnet nuget update source yubikit-alpha --source {feed.AbsoluteUri}</code></pre>
        <h2>Download a module</h2>
        <ul>{string.Concat(packages.Select(id => $"<li><a href=\"{new Uri(feed, Feed.PackagePath("", id, version).Replace('\\', '/'))}\">{id}</a></li>"))}</ul>
        <p>The feed retains up to 14 complete builds. Read <a href="{new Uri(site, "nightly/latest.json").AbsoluteUri}">latest.json</a>
        for the version, source commit, publication time, and list of packages.</p>
        <p>To verify provenance for a downloaded package, run:</p>
        <pre><code>gh attestation verify &lt;package&gt;.nupkg --repo {new Uri(ReleaseSettings.RepositoryUrl).AbsolutePath.Trim('/')}</code></pre>
        """);

    public static string Redirect(Uri site, string reviewDate) => Page("The YubiKit alpha feed moved", $"""
        <p>Use the <a href="{new Uri(site, "nightly/").AbsoluteUri}">nightly feed</a> for development builds.</p>
        <p>The old package-source address still works. Update it to the nightly address before the alias review on {reviewDate}.</p>
        """, $"<meta http-equiv=\"refresh\" content=\"0; url={new Uri(site, "nightly/").AbsoluteUri}\">");

    public static string NotFound(Uri site) => Page("YubiKit package feed: page not found", $"""
        <p>Go to the <a href="{new Uri(site, "nightly/").AbsoluteUri}">nightly feed</a> for installation instructions.
        If you pinned a build outside the retention window, check <a href="{new Uri(site, "nightly/latest.json").AbsoluteUri}">latest.json</a>
        and update all YubiKit packages to the same version.</p>
        """);

    private static string Page(string title, string body, string extraHead = "") => $$"""
        <!doctype html>
        <html lang="en">
        <head>
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <title>{{title}}</title>
        <style>
        body { margin: 0; border-top: .45rem solid #84bd00; color: #202720; font: 1rem/1.6 system-ui, sans-serif; }
        main { max-width: 48rem; margin: 3rem auto; padding: 0 1.25rem; }
        h1, h2 { line-height: 1.2; letter-spacing: -.025em; }
        h2 { margin-top: 2rem; font-size: 1.35rem; }
        a { color: #366400; text-underline-offset: .18em; }
        pre { background: #19231c; color: white; border-radius: .4rem; padding: 1rem; overflow-x: auto; }
        ul { columns: 16rem; padding-left: 1.25rem; }
        </style>
        {{extraHead}}
        </head>
        <body>
        <main>
        <h1>{{title}}</h1>
        {{body}}
        </main>
        </body>
        </html>
        """;
}
