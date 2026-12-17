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

using Yubico.YubiKit.Core;

namespace Yubico.YubiKit.OpenPgp.UnitTests;

public class ExtendedLengthInfoTests
{
    [Fact]
    public void Parse_TwoSizes_ReadsRequestThenResponse()
    {
        var parsed = ExtendedLengthInfo.Parse(Convert.FromHexString("020208000202047F"));

        Assert.Equal(0x0800, parsed.RequestMaxBytes);
        Assert.Equal(0x047F, parsed.ResponseMaxBytes);
    }

    [Fact]
    public void Parse_OtherTags_AreSkipped()
    {
        var parsed = ExtendedLengthInfo.Parse(Convert.FromHexString("8101FF02020100C00002020300"));

        Assert.Equal(0x0100, parsed.RequestMaxBytes);
        Assert.Equal(0x0300, parsed.ResponseMaxBytes);
    }

    [Fact]
    public void Parse_Empty_ReturnsZeroSizes()
    {
        var parsed = ExtendedLengthInfo.Parse([]);

        Assert.Equal(0, parsed.RequestMaxBytes);
        Assert.Equal(0, parsed.ResponseMaxBytes);
    }

    [Fact]
    public void Parse_TruncatedElement_ThrowsBadResponseException()
    {
        Assert.Throws<BadResponseException>(() => ExtendedLengthInfo.Parse(Convert.FromHexString("0202080002030800")));
    }

    [Fact]
    public void Parse_SizeShorterThanTwoBytes_ThrowsBadResponseException()
    {
        Assert.Throws<BadResponseException>(() => ExtendedLengthInfo.Parse(Convert.FromHexString("020108")));
    }
}