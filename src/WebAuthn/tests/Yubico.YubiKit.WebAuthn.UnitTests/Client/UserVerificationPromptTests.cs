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
using System.Buffers;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.WebAuthn.Preferences;
using Yubico.YubiKit.WebAuthn.UnitTests.TestSupport;

namespace Yubico.YubiKit.WebAuthn.UnitTests.Client;

/// <summary>
/// Covers <see cref="ICredentialPrompt.RequestUserVerificationAsync"/>: when the client asks, what it
/// passes, and what each answer does.
/// </summary>
public class UserVerificationPromptTests
{
    private readonly BioBackend _bio = new();

    private RecordingCredentialPrompt Prompt(
        Func<UserVerificationContext, CancellationToken, ValueTask<bool>>? onUv = null, params byte[]?[] pins) =>
        new(onUv, pins) { Events = _bio.Events };

    [Fact]
    public async Task GetAssertion_FingerprintConfigured_ChecksRetriesThenAsksOnceThenUsesBuiltInUv()
    {
        var prompt = Prompt(pins: BioBackend.CorrectPin);
        await using var client = _bio.CreateClient(prompt);

        await client.GetAssertionAsync(BioBackend.Authentication(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["get-info", "uv-retries", "uv-prompt", "uv-token", "get-assertion"], _bio.Events);
        var context = Assert.Single(prompt.UserVerificationContexts);
        Assert.Equal(UserPresenceOperations.Ctap2.GetAssertion, context.Operation);
        Assert.Equal(BioBackend.RpId, context.Scope);
        Assert.True(context.CanUsePin);
        var request = Assert.Single(_bio.GetAssertionRequests);
        Assert.NotNull(request.PinUvAuthParam);
        Assert.False(request.Options?.ContainsKey("uv") ?? false);
    }

    [Fact]
    public async Task MakeCredential_FingerprintConfigured_ReportsMakeCredentialOperation()
    {
        var prompt = Prompt();
        await using var client = _bio.CreateClient(prompt);

        await client.MakeCredentialAsync(BioBackend.Registration(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(UserPresenceOperations.Ctap2.MakeCredential, Assert.Single(prompt.UserVerificationContexts).Operation);
        Assert.Equal(["get-info", "uv-retries", "uv-prompt", "uv-token", "make-credential"], _bio.Events);
    }

    [Fact]
    public async Task Ceremony_ApplicationDeclinesBuiltInUv_UsesPromptedPinWithoutUvAttempt()
    {
        var prompt = Prompt((_, _) => new ValueTask<bool>(false), BioBackend.CorrectPin);
        await using var client = _bio.CreateClient(prompt);

        await client.GetAssertionAsync(BioBackend.Authentication(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["get-info", "uv-retries", "uv-prompt", "pin-prompt", "pin-token", "get-assertion"], _bio.Events);
        Assert.False(Assert.Single(prompt.SecretContexts).IsRetry);
        Assert.All(prompt.IssuedPins, pin => Assert.All(pin, b => Assert.Equal(0, b)));
    }

    [Fact]
    public async Task Ceremony_CallbackCancels_PropagatesWithoutPin()
    {
        var prompt = Prompt((_, _) => throw new OperationCanceledException(), BioBackend.CorrectPin);
        await using var client = _bio.CreateClient(prompt);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.GetAssertionAsync(BioBackend.Authentication(), cancellationToken: TestContext.Current.CancellationToken));

        Assert.DoesNotContain("pin-prompt", _bio.Events);
        Assert.DoesNotContain("uv-token", _bio.Events);
        Assert.DoesNotContain("get-assertion", _bio.Events);
    }

    [Fact]
    public async Task Ceremony_CallbackFaults_PropagatesWithoutPin()
    {
        var fault = new InvalidOperationException("dialog failed");
        var prompt = Prompt((_, _) => throw fault, BioBackend.CorrectPin);
        await using var client = _bio.CreateClient(prompt);

        var actual = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.MakeCredentialAsync(BioBackend.Registration(), cancellationToken: TestContext.Current.CancellationToken));

        Assert.Same(fault, actual);
        Assert.DoesNotContain("pin-prompt", _bio.Events);
        Assert.DoesNotContain("make-credential", _bio.Events);
    }

    [Fact]
    public async Task Ceremony_CallerCancelsWhileCallbackWaits_PropagatesWithoutPin()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var never = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var prompt = Prompt((_, _) =>
        {
            cts.Cancel();
            return new ValueTask<bool>(never.Task);
        }, BioBackend.CorrectPin);
        await using var client = _bio.CreateClient(prompt);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.GetAssertionAsync(BioBackend.Authentication(), cancellationToken: cts.Token));

        Assert.DoesNotContain("pin-prompt", _bio.Events);
        Assert.DoesNotContain("uv-token", _bio.Events);
    }

