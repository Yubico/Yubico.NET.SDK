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

using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Sessions;
using Yubico.YubiKit.Core.Utilities;

namespace Yubico.YubiKit.YubiHsm.Backend;

internal sealed class HsmAuthBackend(ISmartCardProtocol protocol) : IHsmAuthBackend
{
    private readonly ISmartCardProtocol _protocol =
        protocol ?? throw new ArgumentNullException(nameof(protocol));

    public Task<ReadOnlyMemory<byte>> SelectAsync(CancellationToken cancellationToken = default) =>
        _protocol.SelectAsync(ApplicationIds.YubiHsmAuth, cancellationToken);

    public Task<ApduResponse> SendAsync(
        ApduCommand command,
        bool throwOnError = true,
        CancellationToken cancellationToken = default) =>
        _protocol.TransmitAndReceiveAsync(command, throwOnError, cancellationToken);

    internal static FirmwareVersion? ReadVersion(ReadOnlyMemory<byte> response)
    {
        try
        {
            // The first version element wins; elements after it are not read.
            var reader = new TlvReader(response.Span);
            while (reader.TryRead(out var element))
            {
                if (element.Tag != HsmAuthSession.TagVersion)
                    continue;

                var span = element.Value;
                return span.Length == 3 ? new FirmwareVersion(span[0], span[1], span[2]) : null;
            }

            return null;
        }
        catch (BadResponseException)
        {
            // Version metadata is advisory. SELECT itself is required and not caught here.
            return null;
        }
    }
}