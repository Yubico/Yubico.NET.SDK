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

    // The generator points of the curves OpenPGP supports and PIV does not. The P-521 point is the only one that needs
    // long-form lengths: 86 81 85 inside 7F49 81 88.
    [Theory]
    [InlineData(KeyType.P521)]
    [InlineData(KeyType.Secp256k1)]
    [InlineData(KeyType.BrainpoolP256r1)]
    [InlineData(KeyType.BrainpoolP384r1)]
    [InlineData(KeyType.BrainpoolP512r1)]
    public void DecodeTemplate_OpenPgpOnlyCurve_ReturnsECPublicKeyOnThatCurve(KeyType keyType)
    {
        byte[] point = EcCurveTestVectors.Generator(keyType);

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
    public void DecodeDataObjects_MalformedDataObjects_ThrowsCryptographicException(KeyType keyType, string hex)
    {
        byte[] fields = Convert.FromHexString(
            hex.Replace("P", P256Point()).Replace("X", Ed25519Point()).Replace("Z", new string('0', 128)));

        Assert.Throws<CryptographicException>(() => Iso7816PublicKeyDecoder.DecodeDataObjects(fields, keyType));
    }

    [Theory]
    [InlineData("")]        // no data objects
    [InlineData("8641")]    // truncated element
    public void DecodeDataObjects_KeyTypeWithoutPublicKey_ThrowsNotSupportedException(string hex)
    {
        byte[] fields = Convert.FromHexString(hex);

        Assert.Throws<NotSupportedException>(() => Iso7816PublicKeyDecoder.DecodeDataObjects(fields, KeyType.Aes128));
    }

    // The caller expects RSA 2048, so the modulus must be 256 bytes.
    [Theory]
    [InlineData(0, 0)]      // empty modulus
    [InlineData(1, 256)]    // 2048-bit modulus with a leading zero byte
    [InlineData(0, 128)]    // 1024-bit modulus
    [InlineData(128, 128)]  // 1024-bit modulus padded to 256 bytes with leading zero bytes
    public void DecodeDataObjects_ModulusIsNotOfTheExpectedSize_ThrowsCryptographicException(int leadingZeroBytes, int modulusBytes)
    {
        byte[] modulus = [.. new byte[leadingZeroBytes], .. Enumerable.Repeat((byte)0xC5, modulusBytes)];
        byte[] fields = [.. Field(0x81, modulus), .. Field(0x82, [0x01, 0x00, 0x01])];

        Assert.Throws<CryptographicException>(() => Iso7816PublicKeyDecoder.DecodeDataObjects(fields, KeyType.Rsa2048));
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
    public void DecodeDataObjects_RsaExponentIsNotAnOddIntegerAboveOne_ThrowsCryptographicException(string exponentHex)
    {
        byte[] fields = [.. Field(0x81, [.. Enumerable.Repeat((byte)0xC5, 256)]), .. Field(0x82, Convert.FromHexString(exponentHex))];

        Assert.Throws<CryptographicException>(() => Iso7816PublicKeyDecoder.DecodeDataObjects(fields, KeyType.Rsa2048));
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
    public void DecodeTemplate_MalformedTemplate_ThrowsCryptographicExceptionWithTlvError(string hex)
    {
        byte[] data = Convert.FromHexString(hex.Replace("X", Ed25519Point()));

        var exception = Assert.Throws<CryptographicException>(
            () => Iso7816PublicKeyDecoder.DecodeTemplate(data, KeyType.Ed25519));
        Assert.IsType<FormatException>(exception.InnerException);
    }

    [Theory]
    [InlineData(KeyType.P256, "")]               // point missing
    [InlineData(KeyType.P256, "8641P86")]        // truncated element after the point
    [InlineData(KeyType.Rsa2048, "8101AA")]      // exponent missing
    public void DecodeDataObjects_MalformedTlv_ThrowsCryptographicExceptionWithTlvError(KeyType keyType, string hex)
    {
        byte[] fields = Convert.FromHexString(hex.Replace("P", P256Point()));

        var exception = Assert.Throws<CryptographicException>(
            () => Iso7816PublicKeyDecoder.DecodeDataObjects(fields, keyType));
        Assert.IsType<FormatException>(exception.InnerException);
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