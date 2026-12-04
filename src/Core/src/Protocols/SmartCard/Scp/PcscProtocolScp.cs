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

using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Utilities;

namespace Yubico.YubiKit.Core.Protocols.SmartCard.Scp;

/// <summary>
///     Decorator that wraps an ISmartCardProtocol with SCP (Secure Channel Protocol) functionality.
///     Ordinary exchanges use the SCP processor; SelectAsync sends a plaintext SELECT and retains the local
///     secure graph rather than reestablishing authentication. Overlapping calls are refused
///     by the same guard as the wrapped protocol (SCP MAC chaining makes
///     interleaving doubly fatal — each MAC depends on the previous command's MAC).
/// </summary>
internal sealed class PcscProtocolScp : ISmartCardProtocol, IAsyncDisposable
{
    private readonly PcscProtocol _baseProtocol;
    private readonly DataEncryptor _dataEncryptor;
    private readonly ExchangeGuard _exchangeGuard;
    private readonly DisposalGate _disposalGate = new();
    private readonly IApduProcessor _scpProcessor;
    private bool _isDisposed;

    /// <summary>
    ///     Creates a new SCP protocol adapter.
    /// </summary>
    /// <param name="baseProtocol">The underlying base protocol</param>
    /// <param name="scpProcessor">The SCP-wrapped APDU processor</param>
    /// <param name="dataEncryptor">The data encryptor for this SCP session (may be null)</param>
    internal PcscProtocolScp(
        PcscProtocol baseProtocol,
        IApduProcessor scpProcessor,
        DataEncryptor dataEncryptor)
    {
        _baseProtocol = baseProtocol;
        _scpProcessor = scpProcessor;
        _dataEncryptor = dataEncryptor;

        // The SCP processor chain bypasses the base protocol's public methods and drives the same
        // connection directly, so exchanges MUST share the base protocol's guard — otherwise guarded
        // plain traffic and SCP traffic could interleave on the wire.
        _exchangeGuard = baseProtocol.ExchangeGuard;
    }

    /// <summary>
    ///     Gets the data encryptor for this SCP session.
    /// </summary>
    public DataEncryptor GetDataEncryptor() => _dataEncryptor;


    public async Task<ApduResponse> TransmitAndReceiveAsync(
        ApduCommand command,
        bool throwOnError = true,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);

        var response = await _exchangeGuard.RunAsync(
                exchangeToken =>
                {
                    _baseProtocol.ThrowIfRecoveryRequired();
                    return _scpProcessor.TransmitAsync(command, true, exchangeToken);
                },
                cancellationToken)
            .ConfigureAwait(false);

        if (throwOnError && !response.IsOK())
        {
            throw ApduException.FromResponse(response, command, "SCP command failed");
        }

        return response;
    }

    public async Task<ReadOnlyMemory<byte>> SelectAsync(
        ReadOnlyMemory<byte> applicationId,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);

        const byte INS_SELECT = 0xA4;
        const byte P1_SELECT = 0x04;
        const byte P2_SELECT = 0x00;

        var selectCommand = new ApduCommand { Ins = INS_SELECT, P1 = P1_SELECT, P2 = P2_SELECT, Data = applicationId };
        var response = await _exchangeGuard.RunAsync(
                exchangeToken =>
                {
                    _baseProtocol.ThrowIfRecoveryRequired();
                    return _scpProcessor.TransmitAsync(selectCommand, false, exchangeToken);
                },
                cancellationToken)
            .ConfigureAwait(false);

        return response.IsOK()
            ? response.Data
            : throw ApduException.FromResponse(response, selectCommand, "SCP SELECT command failed");
    }

    public void Configure(FirmwareVersion version, ProtocolConfiguration? configuration = null)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        throw new InvalidOperationException(
            "SmartCard protocol configuration must be applied before SCP is established.");
    }

    public void Dispose() => _disposalGate.Dispose(() =>
    {
        _exchangeGuard.CloseAndDrain();
        DisposeAfterDrain();
    });

    public ValueTask DisposeAsync() => _disposalGate.DisposeAsync(async () =>
    {
        await _exchangeGuard.CloseAndDrainAsync().ConfigureAwait(false);
        DisposeAfterDrain();
    });

    private void DisposeAfterDrain()
    {
        _isDisposed = true;
        try
        {
            (_scpProcessor as IDisposable)?.Dispose();
        }
        finally
        {
            _baseProtocol.Dispose();
        }
    }

}