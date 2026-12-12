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

public class SecuritySupportTemplateTests
{
    [Theory]
    [InlineData("9303010203", 0x010203)]
    [InlineData("93020102", 0x0102)]
    [InlineData("930105", 5)]
    [InlineData("930400010203", 0x010203)]
    [InlineData("9300", 0)]
    [InlineData("", 0)]
    [InlineData("C0020000", 0)]
    public void Parse_SignatureCounter_ReadsBigEndianValue(string hex, int expected)
    {
        var parsed = SecuritySupportTemplate.Parse(Convert.FromHexString(hex));

        Assert.Equal(expected, parsed.SignatureCounter);
    }

    [Fact]
    public void Parse_RepeatedCounter_UsesLastOccurrence()
    {
        var parsed = SecuritySupportTemplate.Parse(Convert.FromHexString("930100930107"));

        Assert.Equal(7, parsed.SignatureCounter);
    }

    [Fact]
    public void Parse_TruncatedElement_ThrowsBadResponseException()
    {
        Assert.Throws<BadResponseException>(() => SecuritySupportTemplate.Parse(Convert.FromHexString("93030102")));
    }
}