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
using Yubico.YubiKit.Ctap2;
using Yubico.YubiKit.Ctap2.Cose;
using Yubico.YubiKit.Ctap2.Credentials;
using Yubico.YubiKit.Ctap2.Pin;
using Yubico.YubiKit.WebAuthn.Client;
using Yubico.YubiKit.WebAuthn.Client.Registration;
using Yubico.YubiKit.WebAuthn.Preferences;
using Yubico.YubiKit.WebAuthn.UnitTests.TestSupport;

namespace Yubico.YubiKit.WebAuthn.UnitTests.Client;

/// <summary>
/// Covers how <see cref="WebAuthnBackend"/> handles the caller-owned <c>pinUvAuthParam</c>.
/// </summary>
/// <remarks>
/// <para>
/// The backend copies the caller's parameter into the CTAP options object and zeroes that copy
/// once the command returns. Both halves of that contract matter, and neither is observable
/// through <see cref="IWebAuthnBackend"/>, so these tests drive the concrete backend over a
/// substituted <see cref="ICtap2Session"/>.
/// </para>
/// <para>
/// The reuse scenario is not hypothetical: <c>CredentialFilter</c> derives one
/// <c>pinUvAuthParam</c>, hoists it above its chunk loop, and rebuilds a fresh request around the
/// very same buffer for every chunk. Were the backend to zero the caller's buffer, every chunk
/// after the first would authenticate with an all-zero parameter.
/// </para>
/// </remarks>
public class WebAuthnBackendTests
{
    private readonly ICtap2Session _session = Substitute.For<ICtap2Session>();

    private const int ClientPinResponseKeyAgreement = 0x01; // CTAP §6.5.5 authenticatorClientPIN response key 1
    private const int SharedSecretLengthV2 = 64;             // PIN/UV protocol 2: HMAC key (32) || AES key (32)

    /// <summary>
    ///     CTAP2.3 §6.5.5.4 getKeyAgreement and §6.5.7 protocol-2 encapsulation: checks key shape,
    ///     nonzero derived secret bytes, and the disposal access guard. The fake authenticator supplies
    ///     a real P-256 key, so ECDH runs. No retained view is inspected after disposal; these assertions
    ///     do not establish that the owner's shared-secret bytes were zeroed.
    /// </summary>
    [Fact]
    public async Task EncapsulateAsync_DerivesSharedSecretFromAuthenticatorKeyAgreement_AndZeroesOnDispose()
    {
        using var authenticatorKey = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var authenticatorPublic = authenticatorKey.ExportParameters(includePrivateParameters: false);
        var response = new System.Formats.Cbor.CborWriter(System.Formats.Cbor.CborConformanceMode.Ctap2Canonical);
        response.WriteStartMap(1);
        response.WriteInt32(ClientPinResponseKeyAgreement);
        response.WriteStartMap(5);
        response.WriteInt32(1); response.WriteInt32(2);     // kty: EC2
        response.WriteInt32(3); response.WriteInt32(-25);   // alg: ECDH-ES+HKDF-256
        response.WriteInt32(-1); response.WriteInt32(1);    // crv: P-256
        response.WriteInt32(-2); response.WriteByteString(authenticatorPublic.Q.X!);
        response.WriteInt32(-3); response.WriteByteString(authenticatorPublic.Q.Y!);
        response.WriteEndMap();
        response.WriteEndMap();
        _session.SendCborRequestAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>())
            .Returns(new ReadOnlyMemory<byte>(response.Encode()));

