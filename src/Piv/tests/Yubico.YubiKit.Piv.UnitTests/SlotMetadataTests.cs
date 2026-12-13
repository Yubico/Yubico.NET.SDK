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
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Piv.Keys;
using Yubico.YubiKit.Tests.Shared;

namespace Yubico.YubiKit.Piv.UnitTests;

public class KeyClassificationTests
{
    [Theory]
    [InlineData(KeyType.Rsa1024, true)]
    [InlineData(KeyType.Rsa2048, true)]
    [InlineData(KeyType.Rsa3072, true)]
    [InlineData(KeyType.Rsa4096, true)]
    [InlineData(KeyType.P256, false)]
    [InlineData(KeyType.P384, false)]
    [InlineData(KeyType.Ed25519, false)]
    [InlineData(KeyType.X25519, false)]
    public void IsRsa_ReturnsCorrectValue(KeyType keyType, bool expected)
    {
        Assert.Equal(expected, keyType.IsRsa());
    }

    [Theory]
    [InlineData(KeyType.Rsa1024, false)]
    [InlineData(KeyType.Rsa2048, false)]
    [InlineData(KeyType.Rsa3072, false)]
    [InlineData(KeyType.Rsa4096, false)]
    [InlineData(KeyType.P256, true)]
    [InlineData(KeyType.P384, true)]
    [InlineData(KeyType.Ed25519, true)]
    [InlineData(KeyType.X25519, true)]
    public void IsEcc_ReturnsCorrectValue(KeyType keyType, bool expected)
    {
        Assert.Equal(expected, keyType.IsEllipticCurve());
    }
}

public class SlotMetadataTests
{
    // The P-256 generator point and the RFC 8032 test 1 Ed25519 key. OpenPgpSessionWireTests decodes the same
    // fields through GetPublicKeyAsync and expects the same SubjectPublicKeyInfo.
    private static string P256Point => Convert.ToHexString(EcCurveTestVectors.P256Generator);
    private const string P256SpkiPrefix = "3059301306072A8648CE3D020106082A8648CE3D030107034200";
    private const string Ed25519SpkiPrefix = "302A300506032B6570032100";
    private const string X25519SpkiPrefix = "302A300506032B656E032100";

    public static TheoryData<KeyType, string, string> FixedKeys => new()
    {
        { KeyType.P256, "8641" + P256Point, P256SpkiPrefix + P256Point },
        {
            KeyType.Ed25519, "8620" + Convert.ToHexString(Curve25519TestVectors.Ed25519Test1PublicKey),
            Ed25519SpkiPrefix + Convert.ToHexString(Curve25519TestVectors.Ed25519Test1PublicKey)
        },
        {
            KeyType.X25519, "8620" + Convert.ToHexString(Curve25519TestVectors.X25519AlicePublicKey),
            X25519SpkiPrefix + Convert.ToHexString(Curve25519TestVectors.X25519AlicePublicKey)
        },
    };

    [Theory]
    [MemberData(nameof(FixedKeys))]
    public void GetPublicKey_ReturnsTheSlotKey(KeyType keyType, string fieldsHex, string expectedSpkiHex)
    {
        IPublicKey publicKey = Metadata(keyType, Convert.FromHexString(fieldsHex)).GetPublicKey();

        Assert.Equal(keyType, publicKey.KeyType);
        Assert.Equal(expectedSpkiHex, Convert.ToHexString(publicKey.ExportSubjectPublicKeyInfo()));
    }

    [Fact]
    public void GetPublicKey_RsaFieldsWithLongLengths_ReturnsModulusAndExponent()
    {
        using var source = System.Security.Cryptography.RSA.Create(2048);
        var parameters = source.ExportParameters(false);
        byte[] publicKey = [0x81, 0x82, 0x01, 0x00, .. parameters.Modulus!, 0x82, 0x03, .. parameters.Exponent!];

        var rsaKey = Assert.IsType<RSAPublicKey>(Metadata(KeyType.Rsa2048, publicKey).GetPublicKey());

        Assert.Equal(parameters.Modulus, rsaKey.Parameters.Modulus);
        Assert.Equal(parameters.Exponent, rsaKey.Parameters.Exponent);
    }

    [Theory]
    [MemberData(nameof(FixedKeys))]
    public async Task GetPublicKey_MatchesTheKeyGenerationReturnsForTheSameFields(
        KeyType keyType, string fieldsHex, string expectedSpkiHex)
    {
        byte[] fields = Convert.FromHexString(fieldsHex);
        var backend = new ScriptedBackend([0x7F, 0x49, (byte)fields.Length, .. fields, 0x90, 0x00]);

        IPublicKey generated = await KeyProtocol.GenerateKeyAsync(
            backend, Slot.Authentication, keyType, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(expectedSpkiHex, Convert.ToHexString(generated.ExportSubjectPublicKeyInfo()));
        Assert.Equal(generated.ExportSubjectPublicKeyInfo(), Metadata(keyType, fields).GetPublicKey().ExportSubjectPublicKeyInfo());
    }

    [Theory]
    [InlineData(KeyType.P256, "")]            // point missing
    [InlineData(KeyType.P256, "864104")]      // point shorter than its length
    [InlineData(KeyType.P256, "86")]          // length missing
    [InlineData(KeyType.Rsa2048, "8101AA")]   // exponent missing
    public void GetPublicKey_MalformedPublicKey_ThrowsBadResponseException(KeyType keyType, string hex)
    {
        var metadata = Metadata(keyType, Convert.FromHexString(hex));

        var exception = Assert.Throws<BadResponseException>(() => metadata.GetPublicKey());
        var decodingError = Assert.IsType<CryptographicException>(exception.InnerException);
        Assert.IsType<FormatException>(decodingError.InnerException);
    }

    private static SlotMetadata Metadata(KeyType keyType, byte[] publicKey) => new(
        KeyType: keyType,
        PinPolicy: PinPolicy.Default,
        TouchPolicy: TouchPolicy.Default,
        IsGenerated: true,
        RawPublicKey: publicKey);
}