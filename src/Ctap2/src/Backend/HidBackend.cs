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
using Yubico.YubiKit.Core.Protocols.Fido.Hid;

namespace Yubico.YubiKit.Ctap2.Backend;

/// <summary>
/// FIDO backend that communicates over FIDO HID (CTAPHID_CBOR command).
/// </summary>
/// <remarks>Uses a borrowed protocol. HID keep-alive status 0x02 can request a device-wait
/// notification; the backend resolves the operation from the drained CTAP status before typed
/// decoding. Completed means CTAP success, not verified presence, UV or RP authentication.
/// A successful status-stripped view shares Core's accumulated response array and has no cleanup owner.
/// Failure cleanup clears that untransferred array after terminal resolution, not independent input-report
/// or decoded copies.</remarks>
internal sealed class HidBackend : ICtap2Backend
{
    private readonly IFidoHidProtocol _protocol;
    private readonly ILogger _logger;

    public HidBackend(IFidoHidProtocol protocol)
    {
        ArgumentNullException.ThrowIfNull(protocol);
        _protocol = protocol;
        _logger = YubiKitLogging.LoggerFactory.CreateLogger(nameof(HidBackend));
    }

    public async Task<ReadOnlyMemory<byte>> SendCborAsync(
        ReadOnlyMemory<byte> request,
        UserPresenceNotification userPresenceNotification,
        CancellationToken cancellationToken = default,
        Action? onSuccess = null) =>
        (await SendCborCoreAsync(request, userPresenceNotification, cancellationToken, onSuccess, reportSelectionStatus: false)
            .ConfigureAwait(false)).Data;

    public Task<(CtapStatus Status, ReadOnlyMemory<byte> Data)> SendAssertionForSelectionAsync(
        ReadOnlyMemory<byte> request, UserPresenceNotification notification, CancellationToken cancellationToken) =>
        SendCborCoreAsync(request, notification, cancellationToken, onSuccess: null, reportSelectionStatus: true);

    private async Task<(CtapStatus Status, ReadOnlyMemory<byte> Data)> SendCborCoreAsync(
        ReadOnlyMemory<byte> request, UserPresenceNotification userPresenceNotification,
        CancellationToken cancellationToken, Action? onSuccess, bool reportSelectionStatus)
    {
        ArgumentNullException.ThrowIfNull(userPresenceNotification);

        if (request.Length < 1)
        {
            throw new ArgumentException("Request must contain at least the command byte.", nameof(request));
        }

        _logger.LogDebug(
            "Sending CTAP CBOR via HID: command=0x{Command:X2}, payload={Length} bytes",
            request.Span[0], request.Length - 1);

        // Send the full CTAP request (command byte + CBOR payload) via CTAPHID_CBOR
        var outcome = UserPresenceOutcome.Failed;
        Exception? primaryException = null;
        ReadOnlyMemory<byte> response = default;
        var wasResponseTransferred = false;
        Action? confirmDrain = onSuccess is null ? null : () =>
        {
            outcome = UserPresenceOutcome.Completed;
            onSuccess();
        };
        try
        {
            response = await SendCommandAsync(request, userPresenceNotification, cancellationToken, confirmDrain)
                .ConfigureAwait(false);

            if (response.Length < 1)
            {
                throw new BadResponseException("The HID CTAP response did not contain a status byte.");
            }

            // The production protocol has already notified at the validated drain boundary.
            if (outcome != UserPresenceOutcome.Completed && response.Span[0] == (byte)CtapStatus.Success)
                confirmDrain?.Invoke();

            var status = (CtapStatus)response.Span[0];
            outcome = status switch
            {
                CtapStatus.Success => UserPresenceOutcome.Completed,
                CtapStatus.KeepAliveCancel => UserPresenceOutcome.Cancelled,
                CtapStatus.UserActionTimeout => UserPresenceOutcome.TimedOut,
                _ => UserPresenceOutcome.Failed
            };
            if (reportSelectionStatus && status is CtapStatus.NoCredentials or CtapStatus.RequestTooLarge)
            {
                if (response.Length != 1)
                    throw new BadResponseException("A CTAP error response must contain only the status byte.");
                await userPresenceNotification.ResolveAsync(outcome).ConfigureAwait(false);
                return (status, default); // The finally clears the untransferred response.
            }
            CtapException.ThrowIfError(status);

            _logger.LogDebug("CTAP CBOR response: status={Status}, data={Length} bytes",
                status, response.Length - 1);

            await userPresenceNotification.ResolveAsync(UserPresenceOutcome.Completed).ConfigureAwait(false);

            // Transfer the status-stripped view after notification resolution; typed decode follows later.
            wasResponseTransferred = true;
            return (status, response[1..]);
        }
        catch (OperationCanceledException ex) when (cancellationToken.IsCancellationRequested && outcome != UserPresenceOutcome.Completed)
        {
            outcome = UserPresenceOutcome.Cancelled;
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
            try
            {
                await userPresenceNotification.ResolveAsync(outcome, primaryException).ConfigureAwait(false);
            }
            finally
            {
                if (!wasResponseTransferred && !response.IsEmpty)
                    CryptographicOperations.ZeroMemory(MemoryMarshal.AsMemory(response).Span);
            }
        }
    }

    private Task<ReadOnlyMemory<byte>> SendCommandAsync(ReadOnlyMemory<byte> request,
        UserPresenceNotification notification, CancellationToken cancellationToken, Action? confirmDrain) =>
        confirmDrain is not null && _protocol is FidoHidProtocol protocol
            ? protocol.SendCommandAsync(CtapConstants.CtapHidCbor, request, notification, cancellationToken, confirmDrain)
            : _protocol.SendCommandAsync(CtapConstants.CtapHidCbor, request, notification, cancellationToken);
}