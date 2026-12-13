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

using System.Security.Cryptography;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Core.Utilities;
using Yubico.YubiKit.Tests.Shared;

namespace Yubico.YubiKit.Core.UnitTests.Cryptography;

/// <summary>
/// Covers the ISO/IEC 7816-8 public key data objects that PIV and OpenPGP share: RSA 81/82 and the point 86, either
/// nested in a '7F49' template (PIV key generation and OpenPGP key reads) or bare (PIV slot metadata).
/// </summary>
public class Iso7816PublicKeyDecoderTests
{
    // RFC 8410 SubjectPublicKeyInfo prefixes for a 32-byte Ed25519 or X25519 public key.
    private const string Ed25519SpkiPrefix = "302A300506032B6570032100";
    private const string X25519SpkiPrefix = "302A300506032B656E032100";

    [Theory]
    [InlineData(KeyType.Rsa2048)]
    [InlineData(KeyType.P256)]
    [InlineData(KeyType.P384)]
    [InlineData(KeyType.Ed25519)]
    [InlineData(KeyType.X25519)]
    public void DecodeTemplateAndDecodeDataObjects_SameDataObjects_ReturnTheSameKey(KeyType keyType)
    {
        var (fields, expectedSpki) = CreateFields(keyType);

        IPublicKey fromTemplate = Iso7816PublicKeyDecoder.DecodeTemplate(Wrap(fields), keyType);
        IPublicKey fromDataObjects = Iso7816PublicKeyDecoder.DecodeDataObjects(fields, keyType);

        Assert.Equal(keyType, fromTemplate.KeyType);
        Assert.Equal(expectedSpki, fromTemplate.ExportSubjectPublicKeyInfo());
        Assert.Equal(expectedSpki, fromDataObjects.ExportSubjectPublicKeyInfo());
    }

    // Generator points from SEC 2 v2.0 §§2.4.1, 2.6.1 and RFC 5639 §§3.4, 3.6, 3.7. OpenPGP supports these curves; PIV
    // does not. The P-521 point is the only one that needs long-form lengths: 86 81 85 inside 7F49 81 88.
    [Theory]
    [InlineData(KeyType.P521,
        "0400C6858E06B70404E9CD9E3ECB662395B4429C648139053FB521F828AF606B4D3DBAA14B5E77EFE75928FE1DC127A2FFA8DE3348B3C1856A429BF97E7E31C2E5BD66011839296A789A3BC0045C8A5FB42C7D1BD998F54449579B446817AFBD17273E662C97EE72995EF42640C550B9013FAD0761353C7086A272C24088BE94769FD16650")]
    [InlineData(KeyType.Secp256k1,
        "0479BE667EF9DCBBAC55A06295CE870B07029BFCDB2DCE28D959F2815B16F81798483ADA7726A3C4655DA4FBFC0E1108A8FD17B448A68554199C47D08FFB10D4B8")]
    [InlineData(KeyType.BrainpoolP256r1,
        "048BD2AEB9CB7E57CB2C4B482FFC81B7AFB9DE27E1E3BD23C23A4453BD9ACE3262547EF835C3DAC4FD97F8461A14611DC9C27745132DED8E545C1D54C72F046997")]
    [InlineData(KeyType.BrainpoolP384r1,
        "041D1C64F068CF45FFA2A63A81B7C13F6B8847A3E77EF14FE3DB7FCAFE0CBD10E8E826E03436D646AAEF87B2E247D4AF1E8ABE1D7520F9C2A45CB1EB8E95CFD55262B70B29FEEC5864E19C054FF99129280E4646217791811142820341263C5315")]
    [InlineData(KeyType.BrainpoolP512r1,
        "0481AEE4BDD82ED9645A21322E9C4C6A9385ED9F70B5D916C1B43B62EEF4D0098EFF3B1F78E2D0D48D50D1687B93B97D5F7C6D5047406A5E688B352209BCB9F8227DDE385D566332ECC0EABFA9CF7822FDF209F70024A57B1AA000C55B881F8111B2DCDE494A5F485E5BCA4BD88A2763AED1CA2B2FA8F0540678CD1E0F3AD80892")]
    public void DecodeTemplate_OpenPgpOnlyCurve_ReturnsECPublicKeyOnThatCurve(KeyType keyType, string pointHex)
    {
        byte[] point = Convert.FromHexString(pointHex);

        var key = Assert.IsType<ECPublicKey>(Iso7816PublicKeyDecoder.DecodeTemplate(Wrap(Field(0x86, point)), keyType));

        Assert.Equal(keyType, key.KeyType);
        Assert.Equal(point, key.PublicPoint.ToArray());
    }

