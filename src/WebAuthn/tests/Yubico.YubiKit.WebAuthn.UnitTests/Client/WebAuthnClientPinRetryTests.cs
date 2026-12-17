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
using System.Security.Cryptography;
using System.Text;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Ctap2;
using Yubico.YubiKit.Ctap2.Cose;
using Yubico.YubiKit.Ctap2.Credentials;
using Yubico.YubiKit.Ctap2.Pin;
using Yubico.YubiKit.WebAuthn.Client;
using Yubico.YubiKit.WebAuthn.Client.Authentication;
using Yubico.YubiKit.WebAuthn.Client.Registration;
using Yubico.YubiKit.WebAuthn.Preferences;
using Yubico.YubiKit.WebAuthn.UnitTests.TestSupport;

namespace Yubico.YubiKit.WebAuthn.UnitTests.Client;

/// <summary>
/// Tests for PIN retry behavior in WebAuthnClient.
/// </summary>
public sealed class WebAuthnClientPinRetryTests
{
    private readonly IWebAuthnBackend _mockBackend;
    private readonly WebAuthnOrigin _origin;
    private readonly WebAuthnClient _client;
    private int _tokenCallCount;

    public WebAuthnClientPinRetryTests()
    {
        _mockBackend = Substitute.For<IWebAuthnBackend>();
        if (!WebAuthnOrigin.TryParse("https://example.com", out _origin!))
            throw new InvalidOperationException("Failed to parse origin");

        // Setup default mock responses
        var mockInfo = MockCtap2Responses.CreateMockAuthenticatorInfo(clientPinSupported: true, uvSupported: true);
        _mockBackend.GetInfoAsync(Arg.Any<CancellationToken>())
            .Returns(mockInfo);

        _client = new WebAuthnClient(
            _mockBackend,
            _origin,
            new WebAuthnClientOptions { RpIdValidator = (_, rpId) => rpId == "example.com" });
    }

    [Fact(Timeout = 5000)]
    public async Task MakeCredential_PinAuthInvalid_ThrowsNotAllowed_WithoutRetry()
    {
        // Arrange: Configure backend to throw PinAuthInvalid on token request
        _tokenCallCount = 0;
        _mockBackend.GetPinUvTokenAsync(Arg.Any<AuthenticatorInfo>(), Arg.Any<PinUvAuthMethod>(),
            Arg.Any<PinUvAuthTokenPermissions>(),
            Arg.Any<string?>(),
            Arg.Any<ReadOnlyMemory<byte>?>(),
            Arg.Any<CancellationToken>())
            .Throws(new CtapException(CtapStatus.PinAuthInvalid))
            .AndDoes(_ => _tokenCallCount++);

        var pinBytes = Encoding.UTF8.GetBytes("123456");

        var options = new PublicKeyCredentialCreationOptions
        {
            Rp = new PublicKeyCredentialRpEntity("example.com", "Example"),
            User = new PublicKeyCredentialUserEntity(RandomNumberGenerator.GetBytes(16), "user", "User"),
            Challenge = RandomNumberGenerator.GetBytes(32),
            PubKeyCredParams = [new CoseAlgorithm(-7)],
            UserVerification = UserVerificationPreference.Required
        };

        // Act & Assert
        var ex = await Assert.ThrowsAsync<WebAuthnClientException>(() =>
            _client.MakeCredentialAsync(options, pinBytes, CancellationToken.None));

        Assert.Equal(WebAuthnClientErrorCode.NotAllowed, ex.Code);
        Assert.Contains("PIN authentication failed", ex.Message);

        // CRITICAL: Verify GetPinUvTokenAsync was called EXACTLY once (no retry)
        Assert.Equal(1, _tokenCallCount);
    }

