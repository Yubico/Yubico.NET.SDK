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

using System.Runtime.InteropServices;
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Core.Utilities;

namespace Yubico.YubiKit.OpenPgp.UnitTests;

public class ApplicationRelatedDataTests
{
    /// <summary>
    ///     Builds a realistic Application Related Data (DO 0x6E) TLV for testing.
    /// </summary>
    private static byte[] BuildTestApplicationRelatedData()
    {
        // AID: D276000124010304000612345678 (v3.4, Yubico, serial=12345678)
        byte[] aid = [0xD2, 0x76, 0x00, 0x01, 0x24, 0x01, 0x03, 0x04, 0x00, 0x06, 0x12, 0x34, 0x56, 0x78];

        // Historical bytes
        byte[] historicalBytes = [0x00, 0x73, 0x00, 0x01, 0x80, 0x05, 0x90, 0x00];

        // Algorithm attributes: RSA 2048 for SIG, DEC, AUT
        byte[] rsaAttrs = [0x01, 0x08, 0x00, 0x00, 0x11, 0x00];

        // Extended capabilities (10 bytes)
        byte[] extCaps = [0x75, 0x00, 0x00, 0xFF, 0x04, 0x80, 0x00, 0xFF, 0x00, 0x00];

        // PW Status: Always, max=127, attempts=3/0/3
        byte[] pwStatus = [0x00, 0x7F, 0x7F, 0x7F, 0x03, 0x00, 0x03];

        // Fingerprints (3 slots x 20 bytes = 60 bytes, all zeros)
        var fingerprints = new byte[60];

        // CA fingerprints (60 bytes, all zeros)
        var caFingerprints = new byte[60];

        // Generation times (3 x 4 bytes = 12 bytes, all zeros)
        var genTimes = new byte[12];

        using var writer = new TlvWriter();
        using (writer.PushNested(0x6E))
        {
            writer.Write(0x4F, aid);
            writer.Write(0x5F52, historicalBytes);
            using (writer.PushNested(0x73))
            {
                writer.Write(0xC0, extCaps);
                writer.Write(0xC1, rsaAttrs);
                writer.Write(0xC2, rsaAttrs);
                writer.Write(0xC3, rsaAttrs);
                writer.Write(0xC4, pwStatus);
                writer.Write(0xC5, fingerprints);
                writer.Write(0xC6, caFingerprints);
                writer.Write(0xCD, genTimes);
            }
        }

        return writer.Encode();
    }

    [Fact]
    public void Parse_ValidData_ExtractsAid()
    {
        var data = BuildTestApplicationRelatedData();
        var parsed = ApplicationRelatedData.Parse(data);

        Assert.Equal(3, parsed.Aid.Version.Major);
        Assert.Equal(4, parsed.Aid.Version.Minor);
        Assert.Equal(6, parsed.Aid.Manufacturer);
        Assert.Equal(12345678, parsed.Aid.Serial);
    }

    [Fact]
    public void Parse_ValidData_ExtractsHistoricalBytes()
    {
        var data = BuildTestApplicationRelatedData();
        var parsed = ApplicationRelatedData.Parse(data);

        Assert.False(parsed.HistoricalBytes.IsEmpty);
    }

    [Fact]
    public void Parse_ValidData_ExtractsDiscretionary()
    {
        var data = BuildTestApplicationRelatedData();
        var parsed = ApplicationRelatedData.Parse(data);

        // Algorithm attributes for SIG should be RSA 2048
        var sigAttrs = Assert.IsType<RsaAttributes>(parsed.Discretionary.AlgorithmAttributesSig);
        Assert.Equal(2048, sigAttrs.NLen);

        // PW Status
        Assert.Equal(PinPolicy.Always, parsed.Discretionary.PwStatus.SignaturePinPolicy);
        Assert.Equal(3, parsed.Discretionary.PwStatus.AttemptsUser);
        Assert.Equal(0, parsed.Discretionary.PwStatus.AttemptsReset);
        Assert.Equal(3, parsed.Discretionary.PwStatus.AttemptsAdmin);
    }

    [Fact]
    public void Parse_ValidData_ExtractsExtendedCapabilities()
    {
        var data = BuildTestApplicationRelatedData();
        var parsed = ApplicationRelatedData.Parse(data);

        Assert.NotNull(parsed.Discretionary.ExtendedCapabilities);
        Assert.Equal(255, parsed.Discretionary.ExtendedCapabilities.ChallengeMaxLength);
    }

