// Part of toolchain.cs, pulled in through #:include. See TOOLCHAIN.md.

using System.Diagnostics;
using static Output;

static class BetaTargets
{
    public static void Register(ToolchainContext ctx)
    {
        var stageDir = Path.Combine(ctx.ArtifactsDir, "beta");
        TargetRegistry.Define("beta-list", "Write beta package names to artifacts/beta/packages.txt", () =>
            WriteInventory("packages.txt", writePaths: false));
        TargetRegistry.Define("beta-paths", "Write beta signing paths to artifacts/beta/assemblies.txt", () =>
            WriteInventory("assemblies.txt", writePaths: true));
        TargetRegistry.Define("beta-pack", "Pack and check the staged beta binaries without rebuilding", () => Pack(ctx, stageDir));
        TargetRegistry.Define("beta-consume", "Restore and load the staged beta packages", () => BetaConsumer.Run(ctx, usePublicFeed: false));
        TargetRegistry.Define("beta-consume-public", "Restore and load the beta packages from NuGet.org", () => BetaConsumer.Run(ctx, usePublicFeed: true));
        TargetRegistry.Define("beta-test", "Test beta release checks without packing or publishing", BetaTests.Run);

        void WriteInventory(string fileName, bool writePaths)
        {
            BetaManifest.RequireVersion(ctx.PackageVersion);
            var assemblies = BetaManifest.Read(ctx.RepoRoot);
            BetaManifest.WriteInventory(stageDir, fileName, writePaths ? assemblies.Values : assemblies.Keys);
        }
    }

    static void Pack(ToolchainContext ctx, string stageDir)
    {
        var version = BetaManifest.RequireVersion(ctx.PackageVersion);
        var assemblies = BetaManifest.Read(ctx.RepoRoot);
        BetaPackages.Stage(ctx.RepoRoot, stageDir, assemblies.Values);
        RunDotnet(ctx.RepoRoot, "YubiKitBetaVersion", version, "toolchain.cs", "--", "pack-existing", "--include-docs");
        BetaPackages.CheckSet(ctx.PackagesDir, assemblies.Keys, version);

        var commit = Exec.RunOrFail("git", "rev-parse HEAD", Exec.Display.ErrorsOnly, workingDirectory: ctx.RepoRoot).Output.Trim();
        foreach (var (name, path) in assemblies)
        {
            BetaPackages.CheckPackage(ctx.PackagesDir, stageDir, name, Path.Combine(ctx.RepoRoot, path), version, commit);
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
