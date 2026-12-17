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

using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Piv.Keys;

namespace Yubico.YubiKit.Piv.UnitTests.Keys;

/// <summary>
/// Pins the GENERATE ASYMMETRIC KEY PAIR and IMPORT KEY command bytes, and how generated public keys
/// are read from the response.
/// </summary>
public class KeyProtocolTests
{
    private static readonly byte[] Ok = [0x90, 0x00];
    private static readonly Lazy<RSAParameters> Rsa1024 = new(() => CreateRsaParameters(1024));
    private static readonly Lazy<RSAParameters> Rsa2048 = new(() => CreateRsaParameters(2048));
    private static readonly Lazy<RSAParameters> Rsa4096 = new(() => CreateRsaParameters(4096));

    [Theory]
    [InlineData(KeyType.P256, PinPolicy.Default, TouchPolicy.Default, "AC03800111")]
    [InlineData(KeyType.Rsa2048, PinPolicy.Once, TouchPolicy.Default, "AC06800107AA0102")]
    [InlineData(KeyType.Ed25519, PinPolicy.Default, TouchPolicy.Cached, "AC068001E0AB0103")]
    [InlineData(KeyType.P384, PinPolicy.Always, TouchPolicy.Always, "AC09800114AA0103AB0102")]
    public async Task GenerateKeyAsync_SendsGenerationTemplate(
        KeyType keyType, PinPolicy pinPolicy, TouchPolicy touchPolicy, string expectedData)
    {
        var backend = new ScriptedBackend([0x6A, 0x80]);

        await Assert.ThrowsAsync<ApduException>(() => KeyProtocol.GenerateKeyAsync(
            backend, Slot.Signature, keyType, pinPolicy, touchPolicy, TestContext.Current.CancellationToken));

        var command = Assert.Single(backend.Commands);
        Assert.Equal(0x47, command.Ins);
        Assert.Equal(0x00, command.P1);
        Assert.Equal(0x9C, command.P2);
        Assert.Equal(expectedData, Convert.ToHexString(backend.SentData[0]));
    }

    [Fact]
    public async Task AttestKeyAsync_InvalidCertificate_ThrowsBadResponseException()
    {
        var backend = new ScriptedBackend([0x30, 0x03, 0x02, 0x01, 0x01, 0x90, 0x00]);

        var error = await Assert.ThrowsAsync<BadResponseException>(() => KeyProtocol.AttestKeyAsync(
            backend, Slot.Signature, TestContext.Current.CancellationToken));

        Assert.IsAssignableFrom<CryptographicException>(error.InnerException);
        Assert.Single(backend.Commands);
    }

    [Fact]
    public async Task GenerateKeyAsync_EcResponse_ReturnsPublicPoint()
    {
        using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var q = ec.ExportParameters(false).Q;
        byte[] point = [0x04, .. q.X!, .. q.Y!];
        var backend = new ScriptedBackend([0x7F, 0x49, 0x43, 0x86, 0x41, .. point, .. Ok]);

        var publicKey = await KeyProtocol.GenerateKeyAsync(
            backend, Slot.Authentication, KeyType.P256, cancellationToken: TestContext.Current.CancellationToken);

        var ecKey = Assert.IsType<ECPublicKey>(publicKey);
        Assert.Equal(point, ecKey.PublicPoint.ToArray());
    }

    [Fact]
    public async Task GenerateKeyAsync_Ed25519Response_ReturnsPublicPoint()
    {
        byte[] point = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
        var backend = new ScriptedBackend([0x7F, 0x49, 0x22, 0x86, 0x20, .. point, .. Ok]);

        var publicKey = await KeyProtocol.GenerateKeyAsync(
            backend, Slot.Authentication, KeyType.Ed25519, cancellationToken: TestContext.Current.CancellationToken);

        var curveKey = Assert.IsType<Curve25519PublicKey>(publicKey);
        Assert.Equal(point, curveKey.PublicPoint.ToArray());
    }

    [Fact]
    public async Task GenerateKeyAsync_RsaResponseWithLongLengths_ReturnsModulusAndExponent()
    {
        var parameters = Rsa2048.Value;
        byte[] content = [0x81, 0x82, 0x01, 0x00, .. parameters.Modulus!, 0x82, 0x03, 0x01, 0x00, 0x01];
        var backend = new ScriptedBackend([0x7F, 0x49, 0x82, 0x01, 0x09, .. content, .. Ok]);

        var publicKey = await KeyProtocol.GenerateKeyAsync(
            backend, Slot.Authentication, KeyType.Rsa2048, cancellationToken: TestContext.Current.CancellationToken);

        var rsaKey = Assert.IsType<RSAPublicKey>(publicKey);
        Assert.Equal(parameters.Modulus, rsaKey.Parameters.Modulus);
        Assert.Equal([0x01, 0x00, 0x01], rsaKey.Parameters.Exponent);
    }