    [Fact]
    public void Parse_WithoutExtendedLengthInfo_LeavesNull()
    {
        var data = BuildTestApplicationRelatedData();
        var parsed = ApplicationRelatedData.Parse(data);

        Assert.Null(parsed.ExtendedLengthInfo);
    }

    // Shaped like a YubiKey 5 response: 2-byte 6E length, 7F74 and 7F66 in the outer template, four algorithm
    // attribute slots, 80-byte fingerprint lists, key information and UIF objects inside 73.
    private const string RealDeviceLikeData =
        "6E820143" +
        "4F10D2760001240103040006012345670000" +
        "5F52080073000080059000" +
        "7F7403810120" +
        "7F66080202080002020800" +
        "73820111" +
        "C00A7D000BFE080000FF0000" +
        "C106010800001100" +
        "C20B122B060104019755010501" +
        "C30A162B06010401DA470F01" +
        "DA09132A8648CE3D030107" +
        "C407017F7F7F030003" +
        "C550" + "0102030405060708090A0B0C0D0E0F1011121314" + ZeroBytes60 +
        "C650" + ZeroBytes60 + "0000000000000000000000000000000000000000" +
        "CD105F5E1000000000000000000000000000" +
        "DE080101020203008101" +
        "D6020120" + "D7020020" + "D8020220" + "D9020320";

    private const string ZeroBytes60 =
        "000000000000000000000000000000000000000000000000000000000000" +
        "000000000000000000000000000000000000000000000000000000000000";

    [Fact]
    public void Parse_RealDeviceLikeData_ReadsEveryModeledField()
    {
        byte[] encoded = Convert.FromHexString(RealDeviceLikeData);

        var parsed = ApplicationRelatedData.Parse(encoded);

        Assert.Equal(encoded, parsed.Raw.ToArray());
        Assert.Equal((3, 4), (parsed.Aid.Version.Major, parsed.Aid.Version.Minor));
        Assert.Equal(6, parsed.Aid.Manufacturer);
        Assert.Equal(1234567, parsed.Aid.Serial);
        Assert.Equal("0073000080059000", Convert.ToHexString(parsed.HistoricalBytes.Span));
        Assert.Equal(GeneralFeatureManagement.Button, parsed.GeneralFeatures);
        Assert.NotNull(parsed.ExtendedLengthInfo);
        Assert.Equal(0x0800, parsed.ExtendedLengthInfo.RequestMaxBytes);
        Assert.Equal(0x0800, parsed.ExtendedLengthInfo.ResponseMaxBytes);

        var discretionary = parsed.Discretionary;
        Assert.Equal(0x0BFE, discretionary.ExtendedCapabilities.ChallengeMaxLength);
        Assert.Equal(2048, Assert.IsType<RsaAttributes>(discretionary.AlgorithmAttributesSig).NLen);
        Assert.Equal(KeyType.X25519, Assert.IsType<EcAttributes>(discretionary.AlgorithmAttributesDec).KeyType);
        Assert.Equal(KeyType.Ed25519, Assert.IsType<EcAttributes>(discretionary.AlgorithmAttributesAut).KeyType);
        Assert.Equal(KeyType.P256, Assert.IsType<EcAttributes>(discretionary.AlgorithmAttributesAtt).KeyType);
        Assert.Equal(PinPolicy.Once, discretionary.PwStatus.SignaturePinPolicy);
        Assert.Equal(
            "0102030405060708090A0B0C0D0E0F1011121314",
            Convert.ToHexString(discretionary.KeyFingerprints[KeyRef.Sig].Span));
        Assert.Equal(4, discretionary.KeyFingerprints.Count);
        Assert.Equal(4, discretionary.CaKeyFingerprints.Count);
        Assert.Equal(0x5F5E1000u, discretionary.GenerationTimes[KeyRef.Sig]);
        Assert.Equal(KeyStatus.Generated, discretionary.KeyInformation[KeyRef.Sig]);
        Assert.Equal(KeyStatus.Imported, discretionary.KeyInformation[KeyRef.Dec]);
        Assert.Equal(KeyStatus.None, discretionary.KeyInformation[KeyRef.Aut]);
        Assert.Equal(KeyStatus.Generated, discretionary.KeyInformation[KeyRef.Att]);
        Assert.Equal(Uif.On, discretionary.UifSig);
        Assert.Equal(Uif.Off, discretionary.UifDec);
        Assert.Equal(Uif.Fixed, discretionary.UifAut);
        Assert.Equal(Uif.Cached, discretionary.UifAtt);
    }