        await using var backend = new WebAuthnBackend(_session);
        _session.GetInfoAsync(Arg.Any<CancellationToken>()).Returns(
            new AuthenticatorInfo { PinUvAuthProtocols = [2] });
        await backend.GetInfoAsync(TestContext.Current.CancellationToken);
        using var secret = await backend.EncapsulateAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, secret.KeyAgreement[1]);                 // the platform key sent back is EC2
        Assert.Equal(SharedSecretLengthV2, secret.SharedSecret.Length);
        var retained = secret.SharedSecret;
        Assert.True(retained.Span.ContainsAnyExcept((byte)0));
        secret.Dispose();
        Assert.Throws<ObjectDisposedException>(() => secret.SharedSecret);
        Assert.False(retained.Span.ContainsAnyExcept((byte)0));
    }

    [Theory]
    [InlineData("A101A301020338182001", null)] // EC2 key without coordinates.
    [InlineData("A101A501020338182002215820" + GeneratorX + "225820" + GeneratorY, null)] // crv is P-384, not P-256.
    [InlineData("A101A501020338182001215820" + ZeroCoordinate + "225820" + ZeroCoordinate, typeof(CryptographicException))] // Off-curve point.
    [InlineData("A10101", typeof(InvalidOperationException))] // keyAgreement is an integer.
    public async Task EncapsulateAsync_MalformedAuthenticatorKey_ThrowsBadResponseException(string responseHex, Type? innerType)
    {
        _session.SendCborRequestAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>())
            .Returns(new ReadOnlyMemory<byte>(Convert.FromHexString(responseHex)));
        await using var backend = new WebAuthnBackend(_session);
        _session.GetInfoAsync(Arg.Any<CancellationToken>()).Returns(
            new AuthenticatorInfo { PinUvAuthProtocols = [2] });
        await backend.GetInfoAsync(TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<Core.BadResponseException>(
            () => backend.EncapsulateAsync(TestContext.Current.CancellationToken));

        if (innerType is null)
            Assert.Null(exception.InnerException);
        else
            Assert.IsType(innerType, exception.InnerException);
    }

    [Fact]
    public async Task GetPinUvTokenAsync_UvKeyAgreementCtapFailure_IsMappedApartFromTheTokenRequest()
    {
        var failure = new CtapException(CtapStatus.UvInvalid);
        _session.SendCborRequestAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Throws(failure);
        var info = new AuthenticatorInfo { PinUvAuthProtocols = [2] };
        _session.GetInfoAsync(Arg.Any<CancellationToken>()).Returns(info);
        await using var backend = new WebAuthnBackend(_session);
        await backend.GetInfoAsync(TestContext.Current.CancellationToken);

        var error = await Assert.ThrowsAsync<WebAuthnClientException>(() => backend.GetPinUvTokenAsync(
            info, PinUvAuthMethod.Uv, PinUvAuthTokenPermissions.GetAssertion, "example.com", pinBytes: null,
            TestContext.Current.CancellationToken));

        Assert.Same(failure, error.InnerException);
        await _session.Received(1).SendCborRequestAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>());
    }

    private const string ZeroCoordinate = "0000000000000000000000000000000000000000000000000000000000000000";
    private const string GeneratorX = "6B17D1F2E12C4247F8BCE6E563A440F277037D812DEB33A0F4A13945D898C296"; // P-256 G (SEC 2 §2.4.2)
    private const string GeneratorY = "4FE342E2FE1A7F9B8EE7EB4A7C0F9E162BCE33576B315ECECBB6406837BF51F5";

    /// <summary>The backend exposes its protocol-2 object without acquiring a token; this does not prove protocol-1 compatibility.</summary>
    [Theory]
    [InlineData(new[] { 1 }, 1)]
    [InlineData(new[] { 2 }, 2)]
    [InlineData(new[] { 1, 2 }, 2)]
    [InlineData(new[] { 3 }, 0)]
    public async Task Protocol_IsNegotiatedFromGetInfo(int[] advertised, int expected)
    {
        _session.GetInfoAsync(Arg.Any<CancellationToken>()).Returns(
            new AuthenticatorInfo { PinUvAuthProtocols = advertised });
        await using var backend = new WebAuthnBackend(_session);
        await backend.GetInfoAsync(TestContext.Current.CancellationToken);

        if (expected == 0)
            Assert.Equal(WebAuthnClientErrorCode.NotSupported, Assert.Throws<WebAuthnClientException>(() => backend.Protocol).Code);
        else
            Assert.Equal(expected, backend.Protocol.Version);
    }

    [Fact]
    public async Task GetInfoAsync_EachCall_QueriesTheAuthenticator()
    {
        var first = new AuthenticatorInfo { PinUvAuthProtocols = [2] };
        var second = new AuthenticatorInfo { PinUvAuthProtocols = [2], Options = new Dictionary<string, bool> { ["clientPin"] = true } };
        _session.GetInfoAsync(Arg.Any<CancellationToken>()).Returns(first, second);
        await using var backend = new WebAuthnBackend(_session);

        Assert.Same(first, await backend.GetInfoAsync(TestContext.Current.CancellationToken));
        Assert.Same(second, await backend.GetInfoAsync(TestContext.Current.CancellationToken));
        await _session.Received(2).GetInfoAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetInfoAsync_AdvertisedProtocolChanges_RenegotiatesProtocol()
    {
        _session.GetInfoAsync(Arg.Any<CancellationToken>()).Returns(
            new AuthenticatorInfo { PinUvAuthProtocols = [2] },
            new AuthenticatorInfo { PinUvAuthProtocols = [1] },
            new AuthenticatorInfo { PinUvAuthProtocols = [1] });
        await using var backend = new WebAuthnBackend(_session);

        await backend.GetInfoAsync(TestContext.Current.CancellationToken);
        var v2 = backend.Protocol;
        await backend.GetInfoAsync(TestContext.Current.CancellationToken);
        var v1 = backend.Protocol;
        await backend.GetInfoAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, v2.Version);
        Assert.Equal(1, v1.Version);
        Assert.Same(v1, backend.Protocol);
    }

    [Fact]
    public async Task Ceremonies_OptionsChangeBetweenCeremonies_SecondCeremonyUsesFreshGetInfo()
    {
        _session.GetInfoAsync(Arg.Any<CancellationToken>()).Returns(
            new AuthenticatorInfo { Versions = ["FIDO_2_1"], Options = new Dictionary<string, bool> { ["rk"] = true } },
            new AuthenticatorInfo { Versions = ["FIDO_2_1"], Options = new Dictionary<string, bool> { ["rk"] = false } });
        var sent = ArrangeSessionMakeCredential();
        await using var client = CreatePublicClient();

        await client.MakeCredentialAsync(CreateCreationOptions(), cancellationToken: TestContext.Current.CancellationToken);
        await client.MakeCredentialAsync(CreateCreationOptions(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal([true, null], sent.Select(options => options.ResidentKey));
    }

    [Fact]
    public async Task Ceremonies_GetInfoFailsAfterSuccess_CeremonyFailsWithoutUsingEarlierInfo()
    {
        _session.GetInfoAsync(Arg.Any<CancellationToken>()).Returns(
            _ => new AuthenticatorInfo { Versions = ["FIDO_2_1"] },
            _ => throw new CtapException(CtapStatus.Other));
        var sent = ArrangeSessionMakeCredential();
        await using var client = CreatePublicClient();
        await client.MakeCredentialAsync(CreateCreationOptions(), cancellationToken: TestContext.Current.CancellationToken);

        var ex = await Assert.ThrowsAsync<WebAuthnClientException>(() => client.MakeCredentialAsync(
            CreateCreationOptions(), cancellationToken: TestContext.Current.CancellationToken));

        Assert.IsType<CtapException>(ex.InnerException);
        Assert.Single(sent);
    }

    private List<MakeCredentialOptions> ArrangeSessionMakeCredential()
    {
        var sent = new List<MakeCredentialOptions>();
        _session.MakeCredentialAsync(
                Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<PublicKeyCredentialRpEntity>(),
                Arg.Any<PublicKeyCredentialUserEntity>(), Arg.Any<IReadOnlyList<PublicKeyCredentialParameters>>(),
                Arg.Do<MakeCredentialOptions>(options => sent.Add(options)), Arg.Any<CancellationToken>())
            .Returns(_ => MockCtap2Responses.CreateMockMakeCredentialResponse());
        return sent;
    }

    private WebAuthnClient CreatePublicClient()
    {
        Assert.True(WebAuthnOrigin.TryParse("https://example.com", out var origin));
        return new WebAuthnClient(_session, Assert.IsType<WebAuthnOrigin>(origin),
            new WebAuthnClientOptions { RpIdValidator = (_, rpId) => rpId == "example.com" });
    }

    private static PublicKeyCredentialCreationOptions CreateCreationOptions() => new()
    {
        Challenge = new byte[32],
        Rp = new PublicKeyCredentialRpEntity("example.com", "Example"),
        User = new PublicKeyCredentialUserEntity(new byte[16], "user@example.com", "User"),
        PubKeyCredParams = [CoseAlgorithm.Es256],
        ResidentKey = ResidentKeyPreference.Preferred
    };

    [Fact]
    public async Task GetAssertionAsync_DoesNotZeroTheCallersPinUvAuthParam()
    {
        var callerParam = TokenBufferAssert.CreateSentinelToken();
        _ = ArrangeGetAssertion();

        await using var backend = new WebAuthnBackend(_session);
        _ = await backend.GetAssertionAsync(
            CreateGetAssertionRequest(callerParam),
            TestContext.Current.CancellationToken);

        TokenBufferAssert.NotZeroed(
            callerParam,
            "the caller still owns this buffer and reuses it for the next exclude-list chunk");
    }

    [Fact]
    public async Task GetAssertionAsync_SecondCallReusingTheSameParam_StillSendsLiveBytes()
    {
        var callerParam = TokenBufferAssert.CreateSentinelToken();
        var sent = ArrangeGetAssertion();

        await using var backend = new WebAuthnBackend(_session);
        _ = await backend.GetAssertionAsync(
            CreateGetAssertionRequest(callerParam),
            TestContext.Current.CancellationToken);
        _ = await backend.GetAssertionAsync(
            CreateGetAssertionRequest(callerParam),
            TestContext.Current.CancellationToken);

        Assert.Equal(2, sent.ParamPerCall.Count);
        TokenBufferAssert.NotZeroed(
            sent.ParamPerCall[1],
            "the second chunk must authenticate with the real parameter, not an all-zero one");
        Assert.Equal(sent.ParamPerCall[0], sent.ParamPerCall[1]);
    }

    [Fact]
    public async Task GetAssertionAsync_ZeroesItsOwnCopyOfThePinUvAuthParam()
    {
        var callerParam = TokenBufferAssert.CreateSentinelToken();
        var sent = ArrangeGetAssertion();

        await using var backend = new WebAuthnBackend(_session);
        _ = await backend.GetAssertionAsync(
            CreateGetAssertionRequest(callerParam),
            TestContext.Current.CancellationToken);

        var options = Assert.Single(sent.OptionsPerCall);
        Assert.NotNull(options.PinUvAuthParam);
        TokenBufferAssert.Zeroed(
            options.PinUvAuthParam.Value.ToArray(),
            "the backend owns the copy it put in the CTAP options and must clear it");
    }

    [Fact]
    public async Task MakeCredentialAsync_DoesNotZeroTheCallersPinUvAuthParam()
    {
        var callerParam = TokenBufferAssert.CreateSentinelToken();
        _ = ArrangeMakeCredential();

        await using var backend = new WebAuthnBackend(_session);
        _ = await backend.MakeCredentialAsync(
            CreateMakeCredentialRequest(callerParam),
            TestContext.Current.CancellationToken);

        TokenBufferAssert.NotZeroed(
            callerParam,
            "the caller still owns this buffer and may reuse it for a follow-up command");
    }

    [Fact]
    public async Task MakeCredentialAsync_SecondCallReusingTheSameParam_StillSendsLiveBytes()
    {
        var callerParam = TokenBufferAssert.CreateSentinelToken();
        var sent = ArrangeMakeCredential();

        await using var backend = new WebAuthnBackend(_session);
        _ = await backend.MakeCredentialAsync(
            CreateMakeCredentialRequest(callerParam),
            TestContext.Current.CancellationToken);
        _ = await backend.MakeCredentialAsync(
            CreateMakeCredentialRequest(callerParam),
            TestContext.Current.CancellationToken);

        Assert.Equal(2, sent.ParamPerCall.Count);
        TokenBufferAssert.NotZeroed(
            sent.ParamPerCall[1],
            "the second command must authenticate with the real parameter, not an all-zero one");
        Assert.Equal(sent.ParamPerCall[0], sent.ParamPerCall[1]);
    }

    [Fact]
    public async Task MakeCredentialAsync_ZeroesItsOwnCopyOfThePinUvAuthParam()
    {
        var callerParam = TokenBufferAssert.CreateSentinelToken();
        var sent = ArrangeMakeCredential();

        await using var backend = new WebAuthnBackend(_session);
        _ = await backend.MakeCredentialAsync(
            CreateMakeCredentialRequest(callerParam),
            TestContext.Current.CancellationToken);

        var options = Assert.Single(sent.OptionsPerCall);
        Assert.NotNull(options.PinUvAuthParam);
        TokenBufferAssert.Zeroed(
            options.PinUvAuthParam.Value.ToArray(),
            "the backend owns the copy it put in the CTAP options and must clear it");
    }

    /// <summary>
    /// What the substituted session saw: the options object the backend built, plus a snapshot of
    /// the <c>pinUvAuthParam</c> bytes taken while the command was still in flight.
    /// </summary>
    /// <remarks>
    /// The snapshot has to be taken inside the call. The backend clears its copy in a
    /// <c>finally</c>, so reading the options object afterwards only ever shows zeroes - which is
    /// exactly what <c>OptionsPerCall</c> is for.
    /// </remarks>
    private sealed record SentCalls<TOptions>(List<byte[]> ParamPerCall, List<TOptions> OptionsPerCall);

    private SentCalls<GetAssertionOptions> ArrangeGetAssertion()
    {
        var sent = new SentCalls<GetAssertionOptions>([], []);

        _session.GetAssertionAsync(
            Arg.Any<string>(),
            Arg.Any<ReadOnlyMemory<byte>>(),
            Arg.Any<GetAssertionOptions>(),
            Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var options = call.Arg<GetAssertionOptions>();
                sent.OptionsPerCall.Add(options);
                sent.ParamPerCall.Add(SnapshotParam(options.PinUvAuthParam));
                return MockCtap2Responses.CreateMockGetAssertionResponse();
            });

        return sent;
    }

    private SentCalls<MakeCredentialOptions> ArrangeMakeCredential()
    {
        var sent = new SentCalls<MakeCredentialOptions>([], []);

        _session.MakeCredentialAsync(
            Arg.Any<ReadOnlyMemory<byte>>(),
            Arg.Any<PublicKeyCredentialRpEntity>(),
            Arg.Any<PublicKeyCredentialUserEntity>(),
            Arg.Any<IReadOnlyList<PublicKeyCredentialParameters>>(),
            Arg.Any<MakeCredentialOptions>(),
            Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var options = call.Arg<MakeCredentialOptions>();
                sent.OptionsPerCall.Add(options);
                sent.ParamPerCall.Add(SnapshotParam(options.PinUvAuthParam));
                return MockCtap2Responses.CreateMockMakeCredentialResponse();
            });

        return sent;
    }

    private static byte[] SnapshotParam(ReadOnlyMemory<byte>? pinUvAuthParam)
    {
        Assert.NotNull(pinUvAuthParam);
        return pinUvAuthParam.Value.ToArray();
    }

    private static BackendGetAssertionRequest CreateGetAssertionRequest(byte[] pinUvAuthParam) => new()
    {
        ClientDataHash = new byte[32],
        RpId = "example.com",
        AllowList = [new PublicKeyCredentialDescriptor(RandomNumberGenerator.GetBytes(32))],
        Options = new Dictionary<string, bool> { ["up"] = false },
        PinUvAuthParam = pinUvAuthParam,
        PinUvAuthProtocol = 2
    };

    private static BackendMakeCredentialRequest CreateMakeCredentialRequest(byte[] pinUvAuthParam) => new()
    {
        ClientDataHash = new byte[32],
        Rp = new PublicKeyCredentialRpEntity("example.com", "Example"),
        User = new PublicKeyCredentialUserEntity(RandomNumberGenerator.GetBytes(16), "user@example.com", "User"),
        PubKeyCredParams = [PublicKeyCredentialParameters.CreateES256()],
        PinUvAuthParam = pinUvAuthParam,
        PinUvAuthProtocol = 2
    };
}