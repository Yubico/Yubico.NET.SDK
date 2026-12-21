// Copyright 2025 Yubico AB
// Licensed under the Apache License, Version 2.0 (the "License").

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.Buffers;
using System.Diagnostics;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Protocols.Otp.Hid;
using Yubico.YubiKit.Core.Transports.Hid;

namespace Yubico.YubiKit.Core.UnitTests.Protocols.Otp.Hid;

/// <summary>
/// Unit tests for OtpHidProtocol behavior and no-hardware runtime resilience invariants.
/// </summary>
public class OtpHidProtocolTests
{
    /// <summary>
    /// Mock sync connection for testing protocol logic without hardware.
    /// </summary>
    private class MockHidConnection : IHidConnection
    {
        private readonly Queue<byte[]> _reportsToReturn = new();
        private readonly List<byte[]> _reportsSent = new();

        public int InputReportSize => 8;
        public int OutputReportSize => 8;
        public ConnectionType Type => ConnectionType.Hid;

        public void QueueReport(byte[] report) => _reportsToReturn.Enqueue(report);
        public IReadOnlyList<byte[]> SentReports => _reportsSent;
        public int ReportsRemaining => _reportsToReturn.Count;
        public int ReportsReceived { get; private set; }
        public Action<byte[]>? OnReportDequeued { get; set; }
        public Action? OnCleanup { get; init; }
        public Exception? ResetFailure { get; set; }
        public int? FailOnReceiveNumber { get; set; }
        public IOException? ReceiveFailure { get; set; }
        public int? FailOnFrameSendNumber { get; set; }
        public IOException? SendFailure { get; set; }

        public byte[] GetReport()
        {
            if (ReportsReceived + 1 == FailOnReceiveNumber)
            {
                FailOnReceiveNumber = null;
                throw ReceiveFailure ?? new IOException("Scripted receive failure.");
            }
            if (_reportsToReturn.Count == 0)
                throw new InvalidOperationException("No reports queued - test setup incomplete");
            byte[] report = _reportsToReturn.Dequeue();
            ReportsReceived++;
            OnReportDequeued?.Invoke(report);
            return report;
        }

        public void SetReport(byte[] report)
        {
            _reportsSent.Add(report.ToArray());
            if (report[OtpConstants.FeatureReportDataSize] == OtpConstants.DummyReportWrite)
                OnCleanup?.Invoke();
            if (report[OtpConstants.FeatureReportDataSize] == OtpConstants.DummyReportWrite && ResetFailure is not null)
                throw ResetFailure;
            if (_reportsSent.Count == FailOnFrameSendNumber)
                throw SendFailure ?? new IOException("Scripted frame write failure.");
        }

        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static OtpHidProtocol CreateProtocolWithMock(
        MockHidConnection mock,
        TimeSpan? touchTimeout = null)
    {
        // Queue initial status report for initialization (firmware 5.4.3)
        mock.QueueReport([0x00, 0x05, 0x04, 0x03, 0x00, 0x00, 0x00, 0x00]);
        return new OtpHidProtocol(new OtpHidConnection(mock), touchTimeout: touchTimeout);
    }

