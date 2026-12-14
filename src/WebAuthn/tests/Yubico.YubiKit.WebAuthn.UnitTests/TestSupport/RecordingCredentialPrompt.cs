// Copyright Yubico AB
//
// Licensed under the Apache License, Version 2.0 (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
// http://www.apache.org/licenses/LICENSE-2.0
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.

using System.Buffers;
using Yubico.YubiKit.Core.Credentials;

namespace Yubico.YubiKit.WebAuthn.UnitTests.TestSupport;

/// <summary>
/// Credential prompt that answers built-in verification requests with a scripted callback and PIN
/// requests with a scripted queue, recording every call and every PIN buffer it hands out.
/// </summary>
internal sealed class RecordingCredentialPrompt(
    Func<UserVerificationContext, CancellationToken, ValueTask<bool>>? onUserVerification = null,
    params byte[]?[] pins) : ICredentialPrompt
{
    private readonly Queue<byte[]?> _pins = new(pins);

    /// <summary>Shared ordered log of prompt calls, which a test can also append backend events to.</summary>
    public List<string> Events { get; init; } = [];

    public List<UserVerificationContext> UserVerificationContexts { get; } = [];

    public List<CredentialPromptContext> SecretContexts { get; } = [];

    /// <summary>The PIN buffers handed out, readable after disposal so zeroing can be asserted.</summary>
    public List<byte[]> IssuedPins { get; } = [];

    public ValueTask<IMemoryOwner<byte>?> RequestSecretAsync(
        CredentialPromptContext context, CancellationToken cancellationToken)
    {
        Events.Add("pin-prompt");
        SecretContexts.Add(context);
        var answer = _pins.Count > 0 ? _pins.Dequeue() : null;
        if (answer is null)
            return ValueTask.FromResult<IMemoryOwner<byte>?>(null);

        var buffer = answer.ToArray();
        IssuedPins.Add(buffer);
        return ValueTask.FromResult<IMemoryOwner<byte>?>(new ArrayOwner(buffer));
    }

    public ValueTask<bool> RequestUserVerificationAsync(
        UserVerificationContext context, CancellationToken cancellationToken)
    {
        Events.Add("uv-prompt");
        UserVerificationContexts.Add(context);
        return onUserVerification?.Invoke(context, cancellationToken) ?? new ValueTask<bool>(true);
    }

    private sealed class ArrayOwner(byte[] buffer) : IMemoryOwner<byte>
    {
        public Memory<byte> Memory => buffer;

        public void Dispose()
        {
        }
    }
}