    [Fact]
    public void Parse_ModelCopiesValues_InputCanBeCleared()
    {
        byte[] encoded = Convert.FromHexString(RealDeviceLikeData);

        var parsed = ApplicationRelatedData.Parse(encoded);
        encoded.AsSpan().Clear();

        Assert.Equal("0073000080059000", Convert.ToHexString(parsed.HistoricalBytes.Span));
        Assert.Equal(1234567, parsed.Aid.Serial);
        Assert.Equal(0x6E, parsed.Raw.Span[0]);
    }

    [Fact]
    public void Parse_WithoutDiscretionaryTemplate_ReadsDataObjectsFromOuterTemplate()
    {
        // Older keys put the discretionary data objects straight into 6E.
        byte[] encoded = Convert.FromHexString(
            "6E3F" +
            "4F10D2760001240102010006123456780000" +
            "C00A7D000BFE080000FF0000" +
            "C106010800001100" +
            "C206010800001100" +
            "C306010800001100" +
            "C407007F7F7F030003");

        var parsed = ApplicationRelatedData.Parse(encoded);

        Assert.Equal(2, parsed.Aid.Version.Major);
        Assert.True(parsed.HistoricalBytes.IsEmpty);
        Assert.Null(parsed.GeneralFeatures);
        Assert.Equal(2048, Assert.IsType<RsaAttributes>(parsed.Discretionary.AlgorithmAttributesAut).NLen);
        Assert.Equal(PinPolicy.Always, parsed.Discretionary.PwStatus.SignaturePinPolicy);
    }

    [Fact]
    public void Parse_RepeatedOuterObject_UsesLastOccurrence()
    {
        byte[] encoded = Convert.FromHexString(
            "6E55" +
            "4F10D2760001240103040006123456780000" +
            "5F520100" +
            "5F520101" +
            "7F7403810100" +
            "7F7403810120" +
            "732D" +
            "C00A7D000BFE080000FF0000" +
            "C106010800001100" +
            "C206010800001100" +
            "C306010800001100" +
            "C407007F7F7F030003");

        var parsed = ApplicationRelatedData.Parse(encoded);

        Assert.Equal("01", Convert.ToHexString(parsed.HistoricalBytes.Span));
        Assert.Equal(GeneralFeatureManagement.Button, parsed.GeneralFeatures);
    }

    [Fact]
    public void Parse_EmptyGeneralFeatureValue_LeavesGeneralFeaturesNull()
    {
        byte[] encoded = Convert.FromHexString(
            "6E46" +
            "4F10D2760001240103040006123456780000" +
            "7F74028100" +
            "732D" +
            "C00A7D000BFE080000FF0000" +
            "C106010800001100" +
            "C206010800001100" +
            "C306010800001100" +
            "C407007F7F7F030003");

        var parsed = ApplicationRelatedData.Parse(encoded);

        Assert.Null(parsed.GeneralFeatures);
    }

    [Theory]
    // Truncated element inside 73.
    [InlineData("6E1C4F10D27600012401030400061234567800007308C00A7D000BFE0800")]
    // Truncated element inside 7F74.
    [InlineData("6E184F10D27600012401030400061234567800007F7403810520")]
    // Outer tag is not 6E.
    [InlineData("6F124F10D2760001240103040006123456780000")]
    // Bytes after the 6E element.
    [InlineData("6E124F10D2760001240103040006123456780000" + "00")]
    // The 6E length runs past the end of the data.
    [InlineData("6E204F10D2760001240103040006123456780000")]
    public void Parse_MalformedData_ThrowsBadResponseException(string hex)
    {
        Assert.Throws<BadResponseException>(() => ApplicationRelatedData.Parse(Convert.FromHexString(hex)));
    }

    [Fact]
    public void Parse_OuterLengthRunsPastTheEnd_ThrowsBadResponseWithTlvError()
    {
        var exception = Assert.Throws<BadResponseException>(() => ApplicationRelatedData.Parse(
            Convert.FromHexString("6E204F10D2760001240103040006123456780000")));

        Assert.IsType<FormatException>(exception.InnerException);
    }

