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
using Yubico.YubiKit.Ctap2.Cose;
using Yubico.YubiKit.Ctap2.Extensions;

namespace Yubico.YubiKit.Ctap2.UnitTests.Extensions;

/// <summary>
/// Unit tests for the ExtensionBuilder class.
/// </summary>
public class ExtensionBuilderTests
{
    [Fact]
    [System.Diagnostics.CodeAnalysis.Experimental("YKEXP001")]
    public void Build_WithPreviewSignRegistration_EncodesExactExtensionMap()
    {
        // ES256 and RS256, with the default signing-key policy requiring user presence.
        var result = new ExtensionBuilder().WithPreviewSign(new PreviewSignRegistrationInput([CoseAlgorithm.Es256, CoseAlgorithm.Rs256])).Build();

        Assert.NotNull(result);
        // {"previewSign": {3: [-7, -257], 4: 1}}
        Assert.Equal(Convert.FromHexString("A16B707265766965775369676EA20382263901000401"), result.Value.ToArray());
    }

    [Theory]
    [InlineData(false, "A16B707265766965775369676EA20240064102")] // {"previewSign": {2: h'', 6: h'02'}}
    [InlineData(true, "A16B707265766965775369676EA302400641020744A1033828")] // Same fields plus 7: h'A1033828'.
    [System.Diagnostics.CodeAnalysis.Experimental("YKEXP001")]
    public void Build_WithPreviewSignSigningParams_EncodesExactExtensionMap(bool includeArgs, string expected)
    {
        // The synthetic args map {3: -41} is wrapped unchanged as a byte string.
        var signingParams = includeArgs
            ? new PreviewSignSigningParams(default, new byte[] { 2 }, Convert.FromHexString("A1033828"))
            : new PreviewSignSigningParams(default, new byte[] { 2 });
        var result = new ExtensionBuilder().WithPreviewSign(signingParams).Build();

        Assert.NotNull(result);
        Assert.Equal(Convert.FromHexString(expected), result.Value.ToArray());
    }

    [Fact]
    public void Build_WithNoExtensions_ReturnsNull()
    {
        // Arrange
        var builder = new ExtensionBuilder();

        // Act
        var result = builder.Build();

        // Assert
        Assert.Null(result);
    }

    [Fact]
    public void Build_WithCredProtect_EncodesCorrectly()
    {
        // Arrange
        var builder = new ExtensionBuilder()
            .WithCredProtect(CredProtectPolicy.UserVerificationRequired);

        // Act
        var result = builder.Build();

        // Assert
        Assert.NotNull(result);
        var reader = new CborReader(result.Value, CborConformanceMode.Lax);
        var count = reader.ReadStartMap();
        Assert.Equal(1, count);
        Assert.Equal("credProtect", reader.ReadTextString());
        Assert.Equal(3, reader.ReadInt32());
    }

    [Fact]
    public void Build_WithCredBlob_EncodesCorrectly()
    {
        // Arrange
        var blob = new byte[] { 1, 2, 3, 4, 5 };
        var builder = new ExtensionBuilder()
            .WithCredBlob(blob);

        // Act
        var result = builder.Build();

        // Assert
        Assert.NotNull(result);
        var reader = new CborReader(result.Value, CborConformanceMode.Lax);
        reader.ReadStartMap();
        Assert.Equal("credBlob", reader.ReadTextString());
        Assert.Equal(blob, reader.ReadByteString());
    }

    [Fact]
    public void Build_WithMinPinLength_EncodesCorrectly()
    {
        // Arrange
        var builder = new ExtensionBuilder()
            .WithMinPinLength();

        // Act
        var result = builder.Build();

        // Assert
        Assert.NotNull(result);
        var reader = new CborReader(result.Value, CborConformanceMode.Lax);
        reader.ReadStartMap();
        Assert.Equal("minPinLength", reader.ReadTextString());
        Assert.True(reader.ReadBoolean());
    }

    /// <summary>CTAP 2.2 §12.9: makeCredential and getAssertion send "thirdPartyPayment": true.</summary>
    [Fact]
    public void Build_WithThirdPartyPayment_EncodesTrueOnceAndIsIdempotent()
    {
        var result = new ExtensionBuilder()
            .WithThirdPartyPayment()
            .WithThirdPartyPayment()
            .Build();

        Assert.NotNull(result);
        Assert.Equal(Convert.FromHexString("A171" + "74686972645061727479506179" + "6D656E74" + "F5"), result.Value.ToArray());
    }

