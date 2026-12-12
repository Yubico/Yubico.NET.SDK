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

using System.Security.Cryptography;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Core.Protocols.SmartCard.Scp;
using Yubico.YubiKit.Core.UnitTests.Cryptography;
using Yubico.YubiKit.Core.Utilities;

namespace Yubico.YubiKit.Core.UnitTests.Protocols.SmartCard.Scp;

/// <summary>
///     Unit tests for Scp11X963Kdf class.
/// </summary>
/// <remarks>
///     Shares <see cref="CryptographyProvidersCollection"/> because these tests exercise the default ECDH/CMAC
///     providers read from the mutable <c>CryptographyProviders</c> statics that
///     <see cref="Yubico.YubiKit.Core.UnitTests.Cryptography.CryptographyProviderExtensionTests"/> temporarily
///     swaps; without this, the two could race under parallel test-collection execution.
/// </remarks>
[Collection(CryptographyProvidersCollection.Name)]
public class Scp11X963KdfTests
{
    [Theory]
    [InlineData(64, 0x04)]
    [InlineData(65, 0x02)]
    public void GetSharedSecret_RejectsMalformedCardPoint(int length, byte prefix)
    {
        using var host = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        using var card = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        using var cardPublicKey = card.PublicKey;
        var point = new byte[length];
        point[0] = prefix;
        using var field = new TlvWriter();
        field.Write(0x5F49, point);
        var encoded = field.Encode();

        Assert.Throws<BadResponseException>(() => Scp11X963Kdf.GetSharedSecret(host, host, cardPublicKey, encoded));
    }

    [Fact]
    public void TestDeriveKeyMaterial_WithTestVectors()
    {
        // Use test vectors from ansx963_2001.rsp (COUNT = 0, 128-bit output)
        var z = Convert.FromHexString("96c05619d56c328ab95fe84b18264b08725b85e33fd34f08");
        var sharedInfo = ReadOnlySpan<byte>.Empty; // Empty SharedInfo
        var expected = Convert.FromHexString("443024c3dae66b95e6f5670601558f71");

        var result = X963Kdf.DeriveKeyMaterial(z, sharedInfo, 16);

        Assert.Equal(expected, result);
    }

    [Fact]
    public void TestGetSharedSecret()
    {
        // Mock EC keys for testing GetSharedSecret
        var pkSdEcka = CreateTestSdPublicKey();
        var ephemeralOceEcka = CreateTestOceEphemeralPrivateKey();
        var skOceEcka = CreateTestOceStaticPrivateKey();
        var epkSdEckaTlvBytes = CreateTestEpkSdEckaTlv();

        var sharedSecret = Scp11X963Kdf.GetSharedSecret(ephemeralOceEcka, skOceEcka, pkSdEcka, epkSdEckaTlvBytes);

        // Expected shared secret: concatenation of ka1 and ka2
        // This case asserts only the combined width, not independently expected shared-secret bytes.
        Assert.Equal(64, sharedSecret.Length); // 32 bytes each for P-256
    }

    [Fact]
    public void GetSharedSecret_WhenSecondPrivateKeyExportFails_ZeroesFirstPrivateValue()
    {
        using var ephemeralOceKey = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        using var staticOceKey = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        using var staticSdKey = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        using ECDiffieHellmanPublicKey staticSdPublicKey = staticSdKey.PublicKey;
        ReadOnlyMemory<byte> ephemeralSdPublicKey = CreateTestEpkSdEckaTlv();
        byte[]? firstPrivateValue = null;
        var exportCalls = 0;

        Assert.Throws<CryptographicException>(() => Scp11X963Kdf.GetSharedSecret(
            ephemeralOceKey,
            staticOceKey,
            staticSdPublicKey,
            ephemeralSdPublicKey,
            key =>
            {
                if (++exportCalls == 2)
                {
                    throw new CryptographicException("Injected second private-key export failure.");
                }

                ECParameters parameters = key.ExportParameters(true);
                firstPrivateValue = parameters.D;
                return parameters;
            }));

        byte[] observedPrivateValue = Assert.IsType<byte[]>(firstPrivateValue);
        Assert.All(observedPrivateValue, value => Assert.Equal(0, value));
    }

    [Fact]
    public void TestGetKeyAgreementData()
    {
        var epkSdEckaTlvBytes = CreateTestEpkSdEckaTlv();
        var hostAuthenticateTlvBytes = CreateTestHostAuthenticateTlv();

        var keyAgreementData = Scp11X963Kdf.GetKeyAgreementData(hostAuthenticateTlvBytes, epkSdEckaTlvBytes);

        // Should be concatenation of hostAuthenticateTlvBytes and epkSdEckaTlvBytes
        var expectedLength = hostAuthenticateTlvBytes.Length + epkSdEckaTlvBytes.Length;
        Assert.Equal(expectedLength, keyAgreementData.Length);
    }