    [Fact(Timeout = 5000)]
    public async Task GetAssertion_PinAuthInvalid_ThrowsNotAllowed_WithoutRetry()
    {
        // Arrange: Configure backend to throw PinAuthInvalid on token request
        _tokenCallCount = 0;
        _mockBackend.GetPinUvTokenAsync(Arg.Any<AuthenticatorInfo>(), Arg.Any<PinUvAuthMethod>(),
            Arg.Any<PinUvAuthTokenPermissions>(),
            Arg.Any<string?>(),
            Arg.Any<ReadOnlyMemory<byte>?>(),
            Arg.Any<CancellationToken>())
            .Throws(new CtapException(CtapStatus.PinAuthInvalid))
            .AndDoes(_ => _tokenCallCount++);

        var pinBytes = Encoding.UTF8.GetBytes("123456");

        var options = new PublicKeyCredentialRequestOptions
        {
            RpId = "example.com",
            Challenge = RandomNumberGenerator.GetBytes(32),
            UserVerification = UserVerificationPreference.Required,
            AllowCredentials =
            [
                new PublicKeyCredentialDescriptor(RandomNumberGenerator.GetBytes(64))
            ]
        };

        // Act & Assert
        var ex = await Assert.ThrowsAsync<WebAuthnClientException>(() =>
            _client.GetAssertionAsync(options, pinBytes, CancellationToken.None));

        Assert.Equal(WebAuthnClientErrorCode.NotAllowed, ex.Code);
        Assert.Contains("PIN authentication failed", ex.Message);

        // CRITICAL: Verify GetPinUvTokenAsync was called EXACTLY once (no retry)
        Assert.Equal(1, _tokenCallCount);
    }

    [Theory(Timeout = 5000)]
    [InlineData(CtapStatus.PinInvalid, 5)]
    [InlineData(CtapStatus.PinBlocked, 0)]
    [InlineData(CtapStatus.PinAuthBlocked, null)]
    public async Task GetAssertion_CallerPinRejected_ReportsRetriesWithoutUvOrPrompt(CtapStatus status, int? expected)
    {
        var prompt = Substitute.For<ICredentialPrompt>();
        await using var client = new WebAuthnClient(_mockBackend, _origin,
            new WebAuthnClientOptions { RpIdValidator = (_, rpId) => rpId == "example.com", CredentialPrompt = prompt });
        _mockBackend.GetInfoAsync(Arg.Any<CancellationToken>()).Returns(MockCtap2Responses.CreateMockAuthenticatorInfo(
            clientPinSupported: true, uvSupported: true, pinUvAuthToken: true));
        _mockBackend.GetPinRetriesAsync(Arg.Any<CancellationToken>()).Returns(5);
        _mockBackend.GetPinUvTokenAsync(Arg.Any<AuthenticatorInfo>(), PinUvAuthMethod.Pin, Arg.Any<PinUvAuthTokenPermissions>(),
                Arg.Any<string?>(), Arg.Any<ReadOnlyMemory<byte>?>(), Arg.Any<CancellationToken>())
            .Throws(new CtapException(status));
        var options = new PublicKeyCredentialRequestOptions
        {
            RpId = "example.com",
            Challenge = RandomNumberGenerator.GetBytes(32),
            UserVerification = UserVerificationPreference.Required
        };

        var ex = await Assert.ThrowsAsync<WebAuthnClientException>(() =>
            client.GetAssertionAsync(options, Encoding.UTF8.GetBytes("123456"), TestContext.Current.CancellationToken));

        Assert.Equal((WebAuthnClientErrorCode.NotAllowed, expected), (ex.Code, ex.RetriesRemaining));
        Assert.Equal(status, Assert.IsType<CtapException>(ex.InnerException).Status);
        await _mockBackend.DidNotReceive().GetUvRetriesAsync(Arg.Any<CancellationToken>());
        await _mockBackend.DidNotReceive().GetPinUvTokenAsync(Arg.Any<AuthenticatorInfo>(), PinUvAuthMethod.Uv,
            Arg.Any<PinUvAuthTokenPermissions>(), Arg.Any<string?>(), Arg.Any<ReadOnlyMemory<byte>?>(), Arg.Any<CancellationToken>());
        Assert.Empty(prompt.ReceivedCalls());
    }
}
