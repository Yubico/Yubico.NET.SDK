// Copyright 2026 Yubico AB
// Licensed under the Apache License, Version 2.0.

using Yubico.YubiKit.Cli.Commands.Otp;

namespace Yubico.YubiKit.Cli.Commands.UnitTests.Otp;

public sealed class OtpHelpersTests
{
    [Theory]
    [InlineData(12345678, "FF0000BC614E")]
    [InlineData(int.MaxValue, "FF007FFFFFFF")]
    public void EncodeSerialAsPublicId_PrefixesBigEndianSerialWithFF00(int serial, string expectedHex) =>
        Assert.Equal(expectedHex, Convert.ToHexString(OtpHelpers.EncodeSerialAsPublicId(serial)));
}