    [Fact]
    public void DecodeDataObjects_RepeatedDataObject_UsesTheLastValue()
    {
        using var rsa = RSA.Create(1024);
        var parameters = rsa.ExportParameters(false);
        byte[] fields = [.. Field(0x81, [0xAA]), .. Field(0x82, parameters.Exponent!), .. Field(0x81, parameters.Modulus!)];

        var key = Assert.IsType<RSAPublicKey>(Iso7816PublicKeyDecoder.DecodeDataObjects(fields, KeyType.Rsa1024));

        Assert.Equal(parameters.Modulus, key.Parameters.Modulus);
    }

    // P stands for a valid uncompressed P-256 point (65 bytes), X for a 32-byte Ed25519 value and Z for 64 zero bytes.
    [Theory]
    [InlineData(KeyType.P256, "")]                   // point missing
    [InlineData(KeyType.P256, "8541P")]              // point under the wrong tag
    [InlineData(KeyType.P256, "8642P")]              // point longer than the data
    [InlineData(KeyType.P256, "8641P86")]            // truncated element after the point
    [InlineData(KeyType.P256, "8620X")]              // point too short for the curve
    [InlineData(KeyType.P256, "864102Z")]            // not an uncompressed point
    [InlineData(KeyType.P256, "864104Z")]            // uncompressed (0, 0), not on the curve
    [InlineData(KeyType.Secp256k1, "864104Z")]       // uncompressed (0, 0), not on the curve
    [InlineData(KeyType.Ed25519, "8641P")]           // point too long for Ed25519
    [InlineData(KeyType.Rsa2048, "8203010001")]      // modulus missing
    [InlineData(KeyType.Rsa2048, "8101AA")]          // exponent missing
    [InlineData(KeyType.Rsa2048, "81820100AA")]      // modulus shorter than its length
    public void DecodeDataObjects_MalformedDataObjects_ThrowsBadResponseException(KeyType keyType, string hex)
    {
        byte[] fields = Convert.FromHexString(
            hex.Replace("P", P256Point()).Replace("X", Ed25519Point()).Replace("Z", new string('0', 128)));

        Assert.Throws<BadResponseException>(() => Iso7816PublicKeyDecoder.DecodeDataObjects(fields, keyType));
    }

    // The caller expects RSA 2048, so the modulus must be 256 bytes.
    [Theory]
    [InlineData(0, 0)]      // empty modulus
    [InlineData(1, 256)]    // 2048-bit modulus with a leading zero byte
    [InlineData(0, 128)]    // 1024-bit modulus
    [InlineData(128, 128)]  // 1024-bit modulus padded to 256 bytes with leading zero bytes
    public void DecodeDataObjects_ModulusIsNotOfTheExpectedSize_ThrowsBadResponseException(int leadingZeroBytes, int modulusBytes)
    {
        byte[] modulus = [.. new byte[leadingZeroBytes], .. Enumerable.Repeat((byte)0xC5, modulusBytes)];
        byte[] fields = [.. Field(0x81, modulus), .. Field(0x82, [0x01, 0x00, 0x01])];

        Assert.Throws<BadResponseException>(() => Iso7816PublicKeyDecoder.DecodeDataObjects(fields, KeyType.Rsa2048));
    }

    [Theory]
    [InlineData(KeyType.Rsa1024)]
    [InlineData(KeyType.Rsa2048)]
    [InlineData(KeyType.Rsa3072)]
    [InlineData(KeyType.Rsa4096)]
    public void DecodeDataObjects_FullWidthModulus_ReturnsKeyOfThatSize(KeyType keyType)
    {
        byte[] modulus = [.. Enumerable.Repeat((byte)0xC5, keyType.GetKeyInfo().KeySizeBytes)];
        byte[] fields = [.. Field(0x81, modulus), .. Field(0x82, [0x01, 0x00, 0x01])];

        var key = Assert.IsType<RSAPublicKey>(Iso7816PublicKeyDecoder.DecodeDataObjects(fields, keyType));

        Assert.Equal(keyType, key.KeyType);
        Assert.Equal(modulus, key.Parameters.Modulus);
    }

