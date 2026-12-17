// Part of toolchain.cs, pulled in through #:include. See TOOLCHAIN.md.

static class BetaTests
{
    const string Name = "Yubico.YubiKit.Core";
    const string Version = "2.0.0-beta.1";
    const string AssemblyPath = "src/Core/src/bin/Release/net10.0/" + Name + ".dll";

    public static void Run()
    {
        ReleaseInventoryTests.Run();
        ReleasePageTests.Run();
        Action[] tests = [NumberedBetasOnly, NextBetaUsesOnlyCurrentTags, CurrentNightliesOnly, HistoricalFeedVersions, NumericFeedOrder,
            ManifestInventory, StageCopiesSelectedAssembly, PackageSetMustMatch];
        foreach (var test in tests)
        {
            test();
            Output.PrintInfo($"Passed {test.Method.Name}");
        }

        Output.PrintInfo($"Beta checks: {tests.Length} passed");
    }

    static void NumberedBetasOnly()
    {
        var prefix = ReleaseVersion.Prefix;
        var beta = $"{prefix}-beta.1";
        Expect(BetaManifest.RequireVersion(beta) == beta, "Accept a numbered beta for the current prefix.");
        foreach (var invalid in new[] { null, prefix, $"{prefix}-dev", $"{prefix}-alpha.1", $"{prefix}-nightly.1.1",
                     $"{prefix}-beta.0", $"{prefix}-beta.01", $"{beta}/other", $"{beta}\n", $"{OtherPrefix}-beta.1" })
        {
            Reject(() => BetaManifest.RequireVersion(invalid), $"{prefix}-beta.N");
        }
    }

    static string OtherPrefix => ReleaseVersion.Prefix == "1.2.3" ? "1.2.4" : "1.2.3";

    static void NextBetaUsesOnlyCurrentTags()
    {
        var prefix = ReleaseVersion.Prefix;
        Expect(ReleaseVersion.NextBeta([]) == $"{prefix}-beta.1", "Start each product version at beta.1.");
        string[] tags = [$"{prefix}-beta.9", $"{prefix}-beta.10", $"{OtherPrefix}-beta.99", $"{prefix}-beta.012", $"{prefix}-rc.20"];
        Expect(ReleaseVersion.NextBeta(tags) == $"{prefix}-beta.11", "Select the next numbered beta numerically.");
    }

    static void CurrentNightliesOnly()
    {
        var prefix = ReleaseVersion.Prefix;
        Expect(ReleaseVersion.IsNightly($"{prefix}-nightly.90000000015.2"), "Accept a current nightly.");
        foreach (var invalid in new[] { null, $"{prefix}-nightly.1", $"{prefix}-nightly.1.0",
                     $"{prefix}-nightly.01.1", $"{prefix}-nightly.1.1\n", $"{OtherPrefix}-nightly.1.1" })
            Expect(!ReleaseVersion.IsNightly(invalid), $"Reject {invalid} as a current nightly.");
    }

    static void HistoricalFeedVersions()
    {
        var alpha = $"{OtherPrefix}-alpha.149";
        var nightly = $"{OtherPrefix}-nightly.90000000015.1";
        Expect(ReleaseVersion.IsFeedVersion(alpha) && !ReleaseVersion.IsHistoricalNightly(alpha),
            "Keep historical alpha packages distinct from nightlies.");
        Expect(ReleaseVersion.IsFeedVersion(nightly) && ReleaseVersion.IsHistoricalNightly(nightly),
            "Keep nightly packages after the product prefix changes.");
        foreach (var invalid in new[] { "01.2.3-alpha.1", "1.2-alpha.1", "1.2.3.4-alpha.1", "1.2.3-alpha.1.1",
                     "1.2.3-nightly.1.01", "1.2.3-nightly.1.1+meta", "1.2.3-beta.1", "1.2.3-dev" })
            Expect(!ReleaseVersion.IsFeedVersion(invalid) && !ReleaseVersion.IsHistoricalNightly(invalid),
                $"Reject {invalid} from feed history.");
    }

