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

using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Protocols;
using Yubico.YubiKit.Core.Protocols.Fido.Hid;
using Yubico.YubiKit.Core.Protocols.Otp.Hid;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Sessions;

namespace Yubico.YubiKit.Core.Devices;

/// <summary>
///     Reads <see cref="DeviceInfo"/> over an already-open connection by building the matching Core protocol.
/// </summary>
/// <remarks>
///     Borrows the supplied connection. It builds and disposes the matching protocol before returning, but
///     protocol disposal does not dispose the connection. The caller retains ownership and must dispose the
///     connection. Discovery and open-time verification discard the connection if identification fails.
/// </remarks>
internal static class ProtocolDeviceInfo
{
    public static async Task<DeviceInfo> ReadAsync(IConnection connection, CancellationToken cancellationToken,
        DiscoveryAttempt? attempt = null)
    {
        // The caller owns the connection, including failure cleanup. This method owns only the protocol;
        // its disposal leaves the borrowed connection available to its owner.
        var protocol = ProtocolFactory.Create(connection);

        try
        {
            if (protocol is ISmartCardProtocol smartCard)
            {
                _ = await smartCard.SelectAsync(ApplicationIds.Management, cancellationToken).ConfigureAwait(false);
            }
            else if (protocol is FidoHidProtocol fidoHid)
            {
                fidoHid.IdentificationStop = cancellationToken;
                await fidoHid.InitializeAsync(cancellationToken).ConfigureAwait(false);
            }
            else if (protocol is OtpHidProtocol otp)
            {
                otp.IsIdentification = attempt is not null;
            }

            return await DeviceInfoReader.ReadAsync(protocol, null, cancellationToken, attempt).ConfigureAwait(false);
        }
        finally
        {
            protocol.Dispose();
        }
    }
}