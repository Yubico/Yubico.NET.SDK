// Copyright 2026 Yubico AB
// Licensed under the Apache License, Version 2.0.

using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Yubico.YubiKit.Cli.Commands.Otp;
using Yubico.YubiKit.Core.Utilities;
using Yubico.YubiKit.YubiOtp;
using Yubico.YubiKit.YubiOtp.Examples.OtpTool;
using Yubico.YubiKit.YubiOtp.Examples.OtpTool.Commands;

namespace Yubico.YubiKit.Cli.Commands.UnitTests.Otp;

[Collection("Command console")]
public sealed class OtpEncodingTests
{
    private const string HexKey = "3132333435363738393031323334353637383930";
    private const string Base32Key = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";

    [Theory]
    [InlineData("--public-id", "cb", "CB", "rn")]
    [InlineData("--public-id-modhex", "cb", "01", "cb")]
    [InlineData("--public-id-modhex", "CbDeFgHiJkLnRtUvCBDEFGHIJKLNRTUV", "0123456789ABCDEF0123456789ABCDEF", "cbdefghijklnrtuvcbdefghijklnrtuv")]
    public void PublicId_OptionSelectsAlphabet(string option, string value, string hex, string modHex)
    {
        var options = Assert.IsType<CliOptions>(CliOptions.Parse(["yubiotp", "1", option, value]));
        byte[]? id = OtpHelpers.ParsePublicId(options.PublicId, options.PublicIdModHex, options.UseSerialPublicId);
        Assert.NotNull(id);
        Assert.Equal(hex, Convert.ToHexString(id));
        Assert.Equal(modHex, ModHex.Encode(id));
    }

    [Theory]
    [InlineData("", null)]
    [InlineData(null, "")]
    [InlineData(null, "c")]
    [InlineData(null, "cbac")]
    [InlineData(null, "cbcbcbcbcbcbcbcbcbcbcbcbcbcbcbcbcb")]
    [InlineData("0101010101010101010101010101010101", null)]
    public void PublicId_RejectsEmptyMalformedOrOverlongText(string? hex, string? modHex) =>
        Assert.Throws<ArgumentException>(() => OtpHelpers.ParsePublicId(hex, modHex, false));

    [Theory]
    [InlineData("--key", HexKey)]
    [InlineData("--key-base32", "gezdgnbv gy3tqojq gezdgnbv gy3tqojq")]
    public void Hotp_ExplicitEncodings_ProgramSameBytesWithoutDisplayingKey(string option, string value)
    {
        var options = Assert.IsType<CliOptions>(CliOptions.Parse(["hotp", "1", option, value]));
        using var output = new StringWriter();
        using var config = OtpHelpers.CreateHotpConfiguration(options.Key, options.KeyBase32, false, false, 0, output);
        byte[] data = config.GetConfig();
        try
        {
            Assert.True(CryptographicOperations.FixedTimeEquals("1234567890123456"u8, data.AsSpan(22, 16)));
            Assert.True(CryptographicOperations.FixedTimeEquals("7890"u8, data.AsSpan(16, 4)));
            Assert.Empty(output.ToString());
        }
        finally { CryptographicOperations.ZeroMemory(data); }
    }

