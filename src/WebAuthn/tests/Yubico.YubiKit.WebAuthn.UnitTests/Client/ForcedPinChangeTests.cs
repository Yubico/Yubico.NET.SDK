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

using NSubstitute;
using Yubico.YubiKit.Ctap2;
using Yubico.YubiKit.WebAuthn.Client;
using Yubico.YubiKit.WebAuthn.Preferences;
using Yubico.YubiKit.WebAuthn.UnitTests.TestSupport;

namespace Yubico.YubiKit.WebAuthn.UnitTests.Client;

/// <summary>
/// Covers a caller-supplied PIN on an authenticator that requires a PIN change: the PIN is never sent,
/// and the ceremony uses built-in verification, runs unverified, or fails, depending on the preference.
/// </summary>
public class ForcedPinChangeTests
{
    [Fact]
    public async Task SuppliedPinWithFingerprint_Required_AsksApprovalAndUsesBuiltInUv()
    {
        var bio = new BioBackend(forcePinChange: true);
        var prompt = new RecordingCredentialPrompt { Events = bio.Events };
        await using var client = bio.CreateClient(prompt);

        await client.GetAssertionAsync(BioBackend.Authentication(), BioBackend.CorrectPin, TestContext.Current.CancellationToken);

        Assert.Equal(["get-info", "uv-retries", "uv-prompt", "uv-token", "get-assertion"], bio.Events);
        Assert.False(Assert.Single(prompt.UserVerificationContexts).CanUsePin);
    }

    [Fact]
    public async Task SuppliedPinWithoutBuiltInUv_Preferred_SendsUnverifiedRequest()
    {
        var bio = new BioBackend(forcePinChange: true, builtInUv: false);
        await using var client = bio.CreateClient(new RecordingCredentialPrompt { Events = bio.Events });

        await client.GetAssertionAsync(
            BioBackend.Authentication(UserVerificationPreference.Preferred), BioBackend.CorrectPin, TestContext.Current.CancellationToken);

        Assert.Equal(["get-info", "get-assertion"], bio.Events);
        var request = Assert.Single(bio.GetAssertionRequests);
        Assert.Null(request.PinUvAuthParam);
        Assert.Null(request.Options);
    }

    [Fact]
    public async Task SuppliedPinWithoutBuiltInUv_Required_FailsBeforeCredentialCommand()
    {
        var bio = new BioBackend(forcePinChange: true, builtInUv: false);
        await using var client = bio.CreateClient(new RecordingCredentialPrompt { Events = bio.Events });

        var error = await Assert.ThrowsAsync<WebAuthnClientException>(() => client.GetAssertionAsync(
            BioBackend.Authentication(), BioBackend.CorrectPin, TestContext.Current.CancellationToken));

        Assert.Equal(WebAuthnClientErrorCode.NotAllowed, error.Code);
        Assert.Equal(["get-info"], bio.Events);
    }

    [Fact]
    public async Task SuppliedPinWithoutBuiltInUv_PuatRequired_EscalatesOnceToForcedChangeFailure()
    {
        var bio = new BioBackend(forcePinChange: true, builtInUv: false);
        bio.Backend.GetAssertionAsync(Arg.Any<BackendGetAssertionRequest>(), Arg.Any<CancellationToken>())
            .Returns<Ctap2.Credentials.GetAssertionResponse>(_ =>
            {
                bio.Events.Add("get-assertion");
                throw new CtapException(CtapStatus.PuatRequired);
            });
        await using var client = bio.CreateClient(new RecordingCredentialPrompt { Events = bio.Events });

        var error = await Assert.ThrowsAsync<WebAuthnClientException>(() => client.GetAssertionAsync(
            BioBackend.Authentication(UserVerificationPreference.Preferred), BioBackend.CorrectPin, TestContext.Current.CancellationToken));

        Assert.Equal(WebAuthnClientErrorCode.NotAllowed, error.Code);
        Assert.Contains("PIN change", error.Message, StringComparison.Ordinal);
        Assert.Equal(["get-info", "get-assertion"], bio.Events);
    }
}