    /// <summary>A prompt written against the original interface gets the default approval.</summary>
    [Fact]
    public async Task Ceremony_PromptImplementsOnlyRequestSecret_UsesBuiltInUv()
    {
        await using var client = _bio.CreateClient(new SecretOnlyPrompt());

        await client.GetAssertionAsync(BioBackend.Authentication(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["get-info", "uv-retries", "uv-token", "get-assertion"], _bio.Events);
    }

    [Fact]
    public async Task Ceremony_NoPromptConfigured_UsesBuiltInUv()
    {
        await using var client = _bio.CreateClient(prompt: null);

        await client.GetAssertionAsync(BioBackend.Authentication(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["get-info", "uv-retries", "uv-token", "get-assertion"], _bio.Events);
    }

    [Fact]
    public async Task Ceremony_CallerSuppliesPin_SkipsCallbackRetryQueryAndUvAttempt()
    {
        var prompt = Prompt();
        await using var client = _bio.CreateClient(prompt);

        await client.GetAssertionAsync(BioBackend.Authentication(), BioBackend.CorrectPin, TestContext.Current.CancellationToken);

        Assert.Equal(["get-info", "pin-token", "get-assertion"], _bio.Events);
    }

    [Fact]
    public async Task Ceremony_RpDenied_DoesNoIoAndInvokesNoCallback()
    {
        var prompt = Prompt();
        await using var client = _bio.CreateClient(prompt, validator: (_, _) => false);

        var error = await Assert.ThrowsAsync<WebAuthnClientException>(() =>
            client.GetAssertionAsync(BioBackend.Authentication(), cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(WebAuthnClientErrorCode.Security, error.Code);
        Assert.Empty(_bio.Events);
        Assert.Empty(_bio.Backend.ReceivedCalls());
    }

    [Fact]
    public async Task Ceremony_VerificationNotNeeded_SendsNoUvNoTokenAndInvokesNoCallback()
    {
        var prompt = Prompt();
        await using var client = _bio.CreateClient(prompt);

        await client.GetAssertionAsync(
            BioBackend.Authentication(UserVerificationPreference.Discouraged), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["get-info", "get-assertion"], _bio.Events);
        var request = Assert.Single(_bio.GetAssertionRequests);
        Assert.Null(request.PinUvAuthParam);
        Assert.Null(request.Options);
    }

    [Fact]
    public async Task Ceremony_WithoutPermissionTokens_AsksThenSendsUvOptionWithoutToken()
    {
        var bio = new BioBackend(pinUvAuthToken: false);
        var prompt = new RecordingCredentialPrompt { Events = bio.Events };
        await using var client = bio.CreateClient(prompt);

        await client.GetAssertionAsync(BioBackend.Authentication(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["get-info", "uv-prompt", "get-assertion"], bio.Events);
        var request = Assert.Single(bio.GetAssertionRequests);
        Assert.Null(request.PinUvAuthParam);
        Assert.Equal(true, request.Options?["uv"]);
    }

    [Fact]
    public async Task Ceremony_WithoutPermissionTokens_ApplicationDeclines_UsesPromptedPinToken()
    {
        var bio = new BioBackend(pinUvAuthToken: false);
        var prompt = new RecordingCredentialPrompt((_, _) => new ValueTask<bool>(false), BioBackend.CorrectPin) { Events = bio.Events };
        await using var client = bio.CreateClient(prompt);

        await client.GetAssertionAsync(BioBackend.Authentication(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["get-info", "uv-prompt", "pin-prompt", "pin-token", "get-assertion"], bio.Events);
        var request = Assert.Single(bio.GetAssertionRequests);
        Assert.NotNull(request.PinUvAuthParam);
        Assert.False(request.Options?.ContainsKey("uv") ?? false);
    }

    [Fact]
    public async Task Ceremony_CallerSuppliesPinButNoPinIsSet_UsesBuiltInUv()
    {
        var bio = new BioBackend(clientPin: false);
        var prompt = new RecordingCredentialPrompt { Events = bio.Events };
        await using var client = bio.CreateClient(prompt);

        await client.GetAssertionAsync(BioBackend.Authentication(), BioBackend.CorrectPin, TestContext.Current.CancellationToken);

        Assert.Equal(["get-info", "uv-retries", "uv-prompt", "uv-token", "get-assertion"], bio.Events);
        Assert.False(Assert.Single(prompt.UserVerificationContexts).CanUsePin);
    }

    [Fact]
    public async Task Ceremony_NoMcGaPermissionsWithClientPin_ReportsPinCannotBeUsed()
    {
        var bio = new BioBackend(noMcGaPermissionsWithClientPin: true);
        var prompt = new RecordingCredentialPrompt { Events = bio.Events };
        await using var client = bio.CreateClient(prompt);

        await client.GetAssertionAsync(BioBackend.Authentication(), BioBackend.CorrectPin, TestContext.Current.CancellationToken);

        Assert.False(Assert.Single(prompt.UserVerificationContexts).CanUsePin);
        Assert.DoesNotContain("pin-token", bio.Events);
    }

    private sealed class SecretOnlyPrompt : ICredentialPrompt
    {
        public ValueTask<IMemoryOwner<byte>?> RequestSecretAsync(
            CredentialPromptContext context, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("No PIN expected.");
    }
}