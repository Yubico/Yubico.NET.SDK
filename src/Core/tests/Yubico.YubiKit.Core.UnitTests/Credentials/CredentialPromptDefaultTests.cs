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

using System.Buffers;
using Yubico.YubiKit.Core.Credentials;

namespace Yubico.YubiKit.Core.UnitTests.Credentials;

public class CredentialPromptDefaultTests
{
    /// <summary>A prompt written before built-in verification existed: it supplies secrets only.</summary>
    private sealed class SecretOnlyPrompt : ICredentialPrompt
    {
        public ValueTask<IMemoryOwner<byte>?> RequestSecretAsync(
            CredentialPromptContext context, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IMemoryOwner<byte>?>(null);
    }

    [Fact]
    public async Task RequestUserVerificationAsync_PromptImplementsOnlyRequestSecret_ApprovesBuiltInVerification()
    {
        ICredentialPrompt prompt = new SecretOnlyPrompt();

        bool approved = await prompt.RequestUserVerificationAsync(
            new UserVerificationContext
            {
                Operation = UserPresenceOperations.Ctap2.GetAssertion,
                Scope = "example.com",
                CanUsePin = true
            },
            TestContext.Current.CancellationToken);

        Assert.True(approved);
    }

    [Fact]
    public async Task RequestUserVerificationAsync_DefaultWithCanceledToken_ThrowsOperationCanceled()
    {
        ICredentialPrompt prompt = new SecretOnlyPrompt();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await cts.CancelAsync();

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await prompt.RequestUserVerificationAsync(
                new UserVerificationContext { Operation = UserPresenceOperations.Ctap2.GetAssertion }, cts.Token));

        Assert.Equal(cts.Token, error.CancellationToken);
    }

    [Fact]
    public void UserVerificationContext_ToString_OmitsScope()
    {
        var context = new UserVerificationContext
        {
            Operation = UserPresenceOperations.Ctap2.GetAssertion,
            Scope = "example.com",
            CanUsePin = true
        };

        string text = context.ToString();

        Assert.Contains(UserPresenceOperations.Ctap2.GetAssertion, text, StringComparison.Ordinal);
        Assert.DoesNotContain("example.com", text, StringComparison.Ordinal);
    }
}