    [Fact]
    public void Constructor_WithNullConnection_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new OtpHidProtocol(null!));
    }

    [Fact]
    public async Task SendAndReceiveAsync_PayloadTooLarge_ThrowsArgumentException()
    {
        var mock = new MockHidConnection();
        var protocol = CreateProtocolWithMock(mock);

        var oversizedPayload = new byte[65]; // Max is 64

        await Assert.ThrowsAsync<ArgumentException>(
            () => protocol.SendAndReceiveAsync(0x13, oversizedPayload, TestContext.Current.CancellationToken));
        Assert.Empty(mock.SentReports);
        Assert.Equal(0, mock.ReportsReceived);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task TransportFaultAfterWireAttempt_AbortsOnceAndEitherReusesOrRefuses(
        bool duringResponse, bool abortFails)
    {
        var receiveFailure = new IOException("Original transport failure.");
        var resetFailure = new IOException("Abort failed.");
        var mock = new MockHidConnection
        {
            ReceiveFailure = receiveFailure,
            ResetFailure = abortFails ? resetFailure : null,
            FailOnReceiveNumber = duringResponse ? 14 : 6
        };
        var protocol = CreateProtocolWithMock(mock);
        mock.QueueReport(Status(programmingSequence: 1));
        for (int i = 0; i < (duringResponse ? 10 : 3); i++)
            mock.QueueReport(Status(programmingSequence: 1));
        if (duringResponse)
            mock.QueueReport(DataReport(sequence: 0, startValue: 1));

        IOException actual = await Assert.ThrowsAsync<IOException>(() => protocol.SendAndReceiveAsync(
            0x13, ReadOnlyMemory<byte>.Empty, TestContext.Current.CancellationToken));

        Assert.Same(receiveFailure, actual);
        int frameReports = duringResponse ? 10 : 3;
        Assert.Equal(frameReports + 1, mock.SentReports.Count);
        Assert.Equal(1, mock.SentReports.Count(report =>
            report[OtpConstants.FeatureReportDataSize] == OtpConstants.DummyReportWrite));

        if (abortFails)
        {
            int received = mock.ReportsReceived;
            mock.QueueReport(Status(programmingSequence: 2));
            InvalidOperationException refusal = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                protocol.SendAndReceiveAsync(0x13, ReadOnlyMemory<byte>.Empty, TestContext.Current.CancellationToken));
            Assert.Same(resetFailure, refusal.InnerException);
            Assert.Equal(frameReports + 1, mock.SentReports.Count);
            Assert.Equal(received, mock.ReportsReceived);
        }
        else
        {
            QueueStatusOnlyExchangeAfterInitialization(mock);
            Assert.Equal(6, (await protocol.SendAndReceiveAsync(
                0x13, ReadOnlyMemory<byte>.Empty, TestContext.Current.CancellationToken)).Length);
            Assert.Equal(frameReports + 11, mock.SentReports.Count);
            Assert.Equal(1, mock.SentReports.Count(report =>
                report[OtpConstants.FeatureReportDataSize] == OtpConstants.DummyReportWrite));
        }
    }

    [Fact]
    public async Task TransportFaultBeforeFirstWrite_DoesNotSendAbort()
    {
        var mock = new MockHidConnection
        {
            FailOnReceiveNumber = 2,
            ReceiveFailure = new IOException("Programming sequence read failed.")
        };
        var protocol = CreateProtocolWithMock(mock);
        mock.QueueReport(Status(programmingSequence: 1));

        IOException actual = await Assert.ThrowsAsync<IOException>(() => protocol.SendAndReceiveAsync(
            0x13, ReadOnlyMemory<byte>.Empty, TestContext.Current.CancellationToken));

        Assert.Same(mock.ReceiveFailure, actual);
        Assert.Empty(mock.SentReports);
        QueueStatusOnlyExchangeAfterInitialization(mock);
        Assert.Equal(6, (await protocol.SendAndReceiveAsync(
            0x13, ReadOnlyMemory<byte>.Empty, TestContext.Current.CancellationToken)).Length);
        Assert.Equal(10, mock.SentReports.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FourthFrameWriteFails_AbortsOnceWithoutReplayingCommand(bool abortFails)
    {
        var sendFailure = new IOException("Fourth frame write failed.");
        var resetFailure = new IOException("Abort failed.");
        var mock = new MockHidConnection
        {
            SendFailure = sendFailure,
            FailOnFrameSendNumber = 4,
            ResetFailure = abortFails ? resetFailure : null
        };
        var protocol = CreateProtocolWithMock(mock);
        mock.QueueReport(Status(programmingSequence: 1));
        for (int i = 0; i < 4; i++)
            mock.QueueReport(Status(programmingSequence: 1));

        IOException actual = await Assert.ThrowsAsync<IOException>(() => protocol.SendAndReceiveAsync(
            0x13, ReadOnlyMemory<byte>.Empty, TestContext.Current.CancellationToken));

        Assert.Same(sendFailure, actual);
        Assert.Equal(5, mock.SentReports.Count);
        Assert.Equal(1, mock.SentReports.Count(report =>
            report[OtpConstants.FeatureReportDataSize] == OtpConstants.DummyReportWrite));

        if (abortFails)
        {
            int received = mock.ReportsReceived;
            InvalidOperationException refusal = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                protocol.SendAndReceiveAsync(0x13, ReadOnlyMemory<byte>.Empty, TestContext.Current.CancellationToken));
            Assert.Same(resetFailure, refusal.InnerException);
            Assert.Equal(5, mock.SentReports.Count);
            Assert.Equal(received, mock.ReportsReceived);
        }
        else
        {
            QueueStatusOnlyExchangeAfterInitialization(mock);
            Assert.Equal(6, (await protocol.SendAndReceiveAsync(
                0x13, ReadOnlyMemory<byte>.Empty, TestContext.Current.CancellationToken)).Length);
            Assert.Equal(15, mock.SentReports.Count);
        }
    }

    [Fact]
    [Trait("Category", "RuntimeResilience")]
    public async Task SendAndReceiveAsync_WhenReadyToWriteImmediately_DoesNotSleepBeforePolling()
    {
        var mock = new MockHidConnection();
        var protocol = CreateProtocolWithMock(mock);

        // Queue reports for: initial status read, 10 frame writes (each needs status check),
        // and response polling
        // Initial programming sequence read
        mock.QueueReport([0x00, 0x05, 0x04, 0x03, 0x01, 0x00, 0x00, 0x00]); // progSeq=1

        // For each of the 10 frame packets, AwaitReadyToWrite reads status
        for (int i = 0; i < 10; i++)
        {
            mock.QueueReport([0x00, 0x05, 0x04, 0x03, 0x01, 0x00, 0x00, 0x00]); // Write flag clear
        }

        // Response: sequence incremented (no data response)
        mock.QueueReport([0x00, 0x05, 0x04, 0x03, 0x02, 0x00, 0x00, 0x00]); // progSeq=2

        var stopwatch = Stopwatch.StartNew();
        var result = await protocol.SendAndReceiveAsync(0x13, ReadOnlyMemory<byte>.Empty, TestContext.Current.CancellationToken);
        stopwatch.Stop();

        Assert.Equal(6, result.Length); // Status-only response returns 6 status bytes
        Assert.Equal(10, mock.SentReports.Count);

        // This fake path is intentionally no-hardware and immediately write-ready. The old
        // sleep-first loop added at least 10 x 50ms before these writes, so a loose 200ms budget
        // catches that regression without relying on BenchmarkDotNet in normal unit runs.
        Assert.True(stopwatch.ElapsedMilliseconds < 200, $"Ready-to-write polling took {stopwatch.ElapsedMilliseconds}ms");
    }

    [Fact]
    public async Task SendAndReceiveAsync_TouchWait_RequestsOnceWithoutResolving()
    {
        var mock = new MockHidConnection();
        var protocol = CreateProtocolWithMock(mock);
        QueueTouchExchange(mock, repeatedWaitReport: true);
        var prompt = new RecordingUserPresencePrompt();
        var context = CreatePresenceContext();

        ReadOnlyMemory<byte> result = await protocol.SendAndReceiveAsync(
            0x30,
            ReadOnlyMemory<byte>.Empty,
            UserPresenceNotification.Create(prompt, context),
            TestContext.Current.CancellationToken);

        Assert.Equal(6, result.Length);
        UserPresenceContext requested = Assert.Single(prompt.Requested);
        Assert.Equal(UserPresenceBasis.DeviceWaiting, requested.Basis);
        Assert.Equal("YubiOTP", requested.Application);
        Assert.Equal("One", requested.Scope);
        Assert.Empty(prompt.Resolved);
    }

    [Fact]
    public async Task SendAndReceiveAsync_WhenObservedTouchWaitExpires_ThrowsTouchSpecificTimeoutAndResets()
    {
        var mock = new MockHidConnection();
        var protocol = CreateProtocolWithMock(mock, touchTimeout: TimeSpan.Zero);
        QueueUntilTouchWait(mock);
        var prompt = new RecordingUserPresencePrompt();

        OtpHidTouchTimeoutException exception = await Assert.ThrowsAsync<OtpHidTouchTimeoutException>(() =>
            protocol.SendAndReceiveAsync(
                0x30,
                ReadOnlyMemory<byte>.Empty,
                CreatePresenceNotification(prompt),
                TestContext.Current.CancellationToken));

        Assert.IsAssignableFrom<TimeoutException>(exception);
        Assert.Single(prompt.Requested);
        Assert.Empty(prompt.Resolved);
        Assert.Equal(OtpConstants.DummyReportWrite, mock.SentReports[^1][OtpConstants.FeatureReportDataSize]);
    }

    [Fact]
    public async Task SendAndReceiveAsync_CancelledDuringTouch_ResetsStateWithoutResolving()
    {
        using var cancellation = new CancellationTokenSource();
        var mock = new MockHidConnection();
        var protocol = CreateProtocolWithMock(mock);
        QueueUntilTouchWait(mock);
        var prompt = new RecordingUserPresencePrompt(() => cancellation.Cancel());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => protocol.SendAndReceiveAsync(
            0x30,
            ReadOnlyMemory<byte>.Empty,
            CreatePresenceNotification(prompt),
            cancellation.Token));

        Assert.Single(prompt.Requested);
        Assert.Empty(prompt.Resolved);
        Assert.Equal(OtpConstants.DummyReportWrite, mock.SentReports[^1][OtpConstants.FeatureReportDataSize]);

        QueueStatusOnlyExchangeAfterInitialization(mock);
        ReadOnlyMemory<byte> response = await protocol.SendAndReceiveAsync(
            0x13,
            ReadOnlyMemory<byte>.Empty,
            TestContext.Current.CancellationToken);
        Assert.Equal(6, response.Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedAbandonmentReset_PreservesCurrentOutcomeAndRejectsFurtherExchanges(bool timeout)
    {
        using var cancellation = new CancellationTokenSource();
        var mock = new MockHidConnection { ResetFailure = new IOException("Reset failed.") };
        var protocol = CreateProtocolWithMock(mock, timeout ? TimeSpan.Zero : null);
        QueueUntilTouchWait(mock);
        var prompt = new RecordingUserPresencePrompt(timeout ? null : () => cancellation.Cancel());

        if (timeout)
        {
            await Assert.ThrowsAsync<OtpHidTouchTimeoutException>(() => protocol.SendAndReceiveAsync(
                0x30, ReadOnlyMemory<byte>.Empty, CreatePresenceNotification(prompt), cancellation.Token));
        }
        else
        {
            OperationCanceledException cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                protocol.SendAndReceiveAsync(
                    0x30, ReadOnlyMemory<byte>.Empty, CreatePresenceNotification(prompt), cancellation.Token));
            Assert.Equal(cancellation.Token, cancelled.CancellationToken);
        }

        int sent = mock.SentReports.Count;
        int received = mock.ReportsReceived;
        Assert.Equal(11, sent);
        mock.QueueReport(Status(programmingSequence: 2));

        InvalidOperationException sendFailure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            protocol.SendAndReceiveAsync(0x13, ReadOnlyMemory<byte>.Empty, TestContext.Current.CancellationToken));
        Assert.Same(mock.ResetFailure, sendFailure.InnerException);
        Assert.Contains("unusable", sendFailure.Message, StringComparison.Ordinal);
        InvalidOperationException statusFailure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            protocol.ReadStatusAsync(TestContext.Current.CancellationToken));
        Assert.Same(mock.ResetFailure, statusFailure.InnerException);
        InvalidOperationException configureFailure = Assert.Throws<InvalidOperationException>(() =>
            protocol.Configure(new FirmwareVersion(5, 4, 3)));
        Assert.Same(mock.ResetFailure, configureFailure.InnerException);
        Assert.Equal(sent, mock.SentReports.Count);
        Assert.Equal(received, mock.ReportsReceived);
        Assert.Equal(1, mock.ReportsRemaining);

        var otherMock = new MockHidConnection();
        var otherProtocol = CreateProtocolWithMock(otherMock);
        QueueStatusOnlyExchangeAfterInitialization(otherMock);
        Assert.Equal(6, (await otherProtocol.SendAndReceiveAsync(
            0x13, ReadOnlyMemory<byte>.Empty, TestContext.Current.CancellationToken)).Length);
        await protocol.DisposeAsync();
        Assert.Equal(sent, mock.SentReports.Count);
    }

    [Fact]
    public async Task FailedAbandonmentReset_WhenWarningLoggerThrows_StillPreservesCancellationAndFaultsProtocol()
    {
        using var cancellation = new CancellationTokenSource();
        var mock = new MockHidConnection { ResetFailure = new IOException("Reset failed.") };
        mock.QueueReport(Status(versionMajor: 5));
        var protocol = new OtpHidProtocol(new OtpHidConnection(mock), new ThrowingWarningLogger());
        QueueUntilTouchWait(mock);
        var prompt = new RecordingUserPresencePrompt(() => cancellation.Cancel());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => protocol.SendAndReceiveAsync(
            0x30, ReadOnlyMemory<byte>.Empty, CreatePresenceNotification(prompt), cancellation.Token));

        int sent = mock.SentReports.Count;
        InvalidOperationException failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            protocol.ReadStatusAsync(TestContext.Current.CancellationToken));
        Assert.Same(mock.ResetFailure, failure.InnerException);
        Assert.Equal(sent, mock.SentReports.Count);
    }

    [Fact]
    [Trait("Category", "RuntimeResilience")]
    public async Task IdentificationRecovery_EvidenceRetiredAtCleanup_DoesNotSendAnotherFrame()
    {
        var retired = false;
        var mock = new MockHidConnection { OnCleanup = () => retired = true };
        var status = Status(versionMajor: 5, programmingSequence: 1);
        mock.QueueReport(status);
        mock.OnReportDequeued = _ => mock.QueueReport(status);
        var token = TestContext.Current.CancellationToken;
        var attempt = new DiscoveryAttempt(TimeSpan.FromSeconds(10), () => retired);
        await using var connection = new OtpHidConnection(mock);
        await Assert.ThrowsAsync<TimeoutException>(() => ProtocolDeviceInfo.ReadAsync(connection, token, attempt));
        Assert.True(retired);
        Assert.Equal(11, mock.SentReports.Count);
        Assert.Equal(OtpConstants.DummyReportWrite, mock.SentReports[^1][^1]);
    }

    [Fact]
    public async Task DiscoveryRecovery_TimeoutOnSecondPage_DoesNotRestartFirstPage()
    {
        var mock = new MockHidConnection();
        var status = Status(versionMajor: 5, programmingSequence: 1);
        for (var i = 0; i < 12; i++)
            mock.QueueReport(status);
        byte[] page = [3, 0x10, 1, 1]; // One more page.
        var crc = (ushort)~ChecksumUtils.CalculateCrc(page, page.Length);
        mock.QueueReport([.. page, (byte)crc, (byte)(crc >> 8), 0, OtpConstants.ResponsePendingFlag]);
        mock.QueueReport(DataReport(sequence: 0, startValue: 0));
        mock.OnReportDequeued = _ => mock.QueueReport(status);
        await using var connection = new OtpHidConnection(mock);
        var token = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<TimeoutException>(() => ProtocolDeviceInfo.ReadAsync(connection, token,
            new DiscoveryAttempt(TimeSpan.FromSeconds(10), null)));
        Assert.Equal(22, mock.SentReports.Count);
        Assert.Equal(1, mock.SentReports[11][0]);
    }

    [Fact]
    public async Task DiscoveryRecovery_DoesNotRepeatTransportTimeout()
    {
        var mock = new MockHidConnection();
        mock.QueueReport([0, 5, 4, 3, 0, 0, 0, 0]);
        var failure = new TimeoutException("Transport did not respond");
        mock.OnReportDequeued = _ =>
        {
            if (mock.SentReports.Count == 10)
            {
                mock.OnReportDequeued = null;
                throw failure;
            }
            mock.QueueReport(Status(programmingSequence: 1));
        };
        await using var connection = new OtpHidConnection(mock);
        var token = TestContext.Current.CancellationToken;
        var observed = await Assert.ThrowsAsync<TimeoutException>(() => ProtocolDeviceInfo.ReadAsync(connection, token,
            new DiscoveryAttempt(TimeSpan.FromSeconds(10), null)));
        Assert.Same(failure, observed);
        Assert.Equal(11, mock.SentReports.Count);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task IdentificationTimeout_TouchOrFailedCleanup_PreventsRepeat(bool sawTouch, bool failsCleanup)
    {
        var mock = new MockHidConnection { ResetFailure = failsCleanup ? new IOException() : null };
        var status = Status(versionMajor: 5, programmingSequence: 1);
        for (var i = 0; i < 12; i++)
            mock.QueueReport(status);
        if (sawTouch)
            mock.QueueReport([0, 0, 0, 0, 0, 0, 0, OtpConstants.ResponseTimeoutWaitFlag]);
        mock.OnReportDequeued = _ => mock.QueueReport(status);
        await using var connection = new OtpHidConnection(mock);
        await Assert.ThrowsAsync<TimeoutException>(() => ProtocolDeviceInfo.ReadAsync(connection,
            TestContext.Current.CancellationToken, new DiscoveryAttempt(TimeSpan.FromSeconds(10), null)));
        Assert.Equal(11, mock.SentReports.Count);
    }

    [Theory]
    [InlineData(5, 4, 3, false, false, 1)]
    [InlineData(5, 4, 3, true, true, 1)]
    [InlineData(5, 4, 3, true, false, 2)]
    [InlineData(4, 3, 7, true, false, 2)]
    [InlineData(5, 5, 1, true, false, 2)]
    [InlineData(5, 6, 0, true, false, 1)]
    [InlineData(0, 5, 1, true, false, 1)]
    public async Task DiscoveryRecovery_StuckCapabilities_RespectsCancellationAndAttemptLimit(
        byte major, byte minor, byte patch, bool isIdentification, bool cancelAtCleanup, int attempts)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var mock = new MockHidConnection { OnCleanup = cancelAtCleanup ? stop.Cancel : null };
        byte[] status = [0, major, minor, patch, 1, 0, 0, 0];
        mock.QueueReport(status);
        mock.OnReportDequeued = _ => mock.QueueReport(status);
        await using var connection = new OtpHidConnection(mock);
        await Assert.ThrowsAsync<TimeoutException>(() => ProtocolDeviceInfo.ReadAsync(connection,
            stop.Token, isIdentification ? new DiscoveryAttempt(TimeSpan.FromSeconds(10), null) : null));
        Assert.Equal(attempts, mock.SentReports.Count(r => r[^1] == OtpConstants.DummyReportWrite));
        Assert.Equal(11 * attempts, mock.SentReports.Count);
    }

    [Fact]
    public async Task FailedResetAfterResponsePollingTimeout_PreservesTimeoutAndRefusesFurtherReports()
    {
        var mock = new MockHidConnection { ResetFailure = new IOException("Reset failed.") };
        var protocol = CreateProtocolWithMock(mock);
        mock.QueueReport(Status(programmingSequence: 1));
        for (int i = 0; i < 10; i++)
            mock.QueueReport(Status(programmingSequence: 1));
        // The command never completes: after the frame, status stays at the original sequence.
        mock.OnReportDequeued = _ =>
        {
            if (mock.ReportsRemaining == 0)
                mock.QueueReport(Status(programmingSequence: 1));
        };

        var timeout = await Assert.ThrowsAsync<TimeoutException>(() => protocol.SendAndReceiveAsync(
            0x13, ReadOnlyMemory<byte>.Empty, TestContext.Current.CancellationToken));
        Assert.False(protocol.RecoveredFromResponseTimeout(timeout));

        int sent = mock.SentReports.Count;
        int received = mock.ReportsReceived;
        mock.OnReportDequeued = null;
        mock.QueueReport(Status(programmingSequence: 2));
        InvalidOperationException failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            protocol.ReadStatusAsync(TestContext.Current.CancellationToken));
        Assert.Same(mock.ResetFailure, failure.InnerException);
        Assert.Equal(sent, mock.SentReports.Count);
        Assert.Equal(received, mock.ReportsReceived);
        Assert.True(mock.ReportsRemaining > 0);
    }

    [Fact]
    public async Task FailedResetAfterCompleteDataResponse_FaultsProtocolWithoutFurtherReports()
    {
        var reports = new MockHidConnection { ResetFailure = new IOException("Reset failed.") };
        var protocol = CreateProtocolWithMock(reports);
        reports.QueueReport(Status(programmingSequence: 1));
        for (int i = 0; i < 10; i++)
            reports.QueueReport(Status(programmingSequence: 1));
        reports.QueueReport(DataReport(sequence: 0, startValue: 1));
        reports.QueueReport(DataReport(sequence: 0, startValue: 0));

        await Assert.ThrowsAsync<IOException>(() => protocol.SendAndReceiveAsync(
            0x13, ReadOnlyMemory<byte>.Empty, TestContext.Current.CancellationToken));

        int sent = reports.SentReports.Count;
        int received = reports.ReportsReceived;
        reports.QueueReport(Status(programmingSequence: 2));
        InvalidOperationException failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            protocol.SendAndReceiveAsync(0x13, ReadOnlyMemory<byte>.Empty, TestContext.Current.CancellationToken));
        Assert.Same(reports.ResetFailure, failure.InnerException);
        Assert.Equal(1, reports.SentReports.Count(report =>
            report[OtpConstants.FeatureReportDataSize] == OtpConstants.DummyReportWrite));
        Assert.Equal(sent, reports.SentReports.Count);
        Assert.Equal(received, reports.ReportsReceived);
        Assert.Equal(1, reports.ReportsRemaining);
    }

    [Fact]
    public async Task FailedResetDuringNeoInitialization_ConfigureRefusesFaultedProtocolAndFurtherReports()
    {
        var reports = new MockHidConnection { ResetFailure = new IOException("Reset failed.") };
        reports.QueueReport(Status(versionMajor: 3));
        var protocol = new OtpHidProtocol(new OtpHidConnection(reports));
        reports.QueueReport(Status(programmingSequence: 1));
        for (int i = 0; i < 10; i++)
            reports.QueueReport(Status(programmingSequence: 1));
        reports.QueueReport(DataReport(sequence: 0, startValue: 1));
        reports.QueueReport(DataReport(sequence: 0, startValue: 0));

        IOException failure = Assert.Throws<IOException>(() => protocol.Configure(new FirmwareVersion(3, 0, 0)));
        Assert.Same(reports.ResetFailure, failure);

        int sent = reports.SentReports.Count;
        int received = reports.ReportsReceived;
        reports.QueueReport(Status(programmingSequence: 2));
        InvalidOperationException statusFailure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            protocol.ReadStatusAsync(TestContext.Current.CancellationToken));
        Assert.Same(failure, statusFailure.InnerException);
        InvalidOperationException configureFailure = Assert.Throws<InvalidOperationException>(() =>
            protocol.Configure(new FirmwareVersion(3, 0, 0)));
        Assert.Same(failure, configureFailure.InnerException);
        Assert.Equal(sent, reports.SentReports.Count);
        Assert.Equal(received, reports.ReportsReceived);
        Assert.Equal(1, reports.ReportsRemaining);
    }

    [Fact]
    public async Task SendAndReceiveAsync_RequestCallbackFails_ResetsStateBeforePropagating()
    {
        var mock = new MockHidConnection();
        var protocol = CreateProtocolWithMock(mock);
        QueueUntilTouchWait(mock);
        var expected = new InvalidOperationException("Prompt failed.");
        var prompt = new RecordingUserPresencePrompt(() => throw expected);

        InvalidOperationException actual = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            protocol.SendAndReceiveAsync(
                0x30,
                ReadOnlyMemory<byte>.Empty,
                CreatePresenceNotification(prompt),
                TestContext.Current.CancellationToken));

        Assert.Same(expected, actual);
        Assert.Empty(prompt.Resolved);
        Assert.Equal(OtpConstants.DummyReportWrite, mock.SentReports[^1][OtpConstants.FeatureReportDataSize]);
    }

    [Fact]
    public async Task SendAndReceiveAsync_CancelledDuringTouchWithoutPrompt_ResetsStateAndCancels()
    {
        using var cancellation = new CancellationTokenSource();
        var mock = new MockHidConnection();
        var protocol = CreateProtocolWithMock(mock);
        QueueUntilTouchWait(mock);
        mock.OnReportDequeued = report =>
        {
            if ((report[OtpConstants.FeatureReportDataSize] & OtpConstants.ResponseTimeoutWaitFlag) != 0)
                cancellation.Cancel();
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => protocol.SendAndReceiveAsync(
            0x30,
            ReadOnlyMemory<byte>.Empty,
            cancellation.Token));

        Assert.Equal(OtpConstants.DummyReportWrite, mock.SentReports[^1][OtpConstants.FeatureReportDataSize]);
    }

    [Fact]
    public async Task SendAndReceiveAsync_WhenTouchCompletionAndCancellationSharePoll_ReturnsDeviceCompletion()
    {
        using var cancellation = new CancellationTokenSource();
        var mock = new MockHidConnection();
        var protocol = CreateProtocolWithMock(mock);
        QueueTouchExchange(mock, repeatedWaitReport: false);
        var prompt = new RecordingUserPresencePrompt();
        var touchSeen = false;
        mock.OnReportDequeued = report =>
        {
            byte status = report[OtpConstants.FeatureReportDataSize];
            if ((status & OtpConstants.ResponseTimeoutWaitFlag) != 0)
            {
                touchSeen = true;
            }
            else if (touchSeen)
            {
                cancellation.Cancel();
                mock.OnReportDequeued = null;
            }
        };

        ReadOnlyMemory<byte> response = await protocol.SendAndReceiveAsync(
            0x30,
            ReadOnlyMemory<byte>.Empty,
            CreatePresenceNotification(prompt),
            cancellation.Token);

        Assert.Equal(6, response.Length);
        Assert.Single(prompt.Requested);
        Assert.Empty(prompt.Resolved);
        Assert.DoesNotContain(
            mock.SentReports,
            report => report[OtpConstants.FeatureReportDataSize] == OtpConstants.DummyReportWrite);
    }

    [Fact]
    public void FirmwareVersion_AfterInitialization_ReturnsCorrectVersion()
    {
        var mock = new MockHidConnection();
        var protocol = CreateProtocolWithMock(mock);

        // Trigger initialization by calling Configure
        protocol.Configure(new FirmwareVersion(5, 4, 3));

        Assert.NotNull(protocol.FirmwareVersion);
        Assert.Equal(5, protocol.FirmwareVersion.Major);
        Assert.Equal(4, protocol.FirmwareVersion.Minor);
        Assert.Equal(3, protocol.FirmwareVersion.Patch);
    }

    [Fact]
    public async Task ReadStatusAsync_ReturnsStatusBytes()
    {
        var connection = new RetainingOtpHidConnection();
        byte[] initialization = Status(versionMajor: 5);
        byte[] report = [0x00, 0x05, 0x04, 0x03, 0x01, 0x02, 0x03, 0x00];
        connection.Enqueue(initialization);
        connection.Enqueue(report);
        var protocol = new OtpHidProtocol(connection);

        var status = await protocol.ReadStatusAsync(TestContext.Current.CancellationToken);

        ReadOnlyMemory<byte> expectedView = report.AsMemory(1, 6);
        Assert.True(expectedView.Equals(status));
        Assert.Equal<byte>([0x05, 0x04, 0x03, 0x01, 0x02, 0x03], status.ToArray());
        Assert.All(initialization, value => Assert.Equal(0, value));
    }

    [Fact]
    public void Dispose_MultipleCalls_DoesNotThrow()
    {
        var mock = new MockHidConnection();
        var protocol = CreateProtocolWithMock(mock);

        protocol.Dispose();
        protocol.Dispose(); // Should not throw
    }

    [Fact]
    public async Task SendAndReceiveAsync_AfterDispose_ThrowsObjectDisposedException()
    {
        var mock = new MockHidConnection();
        var protocol = CreateProtocolWithMock(mock);
        protocol.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(
            () => protocol.SendAndReceiveAsync(0x13, ReadOnlyMemory<byte>.Empty, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SendAndReceiveAsync_AfterSuccessfulSends_ZerosSdkOwnedReportsButNotCallerPayload()
    {
        var connection = new RetainingOtpHidConnection();
        QueueStatusOnlyExchange(connection);
        var protocol = new OtpHidProtocol(connection);
        byte[] callerPayload = [0x11, 0x22, 0x33];

        _ = await protocol.SendAndReceiveAsync(
            0x13,
            callerPayload,
            TestContext.Current.CancellationToken);

        Assert.Equal(new byte[] { 0x11, 0x22, 0x33 }, callerPayload);
        Assert.Equal(10, connection.SentReportSnapshots.Count);
        Assert.Equal(new byte[] { 0x11, 0x22, 0x33 }, connection.SentReportSnapshots[0][..3]);
        Assert.All(connection.RetainedSentReports, report =>
            Assert.All(report.ToArray(), value => Assert.Equal(0, value)));
    }

    [Fact]
    public async Task SendAndReceiveAsync_WhenSendThrows_ZerosSdkOwnedReportButNotCallerPayload()
    {
        var connection = new RetainingOtpHidConnection();
        connection.Enqueue(Status(versionMajor: 5));
        connection.Enqueue(Status(programmingSequence: 1));
        connection.Enqueue(Status(programmingSequence: 1));
        connection.ThrowOnNextSend = true;
        var protocol = new OtpHidProtocol(connection);
        byte[] callerPayload = [0x11, 0x22, 0x33];

        await Assert.ThrowsAsync<IOException>(() => protocol.SendAndReceiveAsync(
            0x13,
            callerPayload,
            TestContext.Current.CancellationToken));

        Assert.Equal(new byte[] { 0x11, 0x22, 0x33 }, callerPayload);
        Assert.Equal(2, connection.RetainedSentReports.Count);
        Assert.All(connection.RetainedSentReports, retained =>
            Assert.All(retained.ToArray(), value => Assert.Equal(0, value)));
        Assert.Equal(new byte[] { 0x11, 0x22, 0x33 }, connection.SentReportSnapshots[0][..3]);
        Assert.Equal(OtpConstants.DummyReportWrite,
            connection.SentReportSnapshots[1][OtpConstants.FeatureReportDataSize]);
    }

    [Fact]
    public async Task SendAndReceiveAsync_DataResponse_ZerosRentedAccumulationBufferAndPreservesReturnedCopy()
    {
        var connection = new RetainingOtpHidConnection();
        QueueDataExchange(connection, completeResponse: true);
        var pool = new RetainingArrayPool();
        var protocol = new OtpHidProtocol(connection, bufferPool: pool);

        ReadOnlyMemory<byte> response = await protocol.SendAndReceiveAsync(
            0x13,
            ReadOnlyMemory<byte>.Empty,
            TestContext.Current.CancellationToken);

        Assert.Equal(Enumerable.Range(1, 14).Select(value => (byte)value), response.ToArray());
        Assert.NotNull(pool.ReturnedArray);
        Assert.All(pool.ReturnedArray, value => Assert.Equal(0, value));
    }

    [Fact]
    public async Task SendAndReceiveAsync_ProcessingThenDataResponse_ProcessesFirstDataReport()
    {
        var connection = new RetainingOtpHidConnection();
        QueueExchangePrelude(connection);
        byte[] busy = BusyReport();
        byte[] first = DataReport(sequence: 0, startValue: 1);
        byte[] next = DataReport(sequence: 1, startValue: 8);
        byte[] terminal = DataReport(sequence: 0, startValue: 0);
        connection.Enqueue(busy);
        connection.Enqueue(first);
        connection.Enqueue(next);
        connection.Enqueue(terminal);
        var protocol = new OtpHidProtocol(connection);

        ReadOnlyMemory<byte> response = await protocol.SendAndReceiveAsync(
            0x13,
            ReadOnlyMemory<byte>.Empty,
            TestContext.Current.CancellationToken);

        Assert.Equal(Enumerable.Range(1, 14).Select(value => (byte)value), response.ToArray());
        Assert.All(new[] { busy, first, next, terminal }, report =>
            Assert.All(report, value => Assert.Equal(0, value)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SendAndReceiveAsync_MalformedDataSequence_ResetsAndThrowsBadResponse(
        bool firstPacketIsSequenceZero)
    {
        var connection = new RetainingOtpHidConnection();
        QueueExchangePrelude(connection);
        byte[] rejected = DataReport(sequence: firstPacketIsSequenceZero ? (byte)2 : (byte)1, startValue: 8);
        if (firstPacketIsSequenceZero)
        {
            connection.Enqueue(DataReport(sequence: 0, startValue: 1));
        }
        connection.Enqueue(rejected);
        var protocol = new OtpHidProtocol(connection);

        await Assert.ThrowsAsync<BadResponseException>(() => protocol.SendAndReceiveAsync(
            0x13,
            ReadOnlyMemory<byte>.Empty,
            TestContext.Current.CancellationToken));

        Assert.Equal(OtpConstants.DummyReportWrite, connection.SentReportSnapshots[^1][OtpConstants.FeatureReportDataSize]);
        Assert.All(rejected, value => Assert.Equal(0, value));
    }

    [Fact]
    public async Task SendAndReceiveAsync_WhenPendingClearsBeforeTerminalMarker_ResetsAndThrowsBadResponse()
    {
        var connection = new RetainingOtpHidConnection();
        QueueExchangePrelude(connection);
        connection.Enqueue(DataReport(sequence: 0, startValue: 1));
        connection.Enqueue(Status(programmingSequence: 1));
        var protocol = new OtpHidProtocol(connection);

        await Assert.ThrowsAsync<BadResponseException>(() => protocol.SendAndReceiveAsync(
            0x13,
            ReadOnlyMemory<byte>.Empty,
            TestContext.Current.CancellationToken));

        Assert.Equal(OtpConstants.DummyReportWrite, connection.SentReportSnapshots[^1][OtpConstants.FeatureReportDataSize]);
    }

    [Fact]
    public async Task SendAndReceiveAsync_MaximumContiguousSequenceRange_ReturnsAllPackets()
    {
        var connection = new RetainingOtpHidConnection();
        QueueExchangePrelude(connection);
        for (byte sequence = 0; sequence <= OtpConstants.SequenceMask; sequence++)
        {
            connection.Enqueue(DataReport(sequence, sequence));
        }
        connection.Enqueue(DataReport(sequence: 0, startValue: 0));
        var protocol = new OtpHidProtocol(connection);

        ReadOnlyMemory<byte> response = await protocol.SendAndReceiveAsync(
            0x13,
            ReadOnlyMemory<byte>.Empty,
            TestContext.Current.CancellationToken);

        Assert.Equal((OtpConstants.SequenceMask + 1) * OtpConstants.FeatureReportDataSize, response.Length);
        Assert.Equal(0, response.Span[0]);
        Assert.Equal(OtpConstants.SequenceMask + OtpConstants.FeatureReportDataSize - 1, response.Span[^1]);
    }

    [Fact]
    public async Task SendAndReceiveAsync_WhenDataResponseReceiveFails_ZerosRentedAccumulationBuffer()
    {
        var connection = new RetainingOtpHidConnection();
        QueueDataExchange(connection, completeResponse: false);
        var pool = new RetainingArrayPool();
        var protocol = new OtpHidProtocol(connection, bufferPool: pool);

        await Assert.ThrowsAsync<InvalidOperationException>(() => protocol.SendAndReceiveAsync(
            0x13,
            ReadOnlyMemory<byte>.Empty,
            TestContext.Current.CancellationToken));

        Assert.NotNull(pool.ReturnedArray);
        Assert.All(pool.ReturnedArray, value => Assert.Equal(0, value));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(9)]
    public async Task ReadStatusAsync_InitialReportWithWrongSize_ThrowsBadResponseException(int reportLength)
    {
        var connection = new RetainingOtpHidConnection();
        connection.Enqueue(new byte[reportLength]);
        var protocol = new OtpHidProtocol(connection);

        await Assert.ThrowsAsync<BadResponseException>(() =>
            protocol.ReadStatusAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SendAndReceiveAsync_ShortReportDuringResponse_ResetsAndThrowsBadResponseException()
    {
        var connection = new RetainingOtpHidConnection();
        QueueExchangePrelude(connection);
        connection.Enqueue(DataReport(sequence: 0, startValue: 1));
        connection.Enqueue(new byte[OtpConstants.FeatureReportDataSize]);
        var protocol = new OtpHidProtocol(connection);

        await Assert.ThrowsAsync<BadResponseException>(() => protocol.SendAndReceiveAsync(
            0x13,
            ReadOnlyMemory<byte>.Empty,
            TestContext.Current.CancellationToken));

        Assert.Equal(OtpConstants.DummyReportWrite, connection.SentReportSnapshots[^1][OtpConstants.FeatureReportDataSize]);
    }

    [Fact]
    public async Task OtpHidConnection_ReceiveAsync_ReportWithWrongSize_ThrowsBadResponseException()
    {
        var mock = new MockHidConnection();
        mock.QueueReport(new byte[OtpConstants.FeatureReportDataSize]);
        using var connection = new OtpHidConnection(mock);

        await Assert.ThrowsAsync<BadResponseException>(() =>
            connection.ReceiveAsync(TestContext.Current.CancellationToken));
    }

    private static void QueueStatusOnlyExchange(RetainingOtpHidConnection connection)
    {
        connection.Enqueue(Status(versionMajor: 5));
        connection.Enqueue(Status(programmingSequence: 1));
        for (int i = 0; i < 10; i++)
            connection.Enqueue(Status(programmingSequence: 1));
        connection.Enqueue(Status(programmingSequence: 2));
    }

    private static void QueueStatusOnlyExchangeAfterInitialization(MockHidConnection connection)
    {
        connection.QueueReport(Status(programmingSequence: 1));
        for (int i = 0; i < 10; i++)
            connection.QueueReport(Status(programmingSequence: 1));
        connection.QueueReport(Status(programmingSequence: 2));
    }

    private static UserPresenceContext CreatePresenceContext() => new()
    {
        Basis = UserPresenceBasis.PolicyMayRequire,
        Application = "YubiOTP",
        Scope = "One"
    };

    private static UserPresenceNotification CreatePresenceNotification(IUserPresencePrompt prompt) =>
        UserPresenceNotification.Create(prompt, CreatePresenceContext());

    private static void QueueTouchExchange(MockHidConnection connection, bool repeatedWaitReport)
    {
        QueueUntilTouchWait(connection);
        if (repeatedWaitReport)
        {
            connection.QueueReport(TouchWaitReport());
        }

        connection.QueueReport(Status(programmingSequence: 2));
    }

    private static void QueueUntilTouchWait(MockHidConnection connection)
    {
        connection.QueueReport(Status(programmingSequence: 1));
        for (int i = 0; i < 10; i++)
        {
            connection.QueueReport(Status(programmingSequence: 1));
        }

        connection.QueueReport(TouchWaitReport());
    }

    private static byte[] TouchWaitReport()
    {
        byte[] report = Status(programmingSequence: 1);
        report[OtpConstants.FeatureReportDataSize] = OtpConstants.ResponseTimeoutWaitFlag;
        return report;
    }

    private static void QueueDataExchange(RetainingOtpHidConnection connection, bool completeResponse)
    {
        QueueExchangePrelude(connection);

        connection.Enqueue(DataReport(sequence: 0, startValue: 1));
        if (completeResponse)
        {
            connection.Enqueue(DataReport(sequence: 1, startValue: 8));
            connection.Enqueue(DataReport(sequence: 0, startValue: 0));
        }
    }

    private static void QueueExchangePrelude(RetainingOtpHidConnection connection)
    {
        connection.Enqueue(Status(versionMajor: 5));
        connection.Enqueue(Status(programmingSequence: 1));
        for (int i = 0; i < 10; i++)
            connection.Enqueue(Status(programmingSequence: 1));
    }

    private static byte[] BusyReport()
    {
        byte[] report = Status(programmingSequence: 1);
        report[OtpConstants.FeatureReportDataSize] = 0x01;
        return report;
    }

    private static byte[] DataReport(byte sequence, byte startValue)
    {
        var report = new byte[OtpConstants.FeatureReportSize];
        for (int i = 0; i < OtpConstants.FeatureReportDataSize; i++)
            report[i] = (byte)(startValue + i);
        report[OtpConstants.FeatureReportDataSize] = (byte)(OtpConstants.ResponsePendingFlag | sequence);
        return report;
    }

    private static byte[] Status(byte versionMajor = 0, byte programmingSequence = 0) =>
        [0x00, versionMajor, 0x04, 0x03, programmingSequence, 0x00, 0x00, 0x00];

    private sealed class RetainingOtpHidConnection : IOtpHidConnection
    {
        private readonly Queue<byte[]> _reports = new();

        public int FeatureReportSize => 8;
        public ConnectionType Type => ConnectionType.HidOtp;
        public bool ThrowOnNextSend { get; set; }
        public List<ReadOnlyMemory<byte>> RetainedSentReports { get; } = [];
        public List<byte[]> SentReportSnapshots { get; } = [];

        public void Enqueue(byte[] report) => _reports.Enqueue(report);

        public Task SendAsync(ReadOnlyMemory<byte> report, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RetainedSentReports.Add(report);
            SentReportSnapshots.Add(report.ToArray());
            if (ThrowOnNextSend)
            {
                ThrowOnNextSend = false;
                throw new IOException("Scripted send failure.");
            }

            return Task.CompletedTask;
        }

        public Task<byte[]> ReceiveAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_reports.Dequeue());
        }

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class RetainingArrayPool : ArrayPool<byte>
    {
        public byte[]? ReturnedArray { get; private set; }

        public override byte[] Rent(int minimumLength) => new byte[minimumLength];

        public override void Return(byte[] array, bool clearArray = false) => ReturnedArray = array;
    }

    private sealed class ThrowingWarningLogger : ILogger<OtpHidProtocol>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull =>
            NullLogger.Instance.BeginScope(state);

        public bool IsEnabled(LogLevel logLevel) => logLevel == LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
                throw new InvalidOperationException("Logger failed.");
        }
    }

    private sealed class RecordingUserPresencePrompt(
        Action? onRequested = null,
        Exception? resolvedException = null) : IUserPresencePrompt
    {
        public List<UserPresenceContext> Requested { get; } = [];
        public List<(UserPresenceContext Context, UserPresenceOutcome Outcome, CancellationToken CancellationToken)> Resolved { get; } = [];

        public ValueTask OnUserPresenceRequestedAsync(
            UserPresenceContext context,
            CancellationToken cancellationToken)
        {
            Requested.Add(context);
            onRequested?.Invoke();
            return ValueTask.CompletedTask;
        }

        public ValueTask OnUserPresenceResolvedAsync(
            UserPresenceContext context,
            UserPresenceOutcome outcome,
            CancellationToken cancellationToken)
        {
            Resolved.Add((context, outcome, cancellationToken));
            return resolvedException is null
                ? ValueTask.CompletedTask
                : ValueTask.FromException(resolvedException);
        }
    }
}