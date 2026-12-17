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

using NSubstitute;
using NSubstitute.ExceptionExtensions;
using System.Buffers;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Ctap2;
using Yubico.YubiKit.WebAuthn.Client;
using Yubico.YubiKit.WebAuthn.Preferences;
using Yubico.YubiKit.WebAuthn.UnitTests.TestSupport;

namespace Yubico.YubiKit.WebAuthn.UnitTests.Client;

/// <summary>
/// Covers the PIN prompt state one ceremony keeps: the prompt budget is shared across a UV
/// escalation, and every prompted PIN buffer is released once whatever the token request does.
/// </summary>
public class PinPromptCeremonyStateTests
{
    private readonly BioBackend _bio = new() { UvRetries = () => 0 };

    private WebAuthnClient CreateClient(ICredentialPrompt prompt, int maxPromptAttempts = 3)
    {
        Assert.True(WebAuthnOrigin.TryParse("https://example.com", out var origin));
        return new WebAuthnClient(_bio.Backend, Assert.IsType<WebAuthnOrigin>(origin), new WebAuthnClientOptions
        {
            RpIdValidator = (_, rpId) => rpId == BioBackend.RpId,
            CredentialPrompt = prompt,
            MaxPromptAttempts = maxPromptAttempts
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnePromptAllowed_VerifiedAttemptPuatRequired_DoesNotPromptAgain(bool registration)
    {
        _bio.Backend.MakeCredentialAsync(Arg.Any<BackendMakeCredentialRequest>(), Arg.Any<CancellationToken>())
            .Throws(new CtapException(CtapStatus.PuatRequired));
        _bio.Backend.GetAssertionAsync(Arg.Any<BackendGetAssertionRequest>(), Arg.Any<CancellationToken>())
            .Throws(new CtapException(CtapStatus.PuatRequired));
        var prompt = new RecordingCredentialPrompt(null, BioBackend.CorrectPin, BioBackend.CorrectPin) { Events = _bio.Events };
        await using var client = CreateClient(prompt, maxPromptAttempts: 1);
        var ct = TestContext.Current.CancellationToken;

        var error = await Assert.ThrowsAsync<WebAuthnClientException>(() => registration
            ? client.MakeCredentialAsync(BioBackend.Registration(UserVerificationPreference.Preferred), cancellationToken: ct)
            : client.GetAssertionAsync(BioBackend.Authentication(UserVerificationPreference.Preferred), cancellationToken: ct));

        Assert.Equal(WebAuthnClientErrorCode.NotAllowed, error.Code);
        Assert.Single(prompt.SecretContexts);
        Assert.Equal(1, _bio.Events.Count(e => e == "pin-token"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnePromptAllowed_EscalationFromUnverifiedAttempt_PromptsOnce(bool registration)
    {
        var bio = new BioBackend(makeCredUvNotRqd: true) { UvRetries = () => 0 };
        var calls = 0;
        bio.Backend.MakeCredentialAsync(Arg.Any<BackendMakeCredentialRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ => ++calls == 1
                ? throw new CtapException(CtapStatus.PuatRequired)
                : MockCtap2Responses.CreateMockMakeCredentialResponse());
        bio.Backend.GetAssertionAsync(Arg.Any<BackendGetAssertionRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ => ++calls == 1
                ? throw new CtapException(CtapStatus.PuatRequired)
                : MockCtap2Responses.CreateMockGetAssertionResponse());
        var prompt = new RecordingCredentialPrompt(null, BioBackend.CorrectPin) { Events = bio.Events };
        Assert.True(WebAuthnOrigin.TryParse("https://example.com", out var origin));
        await using var client = new WebAuthnClient(bio.Backend, Assert.IsType<WebAuthnOrigin>(origin), new WebAuthnClientOptions
        {
            RpIdValidator = (_, rpId) => rpId == BioBackend.RpId,
            CredentialPrompt = prompt,
            MaxPromptAttempts = 1
        });
        var ct = TestContext.Current.CancellationToken;

        if (registration)
            await client.MakeCredentialAsync(BioBackend.Registration(UserVerificationPreference.Discouraged), cancellationToken: ct);
        else
            await client.GetAssertionAsync(BioBackend.Authentication(UserVerificationPreference.Discouraged), cancellationToken: ct);

        Assert.Equal(2, calls);
        Assert.False(Assert.Single(prompt.SecretContexts).IsRetry);
    }

    [Fact]
    public async Task PromptedPinAccepted_OwnerDisposeThrows_ReportsCleanupFailureAndClearsToken()
    {
        var cleanupFailure = new InvalidOperationException("dispose failed");
        var prompt = new ThrowingOwnerPrompt(cleanupFailure, BioBackend.CorrectPin);
        await using var client = CreateClient(prompt);

        var actual = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.GetAssertionAsync(BioBackend.Authentication(), cancellationToken: TestContext.Current.CancellationToken));

        Assert.Same(cleanupFailure, actual);
        Assert.Equal([1], prompt.DisposeCounts);
        Assert.All(Assert.Single(_bio.IssuedTokens), b => Assert.Equal(0, b));
        Assert.DoesNotContain("get-assertion", _bio.Events);
    }

    [Fact]
    public async Task PromptedPinRejected_OwnerDisposeThrows_KeepsPinRejection()
    {
        var prompt = new ThrowingOwnerPrompt(new InvalidOperationException("dispose failed"), "000000"u8.ToArray());
        await using var client = CreateClient(prompt, maxPromptAttempts: 1);

        var error = await Assert.ThrowsAsync<WebAuthnClientException>(() =>
            client.GetAssertionAsync(BioBackend.Authentication(), cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(WebAuthnClientErrorCode.NotAllowed, error.Code);
        Assert.Equal(CtapStatus.PinInvalid, Assert.IsType<CtapException>(error.InnerException).Status);
        Assert.Equal([1], prompt.DisposeCounts);
    }

    [Fact]
    public async Task ApprovalCallbackThrowsCtapException_ReachesCallerUnchanged()
    {
        var bio = new BioBackend();
        var thrown = new CtapException(CtapStatus.UvInvalid);
        var prompt = new RecordingCredentialPrompt((_, _) => throw thrown, BioBackend.CorrectPin) { Events = bio.Events };
        await using var client = bio.CreateClient(prompt);

        var actual = await Assert.ThrowsAsync<CtapException>(() =>
            client.GetAssertionAsync(BioBackend.Authentication(), cancellationToken: TestContext.Current.CancellationToken));

        Assert.Same(thrown, actual);
        Assert.Equal(["get-info", "uv-retries", "uv-prompt"], bio.Events);
    }

    [Fact]
    public async Task SecretCallbackThrowsCtapException_ReachesCallerUnchanged()
    {
        var thrown = new CtapException(CtapStatus.PinInvalid);
        await using var client = CreateClient(new FailingSecretPrompt(() => throw thrown));

        var actual = await Assert.ThrowsAsync<CtapException>(() =>
            client.GetAssertionAsync(BioBackend.Authentication(), cancellationToken: TestContext.Current.CancellationToken));

        Assert.Same(thrown, actual);
        Assert.Equal(["get-info", "uv-retries"], _bio.Events);
    }

    [Fact]
    public async Task PromptedOwnerMemoryThrowsCtapException_ReachesCallerUnchangedAndReleasesOwner()
    {
        var thrown = new CtapException(CtapStatus.PinInvalid);
        var owner = new FailingMemoryOwner(thrown);
        await using var client = CreateClient(new FailingSecretPrompt(() => owner));

        var actual = await Assert.ThrowsAsync<CtapException>(() =>
            client.GetAssertionAsync(BioBackend.Authentication(), cancellationToken: TestContext.Current.CancellationToken));

        Assert.Same(thrown, actual);
        Assert.Equal(1, owner.DisposeCount);
        Assert.Equal(["get-info", "uv-retries"], _bio.Events);
    }

    private sealed class FailingSecretPrompt(Func<IMemoryOwner<byte>?> answer) : ICredentialPrompt
    {
        public ValueTask<IMemoryOwner<byte>?> RequestSecretAsync(CredentialPromptContext context, CancellationToken cancellationToken) =>
            ValueTask.FromResult(answer());
    }

    private sealed class FailingMemoryOwner(Exception failure) : IMemoryOwner<byte>
    {
        public int DisposeCount { get; private set; }

        public Memory<byte> Memory => throw failure;

        public void Dispose() => DisposeCount++;
    }

    private sealed class ThrowingOwnerPrompt(Exception disposeFailure, byte[] pin) : ICredentialPrompt
    {
        private readonly List<ThrowingOwner> _owners = [];

        public IEnumerable<int> DisposeCounts => _owners.Select(o => o.DisposeCount);

        public ValueTask<IMemoryOwner<byte>?> RequestSecretAsync(CredentialPromptContext context, CancellationToken cancellationToken)
        {
            var owner = new ThrowingOwner(pin.ToArray(), disposeFailure);
            _owners.Add(owner);
            return ValueTask.FromResult<IMemoryOwner<byte>?>(owner);
        }

        public ValueTask<bool> RequestUserVerificationAsync(UserVerificationContext context, CancellationToken cancellationToken) =>
            new(false);
    }

    private sealed class ThrowingOwner(byte[] buffer, Exception failure) : IMemoryOwner<byte>
    {
        public int DisposeCount { get; private set; }

        public Memory<byte> Memory => buffer;

        public void Dispose()
        {
            DisposeCount++;
            throw failure;
        }
    }
}