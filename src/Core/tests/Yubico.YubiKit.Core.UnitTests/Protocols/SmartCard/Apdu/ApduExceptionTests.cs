// Copyright 2026 Yubico AB
//
// Licensed under the Apache License, Version 2.0 (the "License").
// You may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
//     http://www.apache.org/licenses/LICENSE-2.0
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.

using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;

namespace Yubico.YubiKit.Core.UnitTests.Protocols.SmartCard.Apdu;

public class ApduExceptionTests
{
    [Fact]
    public void Constructor_ErrorStatusWord_CarriesStatusWordAndMessage()
    {
        var exception = new ApduException(SWConstants.SecurityStatusNotSatisfied, "failed");

        Assert.Equal(SWConstants.SecurityStatusNotSatisfied, exception.StatusWord);
        Assert.Equal("failed", exception.Message);
        Assert.Null(exception.Cla);
        Assert.Null(exception.Ins);
        Assert.Null(exception.P1);
        Assert.Null(exception.P2);
    }

    [Theory]
    [InlineData(0x6300)]
    [InlineData(0x63C2)]
    [InlineData(0x6282)]
    public void Constructor_WarningStatusWord_IsAccepted(int sw)
    {
        var exception = new ApduException(unchecked((short)sw), "warning");

        Assert.Equal(unchecked((short)sw), exception.StatusWord);
    }

    [Fact]
    public void Constructor_WithInnerException_CarriesStatusWordAndInnerException()
    {
        var inner = new InvalidOperationException("inner");

        var exception = new ApduException(SWConstants.FileOrApplicationNotFound, "failed", inner);

        Assert.Equal(SWConstants.FileOrApplicationNotFound, exception.StatusWord);
        Assert.Same(inner, exception.InnerException);
    }

    [Fact]
    public void Constructor_SuccessStatusWord_ThrowsArgumentOutOfRangeException()
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ApduException(SWConstants.Success, "failed"));

        Assert.Equal("sw", error.ParamName);
    }

    [Fact]
    public void ConstructorWithInnerException_SuccessStatusWord_ThrowsArgumentOutOfRangeException()
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ApduException(SWConstants.Success, "failed", new InvalidOperationException("inner")));

        Assert.Equal("sw", error.ParamName);
    }

    [Fact]
    public void FromResponse_ErrorResponse_CarriesStatusWordAndCommandHeader()
    {
        var response = new ApduResponse([], SWConstants.InvalidCommandDataParameter);
        var command = new ApduCommand(0x00, 0xA4, 0x04, 0x00);

        var exception = ApduException.FromResponse(response, command, "SELECT failed");

        Assert.Equal(SWConstants.InvalidCommandDataParameter, exception.StatusWord);
        Assert.Equal((byte)0x00, exception.Cla);
        Assert.Equal((byte)0xA4, exception.Ins);
        Assert.Equal((byte)0x04, exception.P1);
        Assert.Equal((byte)0x00, exception.P2);
        Assert.StartsWith("SELECT failed: ", exception.Message);
    }

    [Fact]
    public void FromResponse_SuccessResponse_ThrowsArgumentOutOfRangeException()
    {
        var response = new ApduResponse([], SWConstants.Success);

        var error = Assert.Throws<ArgumentOutOfRangeException>(() => ApduException.FromResponse(response));

        Assert.Equal("response", error.ParamName);
    }

    [Fact]
    public void FromStatusWord_ErrorStatusWord_CarriesStatusWord()
    {
        var exception = ApduException.FromStatusWord(SWConstants.ConditionsNotSatisfied);

        Assert.Equal(SWConstants.ConditionsNotSatisfied, exception.StatusWord);
        Assert.Null(exception.Ins);
    }

    [Fact]
    public void FromStatusWord_SuccessStatusWord_ThrowsArgumentOutOfRangeException()
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() =>
            ApduException.FromStatusWord(SWConstants.Success, "context"));

        Assert.Equal("sw", error.ParamName);
    }
}