    [Fact]
    public void Parse_MissingAid_ThrowsBadResponseException()
    {
        byte[] encoded = Convert.FromHexString(
            "6E2F" +
            "732D" +
            "C00A7D000BFE080000FF0000" +
            "C106010800001100" +
            "C206010800001100" +
            "C306010800001100" +
            "C407007F7F7F030003");

        Assert.Throws<BadResponseException>(() => ApplicationRelatedData.Parse(encoded));
    }

    [Fact]
    public void DiscretionaryParse_MissingPinStatus_ThrowsBadResponseException()
    {
        byte[] encoded = Convert.FromHexString(
            "C00A7D000BFE080000FF0000" +
            "C106010800001100" +
            "C206010800001100" +
            "C306010800001100");

        Assert.Throws<BadResponseException>(() => DiscretionaryDataObjects.Parse(encoded));
    }

    [Theory]
    [InlineData("4F06D27600012401")] // AID shorter than 14 bytes.
    [InlineData("4F10D2760001240103040006123456780000" + "7F660302010C")] // Extended length size of one byte.
    public void Parse_MalformedOuterField_ThrowsBadResponseException(string outerFields)
    {
        byte[] encoded = BuildOuterTemplate(
            Convert.FromHexString(outerFields + "732D" + "C00A7D000BFE080000FF0000" + RsaSlots + "C407007F7F7F030003"));

        Assert.Throws<BadResponseException>(() => ApplicationRelatedData.Parse(encoded));
    }

    [Theory]
    [InlineData("C0097D000BFE080000FF00" + RsaSlots + "C407007F7F7F030003")] // Extended capabilities of 9 bytes.
    [InlineData("C00A7D000BFE080000FF0000" + "C10401080000" + "C206010800001100C306010800001100" + "C407007F7F7F030003")]
    [InlineData("C00A7D000BFE080000FF0000" + RsaSlots + "C406007F7F7F0300")] // PIN status of 6 bytes.
    [InlineData("C00A7D000BFE080000FF0000" + RsaSlots + "C407007F7F7F030003" + "CD03000000")] // Generation times.
    [InlineData("C00A7D000BFE080000FF0000" + RsaSlots + "C407007F7F7F030003" + "D600")] // Empty UIF.
    public void DiscretionaryParse_MalformedField_ThrowsBadResponseWithFieldError(string hex)
    {
        byte[] discretionary = Convert.FromHexString(hex);

        var error = Assert.Throws<BadResponseException>(() => DiscretionaryDataObjects.Parse(discretionary));
        Assert.IsAssignableFrom<ArgumentException>(error.InnerException);

        byte[] encoded = BuildOuterTemplate(
            [.. Convert.FromHexString("4F10D2760001240103040006123456780000"), 0x73, (byte)discretionary.Length, .. discretionary]);
        var outerError = Assert.Throws<BadResponseException>(() => ApplicationRelatedData.Parse(encoded));
        Assert.IsAssignableFrom<ArgumentException>(outerError.InnerException);
    }