    // P stands for a 32-byte point.
    [Theory]
    [InlineData("7F48228620P")]      // wrong template tag
    [InlineData("7F49228520P")]      // wrong point tag
    [InlineData("7F49228621P")]      // point longer than the template
    [InlineData("7F49228620P00")]    // one byte after the template
    [InlineData("7F49238620P")]      // template longer than the data
    [InlineData("7F49")]             // template length missing
    [InlineData("")]                 // no data
    public async Task GenerateKeyAsync_MalformedEd25519Response_ThrowsBadResponseException(string hex)
    {
        var backend = new ScriptedBackend([.. Convert.FromHexString(hex.Replace("P", new string('0', 64))), .. Ok]);

        await Assert.ThrowsAsync<BadResponseException>(() => KeyProtocol.GenerateKeyAsync(
            backend, Slot.Authentication, KeyType.Ed25519, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GenerateKeyAsync_ElementAfterPointInsideTemplate_IsIgnored()
    {
        byte[] point = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
        var backend = new ScriptedBackend([0x7F, 0x49, 0x24, 0x86, 0x20, .. point, 0x87, 0x00, .. Ok]);

        var publicKey = await KeyProtocol.GenerateKeyAsync(
            backend, Slot.Authentication, KeyType.Ed25519, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(point, Assert.IsType<Curve25519PublicKey>(publicKey).PublicPoint.ToArray());
    }

    [Theory]
    [InlineData("7F49058203010001")]   // missing modulus
    [InlineData("7F4903810100")]       // missing exponent
    [InlineData("7F490481050000")]     // modulus longer than the template
    public async Task GenerateKeyAsync_MalformedRsaResponse_ThrowsBadResponseException(string hex)
    {
        var backend = new ScriptedBackend([.. Convert.FromHexString(hex), .. Ok]);

        var exception = await Assert.ThrowsAsync<BadResponseException>(() => KeyProtocol.GenerateKeyAsync(
            backend, Slot.Authentication, KeyType.Rsa2048, cancellationToken: TestContext.Current.CancellationToken));
        var decodingError = Assert.IsType<CryptographicException>(exception.InnerException);
        Assert.IsType<FormatException>(decodingError.InnerException);
    }

    [Fact]
    public async Task GenerateKeyAsync_EcPointNotOnCurve_ThrowsBadResponseException()
    {
        byte[] point = [0x04, .. new byte[64]];
        var backend = new ScriptedBackend([0x7F, 0x49, 0x43, 0x86, 0x41, .. point, .. Ok]);

        var exception = await Assert.ThrowsAsync<BadResponseException>(() => KeyProtocol.GenerateKeyAsync(
            backend, Slot.Authentication, KeyType.P256, cancellationToken: TestContext.Current.CancellationToken));
        Assert.IsType<CryptographicException>(exception.InnerException);
    }

    [Fact]
    public async Task PutKeyAsync_Rsa1024_SendsShortFormComponents()
    {
        var parameters = Rsa1024.Value;
        using var key = RSAPrivateKey.CreateFromParameters(parameters);
        var backend = new ScriptedBackend();

        await KeyProtocol.PutKeyAsync(backend, Slot.Authentication, key, cancellationToken: TestContext.Current.CancellationToken);

        byte[] expected =
        [
            0x01, 0x40, .. parameters.P!, 0x02, 0x40, .. parameters.Q!, 0x03, 0x40, .. parameters.DP!,
            0x04, 0x40, .. parameters.DQ!, 0x05, 0x40, .. parameters.InverseQ!
        ];
        AssertImport(backend, algorithmId: 0x06, slot: 0x9A, expected);
    }

    [Fact]
    public async Task PutKeyAsync_Rsa2048WithPolicies_SendsOneByteLongFormLengthsThenPolicies()
    {
        var parameters = Rsa2048.Value;
        using var key = RSAPrivateKey.CreateFromParameters(parameters);
        var backend = new ScriptedBackend();

        await KeyProtocol.PutKeyAsync(backend, Slot.KeyManagement, key, PinPolicy.Never, TouchPolicy.Always,
            TestContext.Current.CancellationToken);

        byte[] expected =
        [
            0x01, 0x81, 0x80, .. parameters.P!, 0x02, 0x81, 0x80, .. parameters.Q!,
            0x03, 0x81, 0x80, .. parameters.DP!, 0x04, 0x81, 0x80, .. parameters.DQ!,
            0x05, 0x81, 0x80, .. parameters.InverseQ!, 0xAA, 0x01, 0x01, 0xAB, 0x01, 0x02
        ];
        AssertImport(backend, algorithmId: 0x07, slot: 0x9D, expected);
    }

    [Fact]
    public async Task PutKeyAsync_Rsa4096_SendsTwoByteLongFormLengths()
    {
        var parameters = Rsa4096.Value;
        using var key = RSAPrivateKey.CreateFromParameters(parameters);
        var backend = new ScriptedBackend();

        await KeyProtocol.PutKeyAsync(backend, Slot.Authentication, key, PinPolicy.Once,
            cancellationToken: TestContext.Current.CancellationToken);

        byte[] expected =
        [
            0x01, 0x82, 0x01, 0x00, .. parameters.P!, 0x02, 0x82, 0x01, 0x00, .. parameters.Q!,
            0x03, 0x82, 0x01, 0x00, .. parameters.DP!, 0x04, 0x82, 0x01, 0x00, .. parameters.DQ!,
            0x05, 0x82, 0x01, 0x00, .. parameters.InverseQ!, 0xAA, 0x01, 0x02
        ];
        AssertImport(backend, algorithmId: 0x16, slot: 0x9A, expected);
    }

    [Theory]
    [InlineData(KeyType.P256, 32, 0x11)]
    [InlineData(KeyType.P384, 48, 0x14)]
    public async Task PutKeyAsync_Ec_SendsPrivateScalar(KeyType keyType, int scalarLength, byte algorithmId)
    {
        byte[] scalar = Enumerable.Range(1, scalarLength).Select(i => (byte)i).ToArray();
        using var key = ECPrivateKey.CreateFromValue(scalar, keyType);
        var backend = new ScriptedBackend();

        await KeyProtocol.PutKeyAsync(backend, Slot.Signature, key, touchPolicy: TouchPolicy.Cached,
            cancellationToken: TestContext.Current.CancellationToken);

        AssertImport(backend, algorithmId, slot: 0x9C, [0x06, (byte)scalarLength, .. scalar, 0xAB, 0x01, 0x03]);
    }

    [Theory]
    [InlineData(KeyType.Ed25519, 0x07, 0xE0)]
    [InlineData(KeyType.X25519, 0x08, 0xE1)]
    public async Task PutKeyAsync_Curve25519_SendsPrivateValue(KeyType keyType, byte tag, byte algorithmId)
    {
        byte[] value = Enumerable.Range(0x40, 32).Select(i => (byte)i).ToArray();
        using var key = Curve25519PrivateKey.CreateFromValue(value, keyType);
        var backend = new ScriptedBackend();

        await KeyProtocol.PutKeyAsync(backend, Slot.Retired1, key, cancellationToken: TestContext.Current.CancellationToken);

        AssertImport(backend, algorithmId, slot: 0x82, [tag, 0x20, .. value]);
    }

    [Fact]
    public async Task PutKeyAsync_ClearsCommandDataAfterSending()
    {
        byte[] scalar = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
        using var key = ECPrivateKey.CreateFromValue(scalar, KeyType.P256);
        var backend = new ScriptedBackend();

        await KeyProtocol.PutKeyAsync(backend, Slot.Authentication, key, PinPolicy.Once, TouchPolicy.Always,
            TestContext.Current.CancellationToken);

        Assert.True(MemoryMarshal.TryGetArray(backend.Commands[0].Data, out var segment));
        Assert.All(segment.Array!, b => Assert.Equal(0, b));
    }

    private static void AssertImport(ScriptedBackend backend, byte algorithmId, byte slot, byte[] expectedData)
    {
        var command = Assert.Single(backend.Commands);
        Assert.Equal(0xFE, command.Ins);
        Assert.Equal(algorithmId, command.P1);
        Assert.Equal(slot, command.P2);
        Assert.Equal(Convert.ToHexString(expectedData), Convert.ToHexString(backend.SentData[0]));
    }

    private static RSAParameters CreateRsaParameters(int bits)
    {
        using var rsa = RSA.Create(bits);
        return rsa.ExportParameters(includePrivateParameters: true);
    }
}