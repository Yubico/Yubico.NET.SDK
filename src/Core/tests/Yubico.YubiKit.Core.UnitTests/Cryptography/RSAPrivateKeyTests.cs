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

namespace Yubico.YubiKit.Core.UnitTests.Cryptography;

public class RSAPrivateKeyTests
{
    [Fact]
    [Trait("Audit", "YESDK-1670")]
    public void CreateFromParameters_ShortDp_UsesModulusSizeAndNormalizesForSigning()
    {
        var parameters = KnownPrivateKeyVectors.Rsa2048ShortDp();
        try
        {
            byte[] originalDp = Assert.IsType<byte[]>(parameters.DP);
            Assert.Equal(127, originalDp.Length);

            using var key = RSAPrivateKey.CreateFromParameters(parameters);

            Assert.Same(CryptographicDefinitions.Keys.Rsa2048, key.KeyInfo);
            Assert.Equal(128, Assert.IsType<byte[]>(key.Parameters.DP).Length);

            using var signer = RSA.Create(key.Parameters);
            using var verifier = RSA.Create(new RSAParameters { Modulus = parameters.Modulus, Exponent = parameters.Exponent });
            byte[] digest = SHA256.HashData("YESDK-1670"u8);
            byte[] signature = signer.SignHash(digest, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            Assert.True(verifier.VerifyHash(digest, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        }
        finally
        {
            ClearPrivateParameters(parameters);
        }
    }

    [Theory]
    [Trait("Audit", "YESDK-1670")]
    [InlineData(1)] // A DER-style sign byte must not turn 2048 into an unsupported 2064.
    [InlineData(64)] // 192-byte DP previously mislabeled this 2048-bit key as RSA-3072.
    public void CreateFromParameters_ZeroPaddedDp_UsesModulusSize(int paddingLength)
    {
        var original = KnownPrivateKeyVectors.Rfc7517Rsa2048();
        var parameters = original with { DP = PadWithZeroes(Assert.IsType<byte[]>(original.DP), paddingLength) };
        try
        {
            using var key = RSAPrivateKey.CreateFromParameters(parameters);

            Assert.Same(CryptographicDefinitions.Keys.Rsa2048, key.KeyInfo);
            Assert.Equal(KeyType.Rsa2048, key.KeyType);
            Assert.Equal(2048, key.KeyInfo.KeySizeBits);
            Assert.Equal(256, key.KeyInfo.KeySizeBytes);
        }
        finally
        {
            ClearPrivateParameters(original);
            ClearPrivateParameters(parameters);
        }
    }

    [Theory]
    [Trait("Audit", "YESDK-1670")]
    [InlineData(1)] // A DER sign byte must not change size admission to 2056 bits.
    [InlineData(128)] // Zero padding must not select the next supported modulus storage width.
    public void CreateFromParameters_ZeroPaddedModulus_UsesValueWidth(int paddingLength)
    {
        var original = KnownPrivateKeyVectors.Rsa2048ShortDp();
        var parameters = original with { Modulus = PadWithZeroes(Assert.IsType<byte[]>(original.Modulus), paddingLength) };
        try
        {
            using var key = RSAPrivateKey.CreateFromParameters(parameters);

            Assert.Same(CryptographicDefinitions.Keys.Rsa2048, key.KeyInfo);
            Assert.Equal(parameters.Modulus, key.Parameters.Modulus); // Sizing does not rewrite caller storage.
        }
        finally
        {
            ClearPrivateParameters(parameters);
        }
    }

    [Fact]
    [Trait("Audit", "YESDK-1670")]
    public void CreateFromPkcs8_ShortDpAndModulusSignByte_DecoderNormalizesBeforeConstruction()
    {
        var parameters = KnownPrivateKeyVectors.Rsa2048ShortDp();
        RSAParameters normalized = default;
        RSAParameters decoded = default;
        byte[]? pkcs8 = null;
        try
        {
            normalized = parameters.NormalizeParameters();
            using var oracle = RSA.Create(normalized);
            pkcs8 = oracle.ExportPkcs8PrivateKey();
            var privateKeyInfo = new AsnReader(pkcs8, AsnEncodingRules.DER).ReadSequence();
            _ = privateKeyInfo.ReadInteger();
            _ = privateKeyInfo.ReadSequence();
            Assert.True(privateKeyInfo.TryReadPrimitiveOctetString(out var rsaEncoding));
            var rsaSequence = new AsnReader(rsaEncoding, AsnEncodingRules.DER).ReadSequence();
            _ = rsaSequence.ReadInteger();
            var encodedModulus = rsaSequence.ReadIntegerBytes();
            Assert.Equal(257, encodedModulus.Length);
            Assert.Equal(0, encodedModulus.Span[0]);
            for (int i = 0; i < 4; i++) // e, d, p, q
            {
                _ = rsaSequence.ReadIntegerBytes();
            }
            Assert.Equal(127, rsaSequence.ReadIntegerBytes().Length); // Minimal DER DP.

            decoded = AsnPrivateKeyDecoder.CreateRSAParameters(pkcs8);
            Assert.Equal(256, Assert.IsType<byte[]>(decoded.Modulus).Length);
            Assert.Equal(128, Assert.IsType<byte[]>(decoded.DP).Length);

            using var key = RSAPrivateKey.CreateFromPkcs8(pkcs8);
            Assert.Same(CryptographicDefinitions.Keys.Rsa2048, key.KeyInfo);
        }
        finally
        {
            ClearPrivateParameters(parameters);
            ClearPrivateParameters(normalized);
            ClearPrivateParameters(decoded);
            CryptographicOperations.ZeroMemory(pkcs8);
        }
    }

    private static byte[] PadWithZeroes(byte[] value, int paddingLength)
    {
        var padded = new byte[value.Length + paddingLength];
        value.CopyTo(padded, paddingLength);
        return padded;
    }

    private static void ClearPrivateParameters(RSAParameters parameters)
    {
        CryptographicOperations.ZeroMemory(parameters.D);
        CryptographicOperations.ZeroMemory(parameters.P);
        CryptographicOperations.ZeroMemory(parameters.Q);
        CryptographicOperations.ZeroMemory(parameters.DP);
        CryptographicOperations.ZeroMemory(parameters.DQ);
        CryptographicOperations.ZeroMemory(parameters.InverseQ);
    }
}