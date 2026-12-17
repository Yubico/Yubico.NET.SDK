// Part of toolchain.cs, pulled in through #:include. See TOOLCHAIN.md.

using System.Diagnostics;
using static Output;

static class BetaTargets
{
    public static void Register(ToolchainContext ctx)
    {
        var stageDir = Path.Combine(ctx.ArtifactsDir, "beta");
        TargetRegistry.Define("beta-list", "Write beta package IDs and target framework to artifacts/beta", () =>
        {
            BetaManifest.RequireVersion(ctx.PackageVersion);
            ctx.Inventory.Write(stageDir);
        });
        TargetRegistry.Define("beta-paths", "Validate and write beta signing paths to artifacts/beta/assemblies.txt", () =>
        {
            BetaManifest.RequireVersion(ctx.PackageVersion);
            var inventory = ctx.Inventory;
            BetaManifest.Validate(ctx.RepoRoot, inventory);
            Directory.CreateDirectory(stageDir);
            File.WriteAllLines(Path.Combine(stageDir, "assemblies.txt"), inventory.Assemblies.Values);
        });
        TargetRegistry.Define("beta-pack", "Pack and check the staged beta binaries without rebuilding", () => Pack(ctx, stageDir));
        TargetRegistry.Define("beta-consume", "Restore and load the staged beta packages", () => BetaConsumer.Run(ctx, usePublicFeed: false));
        TargetRegistry.Define("beta-consume-public", "Restore and load the beta packages from NuGet.org", () => BetaConsumer.Run(ctx, usePublicFeed: true));
        TargetRegistry.Define("beta-test", "Test beta release checks without packing or publishing", BetaTests.Run);
    }

    static void Pack(ToolchainContext ctx, string stageDir)
    {
        var version = BetaManifest.RequireVersion(ctx.PackageVersion);
        var inventory = ctx.Inventory;
        BetaPackages.Stage(ctx.RepoRoot, stageDir, inventory.PackInputs);
        RunDotnet(ctx.RepoRoot, "YubiKitBetaVersion", version, "toolchain.cs", "--", "pack-existing", "--include-docs");
        BetaPackages.CheckSet(ctx.PackagesDir, inventory.Assemblies.Keys, version);

        var commit = Exec.RunOrFail("git", "rev-parse HEAD", Exec.Display.ErrorsOnly, workingDirectory: ctx.RepoRoot).Output.Trim();
        var notice = ReleasePages.ReadBetaNotice(ctx.RepoRoot);
        foreach (var (name, path) in inventory.Assemblies)
        {
            BetaPackages.CheckPackage(ctx.PackagesDir, stageDir, name, Path.Combine(ctx.RepoRoot, path), version, commit, inventory.Framework, notice);
            PrintInfo($"Checked {name}.{version} and symbols");
        }
    }

    internal static void RunDotnet(string directory, string variable, string value, params string[] arguments)
    {
        var command = $"dotnet {string.Join(' ', arguments)}";
        PrintRun(command);
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = directory, UseShellExecute = false };
        start.Environment[variable] = value;
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start) ?? throw new ToolchainException($"Could not start {command}.");
        process.WaitForExit();
        if (process.ExitCode != 0)
            throw new ToolchainException($"`{command}` exited with code {process.ExitCode}.");
    }
}
