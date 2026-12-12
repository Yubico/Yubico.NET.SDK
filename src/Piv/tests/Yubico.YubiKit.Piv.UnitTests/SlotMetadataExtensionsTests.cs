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

using Yubico.YubiKit.Core.Cryptography;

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

public class SlotMetadataExtensionsTests
{
    [Fact]
    public void GetRsaPublicKey_WithEccAlgorithm_ThrowsInvalidOperationException()
    {
        // Arrange: Create metadata with ECC algorithm
        var metadata = new SlotMetadata(
            KeyType: KeyType.P256,
            PinPolicy: PinPolicy.Default,
            TouchPolicy: TouchPolicy.Default,
            IsGenerated: true,
            PublicKey: ReadOnlyMemory<byte>.Empty);

        // Act & Assert
        var exception = Assert.Throws<InvalidOperationException>(() => metadata.GetRsaPublicKey());
        Assert.Contains("RSA", exception.Message);
        Assert.Contains("0x11", exception.Message);
    }

    [Fact]
    public void GetECDsaPublicKey_WithRsaAlgorithm_ThrowsInvalidOperationException()
    {
        // Arrange: Create metadata with RSA algorithm
        var metadata = new SlotMetadata(
            KeyType: KeyType.Rsa2048,
            PinPolicy: PinPolicy.Default,
            TouchPolicy: TouchPolicy.Default,
            IsGenerated: true,
            PublicKey: ReadOnlyMemory<byte>.Empty);

        // Act & Assert
        var exception = Assert.Throws<InvalidOperationException>(() => metadata.GetECDsaPublicKey());
        Assert.Contains("ECC", exception.Message);
        Assert.Contains("0x07", exception.Message);
    }

    [Theory]
    [InlineData(KeyType.Ed25519)]
    [InlineData(KeyType.X25519)]
    public void GetECDsaPublicKey_WithCurve25519Algorithm_ThrowsInvalidOperationException(KeyType keyType)
    {
        // Arrange: Create metadata with Curve25519 algorithm
        var metadata = new SlotMetadata(
            KeyType: keyType,
            PinPolicy: PinPolicy.Default,
            TouchPolicy: TouchPolicy.Default,
            IsGenerated: true,
            PublicKey: ReadOnlyMemory<byte>.Empty);

        // Act & Assert
        var exception = Assert.Throws<InvalidOperationException>(() => metadata.GetECDsaPublicKey());
        Assert.Contains("Curve25519", exception.Message);
        Assert.Contains(keyType.ToString(), exception.Message);
    }

    [Fact]
    public void GetRsaPublicKey_ReadsModulusAndExponentWithLongLengths()
    {
        using var source = System.Security.Cryptography.RSA.Create(2048);
        var parameters = source.ExportParameters(false);
        byte[] publicKey = [0x81, 0x82, 0x01, 0x00, .. parameters.Modulus!, 0x82, 0x03, .. parameters.Exponent!];

        using var rsa = Metadata(KeyType.Rsa2048, publicKey).GetRsaPublicKey();

        var actual = rsa.ExportParameters(false);
        Assert.Equal(parameters.Modulus, actual.Modulus);
        Assert.Equal(parameters.Exponent, actual.Exponent);
    }

    [Fact]
    public void GetRsaPublicKey_RepeatedTag_UsesLastOne()
    {
        using var source = System.Security.Cryptography.RSA.Create(1024);
        var parameters = source.ExportParameters(false);
        byte[] publicKey = [0x81, 0x01, 0xAA, 0x82, 0x03, .. parameters.Exponent!, 0x81, 0x81, 0x80, .. parameters.Modulus!];

        using var rsa = Metadata(KeyType.Rsa1024, publicKey).GetRsaPublicKey();

        Assert.Equal(parameters.Modulus, rsa.ExportParameters(false).Modulus);
    }

    [Theory]
    [InlineData("820301000 1")]        // modulus missing
    [InlineData("8101AA")]             // exponent missing
    public void GetRsaPublicKey_MissingField_ThrowsInvalidOperationException(string hex)
    {
        var metadata = Metadata(KeyType.Rsa2048, Convert.FromHexString(hex.Replace(" ", "")));

        Assert.Throws<InvalidOperationException>(() => metadata.GetRsaPublicKey());
    }

    [Theory]
    [InlineData("81820100AA")]         // modulus shorter than its length
    [InlineData("8101AA82")]           // exponent length missing
    public void GetRsaPublicKey_MalformedPublicKey_ThrowsBadResponseException(string hex)
    {
        var metadata = Metadata(KeyType.Rsa2048, Convert.FromHexString(hex));

        Assert.Throws<Yubico.YubiKit.Core.BadResponseException>(() => metadata.GetRsaPublicKey());
    }

    [Theory]
    [InlineData(true, "")]
    [InlineData(false, "")]
    [InlineData(true, "8700")] // bytes after the point element are ignored
    public void GetECDsaPublicKey_ReadsPointWithOrWithoutPointTag(bool isWrapped, string trailer)
    {
        using var source = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        var q = source.ExportParameters(false).Q;
        byte[] point = [0x04, .. q.X!, .. q.Y!];
        byte[] publicKey = isWrapped ? [0x86, 0x41, .. point, .. Convert.FromHexString(trailer)] : point;

        using var ecdsa = Metadata(KeyType.P256, publicKey).GetECDsaPublicKey();

        var actual = ecdsa.ExportParameters(false).Q;
        Assert.Equal(q.X, actual.X);
        Assert.Equal(q.Y, actual.Y);
    }

    [Theory]
    [InlineData("864104")]   // point shorter than its length
    [InlineData("86")]       // length missing
    public void GetECDsaPublicKey_MalformedPointTag_ThrowsBadResponseException(string hex)
    {
        var metadata = Metadata(KeyType.P256, Convert.FromHexString(hex));

        Assert.Throws<Yubico.YubiKit.Core.BadResponseException>(() => metadata.GetECDsaPublicKey());
    }

    private static SlotMetadata Metadata(KeyType keyType, byte[] publicKey) => new(
        KeyType: keyType,
        PinPolicy: PinPolicy.Default,
        TouchPolicy: TouchPolicy.Default,
        IsGenerated: true,
        PublicKey: publicKey);
}