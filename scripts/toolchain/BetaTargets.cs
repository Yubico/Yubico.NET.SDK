// Part of toolchain.cs, pulled in through #:include. See TOOLCHAIN.md.

using System.Diagnostics;
using static Output;

static class BetaTargets
{
    public static void Register(ToolchainContext ctx)
    {
        var stageDir = Path.Combine(ctx.ArtifactsDir, "beta");
        TargetRegistry.Define("beta-pack", "Pack and check the staged beta binaries without rebuilding", () => Pack(ctx, stageDir));
        TargetRegistry.Define("beta-test", "Check version parsing, beta selection and feed ordering", BetaTests.Run);
    }

    static void Pack(ToolchainContext ctx, string stageDir)
    {
        var version = BetaManifest.RequireVersion(ctx.PackageVersion);
        var inventory = ctx.Inventory;
        BetaPackages.Stage(ctx.RepoRoot, stageDir, inventory.PackInputs);
        PackExisting(ctx.RepoRoot, version);
        BetaPackages.CheckSet(ctx.PackagesDir, inventory.Assemblies.Keys, version);

        var commit = Exec.RunOrFail("git", "rev-parse HEAD", Exec.Display.ErrorsOnly, workingDirectory: ctx.RepoRoot).Output.Trim();
        var notice = ReleasePages.ReadBetaNotice(ctx.RepoRoot);
        foreach (var (name, path) in inventory.Assemblies)
        {
            BetaPackages.CheckPackage(ctx.PackagesDir, stageDir, name, Path.Combine(ctx.RepoRoot, path), version, commit, inventory.Framework, notice);
            PrintInfo($"Checked {name}.{version} and symbols");
        }
    }

    static void PackExisting(string directory, string version)
    {
        const string arguments = "toolchain.cs -- pack-existing --include-docs";
        const string command = "dotnet " + arguments;
        PrintRun(command);
        var start = new ProcessStartInfo("dotnet", arguments) { WorkingDirectory = directory, UseShellExecute = false };
        start.Environment["YubiKitBetaVersion"] = version;

        using var process = Process.Start(start) ?? throw new ToolchainException($"Could not start {command}.");
        process.WaitForExit();
        if (process.ExitCode != 0)
            throw new ToolchainException($"`{command}` exited with code {process.ExitCode}.");
    }
}
