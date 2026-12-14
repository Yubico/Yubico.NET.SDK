// Copyright 2025 Yubico AB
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

using System.Formats.Cbor;
using Yubico.YubiKit.Ctap2.Extensions;

namespace Yubico.YubiKit.Ctap2.UnitTests.Extensions;

/// <summary>
/// Unit tests for the ExtensionOutput class.
/// </summary>
public class ExtensionOutputTests
{
    [Fact]
    public void Decode_EmptyData_ReturnsEmptyOutput()
    {
        var data = ReadOnlyMemory<byte>.Empty;

        var output = ExtensionOutput.Decode(data);

        Assert.False(output.HasExtensions);
        Assert.Empty(output.ExtensionIds);
    }

    [Fact]
    public void Decode_WithCredProtect_ParsesCorrectly()
    {
        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(1);
        writer.WriteTextString("credProtect");
        writer.WriteInt32(2);
        writer.WriteEndMap();
        var data = writer.Encode();

        var output = ExtensionOutput.DecodeWithRawData(data);

        Assert.True(output.HasExtensions);
        Assert.True(output.TryGetCredProtect(out var policy));
        Assert.Equal(CredProtectPolicy.UserVerificationOptionalWithCredentialIdList, policy);
    }

    [Fact]
    public void Decode_WithCredBlobStored_ParsesCorrectly()
    {
        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(1);
        writer.WriteTextString("credBlob");
        writer.WriteBoolean(true);
        writer.WriteEndMap();
        var data = writer.Encode();

        var output = ExtensionOutput.DecodeWithRawData(data);

        Assert.True(output.TryGetCredBlobStored(out var stored));
        Assert.True(stored);
    }

    [Fact]
    public void Decode_WithCredBlobData_ParsesCorrectly()
    {
        var blob = new byte[] { 10, 20, 30, 40 };
        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(1);
        writer.WriteTextString("credBlob");
        writer.WriteByteString(blob);
        writer.WriteEndMap();
        var data = writer.Encode();

        var output = ExtensionOutput.DecodeWithRawData(data);

        Assert.True(output.TryGetCredBlob(out var result));
        Assert.Equal(blob, result.ToArray());
    }

    [Fact]
    public void Decode_WithMinPinLength_ParsesCorrectly()
    {
        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(1);
        writer.WriteTextString("minPinLength");
        writer.WriteInt32(6);
        writer.WriteEndMap();
        var data = writer.Encode();

        var output = ExtensionOutput.DecodeWithRawData(data);

        Assert.True(output.TryGetMinPinLength(out var minLength));
        Assert.Equal(6, minLength);
    }

    [Theory]
    [InlineData("F5", true, true)]
    [InlineData("F4", true, false)]
    [InlineData("A1677772697474656EF5", false, false)]
    public void Decode_LargeBlobSupport_OnlyReadsLegacyRegistrationBoolean(string encoded, bool found, bool supported)
    {
        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(1);
        writer.WriteTextString("largeBlob");
        writer.WriteEncodedValue(Convert.FromHexString(encoded));
        writer.WriteEndMap();
        var data = writer.Encode();

        var output = ExtensionOutput.DecodeWithRawData(data);

        Assert.Equal(found, output.TryGetLargeBlobSupport(out bool result));
        Assert.Equal(supported, result);
    }

    [Fact]
    public void Decode_WithHmacSecret_ParsesCorrectly()
    {
        var outputData = new byte[48];
        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(1);
        writer.WriteTextString("hmac-secret");
        writer.WriteByteString(outputData);
        writer.WriteEndMap();
        var data = writer.Encode();

        var output = ExtensionOutput.DecodeWithRawData(data);

        Assert.True(output.TryGetHmacSecret(out var hmacOutput));
        Assert.NotNull(hmacOutput);
        Assert.Equal(48, hmacOutput.Output.Length);
    }

    [Fact]
    public void TryGetCredProtect_MissingExtension_ReturnsFalse()
    {
        var output = ExtensionOutput.Decode(ReadOnlyMemory<byte>.Empty);

        var result = output.TryGetCredProtect(out _);

        Assert.False(result);
    }

    [Fact]
    public void TryGetMinPinLength_MissingExtension_ReturnsFalse()
    {
        var output = ExtensionOutput.Decode(ReadOnlyMemory<byte>.Empty);

        var result = output.TryGetMinPinLength(out _);

        Assert.False(result);
    }