    /// <summary>CTAP 2.1 §12.5 / 2.2-2.3 §12.7: makeCredential sends hmac-secret:true for credential support.</summary>
    [Fact]
    public void Build_WithHmacSecretRequested_EncodesBooleanTrue()
    {
        var result = new ExtensionBuilder().WithHmacSecret().Build();

        Assert.NotNull(result);
        var reader = new CborReader(result.Value, CborConformanceMode.Ctap2Canonical);
        Assert.Equal(1, reader.ReadStartMap());
        Assert.Equal("hmac-secret", reader.ReadTextString());
        Assert.True(reader.ReadBoolean());
    }

    [Fact]
    public void Build_WithHmacSecretRequested_AndGetAssertionInput_ThrowsAtBuild()
    {
        var builder = new ExtensionBuilder()
            .WithHmacSecret()
            .WithHmacSecret(new HmacSecretInput
            {
                KeyAgreement = new Dictionary<int, object?> { [1] = 2 },
                SaltEnc = new byte[48],
                SaltAuth = new byte[16],
                PinUvAuthProtocol = 2
            });

        Assert.Throws<InvalidOperationException>(() => builder.Build());
    }

    /// <summary>
    /// CTAP 2.2-2.3 §12.8: hmac-secret-mc carries "the same as the hmac secret extension's getAssertion input" and
    /// "the hmac-secret extension MUST also be present with the value of "hmac-secret" set to true".
    /// </summary>
    /// <remarks>The synthetic key/tag values test map/companion presence, not protocol-2 cryptography or complete nested bytes.</remarks>
    [Fact]
    public void Build_WithHmacSecretMakeCredential_EncodesHmacSecretTrueAndTheInputMap()
    {
        var result = new ExtensionBuilder()
            .WithHmacSecretMakeCredential(new HmacSecretInput
            {
                KeyAgreement = new Dictionary<int, object?> { [1] = 2 },
                SaltEnc = new byte[48],
                SaltAuth = new byte[16],
                PinUvAuthProtocol = 2
            })
            .Build();

        Assert.NotNull(result);
        var reader = new CborReader(result.Value, CborConformanceMode.Ctap2Canonical);
        Assert.Equal(2, reader.ReadStartMap());
        Assert.Equal("hmac-secret", reader.ReadTextString());
        Assert.True(reader.ReadBoolean());
        Assert.Equal("hmac-secret-mc", reader.ReadTextString());
        Assert.Equal(4, reader.ReadStartMap());
    }

    [Fact]
    public void Build_WithLargeBlobKey_EncodesCorrectly()
    {
        // Arrange
        var builder = new ExtensionBuilder()
            .WithLargeBlobKey();

        // Act
        var result = builder.Build();

        // Assert
        Assert.NotNull(result);
        var reader = new CborReader(result.Value, CborConformanceMode.Lax);
        reader.ReadStartMap();
        Assert.Equal("largeBlobKey", reader.ReadTextString());
        Assert.True(reader.ReadBoolean());
    }

    [Fact]
    public void Build_WithCredBlobOversized_AllowsOversizedInput()
    {
        // Arrange
        var oversizedBlob = new byte[128]; // Builder has no size gate; maxCredBlobLength is device-specific (at least 32).
        var builder = new ExtensionBuilder()
            .WithCredBlob(oversizedBlob);

        // Act
        var result = builder.Build();

        // Assert
        // SDK currently has no size validation - builder accepts any size
        Assert.NotNull(result);
        var reader = new CborReader(result.Value, CborConformanceMode.Lax);
        reader.ReadStartMap();
        Assert.Equal("credBlob", reader.ReadTextString());
        var decoded = reader.ReadByteString();
        Assert.Equal(128, decoded.Length);
    }



    [Fact]
    public void Build_WithMultipleExtensions_EncodesAllCorrectly()
    {
        // Arrange
        var builder = new ExtensionBuilder()
            .WithCredProtect(CredProtectPolicy.UserVerificationOptionalWithCredentialIdList)
            .WithCredBlob(new byte[] { 1, 2, 3 })
            .WithMinPinLength();

        // Act
        var result = builder.Build();

        // Assert
        Assert.NotNull(result);
        var reader = new CborReader(result.Value, CborConformanceMode.Lax);
        var count = reader.ReadStartMap();
        Assert.Equal(3, count);

        // For these keys, encoded-length canonical order is credBlob, credProtect, minPinLength.
        Assert.Equal("credBlob", reader.ReadTextString());
        reader.SkipValue(); // byte string

        Assert.Equal("credProtect", reader.ReadTextString());
        Assert.Equal(2, reader.ReadInt32());

        Assert.Equal("minPinLength", reader.ReadTextString());
        Assert.True(reader.ReadBoolean());
    }

