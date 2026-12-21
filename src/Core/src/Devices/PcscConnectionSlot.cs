// Copyright 2026 Yubico AB
//
// Licensed under the Apache License, Version 2.0 (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
//     http://www.apache.org/licenses/LICENSE-2.0
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.

using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Transports.SmartCard;

namespace Yubico.YubiKit.Core.Devices;

/// <summary>One live enumerated PC/SC interface candidate that can open its raw smart-card connection.</summary>
internal sealed class PcscConnectionSlot : IYubiKeyConnectionSlot
{
    private readonly IPcscDevice _pcscDevice;
    private readonly ISmartCardConnectionFactory _smartCardConnectionFactory;

    internal PcscConnectionSlot(
        IPcscDevice pcscDevice,
        ISmartCardConnectionFactory smartCardConnectionFactory)
    {
        _pcscDevice = pcscDevice;
        _smartCardConnectionFactory = smartCardConnectionFactory;
        InterfaceId = $"pcsc:{pcscDevice.ReaderName}";
    }

    public string InterfaceId { get; }

    public ConnectionType ConnectionType => ConnectionType.SmartCard;

    public async Task<IConnection> OpenRawConnectionAsync(
        ConnectionType connection,
        CancellationToken cancellationToken = default)
    {
        if (connection != ConnectionType)
        {
            throw new NotSupportedException(
                $"Connection type {connection} is not supported by this device connection slot.");
        }

        return await _smartCardConnectionFactory
            .CreateAsync(_pcscDevice, cancellationToken)
            .ConfigureAwait(false);
    }


    internal async Task<IConnection> OpenRegisteredConnectionAsync(
        IDisposable registration,
        CancellationToken cancellationToken)
    {
        if (_smartCardConnectionFactory is IRegisteredSmartCardConnectionFactory registeredFactory)
        {
            return await registeredFactory
                .CreateRegisteredAsync(_pcscDevice, registration, cancellationToken)
                .ConfigureAwait(false);
        }

        try
        {
            var raw = await _smartCardConnectionFactory
                .CreateAsync(_pcscDevice, cancellationToken)
                .ConfigureAwait(false);
            return new RegisteredSmartCardConnection(raw, registration);
        }
        catch (UnrecoveredConnectionException ex)
        {
            DeviceConnectionRegistry.MarkUnrecovered(registration, ex);
            throw;
        }
        catch
        {
            // Ordinary factory failures promise partial-open cleanup.
            registration.Dispose();
            throw;
        }
    }
}