    [Fact]
    public void TestGenerateOceReceipt()
    {
        var receiptVerificationKey = new byte[16]; // Mock 128-bit key
        RandomNumberGenerator.Fill(receiptVerificationKey);
        var keyAgreementData = new byte[32]; // Mock data
        RandomNumberGenerator.Fill(keyAgreementData);

        var receipt = Scp11X963Kdf.GenerateOceReceiptAesCmac(receiptVerificationKey, keyAgreementData);

        Assert.Equal(16, receipt.Length); // CMAC output is 16 bytes for AES-128
    }

    // Helper to emulate YubiKey receipt generation for testing
    private static ReadOnlyMemory<byte> GenerateTestSdReceipt(
        ECDiffieHellmanPublicKey pkSdEcka,
        ECDiffieHellman ephemeralOceEcka,
        ECDiffieHellman skOceEcka,
        ReadOnlyMemory<byte> epkSdEckaTlvBytes,
        ReadOnlyMemory<byte> hostAuthenticateTlvBytes,
        ReadOnlyMemory<byte> keyUsage,
        ReadOnlyMemory<byte> keyType,
        ReadOnlyMemory<byte> keyLen)
    {
        var keyAgreementData = Scp11X963Kdf.GetKeyAgreementData(hostAuthenticateTlvBytes, epkSdEckaTlvBytes);
        var keyMaterial = Scp11X963Kdf.GetSharedSecret(ephemeralOceEcka, skOceEcka, pkSdEcka, epkSdEckaTlvBytes);
        byte[] sharedInfo = [.. keyUsage.Span, .. keyType.Span, .. keyLen.Span];


        // Derive keys
        const int keyCount = 5;
        const int keySizeBytes = 16;
        var derivedKeyMaterial = X963Kdf.DeriveKeyMaterial(keyMaterial, sharedInfo, keyCount * keySizeBytes);

        var keys = new List<byte[]>();
        for (var i = 0; i < keyCount; i++)
            keys.Add(derivedKeyMaterial.AsSpan(i * keySizeBytes, keySizeBytes).ToArray());

        CryptographicOperations.ZeroMemory(derivedKeyMaterial);

        // Compute oceReceipt (emulating YubiKey's receipt)
        var receiptVerificationKey = keys[0];
        var oceReceipt = Scp11X963Kdf.GenerateOceReceiptAesCmac(receiptVerificationKey, keyAgreementData);

        return oceReceipt.AsMemory();
    }

    // Helper methods to create test data
    private static ECDiffieHellmanPublicKey CreateTestSdPublicKey()
    {
        using var ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        return ecdh.PublicKey;
    }

    private static ECDiffieHellman CreateTestOceEphemeralPrivateKey()
    {
        // Use the fixed test key from GetECDHs
        var privateKey = ECPrivateKey.CreateFromValue(
            Convert.FromHexString("549D2A8A03E62DC829ADE4D6850DB9568475147C59EF238F122A08CF557CDB91"),
            KeyType.P256);
        return privateKey.ToECDiffieHellman();
    }

    private static ECDiffieHellman CreateTestOceStaticPrivateKey()
    {
        // Another mock private key
        var privateKey = ECPrivateKey.CreateFromValue(
            Convert.FromHexString("1234567890ABCDEF1234567890ABCDEF1234567890ABCDEF1234567890ABCDEF"),
            KeyType.P256);
        return privateKey.ToECDiffieHellman();
    }

    private static ReadOnlyMemory<byte> CreateTestEpkSdEckaTlv()
    {
        // Generate a valid EC public key point
        using var ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var parameters = ecdh.ExportParameters(false);
        var point = new byte[65];
        point[0] = 0x04; // Uncompressed
        parameters.Q.X.CopyTo(point.AsSpan(1, 32));
        parameters.Q.Y.CopyTo(point.AsSpan(33, 32));

        // TLV: Tag 0x5F49 (2 bytes), length 1 byte (65), value 65 bytes, total 68 bytes
        var tlv = new byte[68];
        tlv[0] = 0x5F;
        tlv[1] = 0x49;
        tlv[2] = 65;
        point.CopyTo(tlv.AsSpan(3));
        return tlv;
    }

    private static ReadOnlyMemory<byte> CreateTestHostAuthenticateTlv()
    {
        // Mock host authenticate TLV data
        var data = new byte[32];
        RandomNumberGenerator.Fill(data);
        return data;
    }

