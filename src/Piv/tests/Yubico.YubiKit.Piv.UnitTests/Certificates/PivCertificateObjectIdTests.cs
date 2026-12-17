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

using System.Buffers.Binary;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Utilities;
using Yubico.YubiKit.Piv.Backends;
using Yubico.YubiKit.Piv.Certificates;
using Yubico.YubiKit.Tests.Shared;

namespace Yubico.YubiKit.Piv.UnitTests.Certificates;

/// <summary>
/// Exact-value coverage for the <c>Slot</c> to PIV certificate data-object-id mapping in
/// <see cref="CertificateProtocol.GetCertificateObjectId(Slot)"/>. Each mapped slot arm
/// asserts the specific <see cref="DataObject"/> constant it must resolve to, so that changing
/// any single arm's mapping fails a test.
/// </summary>
public class PivCertificateObjectIdTests
{
    [Theory]
    [InlineData(Slot.Authentication, DataObject.Authentication)]
    [InlineData(Slot.Signature, DataObject.Signature)]
    [InlineData(Slot.KeyManagement, DataObject.KeyManagement)]
    [InlineData(Slot.CardAuthentication, DataObject.CardAuthentication)]
    [InlineData(Slot.Attestation, DataObject.Attestation)]
    [InlineData(Slot.Retired1, DataObject.Retired1)]
    [InlineData(Slot.Retired2, DataObject.Retired2)]
    [InlineData(Slot.Retired3, DataObject.Retired3)]
    [InlineData(Slot.Retired4, DataObject.Retired4)]
    [InlineData(Slot.Retired5, DataObject.Retired5)]
    [InlineData(Slot.Retired6, DataObject.Retired6)]
    [InlineData(Slot.Retired7, DataObject.Retired7)]
    [InlineData(Slot.Retired8, DataObject.Retired8)]
    [InlineData(Slot.Retired9, DataObject.Retired9)]
    [InlineData(Slot.Retired10, DataObject.Retired10)]
    [InlineData(Slot.Retired11, DataObject.Retired11)]
    [InlineData(Slot.Retired12, DataObject.Retired12)]
    [InlineData(Slot.Retired13, DataObject.Retired13)]
    [InlineData(Slot.Retired14, DataObject.Retired14)]
    [InlineData(Slot.Retired15, DataObject.Retired15)]
    [InlineData(Slot.Retired16, DataObject.Retired16)]
    [InlineData(Slot.Retired17, DataObject.Retired17)]
    [InlineData(Slot.Retired18, DataObject.Retired18)]
    [InlineData(Slot.Retired19, DataObject.Retired19)]
    [InlineData(Slot.Retired20, DataObject.Retired20)]
    public void GetCertificateObjectId_MappedSlot_ReturnsExpectedObjectId(Slot slot, int expectedObjectId)
    {
        int actual = CertificateProtocol.GetCertificateObjectId(slot);

        Assert.Equal(expectedObjectId, actual);
    }

