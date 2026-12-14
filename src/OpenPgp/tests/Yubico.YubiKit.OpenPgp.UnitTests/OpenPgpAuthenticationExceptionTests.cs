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

using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Transports.SmartCard;
using Yubico.YubiKit.Core.Utilities;
using Yubico.YubiKit.Tests.Shared;

namespace Yubico.YubiKit.OpenPgp.UnitTests;

/// <summary>
///     Checks typed retry reporting for simulated VERIFY responses 63Cx, 6982 and 6983.
///     Fake responses establish mapping behavior; device authorization and unsupported-status
///     classification require separate evidence.
/// </summary>
public sealed class OpenPgpAuthenticationExceptionTests
{
    [Fact]
    public void OpenPgpAuthenticationException_IsApduException_ForBackwardCompatibleCatchSites()
    {
        var exception = new OpenPgpAuthenticationException(unchecked((short)0x63C3), 3, "test");

        Assert.IsAssignableFrom<ApduException>(exception);
    }

    [Fact]
    public void Constructor_CarriesStatusWordAndRetries()
    {
        var exception = new OpenPgpAuthenticationException(SWConstants.SecurityStatusNotSatisfied, null, "test");

        Assert.Equal(SWConstants.SecurityStatusNotSatisfied, exception.StatusWord);
        Assert.Null(exception.RetriesRemaining);
        Assert.Equal("test", exception.Message);
    }

