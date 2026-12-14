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
using Yubico.YubiKit.Ctap2;
using Yubico.YubiKit.Ctap2.Cose;
using Yubico.YubiKit.Ctap2.Credentials;
using Yubico.YubiKit.Ctap2.Extensions;
using Yubico.YubiKit.Ctap2.Pin;
using Yubico.YubiKit.WebAuthn.Client;
using Yubico.YubiKit.WebAuthn.Client.Registration;
using Yubico.YubiKit.WebAuthn.Extensions;
using Yubico.YubiKit.WebAuthn.Extensions.Inputs;
using Yubico.YubiKit.WebAuthn.Preferences;
using Yubico.YubiKit.WebAuthn.UnitTests.TestSupport;

namespace Yubico.YubiKit.WebAuthn.UnitTests.Client;

public class WebAuthnClientMakeCredentialTests
{
    [Theory]
    [InlineData(null, true, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public async Task MakeCredential_MinPinLength_OnlySendsRequestedAndSupportedExtension(bool? requested, bool supported, bool sent)
    {
        _mockBackend.GetInfoAsync(Arg.Any<CancellationToken>()).Returns(MockCtap2Responses.CreateMockAuthenticatorInfo(
            extensions: supported ? ["minPinLength"] : []));
        BackendMakeCredentialRequest? captured = null;
        _mockBackend.MakeCredentialAsync(Arg.Do<BackendMakeCredentialRequest>(request => captured = request with
        { Extensions = request.Extensions is { } encoded ? new ReadOnlyMemory<byte>(encoded.ToArray()) : (ReadOnlyMemory<byte>?)null }), Arg.Any<CancellationToken>())
            .Returns(MockCtap2Responses.CreateMockMakeCredentialResponse());
        var result = await _client.MakeCredentialAsync(new PublicKeyCredentialCreationOptions
        {
            Challenge = new byte[32],
            Rp = new("example.com", "Example"),
            User = new(new byte[16], "example", "Example"),
            PubKeyCredParams = [CoseAlgorithm.Es256],
            Extensions = new RegistrationExtensionInputs(MinPinLength: requested is { } value ? new() { IsRequested = value } : null)
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotNull(captured);
        Assert.Equal(sent, captured.Extensions.HasValue);
        if (captured.Extensions is { } cbor)
        {
            var reader = new System.Formats.Cbor.CborReader(cbor);
            Assert.Equal(1, reader.ReadStartMap());
            Assert.Equal("minPinLength", reader.ReadTextString());
            Assert.True(reader.ReadBoolean());
        }
        Assert.Null(result.ClientExtensionResults?.MinPinLength);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task MakeCredential_CredProtectEnforcement_RejectsUnsupportedBeforeCreation(bool supported, bool enforce)
    {
        _mockBackend.GetInfoAsync(Arg.Any<CancellationToken>()).Returns(MockCtap2Responses.CreateMockAuthenticatorInfo(
            extensions: supported ? ["credProtect"] : []));
        var options = new PublicKeyCredentialCreationOptions
        {
            Challenge = new byte[32],
            Rp = new("example.com", "Example"),
            User = new(new byte[16], "example", "Example"),
            PubKeyCredParams = [CoseAlgorithm.Es256],
            Extensions = new RegistrationExtensionInputs(CredProtect: new(CredProtectPolicy.UserVerificationRequired, enforce))
        };
        _mockBackend.MakeCredentialAsync(Arg.Any<BackendMakeCredentialRequest>(), Arg.Any<CancellationToken>())
            .Returns(MockCtap2Responses.CreateMockMakeCredentialResponse());
        var ct = TestContext.Current.CancellationToken;

        if (enforce && !supported)
        {
            var error = await Assert.ThrowsAsync<WebAuthnClientException>(() => _client.MakeCredentialAsync(options, cancellationToken: ct));
            Assert.Equal(WebAuthnClientErrorCode.NotSupported, error.Code);
            await _mockBackend.DidNotReceive().MakeCredentialAsync(Arg.Any<BackendMakeCredentialRequest>(), Arg.Any<CancellationToken>());
        }
        else
        {
            await _client.MakeCredentialAsync(options, cancellationToken: ct);
            await _mockBackend.Received(1).MakeCredentialAsync(
                Arg.Is<BackendMakeCredentialRequest>(request => request.Extensions.HasValue == supported), Arg.Any<CancellationToken>());
        }
    }

    [Theory]
    [InlineData(LargeBlobSupport.Required)]
    [InlineData(LargeBlobSupport.Preferred)]
    public async Task MakeCredential_NondiscoverableLargeBlob_RejectsOnlyRequiredBeforeTraffic(LargeBlobSupport support)
    {
        var options = new PublicKeyCredentialCreationOptions
        {
            Challenge = new byte[32],
            Rp = new("example.com", "Example"),
            User = new(new byte[16], "example", "Example"),
            PubKeyCredParams = [CoseAlgorithm.Es256],
            ResidentKey = ResidentKeyPreference.Discouraged,
            Extensions = new RegistrationExtensionInputs(LargeBlob: new LargeBlobInput { Support = support })
        };
        _mockBackend.MakeCredentialAsync(Arg.Any<BackendMakeCredentialRequest>(), Arg.Any<CancellationToken>())
            .Returns(MockCtap2Responses.CreateMockMakeCredentialResponse());
        var ct = TestContext.Current.CancellationToken;

        if (support == LargeBlobSupport.Required)
        {
            var error = await Assert.ThrowsAsync<WebAuthnClientException>(() => _client.MakeCredentialAsync(options, cancellationToken: ct));
            Assert.Equal(WebAuthnClientErrorCode.NotSupported, error.Code);
            await _mockBackend.DidNotReceive().GetInfoAsync(Arg.Any<CancellationToken>());
        }
        else
        {
            var result = await _client.MakeCredentialAsync(options, cancellationToken: ct);
            Assert.False(result.ClientExtensionResults?.LargeBlob?.Supported);
        }
    }

    private readonly IWebAuthnBackend _mockBackend;
    private readonly WebAuthnOrigin _origin;
    private readonly WebAuthnClient _client;

    public WebAuthnClientMakeCredentialTests()
    {
        _mockBackend = Substitute.For<IWebAuthnBackend>();
        if (!WebAuthnOrigin.TryParse("https://example.com", out _origin!))
            throw new InvalidOperationException("Failed to parse origin");

        // Setup default mock responses
        var mockInfo = MockCtap2Responses.CreateMockAuthenticatorInfo();
        _mockBackend.GetInfoAsync(Arg.Any<CancellationToken>())
            .Returns(mockInfo);

        _client = new WebAuthnClient(
            _mockBackend,
            _origin,
            new WebAuthnClientOptions { RpIdValidator = (_, rpId) => rpId == "example.com" });
    }

    [Fact]
    public async Task MakeCredential_BuildsClientDataHash_PassedToBackend()
    {
        // Arrange
        var challenge = RandomNumberGenerator.GetBytes(32);
        var options = new PublicKeyCredentialCreationOptions
        {
            Challenge = challenge,
            Rp = new PublicKeyCredentialRpEntity("example.com", "Example"),
            User = new PublicKeyCredentialUserEntity(RandomNumberGenerator.GetBytes(16), "user@example.com", "User"),
            PubKeyCredParams = [new CoseAlgorithm(-7)]
        };

        BackendMakeCredentialRequest? capturedRequest = null;
        _mockBackend.MakeCredentialAsync(
            Arg.Do<BackendMakeCredentialRequest>(r => capturedRequest = r),
            Arg.Any<CancellationToken>())
            .Returns(MockCtap2Responses.CreateMockMakeCredentialResponse());

        // Act
        await _client.MakeCredentialAsync(options, pinBytes: null, CancellationToken.None);

        // Assert
        Assert.NotNull(capturedRequest);
        var expectedClientData = WebAuthnClientData.Create("webauthn.create", challenge, _origin, crossOrigin: null, topOrigin: null);
        Assert.Equal(expectedClientData.Hash.ToArray(), capturedRequest.ClientDataHash.ToArray());
    }

    [Fact]
    public async Task MakeCredential_ApplicationRejectsRpId_ThrowsSecurity()
    {
        // Arrange
        var options = new PublicKeyCredentialCreationOptions
        {
            Challenge = RandomNumberGenerator.GetBytes(32),
            Rp = new PublicKeyCredentialRpEntity("evil.com", "Evil"),
            User = new PublicKeyCredentialUserEntity(RandomNumberGenerator.GetBytes(16), "user@example.com", "User"),
            PubKeyCredParams = [new CoseAlgorithm(-7)]
        };

        // Act & Assert
        var ex = await Assert.ThrowsAsync<WebAuthnClientException>(() =>
            _client.MakeCredentialAsync(options, pinBytes: null, CancellationToken.None));

        Assert.Equal(WebAuthnClientErrorCode.Security, ex.Code);
    }

    [Fact]
    public async Task MakeCredential_ApplicationAuthorizesParentRpId_Allowed()
    {
        // Arrange
        WebAuthnOrigin.TryParse("https://login.example.com", out var origin);
        var client = new WebAuthnClient(
            _mockBackend,
            origin!,
            new WebAuthnClientOptions { RpIdValidator = (_, rpId) => rpId == "example.com" });

        var options = new PublicKeyCredentialCreationOptions
        {
            Challenge = RandomNumberGenerator.GetBytes(32),
            Rp = new PublicKeyCredentialRpEntity("example.com", "Example"),
            User = new PublicKeyCredentialUserEntity(RandomNumberGenerator.GetBytes(16), "user@example.com", "User"),
            PubKeyCredParams = [new CoseAlgorithm(-7)]
        };

        _mockBackend.MakeCredentialAsync(
            Arg.Any<BackendMakeCredentialRequest>(),
            Arg.Any<CancellationToken>())
            .Returns(MockCtap2Responses.CreateMockMakeCredentialResponse());

        // Act (should not throw)
        await client.MakeCredentialAsync(options, pinBytes: null, CancellationToken.None);

        // Assert - verify backend was called
        await _mockBackend.Received(1).MakeCredentialAsync(
            Arg.Any<BackendMakeCredentialRequest>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MakeCredential_ApplicationAuthorizesPartnerRpId_Allowed()
    {
        // Arrange
        var client = new WebAuthnClient(
            _mockBackend,
            _origin,
            new WebAuthnClientOptions
            {
                RpIdValidator = (_, rpId) => rpId == "partner.test"
            });

        var options = new PublicKeyCredentialCreationOptions
        {
            Challenge = RandomNumberGenerator.GetBytes(32),
            Rp = new PublicKeyCredentialRpEntity("partner.test", "Partner"),
            User = new PublicKeyCredentialUserEntity(RandomNumberGenerator.GetBytes(16), "user@example.com", "User"),
            PubKeyCredParams = [new CoseAlgorithm(-7)]
        };

        _mockBackend.MakeCredentialAsync(
            Arg.Any<BackendMakeCredentialRequest>(),
            Arg.Any<CancellationToken>())
            .Returns(MockCtap2Responses.CreateMockMakeCredentialResponse());

        // Act (should not throw)
        await client.MakeCredentialAsync(options, pinBytes: null, CancellationToken.None);

        // Assert - verify backend was called
        await _mockBackend.Received(1).MakeCredentialAsync(
            Arg.Any<BackendMakeCredentialRequest>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MakeCredential_ResidentKeyRequired_SetsRkOption()
    {
        // Arrange
        _mockBackend.GetInfoAsync(Arg.Any<CancellationToken>())
            .Returns(MockCtap2Responses.CreateMockAuthenticatorInfo(residentKeySupported: true));
        var options = new PublicKeyCredentialCreationOptions
        {
            Challenge = RandomNumberGenerator.GetBytes(32),
            Rp = new PublicKeyCredentialRpEntity("example.com", "Example"),
            User = new PublicKeyCredentialUserEntity(RandomNumberGenerator.GetBytes(16), "user@example.com", "User"),
            PubKeyCredParams = [new CoseAlgorithm(-7)],
            ResidentKey = ResidentKeyPreference.Required
        };

        BackendMakeCredentialRequest? capturedRequest = null;
        _mockBackend.MakeCredentialAsync(
            Arg.Do<BackendMakeCredentialRequest>(r => capturedRequest = r),
            Arg.Any<CancellationToken>())
            .Returns(MockCtap2Responses.CreateMockMakeCredentialResponse());

        // Act
        await _client.MakeCredentialAsync(options, pinBytes: null, CancellationToken.None);

        // Assert
        Assert.NotNull(capturedRequest);
        Assert.NotNull(capturedRequest.Options);
        Assert.True(capturedRequest.Options.TryGetValue("rk", out var rk) && rk);
    }

    /// <summary>CTAP 2.1-2.3 §6.1: pubKeyCredParams "MUST NOT include duplicate entries"; rejected before any backend call.</summary>
    [Fact]
    [Trait("Audit", "N1")]
    public async Task MakeCredential_DuplicatePubKeyCredParams_ThrowsInvalidRequestBeforeBackendCall()
    {
        var options = new PublicKeyCredentialCreationOptions
        {
            Challenge = RandomNumberGenerator.GetBytes(32),
            Rp = new PublicKeyCredentialRpEntity("example.com", "Example"),
            User = new PublicKeyCredentialUserEntity(RandomNumberGenerator.GetBytes(16), "user@example.com", "User"),
            PubKeyCredParams = [new CoseAlgorithm(-7), new CoseAlgorithm(-257), new CoseAlgorithm(-7)]
        };

        var error = await Assert.ThrowsAsync<WebAuthnClientException>(
            () => _client.MakeCredentialAsync(options, pinBytes: null, CancellationToken.None));

        Assert.Equal(WebAuthnClientErrorCode.InvalidRequest, error.Code);
        await _mockBackend.DidNotReceive().MakeCredentialAsync(Arg.Any<BackendMakeCredentialRequest>(), Arg.Any<CancellationToken>());
    }

    /// <summary>WebAuthn L3 §5.1.3: an authenticator that cannot store discoverable credentials is skipped for "required".</summary>
    [Fact]
    [Trait("Audit", "YESDK-1615")]
    public async Task MakeCredential_ResidentKeyRequired_WithoutRkSupport_ThrowsNotSupportedBeforeBackendCall()
    {
        var options = new PublicKeyCredentialCreationOptions
        {
            Challenge = RandomNumberGenerator.GetBytes(32),
            Rp = new PublicKeyCredentialRpEntity("example.com", "Example"),
            User = new PublicKeyCredentialUserEntity(RandomNumberGenerator.GetBytes(16), "user@example.com", "User"),
            PubKeyCredParams = [new CoseAlgorithm(-7)],
            ResidentKey = ResidentKeyPreference.Required
        };

        var error = await Assert.ThrowsAsync<WebAuthnClientException>(
            () => _client.MakeCredentialAsync(options, pinBytes: null, CancellationToken.None));

        Assert.Equal(WebAuthnClientErrorCode.NotSupported, error.Code);
        await _mockBackend.DidNotReceive().MakeCredentialAsync(Arg.Any<BackendMakeCredentialRequest>(), Arg.Any<CancellationToken>());
    }

    /// <summary>WebAuthn L3 §5.4.6 "preferred": discoverable if the authenticator can, otherwise the key is omitted.</summary>
    [Theory]
    [Trait("Audit", "YESDK-1615")]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task MakeCredential_ResidentKeyPreferred_FollowsAuthenticatorCapability(bool rkSupported, bool expectRkTrue)
    {
        _mockBackend.GetInfoAsync(Arg.Any<CancellationToken>())
            .Returns(MockCtap2Responses.CreateMockAuthenticatorInfo(residentKeySupported: rkSupported));
        var options = new PublicKeyCredentialCreationOptions
        {
            Challenge = RandomNumberGenerator.GetBytes(32),
            Rp = new PublicKeyCredentialRpEntity("example.com", "Example"),
            User = new PublicKeyCredentialUserEntity(RandomNumberGenerator.GetBytes(16), "user@example.com", "User"),
            PubKeyCredParams = [new CoseAlgorithm(-7)],
            ResidentKey = ResidentKeyPreference.Preferred
        };
        BackendMakeCredentialRequest? capturedRequest = null;
        _mockBackend.MakeCredentialAsync(
            Arg.Do<BackendMakeCredentialRequest>(r => capturedRequest = r),
            Arg.Any<CancellationToken>())
            .Returns(MockCtap2Responses.CreateMockMakeCredentialResponse());

        await _client.MakeCredentialAsync(options, pinBytes: null, CancellationToken.None);

        Assert.NotNull(capturedRequest);
        bool hasRkTrue = capturedRequest.Options?.TryGetValue("rk", out var rk) == true && rk;
        Assert.Equal(expectRkTrue, hasRkTrue);
        Assert.False(capturedRequest.Options?.ContainsKey("rk") == true && !expectRkTrue, "rk must be omitted, never false");
    }

    [Fact]
    public async Task MakeCredential_ResponsePopulatesAaguidAndPublicKey()
    {
        // Arrange
        var options = new PublicKeyCredentialCreationOptions
        {
            Challenge = RandomNumberGenerator.GetBytes(32),
            Rp = new PublicKeyCredentialRpEntity("example.com", "Example"),
            User = new PublicKeyCredentialUserEntity(RandomNumberGenerator.GetBytes(16), "user@example.com", "User"),
            PubKeyCredParams = [new CoseAlgorithm(-7)]
        };

        var expectedGuid = Guid.NewGuid();
        _mockBackend.MakeCredentialAsync(
            Arg.Any<BackendMakeCredentialRequest>(),
            Arg.Any<CancellationToken>())
            .Returns(MockCtap2Responses.CreateMockMakeCredentialResponse(expectedGuid));

        // Act
        var response = await _client.MakeCredentialAsync(options, pinBytes: null, CancellationToken.None);

        // Assert
        Assert.Equal(expectedGuid, response.Aaguid.Value);
        Assert.IsType<CoseEc2Key>(response.PublicKey);
    }

    [Theory]
    [InlineData("A10102", typeof(InvalidOperationException))] // EC2 key without an algorithm.
    [InlineData("A3010203262001", typeof(InvalidOperationException))] // EC2 ES256 key without coordinates.
    [InlineData("A203260102", typeof(System.Formats.Cbor.CborContentException))] // Noncanonical key order.
    public async Task MakeCredential_MalformedCredentialPublicKey_ThrowsBadResponseException(string coseKeyHex, Type innerType)
    {
        var options = new PublicKeyCredentialCreationOptions
        {
            Challenge = RandomNumberGenerator.GetBytes(32),
            Rp = new PublicKeyCredentialRpEntity("example.com", "Example"),
            User = new PublicKeyCredentialUserEntity(RandomNumberGenerator.GetBytes(16), "user@example.com", "User"),
            PubKeyCredParams = [new CoseAlgorithm(-7)]
        };
        byte[] authData =
        [
            .. SHA256.HashData("example.com"u8), 0x45, 0, 0, 0, 1, // rpIdHash, UP|UV|AT, signCount
            .. new byte[16], 0x00, 0x01, 0x7A, // AAGUID, credential ID length 1, credential ID
            .. Convert.FromHexString(coseKeyHex)
        ];
        _mockBackend.MakeCredentialAsync(Arg.Any<BackendMakeCredentialRequest>(), Arg.Any<CancellationToken>())
            .Returns(MakeCredentialResponse.Decode(MockCtap2Responses.BuildMakeCredentialResponseCbor(authData, "none")));

        var exception = await Assert.ThrowsAsync<Core.BadResponseException>(() =>
            _client.MakeCredentialAsync(options, pinBytes: null, TestContext.Current.CancellationToken));

        Assert.IsType(innerType, exception.InnerException);
    }

    [Fact]
    public async Task MakeCredential_ExcludeListWithoutToken_DoesNotMutateCallerList()
    {
        // Arrange
        var excludeCredential = new PublicKeyCredentialDescriptor(RandomNumberGenerator.GetBytes(32));
        var options = new PublicKeyCredentialCreationOptions
        {
            Challenge = RandomNumberGenerator.GetBytes(32),
            Rp = new PublicKeyCredentialRpEntity("example.com", "Example"),
            User = new PublicKeyCredentialUserEntity(RandomNumberGenerator.GetBytes(16), "user@example.com", "User"),
            PubKeyCredParams = [new CoseAlgorithm(-7)],
            ExcludeCredentials = [excludeCredential]
        };

        BackendMakeCredentialRequest? capturedRequest = null;
        _mockBackend.MakeCredentialAsync(
            Arg.Do<BackendMakeCredentialRequest>(r => capturedRequest = r),
            Arg.Any<CancellationToken>())
            .Returns(MockCtap2Responses.CreateMockMakeCredentialResponse());
        _mockBackend.GetAssertionAsync(Arg.Any<BackendGetAssertionRequest>(), Arg.Any<CancellationToken>())
            .Throws(new CtapException(CtapStatus.NoCredentials));

        // Act
        await _client.MakeCredentialAsync(options, pinBytes: null, TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(capturedRequest);
        Assert.Empty(capturedRequest.ExcludeList!);
        Assert.Same(excludeCredential, Assert.Single(options.ExcludeCredentials));
        await _mockBackend.Received(1).GetAssertionAsync(
            Arg.Any<BackendGetAssertionRequest>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MakeCredential_PuatRequired_RetriesWithUserVerificationRequired()
    {
        // Arrange
        ArrangePinSetUvNotRequired();
        _mockBackend.GetPinUvTokenAsync(Arg.Any<AuthenticatorInfo>(), PinUvAuthMethod.Pin,
            Arg.Any<PinUvAuthTokenPermissions>(),
            "example.com",
            Arg.Any<ReadOnlyMemory<byte>?>(),
            Arg.Any<CancellationToken>())
            .Returns(_ => new PinUvAuthTokenSession(new TestPinUvAuthProtocol(), new byte[32]));

        var options = new PublicKeyCredentialCreationOptions
        {
            Challenge = RandomNumberGenerator.GetBytes(32),
            Rp = new PublicKeyCredentialRpEntity("example.com", "Example"),
            User = new PublicKeyCredentialUserEntity(RandomNumberGenerator.GetBytes(16), "user@example.com", "User"),
            PubKeyCredParams = [new CoseAlgorithm(-7)],
            UserVerification = UserVerificationPreference.Discouraged
        };

        var requests = new List<BackendMakeCredentialRequest>();
        var callCount = 0;
        _mockBackend.MakeCredentialAsync(
            Arg.Do<BackendMakeCredentialRequest>(r => requests.Add(r)),
            Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                callCount++;
                if (callCount == 1)
                {
                    throw new CtapException(CtapStatus.PuatRequired);
                }

                return MockCtap2Responses.CreateMockMakeCredentialResponse();
            });

        // Act
        await _client.MakeCredentialAsync(options, Encoding.UTF8.GetBytes("123456"), CancellationToken.None);

        // Assert
        Assert.Equal(2, requests.Count);
        Assert.Null(requests[0].Options);
        Assert.Null(requests[0].PinUvAuthParam);
        // The token is the verification; CTAP §6.1 forbids the "uv" key next to pinUvAuthParam.
        Assert.False(requests[1].Options?.ContainsKey("uv") ?? false);
        Assert.NotNull(requests[1].PinUvAuthParam);
        Assert.Equal((byte)2, requests[1].PinUvAuthProtocol.GetValueOrDefault());
    }

    [Fact]
    public async Task MakeCredential_VerifiedAttemptPuatRequired_FailsWithoutResendingTheSuppliedPin()
    {
        // Arrange
        var tokenPermissions = new List<PinUvAuthTokenPermissions>();
        _mockBackend.GetInfoAsync(Arg.Any<CancellationToken>())
            .Returns(MockCtap2Responses.CreateMockAuthenticatorInfo(clientPinSupported: true));
        _mockBackend.GetPinUvTokenAsync(Arg.Any<AuthenticatorInfo>(), PinUvAuthMethod.Pin,
            Arg.Do<PinUvAuthTokenPermissions>(p => tokenPermissions.Add(p)),
            "example.com",
            Arg.Any<ReadOnlyMemory<byte>?>(),
            Arg.Any<CancellationToken>())
            .Returns(_ => new PinUvAuthTokenSession(new TestPinUvAuthProtocol(), new byte[32]));
        ArrangePreflightMiss();
        _mockBackend.MakeCredentialAsync(Arg.Any<BackendMakeCredentialRequest>(), Arg.Any<CancellationToken>())
            .Throws(new CtapException(CtapStatus.PuatRequired));

        // Act
        var error = await Assert.ThrowsAsync<WebAuthnClientException>(() => _client.MakeCredentialAsync(
            CreateExcludeListOptions(), Encoding.UTF8.GetBytes("123456"), TestContext.Current.CancellationToken));

        // Assert: the first attempt already carried a PIN token, so PUAT_REQUIRED is not escalated
        // and the supplied PIN is sent once.
        Assert.Equal(WebAuthnClientErrorCode.NotAllowed, error.Code);
        Assert.Equal([PinUvAuthTokenPermissions.MakeCredential | PinUvAuthTokenPermissions.GetAssertion], tokenPermissions);
        await _mockBackend.Received(1).GetAssertionAsync(Arg.Any<BackendGetAssertionRequest>(), Arg.Any<CancellationToken>());
        await _mockBackend.Received(1).MakeCredentialAsync(Arg.Any<BackendMakeCredentialRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MakeCredential_EscalationAfterUnverifiedProbeMiss_VerifiedProbeFindsExcludedCredential()
    {
        // Arrange
        ArrangePinSetUvNotRequired();
        _mockBackend.GetPinUvTokenAsync(Arg.Any<AuthenticatorInfo>(), PinUvAuthMethod.Pin,
            Arg.Any<PinUvAuthTokenPermissions>(), "example.com", Arg.Any<ReadOnlyMemory<byte>?>(), Arg.Any<CancellationToken>())
            .Returns(_ => new PinUvAuthTokenSession(new TestPinUvAuthProtocol(), new byte[32]));
        var options = CreateExcludeListOptions(UserVerificationPreference.Discouraged);
        var excluded = Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<PublicKeyCredentialDescriptor>>(options.ExcludeCredentials));
        var probes = new List<bool>();
        _mockBackend.GetAssertionAsync(Arg.Any<BackendGetAssertionRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                // Only a verified probe sees the credential, as with credProtect level 3.
                bool isVerified = call.Arg<BackendGetAssertionRequest>().PinUvAuthParam is not null;
                probes.Add(isVerified);
                return isVerified
                    ? MockCtap2Responses.CreateMockGetAssertionResponse(excluded.Id.ToArray())
                    : throw new CtapException(CtapStatus.NoCredentials);
            });
        var requests = new List<BackendMakeCredentialRequest>();
        _mockBackend.MakeCredentialAsync(Arg.Do<BackendMakeCredentialRequest>(requests.Add), Arg.Any<CancellationToken>())
            .Returns<MakeCredentialResponse>(_ => throw new CtapException(
                requests.Count == 1 ? CtapStatus.PuatRequired : CtapStatus.CredentialExcluded));

        // Act
        var error = await Assert.ThrowsAsync<WebAuthnClientException>(() => _client.MakeCredentialAsync(
            options, Encoding.UTF8.GetBytes("123456"), TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(WebAuthnClientErrorCode.InvalidState, error.Code);
        Assert.Equal([false, true], probes);
        Assert.Empty(Assert.IsAssignableFrom<IReadOnlyList<PublicKeyCredentialDescriptor>>(requests[0].ExcludeList));
        Assert.True(Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<PublicKeyCredentialDescriptor>>(requests[1].ExcludeList)).Id.Span.SequenceEqual(excluded.Id.Span));
    }

    [Fact]
    public async Task MakeCredential_WithExcludeList_ZeroesEveryIssuedTokenBuffer()
    {
        // Arrange
        var issued = ArrangePinTokenAcquisition();
        ArrangePreflightMiss();
        _mockBackend.MakeCredentialAsync(
            Arg.Any<BackendMakeCredentialRequest>(),
            Arg.Any<CancellationToken>())
            .Returns(MockCtap2Responses.CreateMockMakeCredentialResponse());

        // Act
        _ = await _client.MakeCredentialAsync(
            CreateExcludeListUvRequiredOptions(),
            "123456"u8.ToArray(),
            TestContext.Current.CancellationToken);

        // Assert
        AssertEveryIssuedTokenZeroed(issued, expectedCount: 1);
    }

    [Fact]
    public async Task MakeCredential_WithExcludeList_WhenBackendThrows_ZeroesEveryIssuedTokenBuffer()
    {
        // Arrange
        var issued = ArrangePinTokenAcquisition();
        ArrangePreflightMiss();
        _mockBackend.MakeCredentialAsync(
            Arg.Any<BackendMakeCredentialRequest>(),
            Arg.Any<CancellationToken>())
            .Throws(new CtapException(CtapStatus.OperationDenied));

        // Act
        var ex = await Assert.ThrowsAsync<WebAuthnClientException>(() => _client.MakeCredentialAsync(
            CreateExcludeListUvRequiredOptions(),
            "123456"u8.ToArray(),
            TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(WebAuthnClientErrorCode.NotAllowed, ex.Code);
        AssertEveryIssuedTokenZeroed(issued, expectedCount: 1);
    }

    [Fact]
    public async Task MakeCredential_WithExcludeList_PuatRequiredRetry_ZeroesEveryIssuedTokenBuffer()
    {
        // The unverified first attempt has no token; escalation acquires one token that serves the
        // repeated probe and the creation. The owned buffer must be cleared.
        var issued = ArrangePinTokenAcquisition();
        ArrangePinSetUvNotRequired();
        ArrangePreflightMiss();
        var callCount = 0;
        _mockBackend.MakeCredentialAsync(
            Arg.Any<BackendMakeCredentialRequest>(),
            Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                callCount++;
                return callCount == 1
                    ? throw new CtapException(CtapStatus.PuatRequired)
                    : MockCtap2Responses.CreateMockMakeCredentialResponse();
            });

        // Act
        _ = await _client.MakeCredentialAsync(
            CreateExcludeListOptions(UserVerificationPreference.Discouraged),
            "123456"u8.ToArray(),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(2, callCount);
        AssertEveryIssuedTokenZeroed(issued, expectedCount: 1);
    }

    /// <summary>
    /// Control for <see cref="MakeCredential_InvalidExtensionInput_IsRejectedBeforeAnyTokenIsMinted"/>:
    /// proves the protocol double actually records the tags it issues.
    /// </summary>
    /// <remarks>
    /// Without this, the "no tag was issued" assertion could pass because the recording is broken
    /// rather than because the ceremony genuinely produced nothing.
    /// </remarks>
    [Fact]
    public async Task MakeCredential_WhenTokenIsUsed_RecordsExactlyOnePinUvAuthParam()
    {
        // Arrange
        var protocol = new TestPinUvAuthProtocol();
        ArrangePinTokenAcquisition(protocol);
        _mockBackend.MakeCredentialAsync(
            Arg.Any<BackendMakeCredentialRequest>(),
            Arg.Any<CancellationToken>())
            .Returns(MockCtap2Responses.CreateMockMakeCredentialResponse());

        // Act
        _ = await _client.MakeCredentialAsync(
            CreateUvRequiredOptions(),
            "123456"u8.ToArray(),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Single(protocol.IssuedAuthTags);
    }

    /// <summary>
    /// Invalid extension input is rejected when the extension session is created, before any PIN/UV token
    /// is minted or any auth parameter computed (a largeBlob read at registration: WebAuthn L3 §10.1.5).
    /// </summary>
    [Fact]
    public async Task MakeCredential_InvalidExtensionInput_IsRejectedBeforeAnyTokenIsMinted()
    {
        var protocol = new TestPinUvAuthProtocol();
        ArrangePinTokenAcquisition(protocol);
        var options = CreateUvRequiredOptions() with
        {
            Extensions = new RegistrationExtensionInputs(LargeBlob: new LargeBlobInput { Read = true })
        };

        var ex = await Assert.ThrowsAsync<WebAuthnClientException>(() => _client.MakeCredentialAsync(
            options, "123456"u8.ToArray(), TestContext.Current.CancellationToken));

        Assert.Equal(WebAuthnClientErrorCode.NotSupported, ex.Code);
        Assert.Empty(protocol.IssuedAuthTags);
        await _mockBackend.DidNotReceive().GetPinUvTokenAsync(Arg.Any<AuthenticatorInfo>(), Arg.Any<PinUvAuthMethod>(), Arg.Any<PinUvAuthTokenPermissions>(), Arg.Any<string?>(),
            Arg.Any<ReadOnlyMemory<byte>?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MakeCredential_WhenBackendFails_ThrowsTypedWebAuthnClientException()
    {
        // The main makeCredential command's OperationDenied status is mapped to a client error.
        _mockBackend.MakeCredentialAsync(
            Arg.Any<BackendMakeCredentialRequest>(),
            Arg.Any<CancellationToken>())
            .Returns<MakeCredentialResponse>(_ => throw new CtapException(CtapStatus.OperationDenied));

        var options = new PublicKeyCredentialCreationOptions
        {
            Challenge = RandomNumberGenerator.GetBytes(32),
            Rp = new PublicKeyCredentialRpEntity("example.com", "Example"),
            User = new PublicKeyCredentialUserEntity(RandomNumberGenerator.GetBytes(16), "user@example.com", "User"),
            PubKeyCredParams = [new CoseAlgorithm(-7)]
        };

        var ex = await Assert.ThrowsAsync<WebAuthnClientException>(() =>
            _client.MakeCredentialAsync(options, pinBytes: null, TestContext.Current.CancellationToken));

        Assert.Equal(WebAuthnClientErrorCode.NotAllowed, ex.Code);
    }

    [Fact]
    public async Task MakeCredential_WhenPinNeededAndNoPromptConfigured_ThrowsPinRequired()
    {
        _mockBackend.GetInfoAsync(Arg.Any<CancellationToken>())
            .Returns(MockCtap2Responses.CreateMockAuthenticatorInfo(
                clientPinSupported: true, uvSupported: false));

        var options = new PublicKeyCredentialCreationOptions
        {
            Challenge = RandomNumberGenerator.GetBytes(32),
            Rp = new PublicKeyCredentialRpEntity("example.com", "Example"),
            User = new PublicKeyCredentialUserEntity(RandomNumberGenerator.GetBytes(16), "user@example.com", "User"),
            PubKeyCredParams = [new CoseAlgorithm(-7)],
            UserVerification = UserVerificationPreference.Required
        };

        var ex = await Assert.ThrowsAsync<WebAuthnClientException>(() =>
            _client.MakeCredentialAsync(options, pinBytes: null, TestContext.Current.CancellationToken));

        Assert.Equal(WebAuthnClientErrorCode.PinRequired, ex.Code);
        Assert.Null(ex.RetriesRemaining);
        await _mockBackend.DidNotReceive().MakeCredentialAsync(
            Arg.Any<BackendMakeCredentialRequest>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MakeCredential_BackendDisposed_OnClientDisposeAsync()
    {
        // Arrange
        var mockBackend = Substitute.For<IWebAuthnBackend>();
        var client = new WebAuthnClient(
            mockBackend,
            _origin,
            new WebAuthnClientOptions { RpIdValidator = (_, rpId) => rpId == "example.com" });

        // Act
        await client.DisposeAsync();

        // Assert
        await mockBackend.Received(1).DisposeAsync();
    }

    /// <summary>
    /// Arranges an authenticator with a PIN set and hands out a fresh sentinel-filled buffer for
    /// every token acquisition, so the caller can check each one individually afterwards.
    /// </summary>
    /// <remarks>
    /// One buffer per acquisition matters: a shared buffer would let a single disposal mask every
    /// other token's missing one.
    /// </remarks>
    private List<byte[]> ArrangePinTokenAcquisition()
    {
        var issued = new List<byte[]>();

        _mockBackend.GetInfoAsync(Arg.Any<CancellationToken>())
            .Returns(MockCtap2Responses.CreateMockAuthenticatorInfo(clientPinSupported: true));

        _mockBackend.GetPinUvTokenAsync(Arg.Any<AuthenticatorInfo>(), PinUvAuthMethod.Pin,
            Arg.Any<PinUvAuthTokenPermissions>(),
            "example.com",
            Arg.Any<ReadOnlyMemory<byte>?>(),
            Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                var token = TokenBufferAssert.CreateSentinelToken();
                TokenBufferAssert.NotZeroed(token, "a token must be live when the client receives it");
                issued.Add(token);
                return new PinUvAuthTokenSession(new TestPinUvAuthProtocol(), token);
            });

        return issued;
    }

    /// <summary>
    /// A PIN is set and the authenticator lets makeCredential run unverified, so a discouraged
    /// ceremony sends its first attempt without a token.
    /// </summary>
    private void ArrangePinSetUvNotRequired() =>
        _mockBackend.GetInfoAsync(Arg.Any<CancellationToken>()).Returns(new AuthenticatorInfo
        {
            Versions = ["FIDO_2_1"],
            Options = new Dictionary<string, bool> { ["clientPin"] = true, ["makeCredUvNotRqd"] = true },
            PinUvAuthProtocols = [2]
        });

    /// <summary>
    /// Makes the silent pre-flight probe report no match, so the creation command carries an empty
    /// exclude list.
    /// </summary>
    private void ArrangePreflightMiss() =>
        _mockBackend.GetAssertionAsync(
            Arg.Any<BackendGetAssertionRequest>(),
            Arg.Any<CancellationToken>())
            .Throws(new CtapException(CtapStatus.NoCredentials));

    private static void AssertEveryIssuedTokenZeroed(IReadOnlyList<byte[]> issued, int expectedCount)
    {
        // Guards the zeroing assertions against passing for the wrong reason: a ceremony that
        // minted fewer tokens than expected never reached the paths under test, and a ceremony
        // that reused one buffer would let a single disposal cover for every missing one.
        Assert.Equal(expectedCount, issued.Count);
        Assert.Equal(expectedCount, issued.Cast<object>().Distinct(ReferenceEqualityComparer.Instance).Count());

        for (var i = 0; i < issued.Count; i++)
        {
            TokenBufferAssert.Zeroed(issued[i], $"token buffer {i} of the ceremony must be zeroed");
        }
    }

    /// <summary>
    /// Arranges token acquisition that hands every session the supplied protocol, so a test can
    /// inspect which authentication tags the ceremony produced.
    /// </summary>
    private void ArrangePinTokenAcquisition(TestPinUvAuthProtocol protocol)
    {
        _mockBackend.GetInfoAsync(Arg.Any<CancellationToken>())
            .Returns(MockCtap2Responses.CreateMockAuthenticatorInfo(
                clientPinSupported: true, extensions: MockCtap2Responses.AllKnownExtensions, largeBlobsSupported: true));

        _mockBackend.GetPinUvTokenAsync(Arg.Any<AuthenticatorInfo>(), PinUvAuthMethod.Pin,
            Arg.Any<PinUvAuthTokenPermissions>(),
            "example.com",
            Arg.Any<ReadOnlyMemory<byte>?>(),
            Arg.Any<CancellationToken>())
            .Returns(_ => new PinUvAuthTokenSession(protocol, TokenBufferAssert.CreateSentinelToken()));
    }

    /// <summary>
    /// Options that force token acquisition but carry no exclude list, so pre-flight - which mints
    /// an authentication tag of its own - does not run and the tag count stays attributable to the
    /// request builder alone.
    /// </summary>
    private static PublicKeyCredentialCreationOptions CreateUvRequiredOptions() => new()
    {
        Challenge = RandomNumberGenerator.GetBytes(32),
        Rp = new PublicKeyCredentialRpEntity("example.com", "Example"),
        User = new PublicKeyCredentialUserEntity(RandomNumberGenerator.GetBytes(16), "user@example.com", "User"),
        PubKeyCredParams = [new CoseAlgorithm(-7)],
        UserVerification = UserVerificationPreference.Required
    };

    private static PublicKeyCredentialCreationOptions CreateExcludeListOptions(
        UserVerificationPreference userVerification = UserVerificationPreference.Preferred) => new()
        {
            Challenge = RandomNumberGenerator.GetBytes(32),
            Rp = new PublicKeyCredentialRpEntity("example.com", "Example"),
            User = new PublicKeyCredentialUserEntity(RandomNumberGenerator.GetBytes(16), "user@example.com", "User"),
            PubKeyCredParams = [new CoseAlgorithm(-7)],
            ExcludeCredentials = [new PublicKeyCredentialDescriptor(RandomNumberGenerator.GetBytes(32))],
            UserVerification = userVerification
        };

    private static PublicKeyCredentialCreationOptions CreateExcludeListUvRequiredOptions() =>
        CreateExcludeListOptions(UserVerificationPreference.Required);
}