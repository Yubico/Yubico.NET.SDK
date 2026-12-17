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

using NSubstitute;
using System.Formats.Cbor;
using System.Reflection;
using System.Security.Cryptography;
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Ctap2.CredentialManagement;
using Yubico.YubiKit.Ctap2.Credentials;
using Yubico.YubiKit.Ctap2.Pin;

namespace Yubico.YubiKit.Ctap2.UnitTests.CredentialManagement;

/// <summary>
/// Mock-wire checks for selected credential-management request fields, enumeration and owned views.
/// </summary>
/// <remarks>
/// Enumeration tests match every request before returning the corresponding response.
/// Cancellation/decode failures assert propagation and unchanged supplied responses, not
/// observed clearing of inaccessible local entries or device recovery. Update-user transcripts
/// are not covered. The fake's version-2/16-byte tags are artificial and do not qualify protocol 2.
/// </remarks>
public sealed class CredentialManagementWireTests
{
    private readonly ICtap2Session _session = Substitute.For<ICtap2Session>();
    private readonly WirePinUvAuthProtocol _protocol = new();
    private readonly byte[] _pinUvAuthToken = [0x01, 0x02, 0x03, 0x04];
    private static readonly byte[] SiblingToken = [.. Enumerable.Range(1, 32).Select(value => (byte)value)];

    [Fact]
    public void CredentialManagement_ExposesExactlyOnePublicConstructor_TakingICtap2Session()
    {
        var constructor = Assert.Single(
            typeof(Yubico.YubiKit.Ctap2.CredentialManagement.CredentialManagement)
                .GetConstructors(BindingFlags.Public | BindingFlags.Instance));

        Assert.Equal(typeof(ICtap2Session), constructor.GetParameters()[0].ParameterType);
    }

    [Fact]
    public async Task DisposedHelper_RejectsOperationsWithoutSendingOrReleasingBorrowedDependencies()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var protocol = new PinUvAuthProtocolV1();
        _session.SendCborRequestAsync(Arg.Any<ReadOnlyMemory<byte>>(), cancellationToken)
            .Returns(CreateCredentialMetadataResponse());
        byte[] token = Enumerable.Repeat((byte)1, 32).ToArray();
        var helper = new Yubico.YubiKit.Ctap2.CredentialManagement.CredentialManagement(_session, protocol, token);
        var descriptor = new PublicKeyCredentialDescriptor(new byte[] { 1 });
        var user = new PublicKeyCredentialUserEntity(new byte[] { 2 }, "name", "Name");

