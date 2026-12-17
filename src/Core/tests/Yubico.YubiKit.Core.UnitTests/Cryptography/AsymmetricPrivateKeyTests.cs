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
/// Tests for <see cref="AsymmetricPrivateKey.CreateFromPkcs8"/> and for disposing keys through <see cref="IPrivateKey"/>.
/// </summary>
/// <remarks>
/// EC and RSA inputs come from the .NET runtime, so the expected values do not depend on the SDK encoder.
/// The runtime has no Ed25519 or X25519 key API, so those inputs use published RFC 8032 and RFC 7748 values.
/// </remarks>
public class AsymmetricPrivateKeyTests
{
    [Theory]
    [InlineData(Oids.P256, KeyType.P256)]
    [InlineData(Oids.P384, KeyType.P384)]
    [InlineData(Oids.P521, KeyType.P521)]
    public void CreateFromPkcs8_EcKey_ReturnsECPrivateKeyWithSameParameters(string curveOid, KeyType expectedKeyType)
    {
        using var ecdsa = ECDsa.Create(EcTestSupport.NamedCurve(curveOid));
        var pkcs8 = ecdsa.ExportPkcs8PrivateKey();
        var expected = ecdsa.ExportParameters(includePrivateParameters: true);

        try
        {
            using var key = AsymmetricPrivateKey.CreateFromPkcs8(pkcs8);

            var ecKey = Assert.IsType<ECPrivateKey>(key);
            Assert.Equal(expectedKeyType, key.KeyType);
            Assert.Equal(expected.D, ecKey.Parameters.D);
            Assert.Equal(expected.Q.X, ecKey.Parameters.Q.X);
            Assert.Equal(expected.Q.Y, ecKey.Parameters.Q.Y);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(expected.D);
            CryptographicOperations.ZeroMemory(pkcs8);
        }
    }

    [Fact]
    public void CreateFromPkcs8_RsaKey_ReturnsRSAPrivateKeyWithSameParameters()
    {
        using var rsa = RSA.Create(2048);
        var pkcs8 = rsa.ExportPkcs8PrivateKey();
        var expected = rsa.ExportParameters(includePrivateParameters: true);

        try
        {
            using var key = AsymmetricPrivateKey.CreateFromPkcs8(pkcs8);

            var rsaKey = Assert.IsType<RSAPrivateKey>(key);
            Assert.Equal(KeyType.Rsa2048, key.KeyType);
            Assert.Equal(expected.Modulus, rsaKey.Parameters.Modulus);
            Assert.Equal(expected.Exponent, rsaKey.Parameters.Exponent);
            Assert.Equal(expected.D, rsaKey.Parameters.D);
            Assert.Equal(expected.P, rsaKey.Parameters.P);
            Assert.Equal(expected.Q, rsaKey.Parameters.Q);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(expected.D);
            CryptographicOperations.ZeroMemory(expected.P);
            CryptographicOperations.ZeroMemory(expected.Q);
            CryptographicOperations.ZeroMemory(expected.DP);
            CryptographicOperations.ZeroMemory(expected.DQ);
            CryptographicOperations.ZeroMemory(expected.InverseQ);
            CryptographicOperations.ZeroMemory(pkcs8);
        }
    }

    [Fact]
    public void CreateFromPkcs8_Ed25519Key_ReturnsCurve25519PrivateKeyWithSameSeed()
    {
        var seed = Curve25519TestVectors.Ed25519Test1Seed;
        var pkcs8 = EncodeCurve25519Pkcs8(seed, KeyType.Ed25519);

        try
        {
            using var key = AsymmetricPrivateKey.CreateFromPkcs8(pkcs8);

            var curveKey = Assert.IsType<Curve25519PrivateKey>(key);
            Assert.Equal(KeyType.Ed25519, key.KeyType);
            Assert.Equal(seed, curveKey.PrivateKey.ToArray());
        }
        finally
        {
            CryptographicOperations.ZeroMemory(seed);
            CryptographicOperations.ZeroMemory(pkcs8);
        }
    }

    [Fact]
    public void CreateFromPkcs8_X25519Key_ReturnsCurve25519PrivateKeyWithSameScalar()
    {
        var scalar = Curve25519TestVectors.X25519AlicePrivateKey;
        var pkcs8 = EncodeCurve25519Pkcs8(scalar, KeyType.X25519);

        try
        {
            using var key = AsymmetricPrivateKey.CreateFromPkcs8(pkcs8);

            var curveKey = Assert.IsType<Curve25519PrivateKey>(key);
            Assert.Equal(KeyType.X25519, key.KeyType);
            Assert.Equal(scalar, curveKey.PrivateKey.ToArray());
        }
        finally
        {
            CryptographicOperations.ZeroMemory(scalar);
            CryptographicOperations.ZeroMemory(pkcs8);
        }
    }

    [Fact]
    public void CreateFromPkcs8_UnsupportedAlgorithmOid_ThrowsNotSupportedException()
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        writer.PushSequence();
        writer.WriteInteger(0);
        writer.PushSequence();
        writer.WriteObjectIdentifier("1.2.840.10040.4.1"); // DSA
        writer.PopSequence();
        writer.WriteOctetString([0x02, 0x01, 0x01]);
        writer.PopSequence();

        Assert.Throws<NotSupportedException>(() => AsymmetricPrivateKey.CreateFromPkcs8(writer.Encode()));
    }

    [Fact]
    public void Dispose_ThroughIPrivateKeyUsingStatement_ClearsPrivateValue()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pkcs8 = ecdsa.ExportPkcs8PrivateKey();
        byte[] keyOwnedD;

        try
        {
            using (IPrivateKey key = ECPrivateKey.CreateFromPkcs8(pkcs8))
            {
                keyOwnedD = Assert.IsType<byte[]>(Assert.IsType<ECPrivateKey>(key).Parameters.D);
                Assert.Contains(keyOwnedD, value => value != 0);
            }

            Assert.All(keyOwnedD, value => Assert.Equal(0, value));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pkcs8);
        }
    }

    [Fact]
    public void Dispose_EcKey_ParametersAndExportThrowObjectDisposedException()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = ECPrivateKey.CreateFromECDsa(ecdsa);
        var keyOwnedD = Assert.IsType<byte[]>(key.Parameters.D);

        key.Dispose();

        Assert.All(keyOwnedD, value => Assert.Equal(0, value));
        Assert.Throws<ObjectDisposedException>(() => _ = key.Parameters);
        Assert.Throws<ObjectDisposedException>(() => key.ExportPkcs8PrivateKey());
    }

    [Fact]
    public void Dispose_RsaKey_ParametersAndExportThrowObjectDisposedException()
    {
        using var rsa = RSA.Create(2048);
        var key = RSAPrivateKey.CreateFromRSA(rsa);
        var keyOwnedD = Assert.IsType<byte[]>(key.Parameters.D);

        key.Dispose();

        Assert.All(keyOwnedD, value => Assert.Equal(0, value));
        Assert.Throws<ObjectDisposedException>(() => _ = key.Parameters);
        Assert.Throws<ObjectDisposedException>(() => key.ExportPkcs8PrivateKey());
    }

    private static byte[] EncodeCurve25519Pkcs8(byte[] privateValue, KeyType keyType)
    {
        using var source = Curve25519PrivateKey.CreateFromValue(privateValue, keyType);
        return source.ExportPkcs8PrivateKey();
    }
}