    static void NumericFeedOrder()
    {
        string[] ordered = ["1.2.99-nightly.99.1", "1.10.0-alpha.9", "1.10.0-alpha.10", "1.10.0-nightly.9.1",
            "1.10.0-nightly.10.2", "1.10.0-nightly.10.10", "1.10.0-nightly.9223372036854775807.1",
            "1.10.0-nightly.9223372036854775808.1", "9.0.0-nightly.1.1", "10.0.0-alpha.1"];
        for (var i = 1; i < ordered.Length; i++)
        {
            Expect(ReleaseVersion.Compare(ordered[i - 1], ordered[i]) < 0 &&
                ReleaseVersion.Compare(ordered[i], ordered[i - 1]) > 0,
                $"Order {ordered[i - 1]} before {ordered[i]}.");
        }

        Expect(ReleaseVersion.Compare(ordered[^1], ordered[^1]) == 0, "Equal feed versions compare equal.");
    }

    static void ManifestInventory() => InTemp(root =>
    {
        var manifest = Path.Combine(root, ".github", "scribe", "sdk-assemblies.yaml");
        Directory.CreateDirectory(Path.GetDirectoryName(manifest) ?? throw new InvalidOperationException());
        File.WriteAllText(manifest, $"files:\n  - {AssemblyPath}\n");
        Expect(BetaManifest.Read(root).SequenceEqual([AssemblyPath]), "Read the exact relative signing paths.");

        File.AppendAllText(manifest, $"  - {AssemblyPath}\n");
        Reject(() => BetaManifest.Read(root), "distinct assemblies");
    });

    static void StageCopiesSelectedAssembly() => InTemp(root =>
    {
        var assembly = Path.Combine(root, AssemblyPath);
        var intermediate = Path.Combine(root, "src/Core/src/obj/Release/net10.0");
        var stage = Path.Combine(root, "beta");
        Directory.CreateDirectory(Path.GetDirectoryName(assembly) ?? throw new InvalidOperationException());
        Directory.CreateDirectory(intermediate);
        var intermediateFile = Path.Combine(intermediate, Name + ".dll");
        File.WriteAllText(assembly, "signed");
        File.WriteAllText(intermediateFile, "unsigned");

        BetaPackages.Stage(root, stage, [(AssemblyPath, Path.GetRelativePath(root, intermediateFile))]);

        Expect(File.ReadAllText(assembly) == "signed", "Leave the signing output unchanged.");
        Expect(File.ReadAllText(intermediateFile) == "signed", "Replace the unsigned packing input.");
        Expect(File.ReadAllText(Path.Combine(stage, Name + ".dll")) == "signed", "Keep an exact staged copy.");
    });

    static void PackageSetMustMatch() => InTemp(root =>
    {
        var prefix = Path.Combine(root, $"{Name}.{Version}");
        File.WriteAllText(prefix + ".nupkg", "");
        Reject(() => BetaPackages.CheckSet(root, [Name], Version), ".snupkg");
        File.WriteAllText(prefix + ".snupkg", "");
        BetaPackages.CheckSet(root, [Name], Version);
        File.WriteAllText(Path.Combine(root, "Other.nupkg"), "");
        Reject(() => BetaPackages.CheckSet(root, [Name], Version), "Other.nupkg");
    });

    static void InTemp(Action<string> action)
    {
        var directory = Directory.CreateTempSubdirectory("yubikit-beta-test-");
        try
        {
            action(directory.FullName);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    static void Expect(bool isExpected, string message)
    {
        if (!isExpected)
            throw new ToolchainException(message);
    }

    static void Reject(Action action, string reason)
    {
        try
        {
            action();
        }
        catch (ToolchainException ex) when (ex.Message.Contains(reason, StringComparison.Ordinal))
        {
            return;
        }

        throw new ToolchainException($"Expected beta validation to reject: {reason}");
    }
}
