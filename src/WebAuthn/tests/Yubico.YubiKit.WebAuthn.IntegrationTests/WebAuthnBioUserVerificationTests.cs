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
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Ctap2;
using Yubico.YubiKit.Ctap2.Cose;
using Yubico.YubiKit.Ctap2.Credentials;
using Yubico.YubiKit.Tests.Shared;
using Yubico.YubiKit.Tests.Shared.Infrastructure;
using Yubico.YubiKit.WebAuthn.Client;
using Yubico.YubiKit.WebAuthn.Client.Authentication;
using Yubico.YubiKit.WebAuthn.Client.Registration;
using Yubico.YubiKit.WebAuthn.Preferences;
using static Yubico.YubiKit.WebAuthn.IntegrationTests.WebAuthnTestHelpers;

namespace Yubico.YubiKit.WebAuthn.IntegrationTests;

/// <summary>
/// Attended checks of built-in user verification on a YubiKey Bio with a fingerprint enrolled.
/// </summary>
/// <remarks>
/// <para>
/// Every test needs a person at the key: some need a fingerprint, some a touch. Each test states
/// what to do. Run only with explicit approval, because known-PIN normalization can set or change the
/// PIN and wrong fingerprints consume built-in verification attempts:
/// <c>dotnet toolchain.cs -- test --integration --project WebAuthn --filter "FullyQualifiedName~WebAuthnBioUserVerificationTests"</c>.
/// </para>
/// <para>
/// Tests skip on a key that does not report a configured fingerprint (GetInfo <c>uv: true</c>).
/// </para>
/// </remarks>
[Trait("Category", "Integration")]
[Trait("Feature", "BioUserVerification")]
public class WebAuthnBioUserVerificationTests
{
    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.HidFido)]
    [Trait(TestCategories.Category, TestCategories.RequiresUserPresence)]
    public async Task MakeCredentialThenGetAssertion_FingerprintFirst_NoPinPrompt(YubiKeyTestState state)
    {
        // Attended: present an enrolled finger when the key blinks, twice.
        var prompt = new AttendedPrompt(approveBuiltInUv: true);
        await using var client = await CreateBioClientAsync(state, prompt);

        var registration = await client.MakeCredentialAsync(Registration(UserVerificationPreference.Required));
        var matches = await client.GetAssertionAsync(Authentication(registration.CredentialId));
        var assertion = await Assert.Single(matches).SelectAsync();

        Assert.True(registration.AuthenticatorData.UserVerified);
        Assert.True(assertion.AuthenticatorData.UserVerified);
        Assert.Equal(
            [UserPresenceOperations.Ctap2.MakeCredential, UserPresenceOperations.Ctap2.GetAssertion],
            prompt.UserVerificationContexts.Select(context => context.Operation));
        Assert.Empty(prompt.SecretContexts);
    }

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.HidFido)]
    [Trait(TestCategories.Category, TestCategories.RequiresUserPresence)]
    public async Task GetAssertion_ApplicationDeclinesBuiltInUv_VerifiesWithPromptedPin(YubiKeyTestState state)
    {
        // Attended: touch the key twice (a fingerprint is not requested in this test).
        var prompt = new AttendedPrompt(approveBuiltInUv: false);
        await using var client = await CreateBioClientAsync(state, prompt);
        var registration = await client.MakeCredentialAsync(Registration(UserVerificationPreference.Required), KnownTestPin);

        var matches = await client.GetAssertionAsync(Authentication(registration.CredentialId));
        var assertion = await Assert.Single(matches).SelectAsync();

        Assert.True(assertion.AuthenticatorData.UserVerified);
        Assert.True(assertion.CredentialId.Span.SequenceEqual(registration.CredentialId.Span));
        Assert.True(Assert.Single(prompt.UserVerificationContexts).CanUsePin);
        Assert.False(Assert.Single(prompt.SecretContexts).IsRetry);
    }

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.HidFido)]
    [Trait(TestCategories.Category, TestCategories.RequiresUserPresence)]
    public async Task GetAssertion_CallerSuppliesPin_VerifiesWithoutAskingForApproval(YubiKeyTestState state)
    {
        // Attended: touch the key twice (a fingerprint is not requested in this test).
        var prompt = new AttendedPrompt(approveBuiltInUv: true);
        await using var client = await CreateBioClientAsync(state, prompt);
        var registration = await client.MakeCredentialAsync(Registration(UserVerificationPreference.Required), KnownTestPin);

        var matches = await client.GetAssertionAsync(Authentication(registration.CredentialId), KnownTestPin);
        var assertion = await Assert.Single(matches).SelectAsync();

        Assert.True(assertion.AuthenticatorData.UserVerified);
        Assert.True(assertion.CredentialId.Span.SequenceEqual(registration.CredentialId.Span));
        Assert.Empty(prompt.UserVerificationContexts);
        Assert.Empty(prompt.SecretContexts);
    }

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.HidFido)]
    [Trait(TestCategories.Category, TestCategories.RequiresUserPresence)]
    public async Task MakeCredential_ExcludeListWithMatchingCredential_ReportsInvalidState(YubiKeyTestState state)
    {
        // Attended: present an enrolled finger for the first registration, then again for the second
        // (the excluded credential is reported only after user presence).
        var prompt = new AttendedPrompt(approveBuiltInUv: true);
        await using var client = await CreateBioClientAsync(state, prompt);
        var existing = await client.MakeCredentialAsync(Registration(UserVerificationPreference.Required));

        var error = await Assert.ThrowsAsync<WebAuthnClientException>(() => client.MakeCredentialAsync(
            Registration(UserVerificationPreference.Required) with
            {
                ExcludeCredentials = [new PublicKeyCredentialDescriptor(RandomNumberGenerator.GetBytes(64)),
                    new PublicKeyCredentialDescriptor(existing.CredentialId)]
            }));

        Assert.Equal(WebAuthnClientErrorCode.InvalidState, error.Code);
        Assert.Equal(2, prompt.UserVerificationContexts.Count);
        Assert.Empty(prompt.SecretContexts);
    }

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.HidFido)]
    [Trait(TestCategories.Category, TestCategories.RequiresUserPresence)]
    public async Task MakeCredential_ExcludeListProbeThenCreate_ReusesOneFingerprintToken(YubiKeyTestState state)
    {
        // Attended: present an enrolled finger once.
        // Registration token reuse is pending qualification on firmware 5.8: the exclude-list probe and
        // makeCredential sign with the same fingerprint token. If the key rejects the reused token, this
        // test fails with NotAllowed (inner PinAuthInvalid); the client must not fall back to the PIN.
        var prompt = new AttendedPrompt(approveBuiltInUv: true);
        await using var client = await CreateBioClientAsync(state, prompt);

        var registration = await client.MakeCredentialAsync(Registration(UserVerificationPreference.Required) with
        {
            ExcludeCredentials = [new PublicKeyCredentialDescriptor(RandomNumberGenerator.GetBytes(64))]
        });

        Assert.True(registration.AuthenticatorData.UserVerified);
        Assert.Single(prompt.UserVerificationContexts);
        Assert.Empty(prompt.SecretContexts);
    }

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.HidFido)]
    [Trait(TestCategories.Category, TestCategories.RequiresUserPresence)]
    public async Task GetAssertion_ApplicationCancelsVerification_StopsWithoutPin(YubiKeyTestState state)
    {
        // Attended: nothing to do; the key must not ask for a fingerprint or touch.
        var prompt = new AttendedPrompt(approveBuiltInUv: null);
        await using var client = await CreateBioClientAsync(state, prompt);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetAssertionAsync(Authentication()));

        Assert.Empty(prompt.SecretContexts);
    }

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.HidFido)]
    [Trait(TestCategories.Category, TestCategories.RequiresUserPresence)]
    public async Task SequentialCeremonies_EachReadsGetInfoAndAsksAgain(YubiKeyTestState state)
    {
        // Attended: present an enrolled finger three times.
        var prompt = new AttendedPrompt(approveBuiltInUv: true);
        await using var client = await CreateBioClientAsync(state, prompt);

        var registration = await client.MakeCredentialAsync(Registration(UserVerificationPreference.Required));
        _ = await client.GetAssertionAsync(Authentication(registration.CredentialId));
        _ = await client.GetAssertionAsync(Authentication(registration.CredentialId));

        Assert.Equal(3, prompt.UserVerificationContexts.Count);
        Assert.Empty(prompt.SecretContexts);
    }

    /// <summary>
    /// Opens a CTAP2 session on a key with an enrolled fingerprint and hands it to a new client, which
    /// owns it from then on. Dispose only the client.
    /// </summary>
    private static async Task<WebAuthnClient> CreateBioClientAsync(YubiKeyTestState state, ICredentialPrompt prompt)
    {
        var session = await state.Device.CreateCtap2SessionAsync();
        try
        {
            var info = await session.GetInfoAsync();
            Skip.IfNot(info.Options.TryGetValue("uv", out bool hasFingerprint) && hasFingerprint,
                "Key does not report an enrolled fingerprint (GetInfo uv: true).");
            await NormalizePinAsync(session);
            Assert.True(WebAuthnOrigin.TryParse(TestOriginUrl, out var origin));
            return new WebAuthnClient(session, Assert.IsType<WebAuthnOrigin>(origin), new WebAuthnClientOptions
            {
                RpIdValidator = (requestOrigin, rpId) => requestOrigin.StringValue == TestOriginUrl && rpId == TestRpId,
                CredentialPrompt = prompt
            });
        }
        catch
        {
            await session.DisposeAsync();
            throw;
        }
    }

    private static PublicKeyCredentialCreationOptions Registration(UserVerificationPreference uv) => new()
    {
        Challenge = RandomNumberGenerator.GetBytes(32),
        Rp = new PublicKeyCredentialRpEntity(TestRpId, "Example Corp"),
        User = new PublicKeyCredentialUserEntity(RandomNumberGenerator.GetBytes(16), "bio@example.com", "Bio User"),
        PubKeyCredParams = [CoseAlgorithm.Es256],
        UserVerification = uv
    };

    private static PublicKeyCredentialRequestOptions Authentication(ReadOnlyMemory<byte>? credentialId = null) => new()
    {
        Challenge = RandomNumberGenerator.GetBytes(32),
        RpId = TestRpId,
        UserVerification = UserVerificationPreference.Required,
        AllowCredentials = credentialId is { } id ? [new PublicKeyCredentialDescriptor(id)] : null
    };

    /// <summary>
    /// Approves, declines or cancels built-in verification as configured, and answers PIN requests
    /// with the known test PIN.
    /// </summary>
    private sealed class AttendedPrompt(bool? approveBuiltInUv) : ICredentialPrompt
    {
        public List<UserVerificationContext> UserVerificationContexts { get; } = [];

        public List<CredentialPromptContext> SecretContexts { get; } = [];

        public ValueTask<IMemoryOwner<byte>?> RequestSecretAsync(
            CredentialPromptContext context, CancellationToken cancellationToken)
        {
            SecretContexts.Add(context);
            return ValueTask.FromResult<IMemoryOwner<byte>?>(
                Core.Utilities.DisposableArrayPoolBuffer.CreateFromSpan(KnownTestPin));
        }

        public ValueTask<bool> RequestUserVerificationAsync(
            UserVerificationContext context, CancellationToken cancellationToken)
        {
            UserVerificationContexts.Add(context);
            return approveBuiltInUv is { } approved
                ? new ValueTask<bool>(approved)
                : ValueTask.FromException<bool>(new OperationCanceledException());
        }
    }
}
