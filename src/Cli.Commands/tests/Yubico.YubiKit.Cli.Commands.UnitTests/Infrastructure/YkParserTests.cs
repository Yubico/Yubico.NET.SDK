// Copyright 2026 Yubico AB
// Licensed under the Apache License, Version 2.0.

using System.Diagnostics;

namespace Yubico.YubiKit.Cli.Commands.UnitTests.Infrastructure;

public sealed class YkParserTests
{
    [Theory]
    [InlineData("otp hotp invalid-slot --key-base32 SYNTHETICINPUT --digits")]
    [InlineData("otp hotp invalid-slot --key=SYNTHETICINPUT --force=bad")]
    [InlineData("otp hotp invalid-slot --key-base32=SYNTHETICINPUT --imf")]
    [InlineData("otp yubiotp invalid-slot --private-id SYNTHETICINPUT --key")]
    [InlineData("otp static invalid-slot --password SYNTHETICINPUT --length")]
    [InlineData("oath accounts add name SYNTHETICINPUT --digits")]
    [InlineData("OATH ACCOUNTS ADD name SYNTHETICINPUT --transport invalid --digits")]
    [InlineData("oath info -pSYNTHETICINPUT --transport invalid --serial")]
    [InlineData("piv info --pin SYNTHETICINPUT --serial")]
    public async Task ParseError_WithSecretArguments_OmitsValuesFromBothStreams(string arguments)
    {
        var (stdout, stderr) = await RunInvalidCommandAsync(arguments);
        Assert.DoesNotContain("SYNTHETICINPUT", stdout);
        Assert.DoesNotContain("SYNTHETICINPUT", stderr);
        Assert.Contains("--help", stderr);
    }

    [Fact]
    public async Task Hotp_CompetingSources_ReportTheConflictWithoutTheKey()
    {
        var (stdout, stderr) = await RunInvalidCommandAsync(
            "otp hotp 1 --key-base32 SYNTHETICINPUT --generate --show-base32 --transport invalid");
        Assert.DoesNotContain("SYNTHETICINPUT", stdout + stderr);
        Assert.Contains("exactly one", stderr);
    }

    [Fact]
    public async Task ParseError_OrdinaryCommand_IdentifiesMissingOptionValue()
    {
        var (stdout, stderr) = await RunInvalidCommandAsync("management info --serial");
        Assert.Contains("serial", stdout + stderr);
        Assert.Contains("no value", stdout + stderr);
    }

    private static async Task<(string Stdout, string Stderr)> RunInvalidCommandAsync(string arguments)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "yk.dll"));
        foreach (string argument in arguments.Split(' ')) { start.ArgumentList.Add(argument); }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start yk.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        Assert.NotEqual(0, process.ExitCode);
        return (await stdout, await stderr);
    }
}