    [Fact]
    public void GetCertificateObjectId_UnmappedSlot_ThrowsArgumentExceptionWithSlotSpecificMessage()
    {
        var slot = (Slot)0x00;

        var exception = Assert.Throws<ArgumentException>(() => CertificateProtocol.GetCertificateObjectId(slot));

        Assert.Equal("slot", exception.ParamName);
        Assert.StartsWith("Slot 0x00 does not support certificates", exception.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("7100")]
    [InlineData("710100")]
    [InlineData("710102")]
    public async Task GetCertificateAsync_AdmitsDerOnlyForUncompressedMode(string certInfo)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=PIV unit test", key, HashAlgorithmName.SHA256);
        using var expected = request.CreateSelfSigned(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddDays(1));
        var backend = new CertificateBackend(expected.RawData, Convert.FromHexString(certInfo));
        var token = TestContext.Current.CancellationToken;

        if (certInfo == "710102")
        {
            await Assert.ThrowsAsync<NotSupportedException>(() =>
                CertificateProtocol.GetCertificateAsync(backend, Slot.Authentication, token));
            return;
        }

        using var actual = await CertificateProtocol.GetCertificateAsync(backend, Slot.Authentication, token);
        Assert.NotNull(actual);
        Assert.Equal(expected.RawData, actual.RawData);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    public async Task GetCertificateAsync_ReadsCompressedDerAndChecksNetIdLength(bool netId, int lengthDelta)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=PIV unit test", key, HashAlgorithmName.SHA256);
        using var expected = request.CreateSelfSigned(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddDays(1));
        var backend = new CertificateBackend(Compress(expected.RawData, netId, lengthDelta), [0x71, 0x01, 0x01]);
        var token = TestContext.Current.CancellationToken;

        if (lengthDelta != 0)
        {
            await Assert.ThrowsAsync<BadResponseException>(() =>
                CertificateProtocol.GetCertificateAsync(backend, Slot.Authentication, token));
            return;
        }

        using var actual = await CertificateProtocol.GetCertificateAsync(backend, Slot.Authentication, token);
        Assert.NotNull(actual);
        Assert.Equal(expected.RawData, actual.RawData);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetCertificateAsync_StopsHighExpansionBeforeLoadingCertificate(bool netId)
    {
        var backend = new CertificateBackend(Compress(new byte[64 * 1024 + 1], netId), [0x71, 0x01, 0x01]);

        var failure = await Assert.ThrowsAsync<BadResponseException>(() =>
            CertificateProtocol.GetCertificateAsync(backend, Slot.Authentication, TestContext.Current.CancellationToken));

        Assert.Contains("64 KiB", failure.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetCertificateAsync_CorruptCompressedData_ThrowsBadResponseExceptionWithDecoderError(bool netId)
    {
        byte[] compressed = Compress(new byte[256], netId);
        int header = netId ? 4 : 0;
        compressed.AsSpan(header, compressed.Length - header).Fill(0xFF);
        var backend = new CertificateBackend(compressed, [0x71, 0x01, 0x01]);

        var failure = await Assert.ThrowsAsync<BadResponseException>(() =>
            CertificateProtocol.GetCertificateAsync(backend, Slot.Authentication, TestContext.Current.CancellationToken));

        Assert.IsType<InvalidDataException>(failure.InnerException);
    }

    [Fact]
    public async Task GetCertificateAsync_CanceledBeforeDecompression_ThrowsOperationCanceledException()
    {
        var backend = new CertificateBackend(Compress(new byte[256], netId: false), [0x71, 0x01, 0x01]);
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            CertificateProtocol.GetCertificateAsync(backend, Slot.Authentication, canceled.Token));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetCertificateAsync_InvalidCertificate_ThrowsBadResponseExceptionWithDecoderError(bool isCompressed)
    {
        byte[] notCertificate = [0x30, 0x03, 0x02, 0x01, 0x01];
        var backend = new CertificateBackend(
            isCompressed ? Compress(notCertificate, netId: false) : notCertificate, [0x71, 0x01, isCompressed ? (byte)1 : (byte)0]);

        var failure = await Assert.ThrowsAsync<BadResponseException>(() =>
            CertificateProtocol.GetCertificateAsync(backend, Slot.Authentication, TestContext.Current.CancellationToken));

        Assert.IsAssignableFrom<CryptographicException>(failure.InnerException);
    }

    [Fact]
    public async Task StoreCertificateAsync_LargeCertificate_SendsTwoByteLengths()
    {
        using var expected = CreateRsaCertificate();
        byte[] der = expected.RawData;
        Assert.InRange(der.Length, 256, 1856);
        var backend = new ScriptedBackend();

        await CertificateProtocol.StoreCertificateAsync(backend, Slot.Signature, expected,
            CertificateCompression.Automatic, TestContext.Current.CancellationToken);

        int objectLength = 4 + der.Length + 3 + 2;
        byte[] expectedData =
        [
            0x5C, 0x03, 0x5F, 0xC1, 0x0A,
            0x53, 0x82, (byte)(objectLength >> 8), (byte)objectLength,
            0x70, 0x82, (byte)(der.Length >> 8), (byte)der.Length, .. der,
            0x71, 0x01, 0x00,
            0xFE, 0x00
        ];
        var command = Assert.Single(backend.Commands);
        Assert.Equal(0xDB, command.Ins);
        Assert.Equal(Convert.ToHexString(expectedData), Convert.ToHexString(backend.SentData[0]));
    }

    [Fact]
    public async Task StoreCertificateAsync_AlwaysCompress_MarksCertificateCompressed()
    {
        using var expected = CreateRsaCertificate();
        var backend = new ScriptedBackend();

        await CertificateProtocol.StoreCertificateAsync(backend, Slot.Authentication, expected,
            CertificateCompression.Always, TestContext.Current.CancellationToken);

        byte[] compressed;
        byte[] info;
        byte[] lrc;
        {
            var command = new TlvReader(backend.SentData[0]);
            Assert.Equal([0x5F, 0xC1, 0x05], command.ReadValue(0x5C).ToArray());
            var certificateObject = new TlvReader(command.ReadValue(0x53));
            command.ThrowIfNotEmpty();
            compressed = certificateObject.ReadValue(0x70).ToArray();
            info = certificateObject.ReadValue(0x71).ToArray();
            lrc = certificateObject.ReadValue(0xFE).ToArray();
            certificateObject.ThrowIfNotEmpty();
        }

        Assert.Equal([0x01], info);
        Assert.Empty(lrc);
        using var input = new MemoryStream(compressed);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        await gzip.CopyToAsync(output, TestContext.Current.CancellationToken);
        Assert.Equal(expected.RawData, output.ToArray());
    }

    [Fact]
    public async Task GetCertificateAsync_RepeatedCertificateTag_UsesLastOne()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=PIV unit test", key, HashAlgorithmName.SHA256);
        using var expected = request.CreateSelfSigned(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddDays(1));
        byte[] objectData;
        using (var writer = new TlvWriter())
        {
            using (writer.PushNested(0x53))
            {
                writer.Write(0x70, [0xAA]);
                writer.Write(0x71, [0x00]);
                writer.Write(0x70, expected.RawData);
                writer.Write(0xFE, []);
            }

            objectData = writer.Encode();
        }

        var backend = new ScriptedBackend([.. objectData, 0x90, 0x00]);

        using var actual = await CertificateProtocol.GetCertificateAsync(backend, Slot.Authentication, TestContext.Current.CancellationToken);

        Assert.NotNull(actual);
        Assert.Equal(expected.RawData, actual.RawData);
    }

    [Theory]
    [InlineData("70820100AABB")]   // certificate shorter than its length
    [InlineData("7003AABBCC71")]   // info length missing
    [InlineData("7080AABB0000")]   // indefinite length
    public async Task GetCertificateAsync_MalformedObject_ThrowsBadResponseException(string objectHex)
    {
        byte[] objectData = Convert.FromHexString(objectHex);
        var backend = new ScriptedBackend([0x53, (byte)objectData.Length, .. objectData, 0x90, 0x00]);

        await Assert.ThrowsAsync<BadResponseException>(() =>
            CertificateProtocol.GetCertificateAsync(backend, Slot.Authentication, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task StoreCertificateAsync_NeverWithCertificateAboveThreshold_StoresDer()
    {
        using var expected = CreateLargeCertificate();
        Assert.True(expected.RawData.Length > 1856);
        var backend = new ScriptedBackend();

        await CertificateProtocol.StoreCertificateAsync(backend, Slot.Authentication, expected,
            CertificateCompression.Never, TestContext.Current.CancellationToken);

        var (certificate, info) = ReadStoredCertificate(backend.SentData[0]);
        Assert.Equal([0x00], info);
        Assert.Equal(expected.RawData, certificate);
    }

    [Fact]
    public async Task StoreCertificateAsync_AutomaticWithCertificateAboveThreshold_Compresses()
    {
        using var expected = CreateLargeCertificate();
        var backend = new ScriptedBackend();

        await CertificateProtocol.StoreCertificateAsync(backend, Slot.Authentication, expected,
            CertificateCompression.Automatic, TestContext.Current.CancellationToken);

        var (_, info) = ReadStoredCertificate(backend.SentData[0]);
        Assert.Equal([0x01], info);
    }

    [Fact]
    public async Task StoreCertificateAsync_AutomaticWithCertificateAtOrBelowThreshold_StoresDer()
    {
        using var expected = CreateRsaCertificate();
        Assert.True(expected.RawData.Length <= 1856);
        var backend = new ScriptedBackend();

        await CertificateProtocol.StoreCertificateAsync(backend, Slot.Authentication, expected,
            CertificateCompression.Automatic, TestContext.Current.CancellationToken);

        var (certificate, info) = ReadStoredCertificate(backend.SentData[0]);
        Assert.Equal([0x00], info);
        Assert.Equal(expected.RawData, certificate);
    }

    [Fact]
    public async Task StoreCertificateAsync_UndefinedCompression_ThrowsBeforeTransmitting()
    {
        using var expected = CreateRsaCertificate();
        var backend = new ScriptedBackend();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => CertificateProtocol.StoreCertificateAsync(
            backend, Slot.Authentication, expected, (CertificateCompression)3, TestContext.Current.CancellationToken));

        Assert.Empty(backend.Commands);
    }

    [Fact]
    public async Task PivSessionStoreCertificateAsync_DefaultCompressionAboveThreshold_StoresDer()
    {
        using var expected = CreateLargeCertificate();
        Assert.True(expected.RawData.Length > 1856);
        byte[] ok = [0x90, 0x00];
        await using var connection = new RecordingSmartCardConnection([ok, [5, 7, 0, .. ok],
            [0x01, 0x01, 0x0A, 0x02, 0x02, 0x00, 0x00, 0x05, 0x01, 0x01, .. ok], .. Enumerable.Repeat(ok, 16)]);
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);
        MarkAuthenticated(session);

        await session.StoreCertificateAsync(Slot.Authentication, expected, cancellationToken: TestContext.Current.CancellationToken);

        var (certificate, info) = ReadStoredCertificate(PutDataPayload(connection));
        Assert.Equal([0x00], info);
        Assert.Equal(expected.RawData, certificate);
    }

    [Theory]
    [InlineData(1856, 0x00)]
    [InlineData(1857, 0x01)]
    public async Task StoreCertificateAsync_AutomaticAtThresholdBoundary_CompressesOnlyAbove(int derLength, byte expectedInfo)
    {
        using var expected = CreateCertificateOfLength(derLength);
        var backend = new ScriptedBackend();

        await CertificateProtocol.StoreCertificateAsync(backend, Slot.Authentication, expected,
            CertificateCompression.Automatic, TestContext.Current.CancellationToken);

        var (_, info) = ReadStoredCertificate(backend.SentData[0]);
        Assert.Equal([expectedInfo], info);
    }

    [Fact]
    public void CertificateCompression_Values_MatchApprovedEncoding()
    {
        Assert.Equal(0, (int)CertificateCompression.Never);
        Assert.Equal(1, (int)CertificateCompression.Always);
        Assert.Equal(2, (int)CertificateCompression.Automatic);
    }

    private static (byte[] Certificate, byte[] Info) ReadStoredCertificate(byte[] putData)
    {
        var command = new TlvReader(putData);
        _ = command.ReadValue(0x5C);
        var certificateObject = new TlvReader(command.ReadValue(0x53));
        byte[] certificate = certificateObject.ReadValue(0x70).ToArray();
        byte[] info = certificateObject.ReadValue(0x71).ToArray();
        return (certificate, info);
    }

    private static X509Certificate2 CreateLargeCertificate()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=PIV unit test above the compression threshold", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509Extension("1.3.6.1.4.1.41482.99", new byte[1200], critical: false));
        return request.CreateSelfSigned(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddDays(1));
    }

    /// <summary>
    /// Creates an RSA-2048 certificate whose DER encoding is exactly <paramref name="length"/> bytes. The
    /// serial number and validity are fixed and RSA PKCS#1 signatures have a fixed length, so one
    /// measurement tells how much to grow the opaque extension.
    /// </summary>
    private static X509Certificate2 CreateCertificateOfLength(int length)
    {
        using var key = RSA.Create(2048);
        var generator = X509SignatureGenerator.CreateForRSA(key, RSASignaturePadding.Pkcs1);
        int padding = length - 600;
        using (var measured = Create(padding))
            padding += length - measured.RawData.Length;

        var certificate = Create(padding);
        Assert.Equal(length, certificate.RawData.Length);
        return certificate;

        X509Certificate2 Create(int extensionLength)
        {
            var subject = new X500DistinguishedName("CN=PIV unit test at the compression threshold");
            var request = new CertificateRequest(subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            request.CertificateExtensions.Add(new X509Extension("1.3.6.1.4.1.41482.99", new byte[extensionLength], critical: false));
            return request.Create(subject, generator, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddDays(1), [0x01, 0x23, 0x45, 0x67]);
        }
    }

    /// <summary>Joins the data fields of the PUT DATA commands sent after session setup.</summary>
    private static byte[] PutDataPayload(RecordingSmartCardConnection connection)
    {
        var payload = new List<byte>();
        foreach (byte[] command in connection.TransmittedCommands.Skip(3).Where(c => c[1] == 0xDB))
        {
            bool isExtended = command[4] == 0 && command.Length > 7;
            int length = isExtended ? (command[5] << 8) | command[6] : command[4];
            payload.AddRange(command.AsSpan(isExtended ? 7 : 5, length).ToArray());
        }

        return [.. payload];
    }

    private static void MarkAuthenticated(PivSession session) =>
        (typeof(PivSession).GetField("_isAuthenticated", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("PIV test seam not found.")).SetValue(session, true);

    private static X509Certificate2 CreateRsaCertificate()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=PIV unit test with a two-byte length", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return request.CreateSelfSigned(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddDays(1));
    }

    private static byte[] Compress(byte[] input, bool netId, int lengthDelta = 0)
    {
        using var output = new MemoryStream();
        if (netId)
        {
            Span<byte> header = [0x01, 0x00, 0x00, 0x00];
            BinaryPrimitives.WriteUInt16LittleEndian(header[2..], unchecked((ushort)(input.Length + lengthDelta)));
            output.Write(header);
        }

        using (Stream encoder = netId
            ? new ZLibStream(output, CompressionMode.Compress, leaveOpen: true)
            : new GZipStream(output, CompressionMode.Compress, leaveOpen: true))
        {
            encoder.Write(input);
        }

        return output.ToArray();
    }

    private sealed class CertificateBackend(byte[] certificate, byte[] certInfo) : IBackend
    {
        public Task<Initialization> ReadInitialStateAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApduResponse> SendAsync(
            ApduCommand command,
            bool throwOnError = true,
            CancellationToken cancellationToken = default)
        {
            Assert.Equal(0xCB, command.Ins);
            using var writer = new TlvWriter();
            writer.Write(0x70, certificate);
            writer.WriteRaw(certInfo);
            writer.Write(0xFE, []);
            return Task.FromResult(new ApduResponse(writer.Encode(), unchecked((short)0x9000)));
        }
    }
}