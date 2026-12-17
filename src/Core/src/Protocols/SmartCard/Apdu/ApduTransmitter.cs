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
using Yubico.YubiKit.Core.Transports.SmartCard;

namespace Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;

internal class ApduTransmitter(ISmartCardConnection connection, IApduFormatter formatter) : IApduProcessor
{

    public IApduFormatter Formatter => formatter;

    public virtual async Task<ApduResponse> TransmitAsync(ApduCommand command, bool useScp = false,
        CancellationToken cancellationToken = default)
    {
        Memory<byte> payload = default;
        try
        {
            payload = formatter.Format(
                command.Cla,
                command.Ins,
                command.P1,
                command.P2,
                command.Data,
                command.Le);

            var responseBytes = await connection.TransmitAndReceiveAsync(payload, cancellationToken).ConfigureAwait(false);
            if (responseBytes.Length < 2)
                throw new BadResponseException(
                    $"The APDU response has {responseBytes.Length} bytes; a response must contain at least the 2-byte status word.");

            return new ApduResponse(responseBytes);
        }
        finally
        {
            if (!payload.IsEmpty)
                CryptographicOperations.ZeroMemory(payload.Span);
        }
    }

}