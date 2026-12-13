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
using System.Security.Cryptography.X509Certificates;
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Protocols.SmartCard.Scp;
using Yubico.YubiKit.Core.Sessions;
using Yubico.YubiKit.Core.Utilities;
using Yubico.YubiKit.Tests.Shared;

namespace Yubico.YubiKit.SecurityDomain.UnitTests;

/// <summary>
///     Pins the TLV bytes that <see cref="SecurityDomainSession"/> sends and how it reads TLV responses.
/// </summary>
public class SecurityDomainTlvWireTests
{
    private static readonly byte[] Ok = [0x90, 0x00];

    private const string PublicPointHex =
        "046B17D1F2E12C4247F8BCE6E563A440F277037D812DEB33A0F4A13945D898C296" +
        "4FE342E2FE1A7F9B8EE7EB4A7C0F9E162BCE33576B315ECECBB6406837BF51F5";

    private const string ZeroCoordinatesHex =
        "0000000000000000000000000000000000000000000000000000000000000000" +
        "0000000000000000000000000000000000000000000000000000000000000000";

    [Fact]
    public async Task GetCardRecognitionDataAsync_TrailingElement_IsIgnored()
    {
        var connection = new RecordingSmartCardConnection(Ok, [0x73, 0x02, 0xAA, 0xBB, 0x99, 0x01, 0x00, 0x90, 0x00]);
        await using var session = await CreateSessionAsync(connection);

        var data = await session.GetCardRecognitionDataAsync(TestContext.Current.CancellationToken);

        Assert.Equal([0xAA, 0xBB], data.ToArray());
    }