    [Fact]
    public void Build_WithHmacSecret_EncodesCorrectly()
    {
        // Arrange
        var keyAgreement = new Dictionary<int, object?>
        {
            { 1, 2 },  // kty = EC2
            { 3, -25 }, // alg = ECDH-ES+HKDF-256
            { -1, 1 }, // crv = P-256
            { -2, new byte[32] }, // x
            { -3, new byte[32] }  // y
        };

        var hmacInput = new HmacSecretInput
        {
            KeyAgreement = keyAgreement,
            SaltEnc = new byte[48],
            SaltAuth = new byte[32],
            PinUvAuthProtocol = 2
        };

        var builder = new ExtensionBuilder()
            .WithHmacSecret(hmacInput);

        // Act
        var result = builder.Build();

        // Assert
        Assert.NotNull(result);
        var reader = new CborReader(result.Value, CborConformanceMode.Lax);
        reader.ReadStartMap();
        Assert.Equal("hmac-secret", reader.ReadTextString());
        // hmac-secret value is a map
        var innerCount = reader.ReadStartMap();
        Assert.Equal(4, innerCount);
    }



    [Fact]
    public void Builder_SupportsChainingAllMethods()
    {
        // Arrange & Act
        var builder = new ExtensionBuilder()
            .WithCredProtect(CredProtectPolicy.UserVerificationRequired)
            .WithCredBlob(new byte[16])
            .WithLargeBlobKey()
            .WithMinPinLength()
            .WithHmacSecret();

        var result = builder.Build();

        // Assert
        Assert.NotNull(result);
        var reader = new CborReader(result.Value, CborConformanceMode.Lax);
        var count = reader.ReadStartMap();
        Assert.Equal(5, count); // All 5 extensions
    }



    /// <summary>CTAP 2.1-2.3 §12.2.1: the getAssertion input is <c>"credBlob": true</c>, not a byte string.</summary>
    [Fact]
    [Trait("Audit", "YESDK-1619")]
    public void WithGetCredBlob_EncodesBooleanTrue()
    {
        var result = new ExtensionBuilder().WithGetCredBlob().Build();

        Assert.NotNull(result);
        var reader = new CborReader(result.Value, CborConformanceMode.Ctap2Canonical);
        Assert.Equal(1, reader.ReadStartMap());
        Assert.Equal("credBlob", reader.ReadTextString());
        Assert.True(reader.ReadBoolean());
    }

    /// <summary>Store (makeCredential) and retrieve (getAssertion) are different ceremonies; one request cannot carry both.</summary>
    [Fact]
    [Trait("Audit", "YESDK-1619")]
    public void WithCredBlob_AndWithGetCredBlob_ThrowsAtBuild()
    {
        var builder = new ExtensionBuilder().WithCredBlob(new byte[] { 0x01 }).WithGetCredBlob();

        Assert.Throws<InvalidOperationException>(() => builder.Build());
    }

    [Fact]
    public void WithCredBlob_EmptyBlob_EncodesEmptyByteString()
    {
        // Arrange
        var builder = new ExtensionBuilder()
            .WithCredBlob(ReadOnlyMemory<byte>.Empty);

        // Act
        var result = builder.Build();

        // Assert
        Assert.NotNull(result);
        var reader = new CborReader(result.Value, CborConformanceMode.Lax);
        reader.ReadStartMap();
        Assert.Equal("credBlob", reader.ReadTextString());
        var blob = reader.ReadByteString();
        Assert.Empty(blob);
    }

    [Theory]
    [InlineData(CredProtectPolicy.UserVerificationOptional, 1)]
    [InlineData(CredProtectPolicy.UserVerificationOptionalWithCredentialIdList, 2)]
    [InlineData(CredProtectPolicy.UserVerificationRequired, 3)]
    public void WithCredProtect_AllPolicies_EncodeCorrectValue(CredProtectPolicy policy, int expectedValue)
    {
        // Arrange
        var builder = new ExtensionBuilder()
            .WithCredProtect(policy);

        // Act
        var result = builder.Build();

        // Assert
        Assert.NotNull(result);
        var reader = new CborReader(result.Value, CborConformanceMode.Lax);
        reader.ReadStartMap();
        Assert.Equal("credProtect", reader.ReadTextString());
        Assert.Equal(expectedValue, reader.ReadInt32());
    }

    [Fact]
    public void WithHmacSecret_AuthenticationFailureClearsOwnedCiphertextAndLeavesInputs()
    {
        using var protocol = new ThrowingSaltProtocol();
        byte[] key = Enumerable.Repeat((byte)0x11, 32).ToArray();
        byte[] salt = Enumerable.Repeat((byte)0x22, 32).ToArray();
        var (keyAgreement, _) = protocol.Encapsulate(new Dictionary<int, object?>());

        Assert.Throws<InvalidOperationException>(() => new ExtensionBuilder().WithHmacSecret(protocol, key, keyAgreement, salt));

        byte[] ciphertext = Assert.IsType<byte[]>(protocol.Ciphertext);
        Assert.Equal(new byte[32], ciphertext);
        Assert.All(key, value => Assert.Equal(0x11, value));
        Assert.All(salt, value => Assert.Equal(0x22, value));
    }

