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

using Yubico.YubiKit.Core;
using Yubico.YubiKit.Ctap2;
using Yubico.YubiKit.WebAuthn.UnitTests.TestSupport;

namespace Yubico.YubiKit.WebAuthn.UnitTests.Client;

/// <summary>
/// Covers what happens after built-in verification is chosen: which failures move on to the PIN,
/// which propagate, and how the final error reports remaining attempts.
/// </summary>
public class BuiltInUvFallbackTests
{
    private static readonly byte[] WrongPin = "000000"u8.ToArray();

    private readonly BioBackend _bio = new();

    private RecordingCredentialPrompt Prompt(params byte[]?[] pins) => new(null, pins) { Events = _bio.Events };

    [Theory]
    [InlineData(CtapStatus.UvInvalid)]
    [InlineData(CtapStatus.UvBlocked)]
    public async Task UvTokenRejected_FallsBackToPromptedPinOnce(CtapStatus status)
    {
        _bio.UvTokenFailure = () => new CtapException(status);
        var prompt = Prompt(BioBackend.CorrectPin);
        await using var client = _bio.CreateClient(prompt);

        await client.MakeCredentialAsync(BioBackend.Registration(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["get-info", "uv-retries", "uv-prompt", "uv-token", "pin-prompt", "pin-token", "make-credential"], _bio.Events);
        Assert.False(Assert.Single(prompt.SecretContexts).IsRetry);
        Assert.NotNull(Assert.Single(_bio.MakeCredentialRequests).PinUvAuthParam);
    }

    [Fact]
    public async Task UvRetriesZero_SkipsCallbackAndUvAttempt()
    {
        _bio.UvRetries = () => 0;
        var prompt = Prompt(BioBackend.CorrectPin);
        await using var client = _bio.CreateClient(prompt);

        await client.GetAssertionAsync(BioBackend.Authentication(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["get-info", "uv-retries", "pin-prompt", "pin-token", "get-assertion"], _bio.Events);
    }

    [Fact]
    public async Task UvRetriesQueryUnsupported_AllowsOneAttempt()
    {
        _bio.UvRetries = () => throw new CtapException(CtapStatus.InvalidSubcommand);
        await using var client = _bio.CreateClient(Prompt());

        await client.GetAssertionAsync(BioBackend.Authentication(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["get-info", "uv-retries", "uv-prompt", "uv-token", "get-assertion"], _bio.Events);
    }

    [Fact]
    public async Task UvRetriesQueryTransportFailure_Propagates()
    {
        var failure = new IOException("transport failed");
        _bio.UvRetries = () => throw failure;
        await using var client = _bio.CreateClient(Prompt(BioBackend.CorrectPin));

        var actual = await Assert.ThrowsAsync<IOException>(() =>
            client.GetAssertionAsync(BioBackend.Authentication(), cancellationToken: TestContext.Current.CancellationToken));

        Assert.Same(failure, actual);
        Assert.DoesNotContain("pin-prompt", _bio.Events);
    }

    [Theory]
    [InlineData(CtapStatus.PinAuthInvalid)]
    [InlineData(CtapStatus.InvalidParameter)]
    [InlineData(CtapStatus.KeepAliveCancel)]
    public async Task UvTokenUnrelatedCtapStatus_MapsWithoutPin(CtapStatus status)
    {
        var failure = new CtapException(status);
        _bio.UvTokenFailure = () => failure;
        await using var client = _bio.CreateClient(Prompt(BioBackend.CorrectPin));

        var error = await Assert.ThrowsAsync<WebAuthnClientException>(() =>
            client.GetAssertionAsync(BioBackend.Authentication(), cancellationToken: TestContext.Current.CancellationToken));

        Assert.Same(failure, error.InnerException);
        Assert.DoesNotContain("pin-prompt", _bio.Events);
        Assert.DoesNotContain("get-assertion", _bio.Events);
    }

    [Fact]
    public async Task UvTokenOperationDenied_MapsToNotAllowedWithoutPin()
    {
        var failure = new CtapException(CtapStatus.OperationDenied);
        _bio.UvTokenFailure = () => failure;
        await using var client = _bio.CreateClient(Prompt(BioBackend.CorrectPin));

        var error = await Assert.ThrowsAsync<WebAuthnClientException>(() =>
            client.MakeCredentialAsync(BioBackend.Registration(), cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(WebAuthnClientErrorCode.NotAllowed, error.Code);
        Assert.Same(failure, error.InnerException);
        Assert.Equal(["get-info", "uv-retries", "uv-prompt", "uv-token"], _bio.Events);
    }

    [Fact]
    public async Task UvTokenKeyAgreementFailure_PropagatesWithoutPin()
    {
        var failure = new WebAuthnClientException(WebAuthnClientErrorCode.NotAllowed, "key agreement failed");
        _bio.UvTokenFailure = () => failure;
        await using var client = _bio.CreateClient(Prompt(BioBackend.CorrectPin));

        var actual = await Assert.ThrowsAsync<WebAuthnClientException>(() =>
            client.GetAssertionAsync(BioBackend.Authentication(), cancellationToken: TestContext.Current.CancellationToken));

        Assert.Same(failure, actual);
        Assert.DoesNotContain("pin-prompt", _bio.Events);
    }

    [Fact]
    public async Task UvRetriesQueryUnrelatedCtapStatus_MapsWithoutPromptOrPin()
    {
        var failure = new CtapException(CtapStatus.Other);
        _bio.UvRetries = () => throw failure;
        await using var client = _bio.CreateClient(Prompt(BioBackend.CorrectPin));

        var error = await Assert.ThrowsAsync<WebAuthnClientException>(() =>
            client.GetAssertionAsync(BioBackend.Authentication(), cancellationToken: TestContext.Current.CancellationToken));

        Assert.Same(failure, error.InnerException);
        Assert.Equal(["get-info", "uv-retries"], _bio.Events);
    }

    public static TheoryData<Exception> NonCtapFailures() => new()
    {
        new IOException("transport failed"),
        new BadResponseException("malformed token response"),
        new OperationCanceledException()
    };

    [Theory]
    [MemberData(nameof(NonCtapFailures))]
    public async Task UvTokenNonCtapFailure_PropagatesWithoutPin(Exception failure)
    {
        _bio.UvTokenFailure = () => failure;
        await using var client = _bio.CreateClient(Prompt(BioBackend.CorrectPin));

        var actual = await Assert.ThrowsAnyAsync<Exception>(() =>
            client.GetAssertionAsync(BioBackend.Authentication(), cancellationToken: TestContext.Current.CancellationToken));

        Assert.Same(failure, actual);
        Assert.DoesNotContain("pin-prompt", _bio.Events);
        Assert.DoesNotContain("get-assertion", _bio.Events);
    }

    [Fact]
    public async Task UvFailsWithoutPrompt_ThrowsPinRequiredKeepingUvCause()
    {
        var uvFailure = new CtapException(CtapStatus.UvInvalid);
        _bio.UvTokenFailure = () => uvFailure;
        await using var client = _bio.CreateClient(prompt: null);

        var error = await Assert.ThrowsAsync<WebAuthnClientException>(() =>
            client.GetAssertionAsync(BioBackend.Authentication(), cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(WebAuthnClientErrorCode.PinRequired, error.Code);
        Assert.Null(error.RetriesRemaining);
        Assert.Same(uvFailure, error.InnerException);
    }

    [Fact]
    public async Task UvFailsAndPromptDeclinesPin_ThrowsPinRequired()
    {
        _bio.UvTokenFailure = () => new CtapException(CtapStatus.UvInvalid);
        await using var client = _bio.CreateClient(Prompt(pins: [null]));

        var error = await Assert.ThrowsAsync<WebAuthnClientException>(() =>
            client.GetAssertionAsync(BioBackend.Authentication(), cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(WebAuthnClientErrorCode.PinRequired, error.Code);
    }

    [Theory]
    [InlineData(CtapStatus.UvInvalid, 2)]
    [InlineData(CtapStatus.UvBlocked, 0)]
    public async Task UvFailsAndNoPinSet_PreservesUvRejection(CtapStatus status, int expected)
    {
        var bio = new BioBackend(clientPin: false);
        var uvFailure = new CtapException(status);
        bio.UvTokenFailure = () => uvFailure;
        bio.UvRetries = () => bio.Events.Contains("uv-token") ? 2 : 3;
        var prompt = new RecordingCredentialPrompt(null, BioBackend.CorrectPin) { Events = bio.Events };
        await using var client = bio.CreateClient(prompt);

        var error = await Assert.ThrowsAsync<WebAuthnClientException>(() =>
            client.GetAssertionAsync(BioBackend.Authentication(), cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal((WebAuthnClientErrorCode.NotAllowed, (int?)expected), (error.Code, error.RetriesRemaining));
        Assert.Same(uvFailure, error.InnerException);
        Assert.Empty(prompt.SecretContexts);
    }

    [Fact]
    public async Task UvFailsAndRetryReadFails_KeepsUvRejection()
    {
        var bio = new BioBackend(clientPin: false);
        var uvFailure = new CtapException(CtapStatus.UvInvalid);
        bio.UvTokenFailure = () => uvFailure;
        bio.UvRetries = () => bio.Events.Contains("uv-token") ? throw new IOException("read failed") : 3;
        await using var client = bio.CreateClient(prompt: null);

        var error = await Assert.ThrowsAsync<WebAuthnClientException>(() =>
            client.GetAssertionAsync(BioBackend.Authentication(), cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal((WebAuthnClientErrorCode.NotAllowed, (int?)null), (error.Code, error.RetriesRemaining));
        Assert.Same(uvFailure, error.InnerException);
    }

    [Fact]
    public async Task UvFailsAndPinPermissionsRefused_PreservesUvRejectionWithoutPin()
    {
        var bio = new BioBackend(noMcGaPermissionsWithClientPin: true);
        var uvFailure = new CtapException(CtapStatus.UvBlocked);
        bio.UvTokenFailure = () => uvFailure;
        var prompt = new RecordingCredentialPrompt(null, BioBackend.CorrectPin) { Events = bio.Events };
        await using var client = bio.CreateClient(prompt);

        var error = await Assert.ThrowsAsync<WebAuthnClientException>(() =>
            client.GetAssertionAsync(BioBackend.Authentication(), cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal((WebAuthnClientErrorCode.NotAllowed, (int?)0), (error.Code, error.RetriesRemaining));
        Assert.Empty(prompt.SecretContexts);
        Assert.DoesNotContain("pin-token", bio.Events);
    }

    [Fact]
    public async Task UvFailsAndForcePinChange_StopsBeforePinEntry()
    {
        var bio = new BioBackend(forcePinChange: true);
        var uvFailure = new CtapException(CtapStatus.UvInvalid);
        bio.UvTokenFailure = () => uvFailure;
        var prompt = new RecordingCredentialPrompt(null, BioBackend.CorrectPin) { Events = bio.Events };
        await using var client = bio.CreateClient(prompt);

        var error = await Assert.ThrowsAsync<WebAuthnClientException>(() =>
            client.GetAssertionAsync(BioBackend.Authentication(), cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(WebAuthnClientErrorCode.NotAllowed, error.Code);
        Assert.Same(uvFailure, error.InnerException);
        Assert.False(Assert.Single(prompt.UserVerificationContexts).CanUsePin);
        Assert.Empty(prompt.SecretContexts);
    }

    [Fact]
    public async Task UvFailsThenPinFails_ReportsPinFailureAndPinCount()
    {
        _bio.UvTokenFailure = () => new CtapException(CtapStatus.UvInvalid);
        _bio.PinRetries = 5;
        var prompt = Prompt(WrongPin, WrongPin, WrongPin);
        await using var client = _bio.CreateClient(prompt);

        var error = await Assert.ThrowsAsync<WebAuthnClientException>(() =>
            client.GetAssertionAsync(BioBackend.Authentication(), cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal((WebAuthnClientErrorCode.NotAllowed, (int?)5), (error.Code, error.RetriesRemaining));
        Assert.Equal(CtapStatus.PinInvalid, Assert.IsType<CtapException>(error.InnerException).Status);
        Assert.Equal([false, true, true], prompt.SecretContexts.Select(c => c.IsRetry));
        Assert.Equal(1, _bio.Events.Count(e => e == "uv-token"));
    }

    [Fact]
    public async Task UvFallbackToPin_ClearsTokensAndPromptedPin()
    {
        _bio.UvTokenFailure = () => new CtapException(CtapStatus.UvInvalid);
        var prompt = Prompt(WrongPin, BioBackend.CorrectPin);
        await using var client = _bio.CreateClient(prompt);

        await client.MakeCredentialAsync(BioBackend.Registration(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(2, prompt.IssuedPins.Count);
        Assert.All(prompt.IssuedPins, pin => Assert.All(pin, b => Assert.Equal(0, b)));
        Assert.All(_bio.IssuedTokens, token => Assert.All(token, b => Assert.Equal(0, b)));
    }

    [Fact]
    public async Task BuiltInUvToken_IsClearedAfterCeremony()
    {
        await using var client = _bio.CreateClient(Prompt());

        await client.GetAssertionAsync(BioBackend.Authentication(), cancellationToken: TestContext.Current.CancellationToken);

        var token = Assert.Single(_bio.IssuedTokens);
        Assert.All(token, b => Assert.Equal(0, b));
    }

    [Fact]
    public async Task SequentialCeremonies_EachAsksAndReadsFreshGetInfo()
    {
        var prompt = Prompt();
        await using var client = _bio.CreateClient(prompt);

        await client.GetAssertionAsync(BioBackend.Authentication(), cancellationToken: TestContext.Current.CancellationToken);
        await client.GetAssertionAsync(BioBackend.Authentication(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(2, _bio.Events.Count(e => e == "get-info"));
        Assert.Equal(2, prompt.UserVerificationContexts.Count);
    }
}