        helper.Dispose();
        helper.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => helper.GetCredentialsMetadataAsync(cancellationToken));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => helper.EnumerateRelyingPartiesAsync(cancellationToken));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => helper.EnumerateCredentialsAsync(new byte[32], cancellationToken));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => helper.DeleteCredentialAsync(descriptor, cancellationToken));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => helper.UpdateUserInformationAsync(descriptor, user, cancellationToken));
        Assert.Empty(_session.ReceivedCalls());
        Assert.Equal(16, protocol.Authenticate(new byte[32], new byte[] { 1 }).Length);
        Assert.All(token, value => Assert.Equal(1, value));
    }

    [Fact]
    public async Task GetCredentialsMetadataAsync_SendsCanonicalCredentialManagementRequest()
    {
        byte[]? capturedRequest = null;
        _session.SendCborRequestAsync(
                Arg.Do<ReadOnlyMemory<byte>>(request => capturedRequest = request.ToArray()),
                Arg.Any<CancellationToken>())
            .Returns(CreateCredentialMetadataResponse());

        using var credentialManagement = new Yubico.YubiKit.Ctap2.CredentialManagement.CredentialManagement(
            _session,
            _protocol,
            _pinUvAuthToken);

        await credentialManagement.GetCredentialsMetadataAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(capturedRequest);
        Assert.Equal(CtapCommand.CredentialManagement, capturedRequest[0]);
        var reader = CborPayloadReader(capturedRequest);
        Assert.Equal(3, reader.ReadStartMap());
        Assert.Equal(1, reader.ReadInt32());
        Assert.Equal(CredManagementSubCommand.GetCredsMetadata, reader.ReadInt32());
        Assert.Equal(3, reader.ReadInt32());
        Assert.Equal(_protocol.Version, reader.ReadInt32());
        Assert.Equal(4, reader.ReadInt32());
        Assert.Equal(_protocol.AuthenticationTagLength, reader.ReadByteString().Length);
        reader.ReadEndMap();
    }

    [Fact]
    public async Task DeleteCredentialAsync_SendsCanonicalCredentialManagementRequest()
    {
        byte[]? capturedRequest = null;
        _session.SendCborRequestAsync(
                Arg.Do<ReadOnlyMemory<byte>>(request => capturedRequest = request.ToArray()),
                Arg.Any<CancellationToken>())
            .Returns(ReadOnlyMemory<byte>.Empty);

        using var credentialManagement = new Yubico.YubiKit.Ctap2.CredentialManagement.CredentialManagement(
            _session,
            _protocol,
            _pinUvAuthToken);

        await credentialManagement.DeleteCredentialAsync(
            new PublicKeyCredentialDescriptor(new byte[] { 0xA1, 0xA2 }),
            TestContext.Current.CancellationToken);

        Assert.NotNull(capturedRequest);
        Assert.Equal(CtapCommand.CredentialManagement, capturedRequest[0]);
        var reader = CborPayloadReader(capturedRequest);
        Assert.Equal(4, reader.ReadStartMap());
        Assert.Equal(1, reader.ReadInt32());
        Assert.Equal(CredManagementSubCommand.DeleteCredential, reader.ReadInt32());
        Assert.Equal(2, reader.ReadInt32());
        AssertCredentialIdParam(reader, [0xA1, 0xA2]);
        Assert.Equal(3, reader.ReadInt32());
        Assert.Equal(_protocol.Version, reader.ReadInt32());
        Assert.Equal(4, reader.ReadInt32());
        Assert.Equal(_protocol.AuthenticationTagLength, reader.ReadByteString().Length);
        reader.ReadEndMap();
    }

    [Fact]
    public async Task EnumerateRelyingPartiesAsync_ReturnsReportedTotalAndPreservesOrder()
    {
        ExpectInventoryTrace(
            [.. Convert.FromHexString("0AA3010203020450"), .. new byte[16]],
            [0x0A, 0xA1, 0x01, 0x03],
            CreateRelyingPartyResponse("first.example", total: 3),
            CreateRelyingPartyResponse("second.example"),
            CreateRelyingPartyResponse("third.example"));

        using var credentialManagement = new Yubico.YubiKit.Ctap2.CredentialManagement.CredentialManagement(
            _session,
            _protocol,
            _pinUvAuthToken);

        var result = await credentialManagement.EnumerateRelyingPartiesAsync(TestContext.Current.CancellationToken);

        Assert.Equal(3, result.ReportedTotal);
        Assert.Equal(["first.example", "second.example", "third.example"], result.RelyingParties.Select(rp => rp.RelyingParty.Id));
        Assert.Equal(3, result.RelyingParties[0].TotalRpCount);
        Assert.Null(result.RelyingParties[1].TotalRpCount);
        Assert.Null(result.RelyingParties[2].TotalRpCount);
        var mutableView = Assert.IsAssignableFrom<IList<RelyingPartyInfo>>(result.RelyingParties);
        Assert.True(mutableView.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => mutableView.Add(result.RelyingParties[0]));
        await _session.Received(3).SendCborRequestAsync(
            Arg.Any<ReadOnlyMemory<byte>>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task EnumerateCredentialsAsync_ReturnsReportedTotalAndPreservesOrder()
    {
        byte[] rpHash = [0xA5, .. new byte[31]];
        ExpectInventoryTrace(
            [.. Convert.FromHexString("0AA4010402A1015820"), .. rpHash, 0x03, 0x02, 0x04, 0x50, .. new byte[16]],
            [0x0A, 0xA1, 0x01, 0x05],
            CreateStoredCredentialResponse(0x11, total: 3),
            CreateStoredCredentialResponse(0x22),
            CreateStoredCredentialResponse(0x33));

        using var credentialManagement = new Yubico.YubiKit.Ctap2.CredentialManagement.CredentialManagement(
            _session,
            _protocol,
            _pinUvAuthToken);

        using var result = await credentialManagement.EnumerateCredentialsAsync(
            rpHash,
            TestContext.Current.CancellationToken);

        Assert.Equal(3, result.ReportedTotal);
        Assert.Equal([0x11, 0x22, 0x33], result.Credentials.Select(credential => credential.CredentialId.Id.Span[0]));
        Assert.Equal(3, result.Credentials[0].TotalCredentials);
        Assert.Null(result.Credentials[1].TotalCredentials);
        Assert.Null(result.Credentials[2].TotalCredentials);
        var mutableView = Assert.IsAssignableFrom<IList<StoredCredentialInfo>>(result.Credentials);
        Assert.True(mutableView.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => mutableView.Add(result.Credentials[0]));
        ReadOnlyMemory<byte>[] capturedRawData = result.Credentials.Select(credential => credential.RawData).ToArray();
        result.Dispose();
        Assert.All(capturedRawData, rawData => Assert.All(rawData.ToArray(), value => Assert.Equal(0, value)));
        Assert.All(result.Credentials, credential =>
            Assert.Throws<ObjectDisposedException>(() => _ = credential.RawData));
        await _session.Received(3).SendCborRequestAsync(
            Arg.Any<ReadOnlyMemory<byte>>(),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData(-1)]
    [InlineData(65536)]
    [InlineData(int.MaxValue)]
    public async Task Enumerations_WithInvalidBeginTotal_StopWithoutContinuation(int? reportedTotal)
    {
        var ct = TestContext.Current.CancellationToken;
        _session.SendCborRequestAsync(default, ct).ReturnsForAnyArgs(
            CreateStoredCredentialResponse(0x11, reportedTotal),
            CreateRelyingPartyResponse("example.com", reportedTotal));

        using var credentialManagement = new Yubico.YubiKit.Ctap2.CredentialManagement.CredentialManagement(
            _session,
            _protocol,
            _pinUvAuthToken);

        await Assert.ThrowsAsync<BadResponseException>(
            () => credentialManagement.EnumerateCredentialsAsync(new byte[32], ct));
        await Assert.ThrowsAsync<BadResponseException>(
            () => credentialManagement.EnumerateRelyingPartiesAsync(ct));

        await _session.Received(2).SendCborRequestAsync(Arg.Any<ReadOnlyMemory<byte>>(), ct);
    }

    // An empty store can answer enumerateRPsBegin with success and totalRPs = 0 instead of
    // NoCredentials; the prototype command defines no NoCredentials rule for that subcommand.
    [Theory]
    [InlineData(false, "A10500")]
    [InlineData(true, "A10500")]
    [InlineData(false, "A303A16269646B6578616D706C652E636F6D04582000000000000000000000000000000000000000000000000000000000000000000500")]
    [InlineData(true, "A303A16269646B6578616D706C652E636F6D04582000000000000000000000000000000000000000000000000000000000000000000500")]
    public async Task EnumerateRelyingPartiesAsync_WhenBeginReportsZeroTotal_ReturnsEmptyResult(
        bool usePreviewCommand, string beginResponse)
    {
        var ct = TestContext.Current.CancellationToken;
        _session.SendCborRequestAsync(default, ct).ReturnsForAnyArgs(
            (ReadOnlyMemory<byte>)Convert.FromHexString(beginResponse));
        using var credentialManagement = new Yubico.YubiKit.Ctap2.CredentialManagement.CredentialManagement(
            _session, _protocol, _pinUvAuthToken, usePreviewCommand);

        var result = await credentialManagement.EnumerateRelyingPartiesAsync(ct);

        Assert.Empty(result.RelyingParties);
        Assert.Equal(0, result.ReportedTotal);
        await _session.Received(1).SendCborRequestAsync(Arg.Any<ReadOnlyMemory<byte>>(), ct);
    }

    [Fact]
    public async Task EnumerateRelyingPartiesAsync_WhenBeginReportsPositiveTotalWithoutRelyingParty_Throws()
    {
        var ct = TestContext.Current.CancellationToken;
        _session.SendCborRequestAsync(default, ct).ReturnsForAnyArgs(
            (ReadOnlyMemory<byte>)Convert.FromHexString("A10501"));
        using var credentialManagement = new Yubico.YubiKit.Ctap2.CredentialManagement.CredentialManagement(
            _session, _protocol, _pinUvAuthToken, usePreviewCommand: true);

        await Assert.ThrowsAsync<BadResponseException>(() => credentialManagement.EnumerateRelyingPartiesAsync(ct));

        await _session.Received(1).SendCborRequestAsync(Arg.Any<ReadOnlyMemory<byte>>(), ct);
    }

    // Both specifications require NoCredentials for an RP without credentials, so a successful
    // enumerateCredentialsBegin reporting totalCredentials = 0 stays malformed.
    [Theory]
    [InlineData("A10900")]
    [InlineData(null)]
    public async Task EnumerateCredentialsAsync_WhenBeginReportsZeroTotal_Throws(string? beginResponse)
    {
        var ct = TestContext.Current.CancellationToken;
        ReadOnlyMemory<byte> response = beginResponse is null
            ? CreateStoredCredentialResponse(0x11, total: 0)
            : Convert.FromHexString(beginResponse);
        _session.SendCborRequestAsync(default, ct).ReturnsForAnyArgs(response);
        using var credentialManagement = new Yubico.YubiKit.Ctap2.CredentialManagement.CredentialManagement(
            _session, _protocol, _pinUvAuthToken, usePreviewCommand: true);

        await Assert.ThrowsAsync<BadResponseException>(
            () => credentialManagement.EnumerateCredentialsAsync(new byte[32], ct));

        await _session.Received(1).SendCborRequestAsync(Arg.Any<ReadOnlyMemory<byte>>(), ct);
    }

    [Fact]
    public async Task EnumerateCredentialsAsync_WithMalformedRpHash_DoesNotSend()
    {
        using var helper = new Yubico.YubiKit.Ctap2.CredentialManagement.CredentialManagement(
            _session, _protocol, _pinUvAuthToken);

        await Assert.ThrowsAsync<ArgumentException>("rpIdHash", () =>
            helper.EnumerateCredentialsAsync(new byte[31], TestContext.Current.CancellationToken));

        Assert.Empty(_session.ReceivedCalls());
    }

    [Fact]
    public async Task EnumerateCredentialsAsync_WhenNoCredentials_ReturnsEmptyResultWithNullTotal()
    {
        _session.SendCborRequestAsync(default, TestContext.Current.CancellationToken).ReturnsForAnyArgs<ReadOnlyMemory<byte>>(
            _ => throw new CtapException(CtapStatus.NoCredentials));

        using var credentialManagement = new Yubico.YubiKit.Ctap2.CredentialManagement.CredentialManagement(
            _session,
            _protocol,
            _pinUvAuthToken);

        using var result = await credentialManagement.EnumerateCredentialsAsync(
            new byte[32],
            TestContext.Current.CancellationToken);

        Assert.Empty(result.Credentials);
        Assert.Null(result.ReportedTotal);
        result.Dispose();
        result.Dispose();
    }

    [Fact]
    public async Task EnumerateCredentialsAsync_WhenContinuationIsCancelled_PropagatesCancellationAndLeavesResponsesUnchanged()
    {
        ReadOnlyMemory<byte> firstResponse = CreateStoredCredentialResponse(0x11, total: 2);
        byte[] expectedFirstResponse = firstResponse.ToArray();
        _session.SendCborRequestAsync(default, TestContext.Current.CancellationToken).ReturnsForAnyArgs(
            _ => Task.FromResult(firstResponse),
            _ => throw new OperationCanceledException(TestContext.Current.CancellationToken));

        using var credentialManagement = new Yubico.YubiKit.Ctap2.CredentialManagement.CredentialManagement(
            _session,
            _protocol,
            _pinUvAuthToken);

        await Assert.ThrowsAsync<OperationCanceledException>(() => credentialManagement.EnumerateCredentialsAsync(
            new byte[32],
            TestContext.Current.CancellationToken));

        Assert.Equal(expectedFirstResponse, firstResponse.ToArray());
    }

    [Fact]
    public async Task EnumerateCredentialsAsync_WhenContinuationCannotBeDecoded_PropagatesAndLeavesResponsesUnchanged()
    {
        ReadOnlyMemory<byte> firstResponse = CreateStoredCredentialResponse(0x11, total: 2);
        byte[] expectedFirstResponse = firstResponse.ToArray();
        ReadOnlyMemory<byte> malformedResponse = new byte[] { 0xA1, 0x06, 0xA0 };
        byte[] expectedMalformedResponse = malformedResponse.ToArray();
        _session.SendCborRequestAsync(default, TestContext.Current.CancellationToken).ReturnsForAnyArgs(
            firstResponse,
            malformedResponse);

        using var credentialManagement = new Yubico.YubiKit.Ctap2.CredentialManagement.CredentialManagement(
            _session,
            _protocol,
            _pinUvAuthToken);

        var exception = await Assert.ThrowsAsync<BadResponseException>(() => credentialManagement.EnumerateCredentialsAsync(
            new byte[32],
            TestContext.Current.CancellationToken));

        Assert.IsType<InvalidOperationException>(exception.InnerException);

        Assert.Equal(expectedFirstResponse, firstResponse.ToArray());
        Assert.Equal(expectedMalformedResponse, malformedResponse.ToArray());
    }

    [Fact]
    public async Task EnumerateRelyingPartiesAsync_NonNoCredentialsFailure_Propagates()
    {
        _session.SendCborRequestAsync(default, TestContext.Current.CancellationToken).ReturnsForAnyArgs<ReadOnlyMemory<byte>>(
            _ => throw new CtapException(CtapStatus.InvalidCbor));

        using var credentialManagement = new Yubico.YubiKit.Ctap2.CredentialManagement.CredentialManagement(
            _session,
            _protocol,
            _pinUvAuthToken);

        var exception = await Assert.ThrowsAsync<CtapException>(
            () => credentialManagement.EnumerateRelyingPartiesAsync(TestContext.Current.CancellationToken));

        Assert.Equal(CtapStatus.InvalidCbor, exception.Status);
    }

    // The expected requests match python-fido2's CredentialManagement output for PIN/UV auth
    // protocol 1 and a token of bytes 0x01-0x20. Standard and prototype requests differ only in
    // the command byte; the subcommands, CBOR and pinUvAuthParam are identical.
    [Theory]
    [InlineData(false, "0AA3010103010450E8AD8C1D8E445D45F79F2258B38297FC")]
    [InlineData(true, "41A3010103010450E8AD8C1D8E445D45F79F2258B38297FC")]
    public async Task GetCredentialsMetadataAsync_SendsPinnedRequestForSelectedCommand(
        bool usePreviewCommand, string expectedRequest)
    {
        ExpectInventoryTrace(Convert.FromHexString(expectedRequest), [], CreateCredentialMetadataResponse());
        using var protocol = new PinUvAuthProtocolV1();
        using var credentialManagement = new Yubico.YubiKit.Ctap2.CredentialManagement.CredentialManagement(
            _session, protocol, SiblingToken, usePreviewCommand);

        await credentialManagement.GetCredentialsMetadataAsync(TestContext.Current.CancellationToken);

        await _session.Received(1).SendCborRequestAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(false, "0AA3010203010450C3BE13BF45E16A709331A4BF7E37A150", "0AA10103")]
    [InlineData(true, "41A3010203010450C3BE13BF45E16A709331A4BF7E37A150", "41A10103")]
    public async Task EnumerateRelyingPartiesAsync_SendsPinnedRequestsForSelectedCommand(
        bool usePreviewCommand, string expectedBegin, string expectedNext)
    {
        ExpectInventoryTrace(
            Convert.FromHexString(expectedBegin),
            Convert.FromHexString(expectedNext),
            CreateRelyingPartyResponse("first.example", total: 2),
            CreateRelyingPartyResponse("second.example"));
        using var protocol = new PinUvAuthProtocolV1();
        using var credentialManagement = new Yubico.YubiKit.Ctap2.CredentialManagement.CredentialManagement(
            _session, protocol, SiblingToken, usePreviewCommand);

        var result = await credentialManagement.EnumerateRelyingPartiesAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, result.RelyingParties.Count);
    }

    [Theory]
    [InlineData(
        false,
        "0AA4010402A1015820A379A6F6EEAFB9A55E378C118034E2751E682FAB9F2D30AB13D2125586CE1947030104503008D144970E3A029A8D996DD5E128D4",
        "0AA10105")]
    [InlineData(
        true,
        "41A4010402A1015820A379A6F6EEAFB9A55E378C118034E2751E682FAB9F2D30AB13D2125586CE1947030104503008D144970E3A029A8D996DD5E128D4",
        "41A10105")]
    public async Task EnumerateCredentialsAsync_SendsPinnedRequestsForSelectedCommand(
        bool usePreviewCommand, string expectedBegin, string expectedNext)
    {
        ExpectInventoryTrace(
            Convert.FromHexString(expectedBegin),
            Convert.FromHexString(expectedNext),
            CreateStoredCredentialResponse(0x11, total: 2),
            CreateStoredCredentialResponse(0x22));
        using var protocol = new PinUvAuthProtocolV1();
        using var credentialManagement = new Yubico.YubiKit.Ctap2.CredentialManagement.CredentialManagement(
            _session, protocol, SiblingToken, usePreviewCommand);

        using var result = await credentialManagement.EnumerateCredentialsAsync(
            SHA256.HashData("example.com"u8),
            TestContext.Current.CancellationToken);

        Assert.Equal(2, result.Credentials.Count);
    }

    [Theory]
    [InlineData(false, "0AA4010602A102A262696442A1A264747970656A7075626C69632D6B6579030104505A568448597B93FB4124ABC3A647E0D3")]
    [InlineData(true, "41A4010602A102A262696442A1A264747970656A7075626C69632D6B6579030104505A568448597B93FB4124ABC3A647E0D3")]
    public async Task DeleteCredentialAsync_SendsPinnedRequestForSelectedCommand(
        bool usePreviewCommand, string expectedRequest)
    {
        ExpectInventoryTrace(Convert.FromHexString(expectedRequest), [], ReadOnlyMemory<byte>.Empty);
        using var protocol = new PinUvAuthProtocolV1();
        using var credentialManagement = new Yubico.YubiKit.Ctap2.CredentialManagement.CredentialManagement(
            _session, protocol, SiblingToken, usePreviewCommand);

        await credentialManagement.DeleteCredentialAsync(
            new PublicKeyCredentialDescriptor(new byte[] { 0xA1, 0xA2 }),
            TestContext.Current.CancellationToken);

        await _session.Received(1).SendCborRequestAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateUserInformationAsync_WithPreviewCommand_ThrowsWithoutSending()
    {
        using var credentialManagement = new Yubico.YubiKit.Ctap2.CredentialManagement.CredentialManagement(
            _session, _protocol, _pinUvAuthToken, usePreviewCommand: true);

        await Assert.ThrowsAsync<NotSupportedException>(() => credentialManagement.UpdateUserInformationAsync(
            new PublicKeyCredentialDescriptor(new byte[] { 0xA1, 0xA2 }),
            new PublicKeyCredentialUserEntity(new byte[] { 0x02 }, "n", "N"),
            TestContext.Current.CancellationToken));

        Assert.Empty(_session.ReceivedCalls());
    }

    private static CborReader CborPayloadReader(byte[] request) =>
        new(request.AsMemory(1), CborConformanceMode.Ctap2Canonical);

    private void ExpectInventoryTrace(byte[] begin, byte[] next, params ReadOnlyMemory<byte>[] responses)
    {
        int index = 0;
        _session.SendCborRequestAsync(Arg.Any<ReadOnlyMemory<byte>>(), TestContext.Current.CancellationToken)
            .Returns(call =>
            {
                Assert.InRange(index, 0, responses.Length - 1);
                Assert.Equal(index == 0 ? begin : next, call.Arg<ReadOnlyMemory<byte>>().ToArray());
                return responses[index++];
            });
    }

    private static void AssertCredentialIdParam(CborReader reader, byte[] expectedId)
    {
        Assert.Equal(1, reader.ReadStartMap());
        Assert.Equal(2, reader.ReadInt32());
        Assert.Equal(2, reader.ReadStartMap());
        Assert.Equal("id", reader.ReadTextString());
        Assert.Equal(expectedId, reader.ReadByteString());
        Assert.Equal("type", reader.ReadTextString());
        Assert.Equal("public-key", reader.ReadTextString());
        reader.ReadEndMap();
        reader.ReadEndMap();
    }

    private static ReadOnlyMemory<byte> CreateCredentialMetadataResponse()
    {
        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(2);
        writer.WriteInt32(1);
        writer.WriteInt32(1);
        writer.WriteInt32(2);
        writer.WriteInt32(24);
        writer.WriteEndMap();
        return writer.Encode();
    }

    private static ReadOnlyMemory<byte> CreateRelyingPartyResponse(string id, int? total = null)
    {
        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(total.HasValue ? 3 : 2);
        writer.WriteInt32(3);
        writer.WriteStartMap(1);
        writer.WriteTextString("id");
        writer.WriteTextString(id);
        writer.WriteEndMap();
        writer.WriteInt32(4);
        writer.WriteByteString(new byte[32]);
        if (total.HasValue)
        {
            writer.WriteInt32(5);
            writer.WriteInt32(total.Value);
        }
        writer.WriteEndMap();
        return writer.Encode();
    }

    private static ReadOnlyMemory<byte> CreateStoredCredentialResponse(byte credentialId, int? total = null)
    {
        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(total.HasValue ? 4 : 3);
        writer.WriteInt32(6);
        writer.WriteStartMap(1);
        writer.WriteTextString("id");
        writer.WriteByteString([0x01]);
        writer.WriteEndMap();
        writer.WriteInt32(7);
        writer.WriteStartMap(2);
        writer.WriteTextString("id");
        writer.WriteByteString([credentialId]);
        writer.WriteTextString("type");
        writer.WriteTextString("public-key");
        writer.WriteEndMap();
        writer.WriteInt32(8);
        writer.WriteStartMap(0);
        writer.WriteEndMap();
        if (total.HasValue)
        {
            writer.WriteInt32(9);
            writer.WriteInt32(total.Value);
        }
        writer.WriteEndMap();
        return writer.Encode();
    }

    private sealed class WirePinUvAuthProtocol : IPinUvAuthProtocol
    {
        public int Version => 2;

        public int AuthenticationTagLength => 16;

        public byte[] Authenticate(ReadOnlySpan<byte> key, ReadOnlySpan<byte> message) => new byte[AuthenticationTagLength];

        public byte[] Encrypt(ReadOnlySpan<byte> key, ReadOnlySpan<byte> plaintext) => plaintext.ToArray();

        public byte[] Decrypt(ReadOnlySpan<byte> key, ReadOnlySpan<byte> ciphertext) => ciphertext.ToArray();

        public (Dictionary<int, object?> KeyAgreement, byte[] SharedSecret) Encapsulate(IReadOnlyDictionary<int, object?> peerCoseKey) =>
            (new Dictionary<int, object?>(), new byte[32]);

        public byte[] Kdf(ReadOnlySpan<byte> z) => new byte[32];

        public bool Verify(ReadOnlySpan<byte> key, ReadOnlySpan<byte> message, ReadOnlySpan<byte> signature) => true;

        public void Dispose()
        {
        }
    }
}