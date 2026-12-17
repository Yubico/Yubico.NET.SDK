using System.Xml.Linq;

static class ConsumerProject
{
    // Only the packages under test can come from the staged directory or nightly feed.
    public static XElement Sources(string? source, IEnumerable<string> packages)
    {
        var sources = new XElement("packageSources", new XElement("clear"));
        var mapping = new XElement("packageSourceMapping", new XElement("clear"));
        if (source is not null)
            Add("candidate", source, packages);
        Add("nuget.org", "https://api.nuget.org/v3/index.json", ["*"]);
        return new XElement("configuration", sources, mapping, new XElement("fallbackPackageFolders", new XElement("clear")));

        void Add(string key, string location, IEnumerable<string> patterns)
        {
            var feed = new XElement("add", new XAttribute("key", key), new XAttribute("value", location));
            if (Uri.TryCreate(location, UriKind.Absolute, out var uri) && uri.IsLoopback && uri.Scheme == Uri.UriSchemeHttp)
                feed.SetAttributeValue("allowInsecureConnections", "true");
            sources.Add(feed);
            mapping.Add(new XElement("packageSource", new XAttribute("key", key),
                patterns.Select(pattern => new XElement("package", new XAttribute("pattern", pattern)))));
        }
    }

    public static XElement Create(string config, IEnumerable<string> packages, string version, string framework) =>
        new("Project", new XAttribute("Sdk", "Microsoft.NET.Sdk"),
            new XElement("PropertyGroup",
                new XElement("OutputType", "Exe"),
                new XElement("TargetFramework", framework),
                new XElement("TreatWarningsAsErrors", "true"),
                new XElement("RestoreConfigFile", config)),
            new XElement("ItemGroup", packages.Select(package =>
                new XElement("PackageReference", new XAttribute("Include", package), new XAttribute("Version", $"[{version}]")))));
}
