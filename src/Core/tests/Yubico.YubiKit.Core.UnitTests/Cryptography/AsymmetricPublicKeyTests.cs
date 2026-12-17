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

using System.Formats.Asn1;
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Tests.Shared;

namespace Yubico.YubiKit.Core.UnitTests.Cryptography;

/// <summary>
/// Tests for <see cref="AsymmetricPublicKey.CreateFromSubjectPublicKeyInfo"/> and for the curve check that
/// <see cref="ECPublicKey"/> applies to its parameters.
/// </summary>
/// <remarks>
/// EC and RSA inputs come from the .NET runtime, so the expected values do not depend on the SDK encoder.
/// The runtime has no Ed25519 or X25519 key API, so those inputs use published RFC 8032 and RFC 7748 values.
/// </remarks>
public class AsymmetricPublicKeyTests
{
    [Theory]
    [InlineData(Oids.P256, KeyType.P256)]
    [InlineData(Oids.P384, KeyType.P384)]
    [InlineData(Oids.P521, KeyType.P521)]
    public void CreateFromSubjectPublicKeyInfo_EcKey_ReturnsECPublicKeyWithSamePoint(
        string curveOid,
        KeyType expectedKeyType)
    {
        using var ecdsa = ECDsa.Create(EcTestSupport.NamedCurve(curveOid));
        var spki = ecdsa.ExportSubjectPublicKeyInfo();
        var expected = ecdsa.ExportParameters(includePrivateParameters: false);

        var key = AsymmetricPublicKey.CreateFromSubjectPublicKeyInfo(spki);

        var ecKey = Assert.IsType<ECPublicKey>(key);
        Assert.Equal(expectedKeyType, key.KeyType);
        Assert.Equal(expected.Q.X, ecKey.Parameters.Q.X);
        Assert.Equal(expected.Q.Y, ecKey.Parameters.Q.Y);
        Assert.Equal(spki, key.ExportSubjectPublicKeyInfo());
    }

    [Fact]
    public void CreateFromSubjectPublicKeyInfo_RsaKey_ReturnsRSAPublicKeyWithSameParameters()
    {
        using var rsa = RSA.Create(2048);
        var spki = rsa.ExportSubjectPublicKeyInfo();
        var expected = rsa.ExportParameters(includePrivateParameters: false);

        var key = AsymmetricPublicKey.CreateFromSubjectPublicKeyInfo(spki);

        var rsaKey = Assert.IsType<RSAPublicKey>(key);
        Assert.Equal(KeyType.Rsa2048, key.KeyType);
        Assert.Equal(expected.Modulus, rsaKey.Parameters.Modulus);
        Assert.Equal(expected.Exponent, rsaKey.Parameters.Exponent);
        Assert.Equal(spki, key.ExportSubjectPublicKeyInfo());
    }

    [Fact]
    public void CreateFromSubjectPublicKeyInfo_Ed25519Key_ReturnsCurve25519PublicKeyWithSameValue()
    {
        var publicValue = Curve25519TestVectors.Ed25519Test1PublicKey;
        var spki = Curve25519PublicKey.CreateFromValue(publicValue, KeyType.Ed25519).ExportSubjectPublicKeyInfo();

        var key = AsymmetricPublicKey.CreateFromSubjectPublicKeyInfo(spki);

        var curveKey = Assert.IsType<Curve25519PublicKey>(key);
        Assert.Equal(KeyType.Ed25519, key.KeyType);
        Assert.Equal(publicValue, curveKey.PublicPoint.ToArray());
    }

    [Fact]
    public void CreateFromSubjectPublicKeyInfo_X25519Key_ReturnsCurve25519PublicKeyWithSameValue()
    {
        var publicValue = Curve25519TestVectors.X25519AlicePublicKey;
        var spki = Curve25519PublicKey.CreateFromValue(publicValue, KeyType.X25519).ExportSubjectPublicKeyInfo();

        var key = AsymmetricPublicKey.CreateFromSubjectPublicKeyInfo(spki);

        var curveKey = Assert.IsType<Curve25519PublicKey>(key);
        Assert.Equal(KeyType.X25519, key.KeyType);
        Assert.Equal(publicValue, curveKey.PublicPoint.ToArray());
    }

    [Fact]
    public void CreateFromSubjectPublicKeyInfo_UnsupportedAlgorithmOid_ThrowsNotSupportedException()
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        writer.PushSequence();
        writer.PushSequence();
        writer.WriteObjectIdentifier("1.2.840.10040.4.1"); // DSA
        writer.PopSequence();
        writer.WriteBitString([0x02, 0x01, 0x01]);
        writer.PopSequence();

