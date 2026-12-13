// Copyright 2026 Yubico AB
//
// Licensed under the Apache License, Version 2.0 (the "License");
// you may not use this file except in compliance with the License.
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
using Yubico.YubiKit.Ctap2.Cose;
using Yubico.YubiKit.Ctap2.Credentials;

namespace Yubico.YubiKit.Ctap2.UnitTests.Cose;

// Each test decodes a key, GetInfo entry or attestation statement carrying a COSE identifier the SDK does not
// name, encodes it again, and compares the bytes, so the identifier must survive whatever type the model stores
// it in.
public class CoseUnknownValueRoundTripTests
{
    private static readonly byte[] Coordinate = Convert.FromHexString(
        "c38bbdd7286196733fa177e43b73cfd3d6d72cd11cc0bb2c9236cf85a42dcff5");

    [Theory]
    [InlineData(-70000, 1)]
    [InlineData(0, 1)]
    [InlineData(int.MinValue, 1)]
    [InlineData(int.MaxValue, 1)]
    [InlineData(-7, 99)]
    [InlineData(-7, 0)]
    [InlineData(-7, -70000)]
    [InlineData(-7, int.MaxValue)]
    public void Ec2Key_WithUnknownAlgorithmOrCurve_EncodesTheDecodedBytes(int algorithm, int curve)
    {
        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(5);
        writer.WriteInt32(1);
        writer.WriteInt32(2);
        writer.WriteInt32(3);
        writer.WriteInt32(algorithm);
        writer.WriteInt32(-1);
        writer.WriteInt32(curve);
        writer.WriteInt32(-2);
        writer.WriteByteString(Coordinate);
        writer.WriteInt32(-3);
        writer.WriteByteString(Coordinate);
        writer.WriteEndMap();
        byte[] encoded = writer.Encode();

        var key = Assert.IsType<CoseEc2Key>(CoseKey.Decode(encoded));

        Assert.Equal(algorithm, key.Algorithm.Value);
        Assert.Equal(encoded, key.Encode());
    }

    [Theory]
    [InlineData(-70000, 6)]
    [InlineData(0, 6)]
    [InlineData(-8, 99)]
    [InlineData(-8, 0)]
    [InlineData(-8, -70000)]
    public void OkpKey_WithUnknownAlgorithmOrCurve_EncodesTheDecodedBytes(int algorithm, int curve)
    {
        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(4);
        writer.WriteInt32(1);
        writer.WriteInt32(1);
        writer.WriteInt32(3);
        writer.WriteInt32(algorithm);
        writer.WriteInt32(-1);
        writer.WriteInt32(curve);
        writer.WriteInt32(-2);
        writer.WriteByteString(Coordinate);
        writer.WriteEndMap();
        byte[] encoded = writer.Encode();

        var key = Assert.IsType<CoseOkpKey>(CoseKey.Decode(encoded));

        Assert.Equal(algorithm, key.Algorithm.Value);
        Assert.Equal(encoded, key.Encode());
    }

    [Theory]
    [InlineData(-70000)]
    [InlineData(0)]
    public void RsaKey_WithUnknownAlgorithm_EncodesTheDecodedBytes(int algorithm)
    {
        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(4);
        writer.WriteInt32(1);
        writer.WriteInt32(3);
        writer.WriteInt32(3);
        writer.WriteInt32(algorithm);
        writer.WriteInt32(-1);
        writer.WriteByteString(Coordinate);
        writer.WriteInt32(-2);
        writer.WriteByteString([0x01, 0x00, 0x01]);
        writer.WriteEndMap();
        byte[] encoded = writer.Encode();

        var key = Assert.IsType<CoseRsaKey>(CoseKey.Decode(encoded));

        Assert.Equal(algorithm, key.Algorithm.Value);
        Assert.Equal(encoded, key.Encode());
    }

    [Theory]
    [InlineData(99, -7)]
    [InlineData(0, -7)]
    [InlineData(4, -7)]
    [InlineData(-65537, -7)]
    [InlineData(int.MaxValue, -7)]
    [InlineData(99, -70000)]
    public void OtherKey_WithUnknownKeyType_EncodesTheDecodedBytes(int keyType, int algorithm)
    {
        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(3);
        writer.WriteInt32(1);
        writer.WriteInt32(keyType);
        writer.WriteInt32(3);
        writer.WriteInt32(algorithm);
        writer.WriteInt32(-1);
        writer.WriteInt32(99);
        writer.WriteEndMap();
        byte[] encoded = writer.Encode();

        var key = Assert.IsType<CoseOtherKey>(CoseKey.Decode(encoded));

        Assert.Equal(keyType, (int)key.KeyType);
        Assert.Equal(algorithm, key.Algorithm.Value);
        Assert.Equal(encoded, key.Encode());
    }