    [Theory]
    [InlineData(new byte[] { })]
    [InlineData(new byte[] { 0x74, 0x02, 0xAA, 0xBB })]
    [InlineData(new byte[] { 0x73, 0x00 })]
    public async Task GetCardRecognitionDataAsync_RecognitionValueAbsentOrEmpty_ThrowsInvalidOperationException(
        byte[] responseData)
    {
        var connection = new RecordingSmartCardConnection(Ok, [.. responseData, 0x90, 0x00]);
        await using var session = await CreateSessionAsync(connection);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            session.GetCardRecognitionDataAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GetCardRecognitionDataAsync_TruncatedValue_ThrowsBadResponseException()
    {
        var connection = new RecordingSmartCardConnection(Ok, [0x73, 0x05, 0xAA, 0x90, 0x00]);
        await using var session = await CreateSessionAsync(connection);

        await Assert.ThrowsAsync<BadResponseException>(() =>
            session.GetCardRecognitionDataAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GetCertificatesAsync_TruncatedBundle_ThrowsBadResponseExceptionBeforeLoading()
    {
        byte[] certificate = CreateCertificateData("issuer");
        var connection = new RecordingSmartCardConnection(Ok, [.. certificate, 0x30, 0x05, 0x00, 0x90, 0x00]);
        await using var session = await CreateSessionAsync(connection);
        var loadedCount = 0;
        session.CertificateLoadedObserver = loaded =>
        {
            loadedCount++;
            loaded.Dispose();
        };

        await Assert.ThrowsAsync<BadResponseException>(() => session.GetCertificatesAsync(
            new KeyReference(ScpKid.SCP11a, 0x01), TestContext.Current.CancellationToken));

        Assert.Equal(0, loadedCount);
    }

    [Fact]
    public async Task StoreCertificatesAsync_SendsKeyReferenceAndConcatenatedCertificates()
    {
        using var issuer = CreateCertificate("issuer");
        using var leaf = CreateCertificate("leaf");
        var connection = new RecordingSmartCardConnection([.. Enumerable.Repeat(Ok, 8)]);
        await using var session = await CreateSessionAsync(connection);

        await session.StoreCertificatesAsync(new KeyReference(0x10, 0x02), [issuer, leaf],
            TestContext.Current.CancellationToken);

        byte[] certificates = [.. issuer.RawData, .. leaf.RawData];
        Assert.True(certificates.Length is > 0xFF and <= 0xFFFF);
        byte[] expected =
        [
            0xA6, 0x04, 0x83, 0x02, 0x10, 0x02,
            0xBF, 0x21, 0x82, (byte)(certificates.Length >> 8), (byte)certificates.Length, .. certificates
        ];
        Assert.Equal(expected, ConcatenateCommandData(connection.TransmittedCommands.Skip(1)));
        Assert.All(connection.TransmittedCommands.Skip(1), command => Assert.Equal([0xE2, 0x90, 0x00], command[1..4]));
    }

    [Fact]
    public async Task GenerateKeyAsync_TrailingElement_IsIgnored()
    {
        byte[] point = Convert.FromHexString(PublicPointHex);
        var connection = new RecordingSmartCardConnection(Ok, [0xB0, 0x41, .. point, 0x99, 0x01, 0x00, 0x90, 0x00]);
        await using var session = await CreateSessionAsync(connection, new FirmwareVersion(5, 7, 2));

        var key = await session.GenerateKeyAsync(new KeyReference(ScpKid.SCP11b, 0x03), KeyReplacement.New,
            TestContext.Current.CancellationToken);

        Assert.Equal(point, key.PublicPoint.ToArray());
    }

    [Theory]
    [InlineData("B141" + PublicPointHex)] // Private-key tag instead of public-key tag
    [InlineData("B0410400")] // Truncated point
    [InlineData("B0020400")] // Point too short for P-256
    [InlineData("B041" + "04" + ZeroCoordinatesHex)] // Uncompressed (0, 0), not on the curve
    public async Task GenerateKeyAsync_MalformedResponse_ThrowsBadResponseException(string responseHex)
    {
        var connection = new RecordingSmartCardConnection(Ok, [.. Convert.FromHexString(responseHex), 0x90, 0x00]);
        await using var session = await CreateSessionAsync(connection, new FirmwareVersion(5, 7, 2));

        await Assert.ThrowsAsync<BadResponseException>(() => session.GenerateKeyAsync(
            new KeyReference(ScpKid.SCP11b, 0x03), KeyReplacement.New, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void EncodeKeyComponent_WritesWrappedKeyThenCheckValue()
    {
        byte[] key = Convert.FromHexString("404142434445464748494A4B4C4D4E4F");
        byte[] wrapped = Convert.FromHexString("00112233445566778899AABBCCDDEEFF");
        byte[]? encryptorOutput = null;
        using var writer = new TlvWriter();

        SecurityDomainKeyMaterial.EncodeKeyComponent(key, _ => encryptorOutput = (byte[])wrapped.Clone(), writer);

        Assert.Equal([0x88, 0x10, .. wrapped, 0x03, .. Kcv(key)], writer.WrittenSpan.ToArray());
        Assert.All(Assert.IsType<byte[]>(encryptorOutput), value => Assert.Equal(0, value));
    }

    [Fact]
    public async Task PutKeyAsync_Scp03_SendsVersionAndThreeWrappedKeysWithCheckValues()
    {
        using var connection = new Scp03HandshakeFakeConnection { CaptureFirstPutKey = true };
        using var parameters = Scp03KeyParameters.Default;
        await using var session = await SecurityDomainSession.CreateAsync(connection,
            new SessionCreationOptions { ScpKeyParameters = parameters }, TestContext.Current.CancellationToken);
        using var keys = StaticKeys.GetDefaultKeys();

        await Assert.ThrowsAsync<ApduException>(() => session.PutKeyAsync(new KeyReference(0x01, 0x02), keys,
            KeyReplacement.New, TestContext.Current.CancellationToken));

        byte[] enc = keys.Enc.ToArray(), mac = keys.Mac.ToArray(), dek = keys.Dek.ToArray();
        byte[] expected =
        [
            0x02,
            0x88, 0x10, .. Wrap(dek, enc), 0x03, .. Kcv(enc),
            0x88, 0x10, .. Wrap(dek, mac), 0x03, .. Kcv(mac),
            0x88, 0x10, .. Wrap(dek, dek), 0x03, .. Kcv(dek)
        ];
        Assert.Equal(expected, Unpad(connection.PutKeyPlaintext));
    }

    [Fact]
    public async Task PutKeyAsync_EcPrivateKey_SendsVersionWrappedKeyAndCurve()
    {
        using var connection = new Scp03HandshakeFakeConnection { CaptureFirstPutKey = true };
        using var parameters = Scp03KeyParameters.Default;
        await using var session = await SecurityDomainSession.CreateAsync(connection,
            new SessionCreationOptions { ScpKeyParameters = parameters }, TestContext.Current.CancellationToken);
        byte[] d = Convert.FromHexString("549D2A8A03E62DC829ADE4D6850DB9568475147C59EF238F122A08CF557CDB91");
        using var privateKey = ECPrivateKey.CreateFromValue(d, KeyType.P256);

        await Assert.ThrowsAsync<ApduException>(() => session.PutKeyAsync(new KeyReference(ScpKid.SCP11b, 0x03),
            privateKey, KeyReplacement.New, TestContext.Current.CancellationToken));

        using var keys = StaticKeys.GetDefaultKeys();
        byte[] expected = [0x03, 0xB1, 0x20, .. Wrap(keys.Dek.ToArray(), d), 0xF0, 0x01, 0x00, 0x00];
        Assert.Equal(expected, Unpad(connection.PutKeyPlaintext));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PutKeyAsync_EcPrivateKey_ClearsWrappedKeyAfterCommand(bool deviceAccepts)
    {
        using var connection = new Scp03HandshakeFakeConnection { CaptureFirstPutKey = true, AcceptPutKey = deviceAccepts };
        using var parameters = Scp03KeyParameters.Default;
        await using var session = await SecurityDomainSession.CreateAsync(connection,
            new SessionCreationOptions { ScpKeyParameters = parameters }, TestContext.Current.CancellationToken);
        byte[]? wrappedKey = null;
        session.WrappedPrivateKeyObserver = encrypted =>
        {
            Assert.Contains(encrypted, value => value != 0);
            wrappedKey = encrypted;
        };
        using var ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        using var privateKey = ECPrivateKey.CreateFromECDiffieHellman(ecdh);

        var error = await Record.ExceptionAsync(() => session.PutKeyAsync(new KeyReference(ScpKid.SCP11b, 0x03),
            privateKey, KeyReplacement.New, TestContext.Current.CancellationToken));

        if (deviceAccepts)
            Assert.Null(error);
        else
            Assert.IsType<ApduException>(error);
        Assert.All(Assert.IsType<byte[]>(wrappedKey), value => Assert.Equal(0, value));
    }

    [Fact]
    public async Task PutKeyAsync_DisposedEcPrivateKey_ThrowsObjectDisposedExceptionBeforeAnyCommand()
    {
        var connection = new RecordingSmartCardConnection(Ok);
        await using var session = await CreateSessionAsync(connection);
        int commandCount = connection.TransmittedCommands.Count;
        using var ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var privateKey = ECPrivateKey.CreateFromECDiffieHellman(ecdh);
        privateKey.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => session.PutKeyAsync(
            new KeyReference(ScpKid.SCP11b, 0x03), privateKey, KeyReplacement.New,
            TestContext.Current.CancellationToken));

        Assert.Equal(commandCount, connection.TransmittedCommands.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PutKeyAsync_EcKeyIsNotP256_ThrowsArgumentExceptionNamingTheKeyBeforeAnyCommand(bool isPrivate)
    {
        var connection = new RecordingSmartCardConnection(Ok);
        await using var session = await CreateSessionAsync(connection);
        int commandCount = connection.TransmittedCommands.Count;
        using var ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP384);
        using var privateKey = ECPrivateKey.CreateFromECDiffieHellman(ecdh);
        var keyReference = new KeyReference(ScpKid.SCP11b, 0x03);
        var token = TestContext.Current.CancellationToken;

        var exception = await Assert.ThrowsAsync<ArgumentException>(() => isPrivate
            ? session.PutKeyAsync(keyReference, privateKey, KeyReplacement.New, token)
            : session.PutKeyAsync(keyReference, ECPublicKey.CreateFromECDiffieHellman(ecdh), KeyReplacement.New, token));

        Assert.Equal(isPrivate ? "privateKey" : "publicKey", exception.ParamName);
        Assert.Equal(commandCount, connection.TransmittedCommands.Count);
    }

    private static async Task<SecurityDomainSession> CreateSessionAsync(
        RecordingSmartCardConnection connection,
        FirmwareVersion? firmwareVersion = null) =>
        await SecurityDomainSession.CreateAsync(connection,
            new SessionCreationOptions { FirmwareVersionOverride = firmwareVersion },
            TestContext.Current.CancellationToken);

    private static byte[] ConcatenateCommandData(IEnumerable<byte[]> shortCommands) =>
        [.. shortCommands.SelectMany(command => command[5..(5 + command[4])])];

    private static byte[] Wrap(byte[] dek, byte[] data)
    {
        using var aes = Aes.Create();
        aes.Key = dek;
        return aes.EncryptCbc(data, new byte[16], PaddingMode.None);
    }

    private static byte[] Kcv(byte[] key)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        byte[] ones = new byte[16];
        ones.AsSpan().Fill(0x01);
        return aes.EncryptEcb(ones, PaddingMode.None)[..3];
    }

    private static byte[] Unpad(byte[]? padded)
    {
        Assert.NotNull(padded);
        int end = Array.LastIndexOf(padded, (byte)0x80);
        Assert.All(padded[(end + 1)..], value => Assert.Equal(0, value));
        return padded[..end];
    }

    private static X509Certificate2 CreateCertificate(string commonName)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={commonName}", key, HashAlgorithmName.SHA256);
        return request.CreateSelfSigned(
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero));
    }

    private static byte[] CreateCertificateData(string commonName)
    {
        using var certificate = CreateCertificate(commonName);
        return certificate.RawData;
    }
}