    [Fact]
    public void TestDeriveSessionKeys_WithDeterministicData()
    {
        // Fixed-input ECDH/KDF/receipt regression. The original claimed device capture has no retained
        // capture identity here; treat the literals as deterministic fixtures, not device qualification.
        //
        // Test setup (artificial but deterministic):
        // - The fixed OCE keypair also supplies the fixture's static SD public key.
        // - Both OCE agreement inputs reuse that private key, as in the normal SCP11b key-role shape.
        // - A separate fixed SD ephemeral point supplies the response fixture.
        // - Fixed inputs make the expected receipt reproducible without a live device.

        // Private key (same for both OCE ephemeral, OCE static, and YubiKey static)
        var privateKeyBytes =
            Convert.FromHexString("549D2A8A03E62DC829ADE4D6850DB9568475147C59EF238F122A08CF557CDB91");

        // Public key corresponding to the private key above
        // This is used for: OCE ephemeral, OCE static, and YubiKey static
        var publicKey =
            Convert.FromHexString(
                "04680103F07EBE8E9F8C56A39BA96CC7A0F236D94F68410A05C62A1675C14712079A93453F9A52F76EB87E75C5A0D600AD88C843B260820A6DF978205B2B388BAC");

        // Fixed SD ephemeral public-key TLV used as the authenticate-response fixture.
        var epkSdEckaTlvBytes = Convert.FromHexString(
            "5F494104182899E51687194868973A16A397EE4BED7DC76800B5614747828DF04446BB4E01AE0614B481317115EEC5A5D09F1E18119BE57B716D87D739288D15BF051167");

        // Fixed expected receipt for these inputs; original capture provenance remains unverified.
        var expectedSdReceipt = Convert.FromHexString("171632BF1F7B2CCC8A7BA3254F987AAA");

        // Reconstruct ECDH keys
        var ephemeralOceEcka = CreateECDiffieHellmanFromPrivateKey(privateKeyBytes); // OCE ephemeral
        var skOceEcka =
            CreateECDiffieHellmanFromPrivateKey(privateKeyBytes); // OCE static (same as ephemeral in SCP11b)

        // YubiKey's static public key (same as OCE public key in this artificial test)
        var pkSdEcka = CreatePublicKeyFromUncompressedPoint(publicKey);

        // SCP11b request: A6 { 90 [11 00], 95 [3C], 80 [88], 81 [10] }, 5F49 [OCE public key]
        byte[] hostAuthenticateTlvBytes =
            [.. Convert.FromHexString("A60D9002110095013C8001888101105F4941"), .. publicKey];

        // Call DeriveSessionKeys - it should compute the same receipt as expectedSdReceipt
        using var sessionKeys = Scp11X963Kdf.DeriveSessionKeys(
            ephemeralOceEcka,
            skOceEcka,
            hostAuthenticateTlvBytes,
            pkSdEcka,
            epkSdEckaTlvBytes,
            expectedSdReceipt);

        // Not throwing means the computed receipt matched expectedSdReceipt. The key values below are a
        // regression record of this derivation, not independently sourced vectors.
        Assert.Equal("7D972141209B4AE90AA9A5BEB38F4D08", Convert.ToHexString(sessionKeys.Senc));
        Assert.Equal("725C9E4AC672FEC3ACB753FBF60A3EBB", Convert.ToHexString(sessionKeys.Smac));
        Assert.Equal("332F95CDA678EBF704251F8A1E4C25E2", Convert.ToHexString(sessionKeys.Srmac));
        Assert.Equal("7FEAEB208F4D910A60EF7804AFB33D83", Convert.ToHexString(sessionKeys.Dek));
    }

    [Fact]
    public void DeriveSessionKeys_HostDataWithoutKeyAgreementTemplate_ThrowsInvalidOperationException()
    {
        using var key = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        using ECDiffieHellmanPublicKey publicKey = key.PublicKey;

        Assert.Throws<InvalidOperationException>(() => Scp11X963Kdf.DeriveSessionKeys(
            key, key, Convert.FromHexString("950101"), publicKey, CreateTestEpkSdEckaTlv(), new byte[16]));
    }

    [Fact]
    public void GetSharedSecret_SdKeyWithWrongTag_ThrowsBadResponseException()
    {
        using var key = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        using ECDiffieHellmanPublicKey publicKey = key.PublicKey;
        byte[] wrongTag = CreateTestEpkSdEckaTlv().ToArray();
        wrongTag[1] = 0x48;

        Assert.Throws<BadResponseException>(() => Scp11X963Kdf.GetSharedSecret(key, key, publicKey, wrongTag));
    }

    private static ECDiffieHellman CreateECDiffieHellmanFromPrivateKey(byte[] privateKeyBytes)
    {
        var parameters = new ECParameters { Curve = ECCurve.NamedCurves.nistP256, D = privateKeyBytes };
        return ECDiffieHellman.Create(parameters);
    }

    private static ECDiffieHellmanPublicKey CreatePublicKeyFromUncompressedPoint(byte[] uncompressedPoint)
    {
        // Uncompressed point format: 0x04 || X (32 bytes) || Y (32 bytes)
        if (uncompressedPoint[0] != 0x04 || uncompressedPoint.Length != 65)
            throw new ArgumentException("Invalid uncompressed point format");

        var x = uncompressedPoint.AsSpan(1, 32).ToArray();
        var y = uncompressedPoint.AsSpan(33, 32).ToArray();

        var parameters = new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = x, Y = y } };

        using var ecdh = ECDiffieHellman.Create(parameters);
        return ecdh.PublicKey;
    }

    private static ECDiffieHellmanPublicKey CreatePublicKeyFromCoordinates(byte[] x, byte[] y)
    {
        var parameters = new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = x, Y = y } };

        using var ecdh = ECDiffieHellman.Create(parameters);
        return ecdh.PublicKey;
    }
}