    [Fact]
    public void Constructor_SuccessStatusWord_ThrowsArgumentOutOfRangeException()
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() =>
            new OpenPgpAuthenticationException(SWConstants.Success, 3, "test"));

        Assert.Equal("sw", error.ParamName);
    }

    [Fact]
    public async Task VerifyPinAsync_LegacyRetryStatus_ExposesRetriesRemainingWithoutMessageParsing()
    {
        // SW 63C4: standard wrong-PIN status word, 4 attempts remaining.
        var connection = CreateLegacyInitializedConnection(KdfNotFoundResponse(), [0x63, 0xC4]);
        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            cancellationToken: TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<OpenPgpAuthenticationException>(() => session.VerifyPinAsync(
            "000000"u8.ToArray(),
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(4, exception.RetriesRemaining);
        Assert.Equal(unchecked((short)0x63C4), exception.StatusWord);
    }

    [Fact]
    public async Task VerifyAdminAsync_LegacyRetryStatus_ExposesRetriesRemaining()
    {
        // SW 63C2: standard wrong-PIN status word, 2 attempts remaining.
        var connection = CreateLegacyInitializedConnection(KdfNotFoundResponse(), [0x63, 0xC2]);
        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            cancellationToken: TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<OpenPgpAuthenticationException>(() => session.VerifyAdminAsync(
            "00000000"u8.ToArray(),
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(2, exception.RetriesRemaining);
        Assert.Equal(unchecked((short)0x63C2), exception.StatusWord);
    }

    [Fact]
    public async Task VerifyPinAsync_WhenPinAlreadyBlocked_ExposesZeroRetriesRemainingWithoutStatusQuery()
    {
        // SW 6983 (Authentication Method Blocked): the addressed credential has zero attempts.
        // Unlike 0x6982, this status word unambiguously means zero retries remain, so no
        // extra GET DATA status query should be issued.
        var connection = CreateInitializedConnection(KdfNotFoundResponse(), [0x69, 0x83]);
        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            cancellationToken: TestContext.Current.CancellationToken);

        var commandCountBeforeVerify = connection.TransmittedCommands.Count;

        var exception = await Assert.ThrowsAsync<OpenPgpAuthenticationException>(() => session.VerifyPinAsync(
            "000000"u8.ToArray(),
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(0, exception.RetriesRemaining);
        Assert.Equal(unchecked((short)0x6983), exception.StatusWord);
        // Exactly two commands (KDF lookup, then VERIFY) were transmitted after session
        // creation: no additional PW status query.
        Assert.Equal(commandCountBeforeVerify + 2, connection.TransmittedCommands.Count);
    }

    [Fact]
    public async Task VerifyPinAsync_WhenSecurityStatusNotSatisfied_FallsBackToPinStatusQuery()
    {
        // SW 6982 (Security Status Not Satisfied): some 5.8.0-alpha firmware reports wrong PIN
        // this way instead of 0x63Cx. The session must fall back to GET DATA PW_STATUS_BYTES.
        var connection = CreateInitializedConnection(
            KdfNotFoundResponse(),
            [0x69, 0x82],
            PwStatusResponse(attemptsUser: 5));
        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            cancellationToken: TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<OpenPgpAuthenticationException>(() => session.VerifyPinAsync(
            "000000"u8.ToArray(),
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(5, exception.RetriesRemaining);
        Assert.Equal(unchecked((short)0x6982), exception.StatusWord);
    }

    [Fact]
    public async Task VerifyAdminAsync_WhenSecurityStatusNotSatisfied_FallsBackToAdminAttemptsFromPinStatusQuery()
    {
        // SW 6982 (Security Status Not Satisfied) for an Admin PIN verify: the fallback must
        // resolve AttemptsAdmin, not AttemptsUser or AttemptsReset. Distinct attempt counts
        // in PwStatusResponse make a wrong arm mapping fail loudly.
        var connection = CreateInitializedConnection(
            KdfNotFoundResponse(),
            [0x69, 0x82],
            PwStatusResponse(attemptsUser: 5, attemptsReset: 6, attemptsAdmin: 7));
        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            cancellationToken: TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<OpenPgpAuthenticationException>(() => session.VerifyAdminAsync(
            "00000000"u8.ToArray(),
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(7, exception.RetriesRemaining);
        Assert.Equal(unchecked((short)0x6982), exception.StatusWord);
    }

    [Fact]
    public async Task VerifyPinAsync_ExtendedWhenSecurityStatusNotSatisfied_FallsBackToUserAttemptsFromPinStatusQuery()
    {
        // P2=82 selects the other-operation state for PW1, not the Reset Code credential.
        var connection = CreateInitializedConnection(
            KdfNotFoundResponse(),
            [0x69, 0x82],
            PwStatusResponse(attemptsUser: 5, attemptsReset: 6, attemptsAdmin: 7));
        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            cancellationToken: TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<OpenPgpAuthenticationException>(() => session.VerifyPinAsync(
            "000000"u8.ToArray(),
            useExtendedMode: true,
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(5, exception.RetriesRemaining);
        Assert.Equal(unchecked((short)0x6982), exception.StatusWord);
    }

    [Fact]
    public async Task VerifyPinAsync_WhenStatusQueryAlsoFails_ExposesNullRetriesRemaining()
    {
        // SW 6982 followed by a failing PW_STATUS_BYTES query: the retry count is genuinely
        // unknown and must not be reported as a fabricated number.
        var connection = CreateInitializedConnection(
            KdfNotFoundResponse(),
            [0x69, 0x82],
            [0x6A, 0x82]);
        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            cancellationToken: TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<OpenPgpAuthenticationException>(() => session.VerifyPinAsync(
            "000000"u8.ToArray(),
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.Null(exception.RetriesRemaining);
        Assert.Equal(unchecked((short)0x6982), exception.StatusWord);
    }

    [Fact]
    public async Task VerifyPinAsync_WhenPinStatusLookupIsCanceled_PropagatesCancellation()
    {
        var recordingConnection = CreateInitializedConnection(
            KdfNotFoundResponse(),
            [0x69, 0x82],
            PwStatusResponse(attemptsUser: 5));
        using var cancellationSource = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);
        var connection = new CancelOnPwStatusLookupConnection(recordingConnection, cancellationSource);
        await using var session = await OpenPgpSession.CreateAsync(
            connection,
            cancellationToken: TestContext.Current.CancellationToken);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.VerifyPinAsync(
            "000000"u8.ToArray(),
            cancellationToken: cancellationSource.Token));

        Assert.True(connection.PinStatusLookupWasCanceled);
        Assert.Equal(0x20, recordingConnection.TransmittedCommands[^1][1]); // VERIFY
    }

    private static RecordingSmartCardConnection CreateInitializedConnection(params byte[][] trailingResponses) =>
        new([OkResponse(), VersionResponse(), ApplicationRelatedDataResponse(), .. trailingResponses]);

    private static RecordingSmartCardConnection CreateLegacyInitializedConnection(params byte[][] trailingResponses) =>
        new([OkResponse(), [0x03, 0x05, 0x00, 0x90, 0x00], ApplicationRelatedDataResponse(), .. trailingResponses]);

    [Theory]
    [InlineData(0x6988)] // Invalid secure-messaging data.
    [InlineData(0x6A86)] // Incorrect P1/P2.
    [InlineData(0x63C4)] // Not interpreted as a retry count on current firmware.
    public async Task VerifyPinAsync_UnclassifiedStatus_PreservesApduErrorAndAllowsAnotherOperation(int sw)
    {
        var token = TestContext.Current.CancellationToken;
        var connection = CreateInitializedConnection(KdfNotFoundResponse(), [(byte)(sw >> 8), (byte)sw],
            KdfNotFoundResponse(), OkResponse());
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        var error = await Assert.ThrowsAsync<ApduException>(() => session.VerifyPinAsync("123456"u8.ToArray(),
            useExtendedMode: true, cancellationToken: token));

        Assert.Equal(unchecked((short)sw), error.StatusWord);
        Assert.Equal<byte?>(0x20, error.Ins);
        Assert.Equal<byte?>(0x82, error.P2);
        await session.VerifyAdminAsync("12345678"u8.ToArray(), token);
        Assert.Equal(new byte[] { 0xA4, 0xF1, 0xCA, 0xCA, 0x20, 0xCA, 0x20 },
            connection.TransmittedCommands.Select(command => command[1]));
    }

    [Theory]
    [InlineData(0x6982, false, 7)]
    [InlineData(0x6985, true, 7)]
    [InlineData(0x6983, false, 0)]
    public async Task ChangeAdminAsync_RecognizedStatus_RetainsPhaseAndAdminCount(int sw, bool legacy, int attempts)
    {
        var token = TestContext.Current.CancellationToken;
        byte[][] responses = [KdfNotFoundResponse(), [(byte)(sw >> 8), (byte)sw], PwStatusResponse(5, 6, 7)];
        var connection = legacy ? CreateLegacyInitializedConnection(responses) : CreateInitializedConnection(responses);
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        var error = await Assert.ThrowsAsync<OpenPgpAuthenticationException>(() =>
            session.ChangeAdminAsync("12345678"u8.ToArray(), "87654321"u8.ToArray(), token));

        Assert.Equal(unchecked((short)sw), error.StatusWord);
        Assert.Equal<byte?>(0x24, error.Ins);
        Assert.Equal<byte?>(0x83, error.P2);
        Assert.Equal(attempts, error.RetriesRemaining);
        Assert.Equal(attempts == 0 ? 5 : 6, connection.TransmittedCommands.Count);
    }

    [Theory]
    [InlineData(0x6982, 6)]
    [InlineData(0x6983, 0)]
    [InlineData(0x6A80, 0)]
    public async Task ResetPinUsingResetCodeAsync_RecognizedStatus_UsesResetCodeCount(int sw, int attempts)
    {
        var token = TestContext.Current.CancellationToken;
        var connection = CreateInitializedConnection(KdfNotFoundResponse(), [(byte)(sw >> 8), (byte)sw],
            PwStatusResponse(5, 6, 7));
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        var error = await Assert.ThrowsAsync<OpenPgpAuthenticationException>(() =>
            session.ResetPinUsingResetCodeAsync("12345678"u8.ToArray(), "123456"u8.ToArray(), token));

        Assert.Equal(unchecked((short)sw), error.StatusWord);
        Assert.Equal<byte?>(0x2C, error.Ins);
        Assert.Equal<byte?>(0, error.P1);
        Assert.Equal(attempts, error.RetriesRemaining);
        Assert.Equal(attempts == 0 ? 5 : 6, connection.TransmittedCommands.Count);
    }

    [Fact]
    public async Task ResetPinUsingAdminAuthenticationAsync_SecurityStatusFailure_IsNotAResetCodeFailure()
    {
        var token = TestContext.Current.CancellationToken;
        var connection = CreateInitializedConnection(KdfNotFoundResponse(), [0x69, 0x82]);
        await using var session = await OpenPgpSession.CreateAsync(connection, cancellationToken: token);

        var error = await Assert.ThrowsAsync<ApduException>(() =>
            session.ResetPinUsingAdminAuthenticationAsync("123456"u8.ToArray(), token));

        Assert.Equal<short?>(0x6982, error.StatusWord);
        Assert.Equal<byte?>(0x2C, error.Ins);
        Assert.Equal<byte?>(2, error.P1);
        Assert.Equal(5, connection.TransmittedCommands.Count);
    }

    // SW 9000: successful APDU response with no data.
    private static byte[] OkResponse() => [0x90, 0x00];

    // OpenPGP version response: BCD 5.8.0 followed by SW 9000.
    private static byte[] VersionResponse() => [0x05, 0x08, 0x00, 0x90, 0x00];

    // Explicit no-KDF object; a rejected F9 read is not equivalent.
    private static byte[] KdfNotFoundResponse() => [0x81, 0x01, 0x00, 0x90, 0x00];

    private static byte[] PwStatusResponse(int attemptsUser, int attemptsReset = 0, int attemptsAdmin = 3) =>
        [0x00, 0x7F, 0x7F, 0x7F, (byte)attemptsUser, (byte)attemptsReset, (byte)attemptsAdmin, 0x90, 0x00];

    private sealed class CancelOnPwStatusLookupConnection(
        RecordingSmartCardConnection inner,
        CancellationTokenSource cancellationSource) : ISmartCardConnection
    {
        public bool PinStatusLookupWasCanceled { get; private set; }

        public Transport Transport => inner.Transport;

        public ConnectionType Type => inner.Type;

        public Task<ReadOnlyMemory<byte>> TransmitAndReceiveAsync(
            ReadOnlyMemory<byte> command,
            CancellationToken cancellationToken = default)
        {
            if (IsPwStatusLookup(command))
            {
                PinStatusLookupWasCanceled = true;
                cancellationSource.Cancel();
                return Task.FromCanceled<ReadOnlyMemory<byte>>(cancellationSource.Token);
            }

            return inner.TransmitAndReceiveAsync(command, cancellationToken);
        }

        public IDisposable BeginTransaction(CancellationToken cancellationToken = default) =>
            inner.BeginTransaction(cancellationToken);

        public bool SupportsExtendedApdu() => inner.SupportsExtendedApdu();

        public void Dispose() => inner.Dispose();

        public ValueTask DisposeAsync() => inner.DisposeAsync();

        private static bool IsPwStatusLookup(ReadOnlyMemory<byte> command) =>
            command.Length >= 4 &&
            command.Span[1] == 0xCA && // GET DATA
            command.Span[2] == 0x00 &&
            command.Span[3] == 0xC4; // PW Status Bytes DO
    }

    private static byte[] ApplicationRelatedDataResponse() => [.. BuildApplicationRelatedData(), 0x90, 0x00];

    private static byte[] BuildApplicationRelatedData()
    {
        // AID: D276000124010304000612345678 (OpenPGP v3.4, Yubico, serial 12345678).
        byte[] aid = [0xD2, 0x76, 0x00, 0x01, 0x24, 0x01, 0x03, 0x04, 0x00, 0x06, 0x12, 0x34, 0x56, 0x78];
        byte[] historicalBytes = [0x00, 0x73, 0x00, 0x01, 0x80, 0x05, 0x90, 0x00];
        byte[] rsa2048Attributes = [0x01, 0x08, 0x00, 0x00, 0x11, 0x00];
        byte[] extendedCapabilities = [0x75, 0x00, 0x00, 0xFF, 0x04, 0x80, 0x00, 0xFF, 0x00, 0x00];
        byte[] pwStatus = [0x00, 0x7F, 0x7F, 0x7F, 0x03, 0x00, 0x03];
        var fingerprints = new byte[60];
        var caFingerprints = new byte[60];
        var generationTimes = new byte[12];

        using var writer = new TlvWriter();
        using (writer.PushNested(0x6E))
        {
            writer.Write(0x4F, aid);
            writer.Write(0x5F52, historicalBytes);
            using (writer.PushNested(0x73))
            {
                writer.Write(0xC0, extendedCapabilities);
                writer.Write(0xC1, rsa2048Attributes);
                writer.Write(0xC2, rsa2048Attributes);
                writer.Write(0xC3, rsa2048Attributes);
                writer.Write(0xC4, pwStatus);
                writer.Write(0xC5, fingerprints);
                writer.Write(0xC6, caFingerprints);
                writer.Write(0xCD, generationTimes);
            }
        }

        return writer.Encode();
    }
}