// Copyright 2026 Yubico AB
// Licensed under the Apache License, Version 2.0.

using Spectre.Console;
using Spectre.Console.Cli;
using System.Buffers;
using System.Security.Cryptography;
using System.Text.Json;
using Yubico.YubiKit.Cli.Commands.Infrastructure;
using Yubico.YubiKit.Cli.Commands.Otp;
using Yubico.YubiKit.Cli.Shared.Device;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Utilities;
using Yubico.YubiKit.YubiOtp;
using Yubico.YubiKit.YubiOtp.Examples.OtpTool;
using Yubico.YubiKit.YubiOtp.Examples.OtpTool.Commands;

namespace Yubico.YubiKit.Cli.Commands.UnitTests.Infrastructure;

public sealed partial class CommandMetadataTests
{
    [Theory]
    [InlineData("hotp 1 --key-base32 MY --generate")]
    [InlineData("hotp 1 --key 01 --key-base32 MY")]
    [InlineData("yubiotp 1 --public-id cb --public-id-modhex cb")]
    [InlineData("yubiotp 1 --public-id-modhex cb --serial-public-id")]
    public async Task Otp_ConflictingSources_StopBeforeSelection(string arguments)
    {
        using var output = new CommandOutput();
        int selections = 0;
        int exit = await RunYkOtpAsync(arguments.Split(' '), (_, _, _) =>
        {
            selections++;
            return Task.FromResult<DeviceSelection?>(null);
        });

        Assert.NotEqual(ExitCode.Success, exit);
        Assert.Equal(0, selections);
        Assert.Contains("exactly one", output.Console.Output);
    }

    private static Task<int> RunYkOtpAsync(string[] arguments,
        Func<ConnectionType[], int?, ConnectionType?, Task<DeviceSelection?>> select)
    {
        var hotp = new OtpHotpCommand { SelectDeviceAsync = select };
        var yubiOtp = new OtpYubiOtpCommand { SelectDeviceAsync = select };
        var app = new CommandApp();
        app.Configure(config =>
        {
            config.ConfigureConsole(AnsiConsole.Console);
            config.AddAsyncDelegate<OtpHotpSettings>("hotp", hotp.ExecuteAsync);
            config.AddAsyncDelegate<OtpYubiOtpSettings>("yubiotp", yubiOtp.ExecuteAsync);
        });
        return app.RunAsync(arguments);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public async Task Hotp_GeneratedKey_MatchesProgrammedBytesAndIsAbsentFromJson(
        bool useOtpTool, bool showBase32, bool useJson)
    {
        using var console = new CommandOutput();
        using var output = new StringWriter();
        var device = new LiveKey();
        byte[] programmed = new byte[20];
        device.Connection.Reply = wire =>
        {
            if (wire.Span[1] == 0xA4)
            {
                return device.Connection.Instructions.Count == 1
                    ? [.. "YubiKey 5.7.0"u8, 0x90, 0]
                    : [5, 7, 0, 9, 0, 0, 0x90, 0];
            }

            // Slot two: the first 16 key bytes are in the key field, the last four in the UID.
            Assert.Equal(0x03, wire.Span[2]);
            ReadOnlySpan<byte> config = wire.Span.Slice(5, 52);
            config.Slice(22, 16).CopyTo(programmed);
            config.Slice(16, 4).CopyTo(programmed.AsSpan(16));
            return [5, 7, 0, 10, 0, 0, 0x90, 0];
        };

        TextWriter original = Console.Out;
        try
        {
            Console.SetOut(output);
            string[] args = ["hotp", "2", "--generate", "--force"];
            if (showBase32) { args = [.. args, "--show-base32"]; }
            if (useOtpTool)
            {
                var options = Assert.IsType<CliOptions>(CliOptions.Parse(useJson ? [.. args, "--json"] : args));
                Assert.Equal(0, await HotpCommand.RunAsync(options, TestContext.Current.CancellationToken,
                    ct => device.CreateYubiOtpSessionAsync(cancellationToken: ct)));
            }
            else
            {
                Assert.Equal(ExitCode.Success, await RunYkOtpAsync(args,
                    (_, _, _) => Task.FromResult<DeviceSelection?>(Selection(device))));
            }

            Assert.Equal(new byte[] { 0xA4, 0xA4, 0x01 }, device.Connection.Instructions);
            Assert.True(device.Connection.Disposed);
            if (useJson)
            {
                using var json = JsonDocument.Parse(output.ToString());
                var result = json.RootElement;
                Assert.Equal(5, result.EnumerateObject().Count());
                Assert.Equal("ok", result.GetProperty("status").GetString());
                Assert.Equal("2", result.GetProperty("slot").GetString());
                Assert.Equal("hotp", result.GetProperty("type").GetString());
                Assert.Equal(6, result.GetProperty("digits").GetInt32());
                Assert.Equal(0, result.GetProperty("imf").GetInt32());
                Assert.Empty(console.Console.Output);
            }
            else
            {
                AssertGeneratedKey(output.ToString(), programmed, showBase32);
            }
        }
        finally
        {
            Console.SetOut(original);
            CryptographicOperations.ZeroMemory(programmed);
        }
    }

    private static void AssertGeneratedKey(string output, ReadOnlySpan<byte> programmed, bool showBase32)
    {
        Span<byte> decoded = stackalloc byte[20];
        try
        {
            var lines = output.AsSpan().EnumerateLines();
            Assert.True(lines.MoveNext());
            ReadOnlySpan<char> hex = lines.Current[(lines.Current.LastIndexOf(' ') + 1)..];
            Assert.Equal(OperationStatus.Done, Convert.FromHexString(hex, decoded, out _, out int written));
            Assert.True(CryptographicOperations.FixedTimeEquals(programmed, decoded[..written]));
            if (showBase32)
            {
                Assert.True(lines.MoveNext());
                ReadOnlySpan<char> base32 = lines.Current[(lines.Current.LastIndexOf(' ') + 1)..];
                Assert.True(Base32.TryDecode(base32, decoded, out written));
                Assert.True(CryptographicOperations.FixedTimeEquals(programmed, decoded[..written]));
            }

            Assert.False(lines.MoveNext() && !lines.Current.IsEmpty);
        }
        finally { CryptographicOperations.ZeroMemory(decoded); }
    }
}
