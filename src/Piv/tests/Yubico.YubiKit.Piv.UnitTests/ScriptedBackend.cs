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

using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Piv.Backends;

namespace Yubico.YubiKit.Piv.UnitTests;

/// <summary>
/// Answers each command with the next scripted response (data followed by SW1 SW2), or 90 00 when the
/// script is used up. Records every command and a copy of its data taken when it was sent.
/// </summary>
internal sealed class ScriptedBackend(params byte[][] responses) : IBackend
{
    private readonly Queue<byte[]> _responses = new(responses);

    public List<ApduCommand> Commands { get; } = [];

    public List<byte[]> SentData { get; } = [];

    public Task<Initialization> ReadInitialStateAsync(CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ApduResponse> SendAsync(
        ApduCommand command,
        bool throwOnError = true,
        CancellationToken cancellationToken = default)
    {
        Commands.Add(command);
        SentData.Add(command.Data.ToArray());
        byte[] response = _responses.Count > 0 ? _responses.Dequeue() : [0x90, 0x00];
        return Task.FromResult(new ApduResponse(response));
    }
}