    [Theory]
    [InlineData(-70000)]
    [InlineData(-65539)]
    [InlineData(0)]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    public void PackedAttestation_WithUnknownAlgorithm_KeepsTheValueAndStatementBytes(int algorithm)
    {
        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(2);
        writer.WriteTextString("alg");
        writer.WriteInt32(algorithm);
        writer.WriteTextString("sig");
        writer.WriteByteString([0x30, 0x00]);
        writer.WriteEndMap();
        byte[] encoded = writer.Encode();

        // The packed statement has no encoder of its own; callers re-emit RawCbor.
        var statement = Assert.IsType<PackedAttestationStatement>(
            AttestationStatement.Decode(AttestationFormat.Packed, encoded));

        Assert.Equal(algorithm, statement.Algorithm.Value);
        Assert.Equal(encoded, statement.RawCbor.ToArray());
    }

    [Theory]
    [InlineData(-70000)]
    [InlineData(-65539)]
    [InlineData(0)]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    public void GetInfoAlgorithm_WithUnknownAlgorithm_EncodesTheDecodedBytes(int algorithm)
    {
        var entryWriter = new CborWriter(CborConformanceMode.Ctap2Canonical);
        entryWriter.WriteStartMap(2);
        entryWriter.WriteTextString("alg");
        entryWriter.WriteInt32(algorithm);
        entryWriter.WriteTextString("type");
        entryWriter.WriteTextString("public-key");
        entryWriter.WriteEndMap();
        byte[] entry = entryWriter.Encode();

        var infoWriter = new CborWriter(CborConformanceMode.Ctap2Canonical);
        infoWriter.WriteStartMap(3);
        infoWriter.WriteInt32(0x01);
        infoWriter.WriteStartArray(1);
        infoWriter.WriteTextString("FIDO_2_1");
        infoWriter.WriteEndArray();
        infoWriter.WriteInt32(0x03);
        infoWriter.WriteByteString(new byte[16]);
        infoWriter.WriteInt32(0x0A);
        infoWriter.WriteStartArray(1);
        infoWriter.WriteEncodedValue(entry);
        infoWriter.WriteEndArray();
        infoWriter.WriteEndMap();

        var info = AuthenticatorInfo.Decode(infoWriter.Encode());
        var reencoded = new CborWriter(CborConformanceMode.Ctap2Canonical);
        Assert.Single(info.Algorithms).Encode(reencoded);

        Assert.Equal(entry, reencoded.Encode());
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.Experimental("YKEXP001")]
    public void ArkgSeedKey_WithUnknownDerivedKeyAlgorithm_EncodesTheDecodedBytes()
    {
        byte[] kem = EncodeNestedP256Key(
            "c38bbdd7286196733fa177e43b73cfd3d6d72cd11cc0bb2c9236cf85a42dcff5",
            "dfa339c1e07dfcdfda8d7be2a5a3c7382991f387dfe332b1dd8da6e0622cfb35");
        byte[] bl = EncodeNestedP256Key(
            "6d3bdf31d0db48988f16d47048fdd24123cd286e42d0512daa9f726b4ecf18df",
            "65ed42169c69675f936ff7de5f9bd93adbc8ea73036b16e8d90adbfabdaddba7");
        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(5);
        writer.WriteInt32(1);
        writer.WriteInt32(2);
        writer.WriteInt32(3);
        writer.WriteInt32(-65700);
        writer.WriteInt32(-1);
        writer.WriteByteString(bl);
        writer.WriteInt32(-2);
        writer.WriteByteString(kem);
        writer.WriteInt32(-3);
        writer.WriteInt32(-70000);
        writer.WriteEndMap();
        byte[] encoded = writer.Encode();

        var key = Assert.IsType<CoseArkgP256SeedKey>(CoseKey.Decode(encoded));

        Assert.Equal(-70000, key.DerivedKeyAlgorithm.Value);
        Assert.Equal(encoded, key.Encode());
    }

    private static byte[] EncodeNestedP256Key(string xHex, string yHex)
    {
        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(5);
        writer.WriteInt32(1);
        writer.WriteInt32(2);
        writer.WriteInt32(3);
        writer.WriteInt32(-7);
        writer.WriteInt32(-1);
        writer.WriteInt32(1);
        writer.WriteInt32(-2);
        writer.WriteByteString(Convert.FromHexString(xHex));
        writer.WriteInt32(-3);
        writer.WriteByteString(Convert.FromHexString(yHex));
        writer.WriteEndMap();
        return writer.Encode();
    }
}