    [Fact]
    public void TryGetRawExtension_MissingExtension_ReturnsFalse()
    {
        var output = ExtensionOutput.Decode(ReadOnlyMemory<byte>.Empty);

        var result = output.TryGetRawExtension("unknown", out _);

        Assert.False(result);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HmacSecretRegistration_PreservesBooleanWithoutTreatingItAsCiphertext(bool enabled)
    {
        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(1);
        writer.WriteTextString("hmac-secret");
        writer.WriteBoolean(enabled);
        writer.WriteEndMap();
        var output = ExtensionOutput.Decode(writer.Encode());

        Assert.True(output.TryGetHmacSecretRegistration(out bool value));
        Assert.Equal(enabled, value);
        Assert.False(output.TryGetHmacSecret(out _));
    }

    [Theory]
    [InlineData("F5", true, true)]
    [InlineData("F4", true, false)]
    [InlineData("01", false, false)]
    public void TryGetThirdPartyPayment_ReadsOnlyBoolean(string valueHex, bool expectedFound, bool expectedEnabled)
    {
        byte[] encoded = [0xA1, 0x71, .. "thirdPartyPayment"u8, .. Convert.FromHexString(valueHex)];
        var output = ExtensionOutput.Decode(encoded);

        Assert.Equal(expectedFound, output.TryGetThirdPartyPayment(out bool isEnabled));
        Assert.Equal(expectedEnabled, isEnabled);
    }

    [Fact]
    public void TryGetThirdPartyPayment_Absent_ReturnsFalse()
    {
        var output = ExtensionOutput.Decode(new byte[] { 0xA0 });

        Assert.False(output.TryGetThirdPartyPayment(out bool isEnabled));
        Assert.False(isEnabled);
    }

    [Theory]
    [InlineData("C1F93C00")] // Tagged half-precision float.
    [InlineData("1BFFFFFFFFFFFFFFFF")]
    [InlineData("A16178F7")] // Nested simple value.
    public void Decode_PreservesUnknownValuesFromEitherOverload(string valueHex)
    {
        byte[] value = Convert.FromHexString(valueHex);
        byte[] encoded = [0xA1, 0x61, 0x78, .. value];

        foreach (var output in new[]
        {
            ExtensionOutput.Decode(encoded),
            ExtensionOutput.Decode(new CborReader(encoded, CborConformanceMode.Strict))
        })
        {
            Assert.True(output.TryGetRawExtension("x", out var raw));
            Assert.Equal(value, raw.ToArray());
            Assert.True(System.Runtime.InteropServices.MemoryMarshal.TryGetArray(raw, out var slice));
            Assert.Same(encoded, slice.Array);
            Assert.Equal(3, slice.Offset);
        }
    }

    [Theory]
    [InlineData("A26178F46178F5")]
    [InlineData("A161784201")]
    public void Decode_RejectsDuplicateOrMalformedValues(string mapHex)
    {
        byte[] encoded = Convert.FromHexString(mapHex);
        Assert.Throws<CborContentException>(() => ExtensionOutput.Decode(encoded));
        Assert.Throws<CborContentException>(() => ExtensionOutput.Decode(new CborReader(encoded, CborConformanceMode.Lax)));
    }

    [Fact]
    public void Decode_WithMultipleExtensions_ParsesAll()
    {
        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(3);

        writer.WriteTextString("credBlob");
        writer.WriteBoolean(true);

        writer.WriteTextString("credProtect");
        writer.WriteInt32(3);

        writer.WriteTextString("minPinLength");
        writer.WriteInt32(4);

        writer.WriteEndMap();
        var data = writer.Encode();

        var output = ExtensionOutput.DecodeWithRawData(data);

        Assert.True(output.HasExtensions);
        Assert.Equal(3, output.ExtensionIds.Count());

        Assert.True(output.TryGetCredBlobStored(out var stored));
        Assert.True(stored);

        Assert.True(output.TryGetCredProtect(out var policy));
        Assert.Equal(CredProtectPolicy.UserVerificationRequired, policy);

        Assert.True(output.TryGetMinPinLength(out var minLength));
        Assert.Equal(4, minLength);
    }

    [Fact]
    public void ExtensionOutput_WithUnsupportedExtension_YieldsEmptyOutputMap()
    {
        // Despite the retained name, this supplies empty input, not an unsupported identifier/value.
        var emptyExtensions = ReadOnlyMemory<byte>.Empty;

        var output = ExtensionOutput.Decode(emptyExtensions);

        Assert.False(output.HasExtensions);
        Assert.Empty(output.ExtensionIds);
        Assert.False(output.TryGetCredProtect(out _));
        Assert.False(output.TryGetMinPinLength(out _));
    }
}