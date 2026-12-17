// Part of toolchain.cs, pulled in through #:include. See TOOLCHAIN.md.

static class ReleasePageTests
{
    const string PackageId = "Yubico.YubiKit.Core";
    const string Version = "2.0.0-beta.9";
    const string DocsBranch = "yubikit/docs";
    const string Notice = "> ## Before you use this release\n>\n> Evaluate it before adopting it.";
    const string Page = """
        # Edited title

        <!-- release-notice:start -->
        > Evaluation only.
        <!-- release-notice:end -->

        ## Add the package to your project

        Text about the `--prerelease` switch and /tree/yubikit/docs.

        <!-- install-command:start -->
        ```bash
        dotnet add package Yubico.YubiKit.Core --prerelease
        ```
        <!-- install-command:end -->

        ## Find out more

        [Module](https://github.com/Yubico/Yubico.NET.SDK/blob/yubikit/docs/src/Core/README.md#example)
        [Repository]: https://github.com/Yubico/Yubico.NET.SDK/tree/yubikit/docs?tab=readme
        <https://github.com/Yubico/Yubico.NET.SDK/tree/yubikit/docs>
        [Unrelated](https://example.com/tree/yubikit/docs)

        ```text
        [Example](https://github.com/Yubico/Yubico.NET.SDK/tree/yubikit/docs)
        dotnet add package Yubico.YubiKit.Core --prerelease
        ```
        """;

    public static void Run()
    {
        Action[] tests = [BetaPagesUseTheRootNotice, NightlyPagesUseTheFeedAndCommit,
            DevelopmentPagesUseTheSourceBranch, SourceValidationChecksMarkersAndBranch];
        foreach (var test in tests)
        {
            test();
            Output.PrintInfo($"Passed {test.Method.Name}");
        }
    }

    static void BetaPagesUseTheRootNotice()
    {
        var directory = Directory.CreateTempSubdirectory("yubikit-release-page-test-");
        try
        {
            var rootSource = Page.Replace("> Evaluation only.", Notice, StringComparison.Ordinal);
            File.WriteAllText(Path.Combine(directory.FullName, "PACKAGE_README.md"), rootSource);
            var edition = new ReleasePages.Edition(Version, Version, ReleasePages.ReadBetaNotice(directory.FullName));
            var packagePage = Render(Page.ReplaceLineEndings("\r\n"), edition);
            var releaseNotes = Render(rootSource, edition);

            foreach (var page in new[] { packagePage, releaseNotes })
            {
                ExpectContains(page, Notice);
                ExpectContains(page, $"dotnet add package {PackageId} --version {Version}");
                ExpectContains(page, $"/blob/{Version}/src/Core/README.md#example");
                ExpectContains(page, $"/tree/{Version}?tab=readme");
                ExpectContains(page, $"/tree/{Version}>");
                ExpectContains(page, "## Add the package to your project");
                ExpectContains(page, "Text about the `--prerelease` switch and /tree/yubikit/docs.");
                ExpectContains(page, "[Unrelated](https://example.com/tree/yubikit/docs)");
                ExpectContains(page, "[Example](https://github.com/Yubico/Yubico.NET.SDK/tree/yubikit/docs)");
                ExpectContains(page, $"dotnet add package {PackageId} --prerelease\n```");
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    static void NightlyPagesUseTheFeedAndCommit()
    {
        const string nightly = "2.0.0-nightly.12.1";
        var page = Render(Page, new(nightly, "selected-commit", ReleasePages.DevelopmentNotice(isNightly: true), IsNightly: true));
        ExpectContains(page, "Nightly - not for production");
        ExpectContains(page, "https://yubico.github.io/Yubico.NET.SDK/nightly/index.json -n yubikit-nightly\n"
            + $"dotnet add package {PackageId} --version {nightly}");
        ExpectContains(page, "/blob/selected-commit/src/Core/README.md");
    }

    static void DevelopmentPagesUseTheSourceBranch()
    {
        var page = Render(Page, new(null, null, ReleasePages.DevelopmentNotice(isNightly: false)));
        ExpectContains(page, "Development build - not for production");
        ExpectContains(page, $"<!-- install-command:start -->\n```bash\ndotnet add package {PackageId} --prerelease");
        ExpectContains(page, "/blob/yubikit/docs/src/Core/README.md");
    }

    static void SourceValidationChecksMarkersAndBranch()
    {
        List<string> Validate(string text) => ReleasePages.ValidateSource("test page", text, PackageId, DocsBranch);

        if (Validate(Page).Count != 0)
            throw new ToolchainException("The edited package page should pass source validation.");

        ExpectContains(string.Join("\n", Validate(Page.Replace("<!-- install-command:start -->", "", StringComparison.Ordinal))),
            "install-command");
        ExpectContains(string.Join("\n", Validate(Page + "\n<!-- release-notice:end -->")), "release-notice");
        ExpectContains(string.Join("\n", Validate(Page + "\ndotnet nuget add source https://example.com/alpha/index.json -n yubikit-alpha")), "development feed");
        ExpectContains(string.Join("\n", Validate(Page.Replace("/blob/yubikit/docs/", "/blob/yubikit/docs-preview/", StringComparison.Ordinal))),
            "expected 'yubikit/docs'");
        ExpectContains(string.Join("\n", Validate(Page.Replace("dotnet add package Yubico.YubiKit.Core --prerelease\n```\n<!-- install-command:end -->",
            "dotnet add package Other --prerelease\n```\n<!-- install-command:end -->", StringComparison.Ordinal))), "install command");
    }

    static string Render(string source, ReleasePages.Edition edition) =>
        ReleasePages.Render("test page", source, PackageId, DocsBranch, edition);

    static void ExpectContains(string text, string expected)
    {
        if (!text.Contains(expected, StringComparison.Ordinal))
            throw new ToolchainException($"Expected the release page check to find '{expected}'.");
    }
}