    [Theory]
    [InlineData(null, "MY======")]
    [InlineData(null, Base32Key + "MY")]
    [InlineData(null, Base32Key + "!")]
    [InlineData(null, "   ")]
    [InlineData("0102", null)]
    [InlineData(HexKey + "00", null)]
    [InlineData("synthetic", null)]
    public void Hotp_InvalidKey_DiagnosticDoesNotIncludeKey(string? hex, string? base32)
    {
        using var output = new StringWriter();
        var error = Assert.Throws<ArgumentException>(() =>
            OtpHelpers.CreateHotpConfiguration(hex, base32, false, false, 0, output));
        Assert.DoesNotContain(hex ?? base32 ?? string.Empty, error.Message);
        Assert.Contains("20", error.Message);
        Assert.Empty(output.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Hotp_GeneratedBase32_IsOptInAndMatchesHex(bool showBase32)
    {
        using var output = new StringWriter();
        using var config = OtpHelpers.CreateHotpConfiguration(null, null, true, showBase32, 0, output);
        string[] lines = output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(showBase32 ? 2 : 1, lines.Length);
        byte[] key = Convert.FromHexString(lines[0].Split(": ")[1]);
        try
        {
            Assert.Equal(20, key.Length);
            if (showBase32) { Assert.EndsWith(Base32.Encode(key), lines[1]); }
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    [Fact]
    public void OtpTool_Json_PreservesHexPublicIdAndSuppressesGeneratedKeyOutput()
    {
        var options = Assert.IsType<CliOptions>(CliOptions.Parse(["hotp", "2", "--generate", "--show-base32", "--json", "--force"]));
        using var output = new StringWriter();
        TextWriter original = Console.Out;
        try
        {
            Console.SetOut(output);
            using var config = HotpCommand.CreateConfiguration(options);
            Assert.Empty(output.ToString());
            YubiOtpCommand.WriteSuccess(Slot.Two, [0xCB, 0x01], useJson: true);
        }
        finally { Console.SetOut(original); }

        using var json = JsonDocument.Parse(output.ToString());
        Assert.Equal("CB01", json.RootElement.GetProperty("publicId").GetString());
        Assert.Equal("rncb", json.RootElement.GetProperty("publicIdModHex").GetString());
    }

    [Fact]
    public void OtpTool_StaticGeneration_UsesOnlyLowercaseModHexForEveryLength()
    {
        Span<char> text = stackalloc char[38];
        try
        {
            for (int length = 1; length <= text.Length; length++)
            {
                text.Fill('#');
                StaticCommand.GenerateStaticPassword(text[..length]);
                Assert.False(text[..length].ContainsAnyExcept("cbdefghijklnrtuv"));
                Assert.False(text[length..].ContainsAnyExcept('#'));
            }
        }
        finally { CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(text)); }
    }

    [Fact]
    public void Yk_ConflictingSources_FailBeforeDeviceSelection()
    {
        var hotp = new OtpHotpSettings { Key = "synthetic", GenerateKey = true };
        var otp = new OtpYubiOtpSettings { PublicId = "cb", UseSerialPublicId = true };

        Assert.False(hotp.Validate().Successful);
        Assert.False(otp.Validate().Successful);
        Assert.False(new OtpHotpSettings { Key = HexKey, KeyBase32 = Base32Key }.Validate().Successful);
        Assert.False(new OtpYubiOtpSettings { PublicId = "cb", PublicIdModHex = "cb" }.Validate().Successful);
        Assert.True(new OtpHotpSettings { KeyBase32 = Base32Key }.Validate().Successful);
        Assert.True(new OtpYubiOtpSettings { PublicIdModHex = "cb" }.Validate().Successful);
    }

    [Theory]
    [InlineData("hotp 1 --key synthetic --generate")]
    [InlineData("hotp 1 --key-base32 synthetic --generate")]
    [InlineData("hotp 1 --key-base32 synthetic --key 01")]
    [InlineData("hotp 1 --key synthetic --show-base32")]
    [InlineData("yubiotp 2 --public-id cb --serial-public-id")]
    [InlineData("yubiotp 2 --public-id-modhex cb --serial-public-id")]
    [InlineData("yubiotp 2 --public-id-modhex cb --public-id cb")]
    public void OtpTool_ConflictingSources_NameTheOptionsWithoutEchoingValues(string arguments)
    {
        var error = Assert.Throws<ArgumentException>(() => CliOptions.Parse(arguments.Split(' ')));
        Assert.DoesNotContain("synthetic", error.Message);
        Assert.DoesNotContain("Unknown option", error.Message);
    }
}