        Assert.Throws<NotSupportedException>(() => AsymmetricPublicKey.CreateFromSubjectPublicKeyInfo(writer.Encode()));
    }

    [Fact]
    public void CreateFromSubjectPublicKeyInfo_EcKeyWithTrailingByte_ThrowsLikeECPublicKey()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        byte[] spki = [.. ecdsa.ExportSubjectPublicKeyInfo(), 0x00];

        Assert.Throws<AsnContentException>(() => AsymmetricPublicKey.CreateFromSubjectPublicKeyInfo(spki));
        Assert.ThrowsAny<CryptographicException>(() => ECPublicKey.CreateFromSubjectPublicKeyInfo(spki));
    }

    [Fact]
    public void CreateFromSubjectPublicKeyInfo_EcKeyWithExtraElementInSequence_ThrowsLikeECPublicKey()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var reader = new AsnReader(ecdsa.ExportSubjectPublicKeyInfo(), AsnEncodingRules.DER).ReadSequence();
        var writer = new AsnWriter(AsnEncodingRules.DER);
        writer.PushSequence();
        writer.WriteEncodedValue(reader.ReadEncodedValue().Span); // AlgorithmIdentifier
        writer.WriteEncodedValue(reader.ReadEncodedValue().Span); // subjectPublicKey
        writer.WriteNull();
        writer.PopSequence();
        var spki = writer.Encode();

        Assert.Throws<AsnContentException>(() => AsymmetricPublicKey.CreateFromSubjectPublicKeyInfo(spki));
        Assert.ThrowsAny<CryptographicException>(() => ECPublicKey.CreateFromSubjectPublicKeyInfo(spki));
    }

    [Fact]
    public void CreateFromSubjectPublicKeyInfo_RsaKeyWithTrailingByteInsideBitString_ThrowsAsnContentException()
    {
        using var rsa = RSA.Create(2048);
        var writer = new AsnWriter(AsnEncodingRules.DER);
        writer.PushSequence();
        writer.PushSequence();
        writer.WriteObjectIdentifier(Oids.Rsa);
        writer.WriteNull();
        writer.PopSequence();
        writer.WriteBitString([.. rsa.ExportRSAPublicKey(), 0x00]);
        writer.PopSequence();

        Assert.Throws<AsnContentException>(() => AsymmetricPublicKey.CreateFromSubjectPublicKeyInfo(writer.Encode()));
    }

    [Theory]
    [InlineData(Oids.Ed25519, KeyType.Ed25519, 31)]
    [InlineData(Oids.X25519, KeyType.X25519, 33)]
    public void CreateFromSubjectPublicKeyInfo_Curve25519ValueWrongLength_ThrowsCryptographicException(
        string algorithmOid,
        KeyType keyType,
        int length)
    {
        var publicValue = new byte[length];
        var writer = new AsnWriter(AsnEncodingRules.DER);
        writer.PushSequence();
        writer.PushSequence();
        writer.WriteObjectIdentifier(algorithmOid);
        writer.PopSequence();
        writer.WriteBitString(publicValue);
        writer.PopSequence();
        var spki = writer.Encode();

        var exception = Assert.Throws<CryptographicException>(() => AsymmetricPublicKey.CreateFromSubjectPublicKeyInfo(spki));
        Assert.IsType<ArgumentException>(exception.InnerException);
        Assert.Throws<CryptographicException>(() => Curve25519PublicKey.CreateFromSubjectPublicKeyInfo(spki));

        // The same value supplied directly is a caller argument error.
        Assert.Throws<ArgumentException>(() => Curve25519PublicKey.CreateFromValue(publicValue, keyType));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RSAPublicKey_CreateFromParameters_MissingModulusOrExponent_ThrowsArgumentExceptionAtConstruction(
        bool omitModulus)
    {
        using var rsa = RSA.Create(2048);
        var complete = rsa.ExportParameters(includePrivateParameters: false);
        var incomplete = omitModulus ? complete with { Modulus = null } : complete with { Exponent = null };

        var exception = Assert.Throws<ArgumentException>(() => RSAPublicKey.CreateFromParameters(incomplete));

        Assert.Equal("parameters", exception.ParamName);
    }

    [Fact]
    public void ECPublicKey_CreateFromParameters_ExplicitCurve_ThrowsNotSupportedException()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        ECParameters explicitParameters;
        try
        {
            explicitParameters = ecdsa.ExportExplicitParameters(includePrivateParameters: false);
        }
        catch (PlatformNotSupportedException)
        {
            Assert.Skip("Host provider does not export explicit EC curve parameters.");
            throw;
        }

        Assert.Throws<NotSupportedException>(() => ECPublicKey.CreateFromParameters(explicitParameters));
    }
}