    [Fact]
    public void ParseUif_Empty_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => UifExtensions.ParseUif([]));
    }

    private const string RsaSlots = "C106010800001100C206010800001100C306010800001100";

    private static byte[] BuildOuterTemplate(byte[] value) => [0x6E, (byte)value.Length, .. value];

    [Fact]
    public void DiscretionaryParse_RepeatedObject_UsesLastOccurrence()
    {
        byte[] encoded = Convert.FromHexString(
            "C00A7D000BFE080000FF0000" +
            "C106010800001100" +
            "C106010C00001100" +
            "C206010800001100" +
            "C306010800001100" +
            "C407007F7F7F030003");

        var parsed = DiscretionaryDataObjects.Parse(encoded);

        Assert.Equal(3072, Assert.IsType<RsaAttributes>(parsed.AlgorithmAttributesSig).NLen);
    }

    [Fact]
    public void DiscretionaryParse_KeyCollections_PreserveLookupEnumerationAndEnumValues()
    {
        byte[] fingerprint = Enumerable.Range(1, 20).Select(static value => (byte)value).ToArray();
        byte[] caFingerprint = Enumerable.Range(21, 20).Select(static value => (byte)value).ToArray();
        byte[] encoded = BuildDiscretionaryData(
            fingerprints: fingerprint,
            caFingerprints: caFingerprint,
            generationTimes: [0x01, 0x02, 0x03, 0x04],
            keyInformation: [(byte)KeyRef.Sig, 0xFE, 0x7F, (byte)KeyStatus.Generated]);

        DiscretionaryDataObjects parsed = DiscretionaryDataObjects.Parse(encoded);

        Assert.Equal(fingerprint, parsed.KeyFingerprints[KeyRef.Sig].ToArray());
        Assert.Equal(caFingerprint, parsed.CaKeyFingerprints[KeyRef.Sig].ToArray());
        Assert.Equal(0x01020304u, parsed.GenerationTimes[KeyRef.Sig]);
        Assert.Equal((KeyStatus)0xFE, parsed.KeyInformation[KeyRef.Sig]);
        Assert.Equal([KeyRef.Sig], parsed.KeyInformation.Select(static entry => entry.Key));
        Assert.False(parsed.KeyInformation.ContainsKey((KeyRef)0x7F));
        Assert.Throws<KeyNotFoundException>(() => parsed.KeyInformation[KeyRef.Dec]);
    }

    [Fact]
    public void DiscretionaryParse_MissingCollectionObjects_ReturnsEmptyCollections()
    {
        byte[] encoded = BuildDiscretionaryData();

        DiscretionaryDataObjects parsed = DiscretionaryDataObjects.Parse(encoded);

        Assert.Empty(parsed.KeyFingerprints);
        Assert.Empty(parsed.CaKeyFingerprints);
        Assert.Empty(parsed.GenerationTimes);
        Assert.Empty(parsed.KeyInformation);
        Assert.False(parsed.KeyFingerprints.TryGetValue(KeyRef.Sig, out _));
    }

    [Fact]
    public void DiscretionaryParse_RepeatedParsingOwnsFingerprintStorageIndependently()
    {
        byte[] fingerprint = Enumerable.Range(1, 20).Select(static value => (byte)value).ToArray();
        byte[] encoded = BuildDiscretionaryData(fingerprints: fingerprint);

        DiscretionaryDataObjects first = DiscretionaryDataObjects.Parse(encoded);
        DiscretionaryDataObjects second = DiscretionaryDataObjects.Parse(encoded);
        encoded.AsSpan().Fill(0xFF);

        Assert.Equal(fingerprint, first.KeyFingerprints[KeyRef.Sig].ToArray());
        Assert.Equal(fingerprint, second.KeyFingerprints[KeyRef.Sig].ToArray());
        Assert.True(MemoryMarshal.TryGetArray(first.KeyFingerprints[KeyRef.Sig], out ArraySegment<byte> firstStorage));
        Assert.True(MemoryMarshal.TryGetArray(second.KeyFingerprints[KeyRef.Sig], out ArraySegment<byte> secondStorage));
        Assert.NotSame(firstStorage.Array, secondStorage.Array);
    }

    private static byte[] BuildDiscretionaryData(
        byte[]? fingerprints = null,
        byte[]? caFingerprints = null,
        byte[]? generationTimes = null,
        byte[]? keyInformation = null)
    {
        byte[] rsaAttributes = [0x01, 0x08, 0x00, 0x00, 0x11, 0x00];
        using var writer = new TlvWriter();
        writer.Write(0xC0, [0x75, 0x00, 0x00, 0xFF, 0x04, 0x80, 0x00, 0xFF, 0x00, 0x00]);
        writer.Write(0xC1, rsaAttributes);
        writer.Write(0xC2, rsaAttributes);
        writer.Write(0xC3, rsaAttributes);
        writer.Write(0xC4, [0x00, 0x7F, 0x7F, 0x7F, 0x03, 0x00, 0x03]);
        WriteOptional(writer, 0xC5, fingerprints);
        WriteOptional(writer, 0xC6, caFingerprints);
        WriteOptional(writer, 0xCD, generationTimes);
        WriteOptional(writer, 0xDE, keyInformation);
        return writer.Encode();
    }

    private static void WriteOptional(TlvWriter writer, int tag, byte[]? value)
    {
        if (value is not null)
        {
            writer.Write(tag, value);
        }
    }
}