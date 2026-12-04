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

using Microsoft.Extensions.Logging;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Protocols.Otp.Hid;

namespace Yubico.YubiKit.YubiOtp.Backend;

/// <summary>
/// Backend implementation for YubiOTP operations over OTP HID (8-byte feature reports).
/// Delegates to <see cref="IOtpHidProtocol"/>. Data reads require the expected prefix plus two CRC bytes
/// and validate that prefix; excess bytes are not returned. Writes check minimum status length here,
/// not the data-response CRC. CRC detects transmission errors, not cryptographic authenticity.
/// </summary>
internal sealed class HidBackend : IYubiOtpBackend
{
    private static readonly ILogger Logger =
        YubiKitLogging.LoggerFactory.CreateLogger<HidBackend>();

    private readonly IOtpHidProtocol _protocol;

    public HidBackend(IOtpHidProtocol protocol)
    {
        ArgumentNullException.ThrowIfNull(protocol);
        _protocol = protocol;
    }

    public static async ValueTask<YubiOtpInitialization> ReadInitialStateAsync(
        IOtpHidProtocol protocol,
        CancellationToken cancellationToken)
    {
        var status = await protocol.ReadStatusAsync(cancellationToken).ConfigureAwait(false);
        // Core's first report establishes protocol firmware (with the NEO refresh when needed);
        // this returned status comes from a second report. Effective overrides are applied later.
        var firmwareVersion = protocol.FirmwareVersion
                              ?? new FirmwareVersion(status.Span[0], status.Span[1], status.Span[2]);

        return new YubiOtpInitialization(firmwareVersion, status);
    }

    public async ValueTask<ReadOnlyMemory<byte>> WriteUpdateAsync(
        ConfigSlot slot,
        ReadOnlyMemory<byte> data,
        CancellationToken cancellationToken)
    {
        Logger.LogDebug("HidBackend WriteUpdate: slot={Slot}", slot);

        var response = await _protocol.SendAndReceiveAsync((byte)slot, data, cancellationToken)
            .ConfigureAwait(false);

        if (response.Length < YubiOtpConstants.StatusBytesLength)
        {
            throw new BadResponseException(
                $"WriteUpdate response too short. Expected at least {YubiOtpConstants.StatusBytesLength} bytes, got {response.Length}.");
        }

        return response;
    }

    public async ValueTask<ReadOnlyMemory<byte>> SendAndReceiveAsync(
        ConfigSlot slot,
        ReadOnlyMemory<byte> data,
        int expectedLength,
        UserPresenceNotification userPresenceNotification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(userPresenceNotification);

        Logger.LogDebug("HidBackend SendAndReceive: slot={Slot}, expectedLength={Length}", slot, expectedLength);

        Exception? primaryException = null;
        var outcome = UserPresenceOutcome.Failed;
        ReadOnlyMemory<byte> response = default;
        var wasResponseTransferred = false;
        try
        {
            response = await _protocol.SendAndReceiveAsync(
                    (byte)slot,
                    data,
                    userPresenceNotification,
                    cancellationToken)
                .ConfigureAwait(false);

            // CRC validation: response contains [data...][crc_lo][crc_hi]
            var totalLength = expectedLength + 2;
            if (response.Length < totalLength)
            {
                throw new BadResponseException(
                    $"Response too short for CRC validation. Expected at least {totalLength} bytes, got {response.Length}.");
            }

            if (!ChecksumUtils.CheckCrc(response.Span, totalLength))
            {
                throw new BadResponseException("Invalid CRC in OTP HID response.");
            }

            outcome = UserPresenceOutcome.Completed;
            await userPresenceNotification.ResolveAsync(outcome).ConfigureAwait(false);
            if (slot is ConfigSlot.ChalHmac1 or ConfigSlot.ChalHmac2)
            {
                CryptographicOperations.ZeroMemory(MemoryMarshal.AsMemory(response[expectedLength..]).Span);
            }

            wasResponseTransferred = true;
            return response[..expectedLength];
        }
        catch (OperationCanceledException ex) when (cancellationToken.IsCancellationRequested)
        {
            outcome = UserPresenceOutcome.Cancelled;
            primaryException = ex;
            throw;
        }
        catch (OtpHidTouchTimeoutException ex)
        {
            outcome = UserPresenceOutcome.TimedOut;
            primaryException = ex;
            throw;
        }
        catch (Exception ex)
        {
            primaryException = ex;
            throw;
        }
        finally
        {
            await userPresenceNotification.ResolveAsync(outcome, primaryException).ConfigureAwait(false);
            if (!wasResponseTransferred && !response.IsEmpty)
            {
                CryptographicOperations.ZeroMemory(MemoryMarshal.AsMemory(response).Span);
            }
        }
    }
}