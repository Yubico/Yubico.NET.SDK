// Copyright 2025 Yubico AB
// Licensed under the Apache License, Version 2.0 (the "License").

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.Buffers.Binary;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Utilities;

namespace Yubico.YubiKit.Core.Protocols.Fido.Hid;

/// <summary>
/// Implements FIDO CTAP HID protocol for communication with YubiKey FIDO interface.
/// Supports CTAP HID framing, channel management, and YubiKey Management vendor commands.
/// Based on FIDO CTAP HID Protocol Specification.
/// </summary>
/// <remarks>
///     This class admits one logical exchange, including lazy channel initialization, at a time and refuses
///     overlap. CTAP 2.3 Proposed Standard (February 26, 2026), §11.2.5 distinguishes same-channel INIT
///     resynchronization from another channel's busy response; an arbitrary foreign initialization packet
///     is not an abort command. The guard covers an exchange rather than a multi-exchange applet workflow.
/// </remarks>
internal class FidoHidProtocol(
    IFidoHidConnection connection,
    ILogger<FidoHidProtocol>? logger = null,
    Func<int, byte[]>? responseBufferFactory = null)
    : IFidoHidProtocol, IAsyncDisposable
{
    private readonly IFidoHidConnection _connection = connection ?? throw new ArgumentNullException(nameof(connection));
    private readonly ExchangeGuard _exchangeGuard = new();
    private readonly DisposalGate _disposalGate = new();
    private readonly AsyncLocal<bool> _insideExchange = new();
    private readonly ILogger<FidoHidProtocol> _logger = logger ?? NullLogger<FidoHidProtocol>.Instance;
    private readonly Func<int, byte[]> _responseBufferFactory = responseBufferFactory ?? (static length => new byte[length]);
    private uint? _channelId;
    private FirmwareVersion? _firmwareVersion;
    private bool _isDisposed;

    // Only identification discards the connection on cancellation. Sessions must drain the response.
    internal CancellationToken IdentificationStop { private get; set; }

    public bool IsChannelInitialized => _channelId.HasValue;
    public FirmwareVersion? FirmwareVersion => _firmwareVersion;

    /// <inheritdoc cref="IProtocol.Configure" />
    public void Configure(FirmwareVersion version, ProtocolConfiguration? configuration = null)
    {
        _logger.LogDebug("HID protocol configured for firmware version {Version}", version);
    }

    /// <inheritdoc cref="IFidoHidProtocol.InitializeAsync" />
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);

        await _exchangeGuard.RunAsync(
                async exchangeToken =>
                {
                    _insideExchange.Value = true;
                    try
                    {
                        await EnsureChannelInitializedAsync(exchangeToken).ConfigureAwait(false);
                        return true;
                    }
                    finally { _insideExchange.Value = false; }
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<ReadOnlyMemory<byte>> SendCommandAsync(
        byte command,
        ReadOnlyMemory<byte> data,
        CancellationToken cancellationToken = default) =>
        SendCommandAsync(command, data, UserPresenceNotification.None, cancellationToken);

    /// <inheritdoc cref="IFidoHidProtocol.SendCommandAsync(byte, ReadOnlyMemory{byte}, UserPresenceNotification, CancellationToken)" />
    public Task<ReadOnlyMemory<byte>> SendCommandAsync(
        byte command,
        ReadOnlyMemory<byte> data,
        UserPresenceNotification userPresenceNotification,
        CancellationToken cancellationToken = default) =>
        SendCommandAsync(command, data, userPresenceNotification, cancellationToken, onCtapSuccess: null);

    // The internal reset observer records device state, even if a subsequent host callback fails.
    internal async Task<ReadOnlyMemory<byte>> SendCommandAsync(
        byte command,
        ReadOnlyMemory<byte> data,
        UserPresenceNotification userPresenceNotification,
        CancellationToken cancellationToken,
        Action? onCtapSuccess)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        ArgumentNullException.ThrowIfNull(userPresenceNotification);

        _logger.LogTrace("Sending CTAP HID command 0x{Command:X2} with {Length} bytes",
            command, data.Length);

        var response = await _exchangeGuard.RunAsync(
                async exchangeToken =>
                {
                    _insideExchange.Value = true;
                    try
                    {
                        await EnsureChannelInitializedAsync(exchangeToken).ConfigureAwait(false);
                        return await TransmitCommand(
                                _channelId!.Value,
                                command,
                                data,
                                userPresenceNotification,
                                exchangeToken,
                                cancellationToken,
                                onCtapSuccess)
                            .ConfigureAwait(false);
                    }
                    finally { _insideExchange.Value = false; }
                },
                cancellationToken)
            .ConfigureAwait(false);

        try
        {
            _logger.LogTrace("Received CTAP HID command response: {Length} bytes", response.Length);
            return response;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsMemory(response).Span);
            throw;
        }
    }

    /// <summary>
    /// Initializes the CTAP HID channel if not already done. Must be called from within the
    /// exchange guard (or single-threaded initialization) — the INIT handshake is itself an
    /// exchange that must not interleave with other traffic.
    /// </summary>
    private async Task EnsureChannelInitializedAsync(CancellationToken cancellationToken)
    {
        if (IsChannelInitialized)
            return;

        _logger.LogDebug("Auto-initializing HID channel");
        await AcquireCtapHidChannelAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Acquires a CTAP HID channel by sending CTAPHID_INIT to the broadcast channel.
    /// </summary>
    private async Task AcquireCtapHidChannelAsync(CancellationToken cancellationToken)
    {
        _logger.LogDebug("Acquiring CTAP HID channel");

        // Generate 8-byte random nonce
        var nonce = new byte[CtapConstants.NonceSize];
        RandomNumberGenerator.Fill(nonce);
        try
        {
            // Send CTAPHID_INIT to broadcast channel
            var response = await TransmitCommand(
                    CtapConstants.BroadcastChannelId,
                    CtapConstants.CtapHidInit,
                    nonce.AsMemory(),
                    UserPresenceNotification.None,
                    exchangeToken: cancellationToken)
                .ConfigureAwait(false);

            // Verify nonce echo
            if (response.Length < 17)  // nonce(8) + channelId(4) + version(1) + firmware(3) + capabilities(1)
            {
                _logger.LogError("CTAPHID_INIT response too short: {Length} bytes. Expected at least 17.", response.Length);
                throw new BadResponseException($"CTAPHID_INIT response too short: {response.Length} bytes");
            }

            var receivedNonce = response.Span[..CtapConstants.NonceSize];
            if (!CryptographicOperations.FixedTimeEquals(nonce, receivedNonce))
            {
                _logger.LogError("CTAPHID_INIT nonce mismatch");
                throw new BadResponseException("CTAPHID_INIT nonce mismatch");
            }

            // Extract channel ID (bytes 8-11, big-endian)
            _channelId = BinaryPrimitives.ReadUInt32BigEndian(response.Span[8..12]);

            // INIT's vendor-defined major/minor/build bytes (13-15), distinct from protocol version at 12.
            // CTAP 2.3 Proposed Standard §11.2.9.1.3 permits responses longer than the 17-byte base layout.
            if (response.Length >= 16)
            {
                var major = response.Span[13];
                var minor = response.Span[14];
                var patch = response.Span[15];
                _firmwareVersion = new FirmwareVersion(major, minor, patch);
                _logger.LogDebug("Extracted firmware version from CTAPHID_INIT: {Version}", _firmwareVersion);
            }

            _logger.LogDebug("Acquired CTAP HID channel: 0x{ChannelId:X8}", _channelId.Value);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(nonce);
        }
    }

    /// <summary>
    /// Transmits a CTAP HID command and receives the response.
    /// </summary>
    private async Task<ReadOnlyMemory<byte>> TransmitCommand(
        uint channelId,
        byte command,
        ReadOnlyMemory<byte> data,
        UserPresenceNotification userPresenceNotification,
        CancellationToken exchangeToken,
        CancellationToken callerToken = default,
        Action? onCtapSuccess = null)
    {
        await SendRequest(channelId, command, data, exchangeToken).ConfigureAwait(false);
        return await ReceiveResponse(
                channelId,
                command,
                userPresenceNotification,
                IdentificationStop.CanBeCanceled ? IdentificationStop : exchangeToken,
                callerToken,
                onCtapSuccess)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Sends a CTAP HID request with proper packet framing.
    /// </summary>
    private async Task SendRequest(
        uint channelId,
        byte command,
        ReadOnlyMemory<byte> data,
        CancellationToken cancellationToken)
    {
        if (data.Length > CtapConstants.MaxPayloadSize)
            throw new ArgumentException(
                $"Data length {data.Length} exceeds max payload size {CtapConstants.MaxPayloadSize}",
                nameof(data));

        _logger.LogTrace("Sending CTAP HID command 0x{Command:X2} with {Length} bytes", command, data.Length);

        // Send initialization packet
        var initPacket = ConstructInitPacket(channelId, command, data.Span, data.Length);
        try
        {
            await _connection.SendAsync(initPacket, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(initPacket);
        }

        // Send continuation packets if needed
        if (data.Length > CtapConstants.InitDataSize)
        {
            var remaining = data[CtapConstants.InitDataSize..];
            byte sequence = 0;

            while (remaining.Length > 0)
            {
                var span = remaining.Span;
                var chunkSize = Math.Min(span.Length, CtapConstants.ContinuationDataSize);
                var continuationPacket = ConstructContinuationPacket(channelId, sequence, span[..chunkSize]);
                try
                {
                    await _connection.SendAsync(continuationPacket, cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(continuationPacket);
                }

                remaining = remaining[chunkSize..];
                sequence++;
            }

            _logger.LogTrace("Sent {Count} continuation packets", sequence);
        }
    }

    /// <summary>
    /// Receives a CTAP HID response, handling keep-alive and multi-packet responses.
    /// </summary>
    /// <remarks>
    /// <paramref name="exchangeToken"/> governs reads. Only disposable identification can interrupt them.
    /// <paramref name="callerToken"/> is signal-only: after a keep-alive it can trigger one
    /// CTAPHID_CANCEL, followed by draining the original response. It never interrupts a pending read;
    /// without further input the exchange can remain pending indefinitely. Transport/framing failures
    /// still require recovery; an uncancellable read token alone does not ensure a successful drain.
    /// </remarks>
    private async Task<ReadOnlyMemory<byte>> ReceiveResponse(
        uint channelId,
        byte expectedCommand,
        UserPresenceNotification userPresenceNotification,
        CancellationToken exchangeToken,
        CancellationToken callerToken,
        Action? onCtapSuccess)
    {
        _logger.LogTrace("Receiving CTAP HID response");

        var (initPacket, isCancelRequested, promptFailure) = await ReceiveTerminalPacketAsync(
            channelId, userPresenceNotification, exchangeToken, callerToken).ConfigureAwait(false);

        var wasTerminalResponseDrained = false;
        try
        {
            int responseLength = ValidateTerminalResponse(initPacket, channelId, expectedCommand);
            byte[] responseData = _responseBufferFactory(responseLength);
            var wasOwnershipTransferred = false;
            try
            {
                await ReadResponseDataAsync(initPacket, responseData, responseLength, channelId, exchangeToken)
                    .ConfigureAwait(false);
                wasTerminalResponseDrained = true;
                bool isCtapSuccess = IsCtapSuccess(expectedCommand, responseData);
                if (isCtapSuccess)
                    onCtapSuccess?.Invoke();

                // Surface a callback failure after complete drain and confirmation, before fallible logging.
                promptFailure?.Throw();
                _logger.LogTrace("Received {Length} bytes in response", responseLength);

                // CTAP 2.3 Proposed Standard §11.2.9.1.5 requires the authenticator to return
                // KEEPALIVE_CANCEL on the canceled original CBOR request, with no reply to CANCEL itself.
                // Returning a raced CBOR success is this SDK's nonrollback policy, not a normative host rule.
                if (isCancelRequested && !isCtapSuccess)
                    callerToken.ThrowIfCancellationRequested();

                wasOwnershipTransferred = true;
                return responseData;
            }
            finally
            {
                if (!wasOwnershipTransferred)
                    CryptographicOperations.ZeroMemory(responseData);
            }
        }
        catch (Exception) when (promptFailure is not null && !wasTerminalResponseDrained)
        {
            WarnAboutTerminalValidationFailure(promptFailure.SourceException);
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(initPacket);
        }
    }

    private void WarnAboutTerminalValidationFailure(Exception promptFailure)
    {
        try
        {
            _logger.LogWarning(
                "User-presence callback failed before CTAP HID terminal response validation also failed; exception type {ExceptionType}",
                promptFailure.GetType().FullName);
        }
        catch (Exception)
        {
            // A logging failure must not replace the original transport or framing failure.
        }
    }

    private async Task<(byte[] Packet, bool IsCancelRequested, ExceptionDispatchInfo? PromptFailure)>
        ReceiveTerminalPacketAsync(uint channelId, UserPresenceNotification userPresenceNotification,
            CancellationToken exchangeToken, CancellationToken callerToken)
    {
        var isCancelRequested = false;
        ExceptionDispatchInfo? promptFailure = null;

        // Get initialization packet, handling keep-alive
        var initPacket = await _connection.ReceiveAsync(exchangeToken).ConfigureAwait(false);
        while (IsKeepAlivePacket(initPacket))
        {
            bool isUserPresenceNeeded;
            try
            {
                ValidateInitPacket(initPacket, channelId);
                isUserPresenceNeeded = promptFailure is null && IsUserPresenceKeepAlive(initPacket);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(initPacket);
            }

            if (isUserPresenceNeeded)
            {
                try
                {
                    await userPresenceNotification.RequestAsync(UserPresenceBasis.DeviceWaiting, callerToken)
                        .ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    promptFailure = ExceptionDispatchInfo.Capture(ex);
                }
            }

            // Abandoning a ceremony without telling the authenticator leaves it holding a
            // user-presence request on a channel nobody is servicing. A failed callback has
            // the same consequence unless this admitted exchange is cancelled and drained.
            if (!isCancelRequested && (callerToken.IsCancellationRequested || promptFailure is not null))
            {
                _logger.LogDebug("Operation abandoned during keep-alive; sending CTAPHID_CANCEL");
                try
                {
                    await SendRequest(
                            channelId,
                            CtapConstants.CtapHidCancel,
                            ReadOnlyMemory<byte>.Empty,
                            exchangeToken)
                        .ConfigureAwait(false);
                }
                catch (Exception ex) when (promptFailure is not null)
                {
                    _logger.LogWarning("Unable to send CTAPHID_CANCEL after user-presence callback failed; exception type {ExceptionType}",
                        ex.GetType().FullName);
                }

                isCancelRequested = true;
            }

            _logger.LogTrace("Received keep-alive, waiting for response");
            initPacket = await _connection.ReceiveAsync(exchangeToken).ConfigureAwait(false);
        }

        return (initPacket, isCancelRequested, promptFailure);
    }

    private static bool IsCtapSuccess(byte command, ReadOnlySpan<byte> response) =>
        command == CtapConstants.CtapHidCbor
        && response.Length > 0
        && response[0] == CtapConstants.CtapStatusSuccess;

    private static bool IsUserPresenceKeepAlive(ReadOnlySpan<byte> packet) =>
        GetPacketLength(packet) > 0 && packet[CtapConstants.InitHeaderSize] == CtapConstants.KeepAliveStatusUpNeeded;

    private static int ValidateTerminalResponse(ReadOnlySpan<byte> packet, uint channelId, byte expectedCommand)
    {
        ValidateInitPacket(packet, channelId);
        int responseLength = GetPacketLength(packet);
        if (responseLength > CtapConstants.MaxPayloadSize)
            throw new BadResponseException($"Response length {responseLength} exceeds max payload size");

        byte responseCommand = GetPacketCommand(packet);
        if (responseCommand == CtapConstants.CtapHidError)
        {
            byte errorCode = responseLength > 0 ? packet[CtapConstants.InitHeaderSize] : (byte)0x7F;
            throw new InvalidOperationException($"CTAP HID error response: 0x{errorCode:X2}");
        }

        byte normalizedExpectedCommand = (byte)(expectedCommand & ~CtapConstants.InitPacketMask);
        if (responseCommand != normalizedExpectedCommand)
            throw new BadResponseException(
                $"CTAP HID response command 0x{responseCommand:X2} does not match request command 0x{expectedCommand:X2}");

        return responseLength;
    }

    private async Task ReadResponseDataAsync(ReadOnlyMemory<byte> initPacket, byte[] responseData,
        int responseLength, uint channelId, CancellationToken exchangeToken)
    {
        // The caller owns the initial packet; this method owns each continuation it receives.
        int initDataLength = Math.Min(responseLength, CtapConstants.InitDataSize);
        initPacket.Span.Slice(CtapConstants.InitHeaderSize, initDataLength).CopyTo(responseData);

        int bytesReceived = initDataLength;
        byte expectedSequence = 0;
        while (bytesReceived < responseLength)
        {
            var contPacket = await _connection.ReceiveAsync(exchangeToken).ConfigureAwait(false);
            try
            {
                ValidateContinuationPacket(contPacket, channelId, expectedSequence);
                int contDataLength = Math.Min(responseLength - bytesReceived, CtapConstants.ContinuationDataSize);
                contPacket.AsSpan(CtapConstants.ContinuationHeaderSize, contDataLength)
                    .CopyTo(responseData.AsSpan(bytesReceived));

                bytesReceived += contDataLength;
                expectedSequence++;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(contPacket);
            }
        }
    }

    /// <summary>
    /// Constructs a CTAP HID initialization packet.
    /// </summary>
    private static byte[] ConstructInitPacket(uint channelId, byte command, ReadOnlySpan<byte> data, int totalLength)
    {
        var packet = new byte[CtapConstants.PacketSize];

        // Channel ID (4 bytes, big-endian)
        BinaryPrimitives.WriteUInt32BigEndian(packet, channelId);

        // Command byte with init bit set (bit 7)
        packet[4] = (byte)(command | CtapConstants.InitPacketMask);

        // Payload length (2 bytes, big-endian)
        packet[5] = (byte)(totalLength >> 8);
        packet[6] = (byte)(totalLength & 0xFF);

        // Data payload (up to 57 bytes)
        var bytesToCopy = Math.Min(data.Length, CtapConstants.InitDataSize);
        data[..bytesToCopy].CopyTo(packet.AsSpan(CtapConstants.InitHeaderSize));

        return packet;
    }

    /// <summary>
    /// Constructs a CTAP HID continuation packet.
    /// </summary>
    private static byte[] ConstructContinuationPacket(uint channelId, byte sequence, ReadOnlySpan<byte> data)
    {
        var packet = new byte[CtapConstants.PacketSize];

        // Channel ID (4 bytes, big-endian)
        BinaryPrimitives.WriteUInt32BigEndian(packet, channelId);

        // Sequence number with init bit clear (bit 7 = 0)
        packet[4] = (byte)(sequence & ~CtapConstants.InitPacketMask);

        // Data payload (up to 59 bytes)
        var bytesToCopy = Math.Min(data.Length, CtapConstants.ContinuationDataSize);
        data[..bytesToCopy].CopyTo(packet.AsSpan(CtapConstants.ContinuationHeaderSize));

        return packet;
    }

    /// <summary>
    /// Extracts the command byte from a packet, removing the init bit.
    /// </summary>
    private static byte GetPacketCommand(ReadOnlySpan<byte> packet) =>
        (byte)(packet[4] & ~CtapConstants.InitPacketMask);

    private static bool IsKeepAlivePacket(ReadOnlySpan<byte> packet) =>
        packet.Length >= CtapConstants.InitHeaderSize &&
        (packet[4] & CtapConstants.InitPacketMask) != 0 &&
        GetPacketCommand(packet) == CtapConstants.CtapHidKeepAlive;

    private static void ValidateInitPacket(ReadOnlySpan<byte> packet, uint channelId)
    {
        if (packet.Length != CtapConstants.PacketSize)
            throw new BadResponseException("CTAP HID init packet must be exactly 64 bytes");

        var packetChannelId = BinaryPrimitives.ReadUInt32BigEndian(packet);
        if (packetChannelId != channelId)
            throw new BadResponseException("CTAP HID init packet channel mismatch");

        if ((packet[4] & CtapConstants.InitPacketMask) == 0)
            throw new BadResponseException("CTAP HID response packet is not an init packet");
    }

    private static void ValidateContinuationPacket(ReadOnlySpan<byte> packet, uint channelId, byte expectedSequence)
    {
        if (packet.Length != CtapConstants.PacketSize)
            throw new BadResponseException("CTAP HID continuation packet must be exactly 64 bytes");

        var packetChannelId = BinaryPrimitives.ReadUInt32BigEndian(packet);
        if (packetChannelId != channelId)
            throw new BadResponseException("CTAP HID continuation packet channel mismatch");

        if ((packet[4] & CtapConstants.InitPacketMask) != 0)
            throw new BadResponseException("CTAP HID continuation packet has init bit set");

        var sequence = packet[4];
        if (!IsExpectedContinuationSequence(sequence, expectedSequence))
            throw new BadResponseException("CTAP HID continuation packet sequence mismatch");
    }

    internal static bool IsExpectedContinuationSequence(byte sequence, byte expectedSequence) =>
        (sequence & ~CtapConstants.InitPacketMask) == (expectedSequence & ~CtapConstants.InitPacketMask);

    /// <summary>
    /// Extracts the payload length from an init packet.
    /// </summary>
    private static int GetPacketLength(ReadOnlySpan<byte> packet) =>
        (packet[5] << 8) | packet[6];

    /// <summary>
    ///     Releases this protocol. The connection is NOT disposed: a protocol is a user of the connection it
    ///     was handed, never its owner. Whoever created the connection disposes it.
    /// </summary>
    public void Dispose()
    {
        if (_insideExchange.Value)
            throw new InvalidOperationException("Cannot synchronously dispose FIDO from its own exchange.");
        _disposalGate.Dispose(() =>
        {
            ValueTask drain = _exchangeGuard.CloseAndDrainAsync();
            if (!drain.IsCompleted && _connection is ITerminalWakeControl wake)
                wake.RequestTerminalWake();
            drain.AsTask().GetAwaiter().GetResult();
            _channelId = null;
            _isDisposed = true;
        });
    }

    public ValueTask DisposeAsync()
    {
        if (_insideExchange.Value)
            throw new InvalidOperationException("Cannot dispose FIDO from its own exchange.");
        return _disposalGate.DisposeAsync(async () =>
        {
            ValueTask drain = _exchangeGuard.CloseAndDrainAsync();
            if (!drain.IsCompleted && _connection is ITerminalWakeControl wake)
                wake.RequestTerminalWake();
            await drain.ConfigureAwait(false);
            _channelId = null;
            _isDisposed = true;
        });
    }
}