    [Theory]
    [InlineData("")]        // empty
    [InlineData("00")]      // zero
    [InlineData("0000")]    // zero with a leading zero byte
    [InlineData("01")]      // one
    [InlineData("010000")]  // even
    public void DecodeDataObjects_RsaExponentIsNotAnOddIntegerAboveOne_ThrowsBadResponseException(string exponentHex)
    {
        byte[] fields = [.. Field(0x81, [.. Enumerable.Repeat((byte)0xC5, 256)]), .. Field(0x82, Convert.FromHexString(exponentHex))];

        Assert.Throws<BadResponseException>(() => Iso7816PublicKeyDecoder.DecodeDataObjects(fields, KeyType.Rsa2048));
    }

    [Theory]
    [InlineData("010001")]
    [InlineData("00010001")] // leading zero byte
    [InlineData("03")]
    public void DecodeDataObjects_RsaExponentIsAnOddIntegerAboveOne_KeepsTheExponentBytes(string exponentHex)
    {
        byte[] exponent = Convert.FromHexString(exponentHex);
        byte[] fields = [.. Field(0x81, [.. Enumerable.Repeat((byte)0xC5, 256)]), .. Field(0x82, exponent)];

        var key = Assert.IsType<RSAPublicKey>(Iso7816PublicKeyDecoder.DecodeDataObjects(fields, KeyType.Rsa2048));

        Assert.Equal(exponent, key.Parameters.Exponent);
    }

    // X stands for a 32-byte Ed25519 value.
    [Theory]
    [InlineData("")]                 // no data
    [InlineData("7F49")]             // template length missing
    [InlineData("7F48228620X")]      // wrong template tag
    [InlineData("7F49238620X")]      // template longer than the data
    [InlineData("7F49228620X00")]    // byte after the template
    public void DecodeTemplate_MalformedTemplate_ThrowsBadResponseException(string hex)
    {
        byte[] data = Convert.FromHexString(hex.Replace("X", Ed25519Point()));

        Assert.Throws<BadResponseException>(() => Iso7816PublicKeyDecoder.DecodeTemplate(data, KeyType.Ed25519));
    }

    private static (byte[] Fields, byte[] ExpectedSpki) CreateFields(KeyType keyType)
    {
        switch (keyType)
        {
            case KeyType.Rsa2048:
                {
                    using var rsa = RSA.Create(2048);
                    var parameters = rsa.ExportParameters(false);
                    return ([.. Field(0x81, parameters.Modulus!), .. Field(0x82, parameters.Exponent!)],
                        rsa.ExportSubjectPublicKeyInfo());
                }
            case KeyType.P256 or KeyType.P384:
                {
                    using var ecdsa = ECDsa.Create(keyType == KeyType.P256 ? ECCurve.NamedCurves.nistP256 : ECCurve.NamedCurves.nistP384);
                    var q = ecdsa.ExportParameters(false).Q;
                    return (Field(0x86, EcTestSupport.UncompressedPoint(q.X!, q.Y!)), ecdsa.ExportSubjectPublicKeyInfo());
                }
            case KeyType.Ed25519:
                {
                    byte[] point = Curve25519TestVectors.Ed25519Test1PublicKey;
                    return (Field(0x86, point), [.. Convert.FromHexString(Ed25519SpkiPrefix), .. point]);
                }
            case KeyType.X25519:
                {
                    byte[] point = Curve25519TestVectors.X25519AlicePublicKey;
                    return (Field(0x86, point), [.. Convert.FromHexString(X25519SpkiPrefix), .. point]);
                }
            default:
                throw new ArgumentOutOfRangeException(nameof(keyType));
        }
    }

    private static string P256Point()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var q = ecdsa.ExportParameters(false).Q;
        return Convert.ToHexString(EcTestSupport.UncompressedPoint(q.X!, q.Y!));
    }

    private static string Ed25519Point() => Convert.ToHexString(Curve25519TestVectors.Ed25519Test1PublicKey);

    private static byte[] Field(int tag, ReadOnlySpan<byte> value)
    {
        using var writer = new TlvWriter();
        writer.Write(tag, value);
        return writer.Encode();
    }

    private static byte[] Wrap(ReadOnlySpan<byte> fields) => Field(0x7F49, fields);
}