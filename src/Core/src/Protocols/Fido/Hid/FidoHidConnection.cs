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

using System.Security.Cryptography;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Transports.Hid;

namespace Yubico.YubiKit.Core.Protocols.Fido.Hid;

/// <summary>
/// Wraps a synchronous HID IO report connection for FIDO/CTAP communication.
/// Provides async interface for 64-byte FIDO HID packets.
/// </summary>
internal class FidoHidConnection(IHidConnection connection) : IFidoHidConnection
{
    private bool _isDisposed;

    public int PacketSize => CtapConstants.PacketSize;
    public ConnectionType Type => ConnectionType.HidFido;

    public Task SendAsync(ReadOnlyMemory<byte> packet, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);

        if (packet.Length != PacketSize)
            throw new ArgumentException($"FIDO packet must be exactly {PacketSize} bytes, got {packet.Length}",
                nameof(packet));

        byte[] report = packet.ToArray();
        try
        {
            connection.SetReport(report);
            return Task.CompletedTask;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(report);
        }
    }

    public Task<byte[]> ReceiveAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);

        var report = connection.GetReport();
        if (report.Length != PacketSize)
            throw new InvalidOperationException($"Expected {PacketSize}-byte packet, got {report.Length} bytes");

        // The report provider may reuse its array; transfer an independent copy to the caller.
        return Task.FromResult(report.AsSpan().ToArray());
    }

    public void Dispose()
    {
        if (_isDisposed) return;

        connection.Dispose();
        _isDisposed = true;
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }
}
