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
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Ctap2;
using Yubico.YubiKit.Ctap2.Cose;
using Yubico.YubiKit.Ctap2.Credentials;
using Yubico.YubiKit.Ctap2.Pin;
using Yubico.YubiKit.WebAuthn.Client;
using Yubico.YubiKit.WebAuthn.Client.Authentication;
using Yubico.YubiKit.WebAuthn.Client.Registration;
using Yubico.YubiKit.WebAuthn.Preferences;

namespace Yubico.YubiKit.WebAuthn.UnitTests.TestSupport;

/// <summary>
/// Fake backend for an authenticator with a PIN set and built-in verification (a fingerprint)
/// configured. Every backend call is appended to <see cref="Events"/> so tests can assert order.
/// </summary>
internal sealed class BioBackend
{
    public const string RpId = "example.com";

    public static readonly byte[] CorrectPin = "123456"u8.ToArray();

    public IWebAuthnBackend Backend { get; } = Substitute.For<IWebAuthnBackend>();

    public List<string> Events { get; } = [];

    /// <summary>Token buffers issued by the fake, readable after the ceremony so zeroing can be asserted.</summary>
    public List<byte[]> IssuedTokens { get; } = [];

    public List<BackendMakeCredentialRequest> MakeCredentialRequests { get; } = [];

    public List<BackendGetAssertionRequest> GetAssertionRequests { get; } = [];

    /// <summary>Answer to getUVRetries; an exception is thrown instead of returned.</summary>
    public Func<int?> UvRetries { get; set; } = () => 3;

    /// <summary>Failure of the built-in verification token request, or null for success.</summary>
    public Func<Exception?> UvTokenFailure { get; set; } = () => null;

    /// <summary>Answer to getPINRetries.</summary>
    public int? PinRetries { get; set; } = 8;

    public BioBackend(
        bool clientPin = true,
        bool pinUvAuthToken = true,
        bool noMcGaPermissionsWithClientPin = false,
        bool? forcePinChange = null,
        bool makeCredUvNotRqd = false,
        bool builtInUv = true)
    {
        var options = new Dictionary<string, bool> { ["uv"] = builtInUv, ["bioEnroll"] = builtInUv, ["clientPin"] = clientPin };
        if (pinUvAuthToken) options["pinUvAuthToken"] = true;
        if (noMcGaPermissionsWithClientPin) options["noMcGaPermissionsWithClientPin"] = true;
        if (makeCredUvNotRqd) options["makeCredUvNotRqd"] = true;
        var info = new AuthenticatorInfo
        {
            Versions = ["FIDO_2_1"],
            Options = options,
            PinUvAuthProtocols = [2],
            ForcePinChange = forcePinChange
        };

        Backend.GetInfoAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            Events.Add("get-info");
            return info;
        });
        Backend.GetUvRetriesAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            Events.Add("uv-retries");
            return UvRetries();
        });
        Backend.GetPinRetriesAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            Events.Add("pin-retries");
            return PinRetries;
        });
        Backend.GetPinUvTokenAsync(Arg.Any<AuthenticatorInfo>(), Arg.Any<PinUvAuthMethod>(), Arg.Any<PinUvAuthTokenPermissions>(),
                Arg.Any<string?>(), Arg.Any<ReadOnlyMemory<byte>?>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var method = call.ArgAt<PinUvAuthMethod>(1);
                if (method == PinUvAuthMethod.Uv)
                {
                    Events.Add("uv-token");
                    if (UvTokenFailure() is { } failure)
                        throw failure;
                }
                else
                {
                    Events.Add("pin-token");
                    var pin = call.ArgAt<ReadOnlyMemory<byte>?>(4);
                    if (pin is null || !pin.Value.Span.SequenceEqual(CorrectPin))
                        throw new CtapException(CtapStatus.PinInvalid);
                }

                var token = RandomNumberGenerator.GetBytes(32);
                IssuedTokens.Add(token);
                return Task.FromResult(new PinUvAuthTokenSession(new TestPinUvAuthProtocol(), token));
            });
        Backend.MakeCredentialAsync(Arg.Any<BackendMakeCredentialRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                Events.Add("make-credential");
                MakeCredentialRequests.Add(call.Arg<BackendMakeCredentialRequest>());
                return MockCtap2Responses.CreateMockMakeCredentialResponse();
            });
        Backend.GetAssertionAsync(Arg.Any<BackendGetAssertionRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                Events.Add("get-assertion");
                GetAssertionRequests.Add(call.Arg<BackendGetAssertionRequest>());
                return MockCtap2Responses.CreateMockGetAssertionResponse();
            });
    }

    public WebAuthnClient CreateClient(ICredentialPrompt? prompt, Func<WebAuthnOrigin, string, bool>? validator = null)
    {
        Assert.True(WebAuthnOrigin.TryParse("https://example.com", out var origin));
        return new WebAuthnClient(Backend, Assert.IsType<WebAuthnOrigin>(origin), new WebAuthnClientOptions
        {
            RpIdValidator = validator is null ? (_, rpId) => rpId == RpId : (o, rpId) => validator(o, rpId),
            CredentialPrompt = prompt
        });
    }

    public static PublicKeyCredentialCreationOptions Registration(
        UserVerificationPreference uv = UserVerificationPreference.Required) => new()
        {
            Challenge = RandomNumberGenerator.GetBytes(32),
            Rp = new PublicKeyCredentialRpEntity(RpId, "Example"),
            User = new PublicKeyCredentialUserEntity(RandomNumberGenerator.GetBytes(16), "user", "User"),
            PubKeyCredParams = [CoseAlgorithm.Es256],
            UserVerification = uv
        };

    public static PublicKeyCredentialRequestOptions Authentication(
        UserVerificationPreference uv = UserVerificationPreference.Required) => new()
        {
            Challenge = RandomNumberGenerator.GetBytes(32),
            RpId = RpId,
            UserVerification = uv
        };
}