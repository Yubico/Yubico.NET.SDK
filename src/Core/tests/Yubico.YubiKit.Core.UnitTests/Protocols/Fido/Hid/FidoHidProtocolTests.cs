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

using Microsoft.Extensions.Logging;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Protocols.Fido.Hid;
using Yubico.YubiKit.Core.Transports.Hid;

namespace Yubico.YubiKit.Core.UnitTests.Protocols.Fido.Hid;

public class FidoHidProtocolTests
{
    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(1, 1, true)]
    [InlineData(0x7F, 0x7F, true)]
    [InlineData(0, 0x80, true)]
    [InlineData(1, 0x81, true)]
    [InlineData(1, 0, false)]
    public void IsExpectedContinuationSequence_MasksSequenceToSevenBits(
        byte sequence,
        byte expectedSequence,
        bool expected)
    {
        Assert.Equal(expected, FidoHidProtocol.IsExpectedContinuationSequence(sequence, expectedSequence));
    }

    [Fact]
    public async Task InitializeAsync_PerformsCtapHidInit()
    {
        var connection = new FakeFidoHidConnection();
        var protocol = new FidoHidProtocol(connection);

        await protocol.InitializeAsync(TestContext.Current.CancellationToken);

        Assert.True(protocol.IsChannelInitialized);
        Assert.Equal(1, connection.InitRequestCount);
    }

    [Fact]
    public async Task InitializeAsync_PopulatesFirmwareVersionFromCtapHidInit()
    {
        var connection = new FakeFidoHidConnection();
        var protocol = new FidoHidProtocol(connection);

        await protocol.InitializeAsync(TestContext.Current.CancellationToken);

        Assert.Equal(new FirmwareVersion(5, 8, 0), protocol.FirmwareVersion);
    }

    [Fact]
    public async Task InitializeAsync_WhenAlreadyInitialized_DoesNotSendSecondInit()
    {
        var connection = new FakeFidoHidConnection();
        var protocol = new FidoHidProtocol(connection);

        await protocol.InitializeAsync(TestContext.Current.CancellationToken);
        await protocol.InitializeAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, connection.InitRequestCount);
    }

    [Fact]
    public async Task InitializeAsync_InitResponseWithWrongNonce_ThrowsBadResponseException()
    {
        var connection = new FakeFidoHidConnection
        {
            InitPayloadTransform = payload =>
            {
                payload[0] ^= 0xFF;
                return payload;
            }
        };
        var protocol = new FidoHidProtocol(connection);

        var ex = await Assert.ThrowsAsync<BadResponseException>(() =>
            protocol.InitializeAsync(TestContext.Current.CancellationToken));

        Assert.Contains("nonce", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(protocol.IsChannelInitialized);
    }

    [Fact]
    public async Task InitializeAsync_InitResponseTooShort_ThrowsBadResponseException()
    {
        var connection = new FakeFidoHidConnection { InitPayloadTransform = payload => payload[..16] };
        var protocol = new FidoHidProtocol(connection);

        var ex = await Assert.ThrowsAsync<BadResponseException>(() =>
            protocol.InitializeAsync(TestContext.Current.CancellationToken));

        Assert.Contains("too short", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(protocol.IsChannelInitialized);
    }

    [Fact]
    public async Task SendCommandAsync_ResponseLengthAboveMaximumPayload_ThrowsBadResponseException()
    {
        var connection = new FakeFidoHidConnection();
        var protocol = new FidoHidProtocol(connection);
        var packet = CreateInitPacket(TestChannelId, CtapConstants.CtapVendorFirst, [0xAA]);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(5), CtapConstants.MaxPayloadSize + 1);
        connection.QueueResponsePackets(packet);

        var ex = await Assert.ThrowsAsync<BadResponseException>(() =>
            protocol.SendCommandAsync(CtapConstants.CtapVendorFirst, ReadOnlyMemory<byte>.Empty, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("max payload size", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task FidoHidConnection_ReceiveAsync_ReportWithWrongSize_ThrowsBadResponseException()
    {
        using var connection = new FidoHidConnection(new FixedReportHidConnection(new byte[CtapConstants.PacketSize - 1]));

        await Assert.ThrowsAsync<BadResponseException>(() =>
            connection.ReceiveAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SendCommandAsync_ResponseWithWrongContinuationSequence_ThrowsBadResponseException()
    {
        var connection = new FakeFidoHidConnection();
        var protocol = new FidoHidProtocol(connection);

        var responsePayload = Enumerable.Range(0, CtapConstants.InitDataSize + 1)
            .Select(i => (byte)i)
            .ToArray();
        connection.QueueResponsePackets(
            CreateInitPacket(TestChannelId, CtapConstants.CtapVendorFirst, responsePayload),
            CreateContinuationPacket(TestChannelId, sequence: 1, responsePayload.AsSpan(CtapConstants.InitDataSize)));

        await Assert.ThrowsAsync<BadResponseException>(() =>
            protocol.SendCommandAsync(CtapConstants.CtapVendorFirst, ReadOnlyMemory<byte>.Empty, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SendCommandAsync_ResponseWithWrongContinuationChannel_ThrowsBadResponseException()
    {
        var connection = new FakeFidoHidConnection();
        var protocol = new FidoHidProtocol(connection);

        var responsePayload = Enumerable.Range(0, CtapConstants.InitDataSize + 1)
            .Select(i => (byte)i)
            .ToArray();
        connection.QueueResponsePackets(
            CreateInitPacket(TestChannelId, CtapConstants.CtapVendorFirst, responsePayload),
            CreateContinuationPacket(0x05060708, sequence: 0, responsePayload.AsSpan(CtapConstants.InitDataSize)));

        var ex = await Assert.ThrowsAsync<BadResponseException>(() =>
            protocol.SendCommandAsync(CtapConstants.CtapVendorFirst, ReadOnlyMemory<byte>.Empty, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("channel", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SendCommandAsync_ResponseWithWrongInitChannel_ThrowsBadResponseException()
    {
        var connection = new FakeFidoHidConnection();
        var protocol = new FidoHidProtocol(connection);

        var responsePayload = new byte[] { 0xAA };
        connection.QueueResponsePackets(
            CreateInitPacket(0x05060708, CtapConstants.CtapVendorFirst, responsePayload));

        var ex = await Assert.ThrowsAsync<BadResponseException>(() =>
            protocol.SendCommandAsync(CtapConstants.CtapVendorFirst, ReadOnlyMemory<byte>.Empty, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("channel", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SendCommandAsync_ResponseWithWrongCommand_ThrowsBadResponseException()
    {
        var connection = new FakeFidoHidConnection();
        var protocol = new FidoHidProtocol(connection);
        connection.QueueResponsePackets(
            CreateInitPacket(TestChannelId, CtapConstants.CtapHidPing, [0xAA]));

        var exception = await Assert.ThrowsAsync<BadResponseException>(() =>
            protocol.SendCommandAsync(
                CtapConstants.CtapVendorFirst,
                ReadOnlyMemory<byte>.Empty,
                cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("command", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(CtapConstants.CtapYubikeyDeviceConfig)]
    [InlineData(CtapConstants.CtapReadConfig)]
    [InlineData(CtapConstants.CtapWriteConfig)]
    [InlineData(CtapConstants.CtapHidPing)]
    public async Task SendCommandAsync_MatchingResponse_NormalizesInitBitOnBothCommands(byte command)
    {
        var connection = new FakeFidoHidConnection();
        var protocol = new FidoHidProtocol(connection);
        connection.QueueResponsePackets(CreateInitPacket(TestChannelId, command, [0xAA]));

        ReadOnlyMemory<byte> response = await protocol.SendCommandAsync(
            command,
            ReadOnlyMemory<byte>.Empty,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(new byte[] { 0xAA }, response.ToArray());
    }

    [Fact]
    public async Task SendCommandAsync_CtapHidError_ThrowsProtocolFailureWithErrorCode()
    {
        var connection = new FakeFidoHidConnection();
        var protocol = new FidoHidProtocol(connection);
        connection.QueueResponsePackets(
            CreateInitPacket(TestChannelId, CtapConstants.CtapHidError, [0x06]));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            protocol.SendCommandAsync(
                CtapConstants.CtapVendorFirst,
                ReadOnlyMemory<byte>.Empty,
                cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("CTAP HID error", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("0x06", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DisposeFromOwnExchangeRefusesSelfDrainAndKeepsExchangeUsable()
    {
        var connection = new FakeFidoHidConnection();
        var protocol = new FidoHidProtocol(connection);
        connection.QueueResponsePackets(CreateInitPacket(TestChannelId, CtapConstants.CtapVendorFirst, [0xA5]));
        var refused = false;
        connection.OnResponseDequeued = _ =>
        {
            Assert.Throws<InvalidOperationException>(protocol.Dispose);
            refused = true;
        };

        var response = await protocol.SendCommandAsync(CtapConstants.CtapVendorFirst,
            ReadOnlyMemory<byte>.Empty, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(refused);
        Assert.Equal((byte)0xA5, response.Span[0]);
        protocol.Dispose();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Dispose_WhenIdle_DoesNotTerminallyWakeBorrowedConnection(bool asynchronous)
    {
        var connection = new FakeFidoHidConnection();
        var protocol = new FidoHidProtocol(connection);
        await protocol.InitializeAsync(TestContext.Current.CancellationToken);

        if (asynchronous)
            await protocol.DisposeAsync();
        else
            protocol.Dispose();

        Assert.Equal(0, connection.TerminalWakeCount);
        Assert.False(connection.IsDisposed);
        var next = new FidoHidProtocol(connection);
        await next.InitializeAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, connection.InitRequestCount);
        await next.DisposeAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Dispose_WhenExchangePending_WakesAndDrainsWithoutReleasingBorrowedConnection(bool asynchronous)
    {
        var connection = new FakeFidoHidConnection();
        var protocol = new FidoHidProtocol(connection);
        await protocol.InitializeAsync(TestContext.Current.CancellationToken);
        connection.HoldNextReceive = true;
        Task<ReadOnlyMemory<byte>> exchange = protocol.SendCommandAsync(
            CtapConstants.CtapVendorFirst, ReadOnlyMemory<byte>.Empty,
            cancellationToken: TestContext.Current.CancellationToken);
        await connection.PendingReceive.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        if (asynchronous)
            await protocol.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        else
            await Task.Run(protocol.Dispose, TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<InvalidOperationException>(() => exchange.WaitAsync(
            TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.Equal(1, connection.TerminalWakeCount);
        Assert.False(connection.IsDisposed);
        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            protocol.SendCommandAsync(CtapConstants.CtapVendorFirst, ReadOnlyMemory<byte>.Empty,
                cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SendCommandAsync_RepeatedUserPresenceKeepAlive_NotifiesOnceAndCompletes()
    {
        var connection = new FakeFidoHidConnection();
        var protocol = new FidoHidProtocol(connection);
        var prompt = new RecordingUserPresencePrompt();
        var context = CreateUserPresenceContext();
        connection.QueueResponsePackets(
            CreateInitPacket(TestChannelId, CtapConstants.CtapHidKeepAlive, [KeepAliveUpNeeded]),
            CreateInitPacket(TestChannelId, CtapConstants.CtapHidKeepAlive, [KeepAliveUpNeeded]),
            CreateInitPacket(TestChannelId, CtapConstants.CtapVendorFirst, [0x00]));

        ReadOnlyMemory<byte> response = await protocol.SendCommandAsync(
            CtapConstants.CtapVendorFirst,
            ReadOnlyMemory<byte>.Empty,
            UserPresenceNotification.Create(prompt, context),
            TestContext.Current.CancellationToken);

        Assert.Equal(new byte[] { 0x00 }, response.ToArray());
        UserPresenceContext requested = Assert.Single(prompt.Requested);
        Assert.Equal(UserPresenceBasis.DeviceWaiting, requested.Basis);
        Assert.Equal("FIDO2", requested.Application);
        Assert.Equal("example.com", requested.Scope);
        Assert.Empty(prompt.Resolved);
    }

    [Fact]
    public async Task SendCommandAsync_ResponseWithShortInitPacket_ThrowsBadResponseException()
    {
        var connection = new FakeFidoHidConnection();
        var protocol = new FidoHidProtocol(connection);

        connection.QueueResponsePackets([0x01, 0x02, 0x03]);

        var ex = await Assert.ThrowsAsync<BadResponseException>(() =>
            protocol.SendCommandAsync(CtapConstants.CtapVendorFirst, ReadOnlyMemory<byte>.Empty, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("exactly", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SendCommandAsync_ResponseWithPartialInitPacket_ThrowsBadResponseException()
    {
        var connection = new FakeFidoHidConnection();
        var protocol = new FidoHidProtocol(connection);

        var packet = CreateInitPacket(TestChannelId, CtapConstants.CtapVendorFirst, [0xAA]);
        connection.QueueResponsePackets(packet[..CtapConstants.InitHeaderSize]);

        var ex = await Assert.ThrowsAsync<BadResponseException>(() =>
            protocol.SendCommandAsync(CtapConstants.CtapVendorFirst, ReadOnlyMemory<byte>.Empty, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("exactly", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SendCommandAsync_ResponseWithPartialContinuationPacket_ThrowsBadResponseException()
    {
        var connection = new FakeFidoHidConnection();
        var protocol = new FidoHidProtocol(connection);

        var responsePayload = Enumerable.Range(0, CtapConstants.InitDataSize + 1)
            .Select(i => (byte)i)
            .ToArray();
        var continuation = CreateContinuationPacket(TestChannelId, sequence: 0, responsePayload.AsSpan(CtapConstants.InitDataSize));
        connection.QueueResponsePackets(
            CreateInitPacket(TestChannelId, CtapConstants.CtapVendorFirst, responsePayload),
            continuation[..CtapConstants.ContinuationHeaderSize]);

        var ex = await Assert.ThrowsAsync<BadResponseException>(() =>
            protocol.SendCommandAsync(CtapConstants.CtapVendorFirst, ReadOnlyMemory<byte>.Empty, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("exactly", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SendCommandAsync_ResponseWithWrongChannelKeepAlive_ThrowsBadResponseException()
    {
        var connection = new FakeFidoHidConnection();
        var protocol = new FidoHidProtocol(connection);

        connection.QueueResponsePackets(
            CreateInitPacket(0x05060708, CtapConstants.CtapHidKeepAlive, [0x01]),
            CreateInitPacket(TestChannelId, CtapConstants.CtapVendorFirst, [0xAA]));

        var ex = await Assert.ThrowsAsync<BadResponseException>(() =>
            protocol.SendCommandAsync(CtapConstants.CtapVendorFirst, ReadOnlyMemory<byte>.Empty, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("channel", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SendCommandAsync_ResponseWithInitPacketAsContinuation_ThrowsBadResponseException()
    {
        var connection = new FakeFidoHidConnection();
        var protocol = new FidoHidProtocol(connection);

        var responsePayload = Enumerable.Range(0, CtapConstants.InitDataSize + 1)
            .Select(i => (byte)i)
            .ToArray();
        connection.QueueResponsePackets(
            CreateInitPacket(TestChannelId, CtapConstants.CtapVendorFirst, responsePayload),
            CreateInitPacket(TestChannelId, CtapConstants.CtapHidPing, responsePayload.AsSpan(CtapConstants.InitDataSize)));

        var ex = await Assert.ThrowsAsync<BadResponseException>(() =>
            protocol.SendCommandAsync(CtapConstants.CtapVendorFirst, ReadOnlyMemory<byte>.Empty, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("continuation", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SendCommandAsync_ResponseWithExpectedContinuationSequence_Succeeds()
    {
        var connection = new FakeFidoHidConnection();
        var protocol = new FidoHidProtocol(connection);

        var responsePayload = Enumerable.Range(0, CtapConstants.InitDataSize + 1)
            .Select(i => (byte)i)
            .ToArray();
        connection.QueueResponsePackets(
            CreateInitPacket(TestChannelId, CtapConstants.CtapVendorFirst, responsePayload),
            CreateContinuationPacket(TestChannelId, sequence: 0, responsePayload.AsSpan(CtapConstants.InitDataSize)));

        var response = await protocol.SendCommandAsync(
            CtapConstants.CtapVendorFirst,
            ReadOnlyMemory<byte>.Empty,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(responsePayload, response.ToArray());
    }

    [Fact]
    public async Task SendCommandAsync_ResponseContinuationInInitPositionMatchingKeepAliveCommand_ThrowsBadResponseException()
    {
        var connection = new FakeFidoHidConnection();
        var protocol = new FidoHidProtocol(connection);

        connection.QueueResponsePackets(
            CreateContinuationPacket(TestChannelId, CtapConstants.CtapHidKeepAlive, [0xAA]),
            CreateInitPacket(TestChannelId, CtapConstants.CtapVendorFirst, [0xBB]));

        var ex = await Assert.ThrowsAsync<BadResponseException>(() => protocol.SendCommandAsync(
            CtapConstants.CtapVendorFirst,
            ReadOnlyMemory<byte>.Empty,
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("init", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SendCommandAsync_AfterSuccessfulSends_ZerosSdkOwnedPacketsButNotCallerPayload()
    {
        var connection = new FakeFidoHidConnection();
        var protocol = new FidoHidProtocol(connection);
        await protocol.InitializeAsync(TestContext.Current.CancellationToken);
        connection.ClearCapturedPackets();
        connection.QueueResponsePackets(
            CreateInitPacket(TestChannelId, CtapConstants.CtapVendorFirst, [0xAA]));
        byte[] callerPayload = Enumerable.Range(1, CtapConstants.InitDataSize + 2)
            .Select(value => (byte)value)
            .ToArray();
        byte[] expectedCallerPayload = callerPayload.ToArray();

        _ = await protocol.SendCommandAsync(
            CtapConstants.CtapVendorFirst,
            callerPayload,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(expectedCallerPayload, callerPayload);
        Assert.Equal(2, connection.SentPacketSnapshots.Count);
        Assert.Equal(
            expectedCallerPayload[..CtapConstants.InitDataSize],
            connection.SentPacketSnapshots[0].AsSpan(
                CtapConstants.InitHeaderSize,
                CtapConstants.InitDataSize).ToArray());
        Assert.Equal(
            expectedCallerPayload[CtapConstants.InitDataSize..],
            connection.SentPacketSnapshots[1].AsSpan(
                CtapConstants.ContinuationHeaderSize,
                expectedCallerPayload.Length - CtapConstants.InitDataSize).ToArray());
        Assert.All(connection.RetainedSentPackets, packet =>
            Assert.All(packet.ToArray(), value => Assert.Equal(0, value)));
    }

    [Fact]
    public async Task SendCommandAsync_WhenSendThrows_ZerosSdkOwnedPacketButNotCallerPayload()
    {
        var connection = new FakeFidoHidConnection();
        var protocol = new FidoHidProtocol(connection);
        await protocol.InitializeAsync(TestContext.Current.CancellationToken);
        connection.ClearCapturedPackets();
        connection.ThrowOnNextSend = true;
        byte[] callerPayload = [0x11, 0x22, 0x33];

        await Assert.ThrowsAsync<IOException>(() => protocol.SendCommandAsync(
            CtapConstants.CtapVendorFirst,
            callerPayload,
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(new byte[] { 0x11, 0x22, 0x33 }, callerPayload);
        ReadOnlyMemory<byte> retained = Assert.Single(connection.RetainedSentPackets);
        Assert.All(retained.ToArray(), value => Assert.Equal(0, value));
        Assert.Contains((byte)0x11, Assert.Single(connection.SentPacketSnapshots));
    }

    [Fact]
    public async Task SendCommandAsync_WhenContinuationValidationFails_ZerosPartialResponseBuffer()
    {
        var allocatedBuffers = new List<byte[]>();
        var connection = new FakeFidoHidConnection();
        var protocol = new FidoHidProtocol(connection, responseBufferFactory: length =>
        {
            var buffer = new byte[length];
            allocatedBuffers.Add(buffer);
            return buffer;
        });
        byte[] responsePayload = Enumerable.Range(1, CtapConstants.InitDataSize + 1)
            .Select(value => (byte)value)
            .ToArray();
        byte[] first = CreateInitPacket(TestChannelId, CtapConstants.CtapVendorFirst, responsePayload);
        byte[] rejected = CreateContinuationPacket(TestChannelId, sequence: 1, responsePayload.AsSpan(CtapConstants.InitDataSize));
        connection.QueueResponsePackets(first, rejected);

        await Assert.ThrowsAsync<BadResponseException>(() => protocol.SendCommandAsync(
            CtapConstants.CtapVendorFirst,
            ReadOnlyMemory<byte>.Empty,
            cancellationToken: TestContext.Current.CancellationToken));

        byte[] partialResponseBuffer = allocatedBuffers[^1];
        Assert.Equal(responsePayload.Length, partialResponseBuffer.Length);
        Assert.All(partialResponseBuffer, value => Assert.Equal(0, value));
        Assert.All(first, value => Assert.Equal(0, value));
        Assert.All(rejected, value => Assert.Equal(0, value));
    }

    [Fact]
    public async Task SendCommandAsync_WhenResponseSucceeds_TransfersUnclearedResponseBuffer()
    {
        var allocatedBuffers = new List<byte[]>();
        var connection = new FakeFidoHidConnection();
        var protocol = new FidoHidProtocol(connection, responseBufferFactory: length =>
        {
            var buffer = new byte[length];
            allocatedBuffers.Add(buffer);
            return buffer;
        });
        byte[] responsePayload = [0xAA, 0xBB, 0xCC];
        byte[] terminal = CreateInitPacket(TestChannelId, CtapConstants.CtapVendorFirst, responsePayload);
        connection.QueueResponsePackets(terminal);

        ReadOnlyMemory<byte> response = await protocol.SendCommandAsync(
            CtapConstants.CtapVendorFirst,
            ReadOnlyMemory<byte>.Empty,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(MemoryMarshal.TryGetArray(response, out ArraySegment<byte> responseSegment));
        Assert.Same(allocatedBuffers[^1], responseSegment.Array);
        Assert.Equal(responsePayload, response.ToArray());
        Assert.All(terminal, value => Assert.Equal(0, value));
        Assert.All(Assert.IsType<byte[]>(connection.DeliveredInitResponse), value => Assert.Equal(0, value));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SendCommandAsync_KeepAliveWithoutUserPresenceNeeded_DoesNotNotify(
        bool zeroLength)
    {
        var connection = new FakeFidoHidConnection();
        var protocol = new FidoHidProtocol(connection);
        var prompt = new RecordingUserPresencePrompt();
        connection.QueueResponsePackets(
            CreateInitPacket(
                TestChannelId,
                CtapConstants.CtapHidKeepAlive,
                zeroLength ? ReadOnlySpan<byte>.Empty : [0x01]),
            CreateInitPacket(TestChannelId, CtapConstants.CtapVendorFirst, [0xAA]));

        ReadOnlyMemory<byte> response = await protocol.SendCommandAsync(
            CtapConstants.CtapVendorFirst,
            ReadOnlyMemory<byte>.Empty,
            CreateUserPresenceNotification(prompt),
            TestContext.Current.CancellationToken);

        Assert.Equal(0xAA, response.Span[0]);
        Assert.Empty(prompt.Requested);
        Assert.Empty(prompt.Resolved);
    }

    [Fact]
    public async Task SendCommandAsync_NonCborResponseStartingWithUnknownStatus_DoesNotMapOutcome()
    {
        var connection = new FakeFidoHidConnection();
        var protocol = new FidoHidProtocol(connection);
        var prompt = new RecordingUserPresencePrompt();
        connection.QueueResponsePackets(
            CreateInitPacket(TestChannelId, CtapConstants.CtapHidKeepAlive, [KeepAliveUpNeeded]),
            CreateInitPacket(TestChannelId, CtapConstants.CtapVendorFirst, [0xAA]));

        ReadOnlyMemory<byte> response = await protocol.SendCommandAsync(
            CtapConstants.CtapVendorFirst,
            ReadOnlyMemory<byte>.Empty,
            CreateUserPresenceNotification(prompt),
            TestContext.Current.CancellationToken);

        Assert.Equal(0xAA, response.Span[0]);
        Assert.Single(prompt.Requested);
        Assert.Empty(prompt.Resolved);
    }

    /// <summary>
    /// Checks one CANCEL, original-response drain, and a subsequent scripted exchange after cancellation
    /// during keep-alive. The vendor-command script is a managed lifetime oracle, not normative CBOR
    /// cancellation behavior or evidence that a physical key requires re-plugging.
    /// </summary>
    /// <remarks>
    /// The caller is abandoned mid-exchange rather than up front: <see cref="ExchangeGuard"/>
    /// rejects an already-cancelled token before the exchange is admitted, so a pre-cancelled
    /// token would never reach the keep-alive loop this covers.
    /// </remarks>
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [Trait("Category", "RuntimeResilience")]
    public async Task SendCommandAsync_AbandonedDuringKeepAlive_SendsExactlyOneCancelAndLeavesChannelUsable(
        int keepAliveCount)
    {
        var connection = new FakeFidoHidConnection();
        var protocol = new FidoHidProtocol(connection);
        var prompt = new RecordingUserPresencePrompt();
        var context = CreateUserPresenceContext();
        using var cts = new CancellationTokenSource();

        // The script reports a touch wait, then terminates the original vendor command with byte 0x2D.
        // CTAPHID CANCEL itself has no response; normative KEEPALIVE_CANCEL belongs to a CBOR response.
        connection.QueueResponsePackets([
            .. Enumerable.Range(0, keepAliveCount).Select(_ =>
                CreateInitPacket(TestChannelId, CtapConstants.CtapHidKeepAlive, [KeepAliveUpNeeded])),
            CreateInitPacket(TestChannelId, CtapConstants.CtapVendorFirst, [0x2D])
        ]);

        // Abandon the moment the authenticator says it is waiting for a touch.
        connection.OnResponseDequeued = packet =>
        {
            if (IsCommand(packet, CtapConstants.CtapHidKeepAlive))
                cts.Cancel();
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            protocol.SendCommandAsync(
                CtapConstants.CtapVendorFirst,
                ReadOnlyMemory<byte>.Empty,
                UserPresenceNotification.Create(prompt, context),
                cts.Token));

        Assert.Equal(
            1,
            connection.SentPacketSnapshots.Count(packet => IsCommand(packet, CtapConstants.CtapHidCancel)));
        Assert.Single(prompt.Requested);
        Assert.Empty(prompt.Resolved);

        // A later scripted response checks that the original response was consumed before reuse.
        connection.OnResponseDequeued = null;
        connection.QueueResponsePackets(
            CreateInitPacket(TestChannelId, CtapConstants.CtapVendorFirst, [0xAA]));

        var afterCancel = await protocol.SendCommandAsync(
            CtapConstants.CtapVendorFirst,
            ReadOnlyMemory<byte>.Empty,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(0xAA, afterCancel.Span[0]);
    }

    [Fact]
    [Trait("Category", "RuntimeResilience")]
    public async Task SendCommandAsync_WhenUserPresenceCallbackThrows_CancelsDrainsAndPropagates()
    {
        var connection = new FakeFidoHidConnection();
        var protocol = new FidoHidProtocol(connection);
        var expected = new InvalidOperationException("prompt failed");
        var prompt = new RecordingUserPresencePrompt(expected);
        connection.QueueResponsePackets(
            CreateInitPacket(TestChannelId, CtapConstants.CtapHidKeepAlive, [KeepAliveUpNeeded]),
            CreateInitPacket(TestChannelId, CtapConstants.CtapVendorFirst, [0x2D]));

        Exception actual = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            protocol.SendCommandAsync(
                CtapConstants.CtapVendorFirst,
                ReadOnlyMemory<byte>.Empty,
                CreateUserPresenceNotification(prompt),
                TestContext.Current.CancellationToken));

        Assert.Same(expected, actual);
        Assert.Contains(
            nameof(RecordingUserPresencePrompt.OnUserPresenceRequestedAsync),
            actual.StackTrace,
            StringComparison.Ordinal);
        Assert.Equal(
            1,
            connection.SentPacketSnapshots.Count(packet => IsCommand(packet, CtapConstants.CtapHidCancel)));
        Assert.Empty(prompt.Resolved);

        connection.QueueResponsePackets(
            CreateInitPacket(TestChannelId, CtapConstants.CtapVendorFirst, [0xAA]));

        ReadOnlyMemory<byte> afterFailure = await protocol.SendCommandAsync(
            CtapConstants.CtapVendorFirst,
            ReadOnlyMemory<byte>.Empty,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(0xAA, afterFailure.Span[0]);
    }

    [Fact]
    [Trait("Category", "RuntimeResilience")]
    public async Task SendCommandAsync_WhenCallbackAndTerminalValidationFail_PreservesProtocolErrorAndLogsCallback()
    {
        var connection = new FakeFidoHidConnection();
        var logger = new RecordingLogger();
        var protocol = new FidoHidProtocol(connection, logger);
        const string marker = "ISC56-callback-credential-sentinel";
        var promptFailure = new ArgumentException($"prompt failed with {marker}");
        var prompt = new RecordingUserPresencePrompt(promptFailure);
        connection.QueueResponsePackets(
            CreateInitPacket(TestChannelId, CtapConstants.CtapHidKeepAlive, [KeepAliveUpNeeded]),
            CreateInitPacket(TestChannelId, CtapConstants.CtapHidInit, [0xAA]));

        BadResponseException actual = await Assert.ThrowsAsync<BadResponseException>(() =>
            protocol.SendCommandAsync(
                CtapConstants.CtapVendorFirst,
                ReadOnlyMemory<byte>.Empty,
                CreateUserPresenceNotification(prompt),
                TestContext.Current.CancellationToken));

        Assert.Contains("does not match request command", actual.Message, StringComparison.Ordinal);
        Assert.NotEmpty(logger.Events);
        Assert.Contains(logger.Events, entry => entry.Contains("User-presence callback failed before CTAP HID terminal response validation also failed", StringComparison.Ordinal));
        Assert.Contains(logger.Events, entry => entry == $"ExceptionType={typeof(ArgumentException).FullName}");
        Assert.DoesNotContain(logger.Events, entry => entry == $"ExceptionType={typeof(BadResponseException).FullName}");
        Assert.DoesNotContain(logger.Events, entry => entry.Contains(marker, StringComparison.Ordinal));
        Assert.DoesNotContain(logger.Exceptions, exception => exception is not null);
    }

    /// <summary>
    /// Checks that a multi-packet vendor response is drained before surfacing cancellation. The later
    /// scripted exchange must receive its own bytes rather than the original response's continuation.
    /// </summary>
    [Fact]
    [Trait("Category", "RuntimeResilience")]
    public async Task SendCommandAsync_AbandonedWhenAnswerIsMultiPacket_DrainsEveryFrame()
    {
        var connection = new FakeFidoHidConnection();
        var protocol = new FidoHidProtocol(connection);
        using var cts = new CancellationTokenSource();

        var racedPayload = new byte[CtapConstants.InitDataSize + 20];
        racedPayload.AsSpan().Fill(0x5A);

        byte[] keepAlive = CreateInitPacket(TestChannelId, CtapConstants.CtapHidKeepAlive, [KeepAliveUpNeeded]);
        byte[] first = CreateInitPacket(TestChannelId, CtapConstants.CtapVendorFirst, racedPayload);
        byte[] continuation = CreateContinuationPacket(TestChannelId, sequence: 0, racedPayload.AsSpan(CtapConstants.InitDataSize));
        connection.QueueResponsePackets(keepAlive, first, continuation);

        connection.OnResponseDequeued = packet =>
        {
            if (IsCommand(packet, CtapConstants.CtapHidKeepAlive))
                cts.Cancel();
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            protocol.SendCommandAsync(
                CtapConstants.CtapVendorFirst,
                ReadOnlyMemory<byte>.Empty,
                cancellationToken: cts.Token));

        Assert.All(new[] { keepAlive, first, continuation }, packet =>
            Assert.All(packet, value => Assert.Equal(0, value)));

        // The continuation frame was consumed, so the next exchange sees its own response rather
        // than the tail of the abandoned one.
        connection.OnResponseDequeued = null;
        connection.QueueResponsePackets(
            CreateInitPacket(TestChannelId, CtapConstants.CtapVendorFirst, [0xAA]));

        var afterCancel = await protocol.SendCommandAsync(
            CtapConstants.CtapVendorFirst,
            ReadOnlyMemory<byte>.Empty,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(1, afterCancel.Length);
        Assert.Equal(0xAA, afterCancel.Span[0]);
    }

    /// <summary>
    /// Checks the SDK's policy of returning a scripted CBOR success that races caller cancellation.
    /// CTAP 2.3 Proposed Standard (February 26, 2026), §11.2.9.1.5 requires the authenticator to return
    /// KEEPALIVE_CANCEL for canceled CBOR work and forbids a reply to CANCEL itself. Returning the raced
    /// success here is an SDK nonrollback policy, rather than a host requirement from that passage.
    /// </summary>
    [Fact]
    [Trait("Category", "RuntimeResilience")]
    [Trait("Audit", "YESDK-1617")]
    public async Task SendCommandAsync_CborAbandonedDuringKeepAlive_LateCtapSuccessIsReturned()
    {
        var connection = new FakeFidoHidConnection();
        var protocol = new FidoHidProtocol(connection);
        using var cts = new CancellationTokenSource();

        connection.QueueResponsePackets(
            CreateInitPacket(TestChannelId, CtapConstants.CtapHidKeepAlive, [KeepAliveUpNeeded]),
            CreateInitPacket(TestChannelId, CtapConstants.CtapHidCbor, [CtapConstants.CtapStatusSuccess, 0xA0]));
        connection.OnResponseDequeued = packet =>
        {
            if (IsCommand(packet, CtapConstants.CtapHidKeepAlive))
                cts.Cancel();
        };

        var response = await protocol.SendCommandAsync(
            CtapConstants.CtapHidCbor,
            ReadOnlyMemory<byte>.Empty,
            cancellationToken: cts.Token);

        Assert.Equal(new byte[] { CtapConstants.CtapStatusSuccess, 0xA0 }, response.ToArray());
        Assert.Equal(
            1,
            connection.SentPacketSnapshots.Count(packet => IsCommand(packet, CtapConstants.CtapHidCancel)));

        connection.OnResponseDequeued = null;
        connection.QueueResponsePackets(
            CreateInitPacket(TestChannelId, CtapConstants.CtapHidCbor, [CtapErrNoCredentials]));
        var afterCancel = await protocol.SendCommandAsync(
            CtapConstants.CtapHidCbor,
            ReadOnlyMemory<byte>.Empty,
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(CtapErrNoCredentials, afterCancel.Span[0]);
    }

    /// <summary>Only a CTAP success survives the cancel; the 0x2D acknowledgement and any other status still cancel.</summary>
    [Theory]
    [InlineData(CtapErrKeepAliveCancel)]
    [InlineData(CtapErrNoCredentials)]
    [Trait("Category", "RuntimeResilience")]
    [Trait("Audit", "YESDK-1617")]
    public async Task SendCommandAsync_CborAbandonedDuringKeepAlive_NonSuccessStillCancels(byte status)
    {
        var connection = new FakeFidoHidConnection();
        var protocol = new FidoHidProtocol(connection);
        using var cts = new CancellationTokenSource();

        connection.QueueResponsePackets(
            CreateInitPacket(TestChannelId, CtapConstants.CtapHidKeepAlive, [KeepAliveUpNeeded]),
            CreateInitPacket(TestChannelId, CtapConstants.CtapHidCbor, [status]));
        connection.OnResponseDequeued = packet =>
        {
            if (IsCommand(packet, CtapConstants.CtapHidKeepAlive))
                cts.Cancel();
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            protocol.SendCommandAsync(
                CtapConstants.CtapHidCbor,
                ReadOnlyMemory<byte>.Empty,
                cancellationToken: cts.Token));

        Assert.Equal(
            1,
            connection.SentPacketSnapshots.Count(packet => IsCommand(packet, CtapConstants.CtapHidCancel)));

        connection.OnResponseDequeued = null;
        connection.QueueResponsePackets(
            CreateInitPacket(TestChannelId, CtapConstants.CtapHidCbor, [CtapConstants.CtapStatusSuccess]));
        var afterCancel = await protocol.SendCommandAsync(
            CtapConstants.CtapHidCbor,
            ReadOnlyMemory<byte>.Empty,
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(CtapConstants.CtapStatusSuccess, afterCancel.Span[0]);
    }

    [Fact]
    [Trait("Category", "RuntimeResilience")]
    public async Task SendCommandAsync_NotAbandoned_DoesNotSendCtapHidCancel()
    {
        var connection = new FakeFidoHidConnection();
        var protocol = new FidoHidProtocol(connection);

        connection.QueueResponsePackets(
            CreateInitPacket(TestChannelId, CtapConstants.CtapHidKeepAlive, [KeepAliveUpNeeded]),
            CreateInitPacket(TestChannelId, CtapConstants.CtapVendorFirst, [0xAA]));

        var response = await protocol.SendCommandAsync(
            CtapConstants.CtapVendorFirst,
            ReadOnlyMemory<byte>.Empty,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(0xAA, response.Span[0]);
        Assert.DoesNotContain(
            connection.SentPacketSnapshots,
            packet => IsCommand(packet, CtapConstants.CtapHidCancel));
    }

    /// <summary>CTAP HID keep-alive status byte meaning a touch is awaited.</summary>
    private const byte KeepAliveUpNeeded = 0x02;
    private const byte CtapErrKeepAliveCancel = 0x2D; // CTAP2_ERR_KEEPALIVE_CANCEL
    private const byte CtapErrNoCredentials = 0x27;   // CTAP2_ERR_NO_CREDENTIALS
    private const uint TestChannelId = 0x01020304;

    private static UserPresenceContext CreateUserPresenceContext() => new()
    {
        Basis = UserPresenceBasis.PolicyRequires,
        Application = "FIDO2",
        Scope = "example.com"
    };

    private static UserPresenceNotification CreateUserPresenceNotification(IUserPresencePrompt prompt) =>
        UserPresenceNotification.Create(prompt, CreateUserPresenceContext());

    private static bool IsCommand(byte[] packet, byte command) =>
        (packet[4] & ~CtapConstants.InitPacketMask) == command;

    private static byte[] CreateInitPacket(uint channelId, byte command, ReadOnlySpan<byte> payload)
    {
        var packet = new byte[CtapConstants.PacketSize];
        BinaryPrimitives.WriteUInt32BigEndian(packet, channelId);
        packet[4] = (byte)(command | CtapConstants.InitPacketMask);
        packet[5] = (byte)(payload.Length >> 8);
        packet[6] = (byte)payload.Length;
        payload[..Math.Min(payload.Length, CtapConstants.InitDataSize)]
            .CopyTo(packet.AsSpan(CtapConstants.InitHeaderSize));
        return packet;
    }

    private static byte[] CreateContinuationPacket(uint channelId, byte sequence, ReadOnlySpan<byte> payload)
    {
        var packet = new byte[CtapConstants.PacketSize];
        BinaryPrimitives.WriteUInt32BigEndian(packet, channelId);
        packet[4] = sequence;
        payload[..Math.Min(payload.Length, CtapConstants.ContinuationDataSize)]
            .CopyTo(packet.AsSpan(CtapConstants.ContinuationHeaderSize));
        return packet;
    }

    private sealed class FakeFidoHidConnection : IFidoHidConnection, ITerminalWakeControl
    {
        private readonly Queue<byte[]> _responsePackets = new();
        private readonly TaskCompletionSource<byte[]> _heldRead =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private byte[]? _lastInitRequest;
        private bool _initResponseSent;

        public int PacketSize => CtapConstants.PacketSize;

        public ConnectionType Type => ConnectionType.HidFido;

        public int InitRequestCount { get; private set; }
        public int TerminalWakeCount { get; private set; }
        public bool IsDisposed { get; private set; }
        public bool HoldNextReceive { get; set; }
        public TaskCompletionSource PendingReceive { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool ThrowOnNextSend { get; set; }
        public Func<byte[], byte[]>? InitPayloadTransform { get; set; }

        /// <summary>
        /// Invoked as each queued packet is handed to the protocol, letting a test act at a
        /// precise point mid-exchange — notably abandoning the caller while a keep-alive is
        /// being processed.
        /// </summary>
        public Action<byte[]>? OnResponseDequeued { get; set; }

        public List<ReadOnlyMemory<byte>> RetainedSentPackets { get; } = [];
        public List<byte[]> SentPacketSnapshots { get; } = [];
        public byte[]? DeliveredInitResponse { get; private set; }

        public void QueueResponsePackets(params byte[][] packets)
        {
            foreach (var packet in packets)
            {
                _responsePackets.Enqueue(packet);
            }
        }

        public Task SendAsync(ReadOnlyMemory<byte> packet, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RetainedSentPackets.Add(packet);
            byte[] snapshot = packet.ToArray();
            SentPacketSnapshots.Add(snapshot);
            if ((snapshot[4] & ~CtapConstants.InitPacketMask) == CtapConstants.CtapHidInit)
            {
                InitRequestCount++;
                _lastInitRequest = snapshot;
                _initResponseSent = false;
            }

            if (ThrowOnNextSend)
            {
                ThrowOnNextSend = false;
                throw new IOException("Scripted send failure.");
            }

            return Task.CompletedTask;
        }

        public void ClearCapturedPackets()
        {
            RetainedSentPackets.Clear();
            SentPacketSnapshots.Clear();
        }

        public Task<byte[]> ReceiveAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (HoldNextReceive)
            {
                HoldNextReceive = false;
                PendingReceive.TrySetResult();
                return _heldRead.Task;
            }
            if (!_initResponseSent)
            {
                _initResponseSent = true;
                var response = CreateInitResponse();
                DeliveredInitResponse = response;
                return Task.FromResult(response);
            }

            var packet = _responsePackets.Dequeue();
            OnResponseDequeued?.Invoke(packet);
            return Task.FromResult(packet);
        }

        public void Dispose()
        {
            IsDisposed = true;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public void RequestTerminalWake()
        {
            TerminalWakeCount++;
            _heldRead.TrySetException(new InvalidOperationException("Terminal wake"));
        }

        private byte[] CreateInitResponse()
        {
            if (_lastInitRequest is null)
                throw new InvalidOperationException("INIT request was not sent.");

            var payload = new byte[17];
            _lastInitRequest.AsSpan(CtapConstants.InitHeaderSize, CtapConstants.NonceSize).CopyTo(payload);
            BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(8), TestChannelId);
            payload[12] = 2;
            payload[13] = 5;
            payload[14] = 8;
            payload[15] = 0;
            payload[16] = 0;
            if (InitPayloadTransform is not null)
                payload = InitPayloadTransform(payload);
            return CreateInitPacket(CtapConstants.BroadcastChannelId, CtapConstants.CtapHidInit, payload);
        }
    }

    private sealed class FixedReportHidConnection(byte[] inputReport) : IHidConnection
    {
        public ConnectionType Type => ConnectionType.Hid;
        public int InputReportSize => CtapConstants.PacketSize;
        public int OutputReportSize => CtapConstants.PacketSize;

        public byte[] GetReport() => inputReport;

        public void SetReport(byte[] report)
        {
        }

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class RecordingUserPresencePrompt(
        Exception? requestedException = null,
        Exception? resolvedException = null) : IUserPresencePrompt
    {
        public List<UserPresenceContext> Requested { get; } = [];
        public List<(UserPresenceContext Context, UserPresenceOutcome Outcome, CancellationToken CancellationToken)>
            Resolved
        { get; } = [];

        public ValueTask OnUserPresenceRequestedAsync(
            UserPresenceContext context,
            CancellationToken cancellationToken)
        {
            Requested.Add(context);
            if (requestedException is not null)
            {
                throw requestedException;
            }

            return default;
        }

        public ValueTask OnUserPresenceResolvedAsync(
            UserPresenceContext context,
            UserPresenceOutcome outcome,
            CancellationToken cancellationToken)
        {
            Resolved.Add((context, outcome, cancellationToken));
            return resolvedException is null
                ? default
                : ValueTask.FromException(resolvedException);
        }
    }

    private sealed class RecordingLogger : ILogger<FidoHidProtocol>
    {
        public List<Exception?> Exceptions { get; } = [];
        public List<string> Events { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Events.Add(formatter(state, exception));
            if (state is IEnumerable<KeyValuePair<string, object?>> values)
            {
                foreach (var value in values)
                    Events.Add($"{value.Key}={value.Value}");
            }
            if (exception is not null)
                Events.Add(exception.ToString());
            Exceptions.Add(exception);
        }
    }
}