    private sealed class ThrowingSaltProtocol : MockPinProtocol
    {
        internal byte[]? Ciphertext { get; private set; }

        public override byte[] Encrypt(ReadOnlySpan<byte> key, ReadOnlySpan<byte> plaintext) =>
            Ciphertext = base.Encrypt(key, plaintext);

        public override byte[] Authenticate(ReadOnlySpan<byte> key, ReadOnlySpan<byte> message)
        {
            Assert.Equal(32, message.Length);
            Assert.Equal(0x33, message[0]);
            throw new InvalidOperationException("Synthetic authentication failure.");
        }
    }

    [Fact]
    public void WithHmacSecret_InvalidSalt1Length_ThrowsArgumentException()
    {
        // Arrange
        var protocol = new MockPinProtocol();
        var sharedSecret = new byte[32];
        var keyAgreement = new Dictionary<int, object?> { { 1, 2 } };
        var invalidSalt1 = new byte[31]; // Wrong length, should be 32

        var builder = new ExtensionBuilder();

        // Act & Assert
        var exception = Assert.Throws<ArgumentException>(() =>
            builder.WithHmacSecret(protocol, sharedSecret, keyAgreement, invalidSalt1));

        Assert.Contains("Salt1 must be exactly 32 bytes", exception.Message);
    }

    [Fact]
    public void WithHmacSecret_InvalidSalt2Length_ThrowsArgumentException()
    {
        // Arrange
        var protocol = new MockPinProtocol();
        var sharedSecret = new byte[32];
        var keyAgreement = new Dictionary<int, object?> { { 1, 2 } };
        var validSalt1 = new byte[32];
        var invalidSalt2 = new byte[31]; // Wrong length, should be 32

        var builder = new ExtensionBuilder();

        // Act & Assert
        var exception = Assert.Throws<ArgumentException>(() =>
            builder.WithHmacSecret(protocol, sharedSecret, keyAgreement, validSalt1, invalidSalt2));

        Assert.Contains("Salt2 must be exactly 32 bytes", exception.Message);
    }

}

/// <summary>
/// Mock PIN/UV auth protocol for unit testing.
/// </summary>
/// <remarks>Version 2 with 16-byte tags and XOR is deliberately a fake, not CTAP protocol-2 crypto evidence.</remarks>
internal class MockPinProtocol : Yubico.YubiKit.Ctap2.Pin.IPinUvAuthProtocol
{
    public int Version => 2;

    public int AuthenticationTagLength => 16;

    public (Dictionary<int, object?> KeyAgreement, byte[] SharedSecret) Encapsulate(IReadOnlyDictionary<int, object?> peerCoseKey)
    {
        ArgumentNullException.ThrowIfNull(peerCoseKey);

        var keyAgreement = new Dictionary<int, object?>
        {
            { 1, 2 }, // kty = EC2
            { 3, -25 }, // alg = ECDH-ES+HKDF-256
            { -1, 1 }, // crv = P-256
            { -2, new byte[32] }, // x
            { -3, new byte[32] }  // y
        };
        var sharedSecret = new byte[32];
        return (keyAgreement, sharedSecret);
    }

    public byte[] Kdf(ReadOnlySpan<byte> z)
    {
        // Simple mock - return fixed key
        return new byte[32];
    }

    public virtual byte[] Encrypt(ReadOnlySpan<byte> key, ReadOnlySpan<byte> plaintext)
    {
        // Simple XOR for testing
        var ciphertext = new byte[plaintext.Length];
        for (int i = 0; i < plaintext.Length; i++)
        {
            ciphertext[i] = (byte)(plaintext[i] ^ key[i % key.Length]);
        }
        return ciphertext;
    }

    public byte[] Decrypt(ReadOnlySpan<byte> key, ReadOnlySpan<byte> ciphertext)
    {
        // Simple XOR for testing (symmetric)
        return Encrypt(key, ciphertext);
    }

    public virtual byte[] Authenticate(ReadOnlySpan<byte> key, ReadOnlySpan<byte> message)
    {
        // Simple hash for testing
        var auth = new byte[16];
        for (int i = 0; i < message.Length; i++)
        {
            auth[i % auth.Length] ^= message[i];
        }
        return auth;
    }

    public bool Verify(ReadOnlySpan<byte> key, ReadOnlySpan<byte> message, ReadOnlySpan<byte> signature)
    {
        var expected = Authenticate(key, message);
        return expected.AsSpan().SequenceEqual(signature);
    }

    public void Dispose()
    {
        // No resources to dispose in mock
    }
}