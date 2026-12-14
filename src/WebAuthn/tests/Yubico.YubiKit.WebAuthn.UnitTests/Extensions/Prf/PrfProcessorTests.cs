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
using System.Formats.Cbor;
using Yubico.YubiKit.Ctap2;
using Yubico.YubiKit.Ctap2.Credentials;
using Yubico.YubiKit.Ctap2.Pin;
using Yubico.YubiKit.WebAuthn.Client;
using Yubico.YubiKit.WebAuthn.Client.Authentication;
using Yubico.YubiKit.WebAuthn.Extensions;
using Yubico.YubiKit.WebAuthn.Extensions.Inputs;
using Yubico.YubiKit.WebAuthn.Extensions.Processing;
using Yubico.YubiKit.WebAuthn.Preferences;
using Yubico.YubiKit.WebAuthn.UnitTests.TestSupport;

namespace Yubico.YubiKit.WebAuthn.UnitTests.Extensions.Prf;

/// <summary>
///     PRF through the extension sessions: WebAuthn L3 REC 2026-08-25 §10.1.4 translation over CTAP
///     hmac-secret (2.1 §12.5; 2.2–2.3 §12.7). The shared secret is the L3 §16.17.1.2 vector so the wire
///     bytes are checkable. These processor tests do not establish verified-PRF enforcement, which
///     remains missing from the current client.
/// </summary>
public class PrfProcessorTests
{
    private const int KeyAgreementKey = 1;   // CTAP §12.7 hmac-secret input map
    private const int SaltEncKey = 2;
    private const int SaltAuthKey = 3;
    private const int PinUvAuthProtocolKey = 4;

    private static readonly byte[] PrfEvalFirst = Convert.FromHexString("576562417574686e20505246207465737420766563746f727302");
    private static readonly byte[] PrfEvalSecond = Convert.FromHexString("576562417574686e20505246207465737420766563746f727303");
    private static readonly byte[] Salt1 = Convert.FromHexString("527413ebb48293772df30f031c5ac4650c7de14bf9498671ae163447b6a772b3");
    private static readonly byte[] Salt2 = Convert.FromHexString("d68ac03329a10ee5e0ec834492bb9a96a0e547baf563bf78ccbe8789b22e776b");
    private static readonly byte[] Output1 = Convert.FromHexString("3c33e07d202c3b029cc21f1722767021bf27d595933b3d2b6a1b9d5dddc77fae");
    private static readonly byte[] Output2 = Convert.FromHexString("a62a8773b19cda90d7ed4ef72a80a804320dbd3997e2f663805ad1fd3293d50b");
    private static readonly byte[] SharedSecretV2 = Convert.FromHexString(
        "0c63083de8170101d38bcf8bd72309568ddb4550867e23404b35d85712f7c20d8bc911ee23c06034cbc14290b9669bec07739053c5a416e313ef905c79955876");
    private static readonly byte[] OutputEncV2Two = Convert.FromHexString(
        "90ee52f739043bc17b3488a74306d7801debb5b61f18662c648a25b5b5678ede482cdaff99a537a44f064fcb10ce6e04dfd27619dc96a0daff8507e499296b1eecf0981f7c8518b277a7a3018f5ec6fb");

    private readonly PinUvAuthProtocolV2 _protocol = new();
    private readonly IWebAuthnBackend _backend = Substitute.For<IWebAuthnBackend>();
    private readonly Dictionary<int, object?> _platformKey = new() { [1] = 2, [3] = -25, [-1] = 1, [-2] = new byte[32], [-3] = new byte[32] };

    private ExtensionContext Context(params string[] extensions)
    {
        _backend.EncapsulateAsync(Arg.Any<CancellationToken>())
            .Returns(_ => new PinUvSharedSecret(_platformKey, (byte[])SharedSecretV2.Clone()));
        return new ExtensionContext(
            MockCtap2Responses.CreateMockAuthenticatorInfo(extensions: extensions), _protocol, _backend);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AssertionRequestsVerifiedPrfOnlyForApplicableSelectedCredential(bool applicable, bool verified)
    {
        _ = Context("hmac-secret");
        _backend.Protocol.Returns(_protocol);
        _backend.GetInfoAsync(Arg.Any<CancellationToken>()).Returns(
            MockCtap2Responses.CreateMockAuthenticatorInfo(uvSupported: applicable, extensions: ["hmac-secret"]));
        var a = new PublicKeyCredentialDescriptor(new byte[] { 1 });
        var b = new PublicKeyCredentialDescriptor(new byte[] { 2 });
        var chosen = applicable ? a : b;
        var outputs = new CborWriter();
        outputs.WriteStartMap(1);
        outputs.WriteTextString("hmac-secret");
        outputs.WriteByteString(OutputEncV2Two);
        outputs.WriteEndMap();

        int probes = 0, assertions = 0;
        _backend.GetAssertionAsync(Arg.Any<BackendGetAssertionRequest>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var request = call.Arg<BackendGetAssertionRequest>();
            var allowList = Assert.IsAssignableFrom<IReadOnlyList<PublicKeyCredentialDescriptor>>(request.AllowList);
            if (request.Options?.GetValueOrDefault("up", true) == false)
            {
                probes++;
                Assert.Null(request.Extensions);
                Assert.Null(request.PinUvAuthParam);
                if (!allowList.Any(d => d.Id.Span.SequenceEqual(chosen.Id.Span)))
                    throw new Ctap2.CtapException(Ctap2.CtapStatus.NoCredentials);
                return MockCtap2Responses.CreateMockGetAssertionResponse(chosen.Id.ToArray(), userVerified: false);
            }

            assertions++;
            Assert.Equal(chosen.Id.ToArray(), Assert.Single(allowList).Id.ToArray());
            Assert.Equal(applicable, request.Options?.GetValueOrDefault("uv") == true);
            Assert.Equal(applicable, request.Extensions.HasValue);
            if (applicable)
                Assert.NotEmpty(ReadHmacSecretInput(request.Extensions.GetValueOrDefault()));
            return MockCtap2Responses.CreateMockGetAssertionResponse(chosen.Id.ToArray(),
                authDataExtensionsCbor: outputs.Encode(), userVerified: verified);
        });

        Assert.True(WebAuthnOrigin.TryParse("https://example.com", out var origin));
        await using var client = new WebAuthnClient(_backend, origin, new() { RpIdValidator = (_, rpId) => rpId == "example.com" });
        var requestOptions = new PublicKeyCredentialRequestOptions
        {
            RpId = "example.com",
            Challenge = new byte[32],
            AllowCredentials = [a, b],
            UserVerification = UserVerificationPreference.Discouraged,
            Extensions = new AuthenticationExtensionInputs(Prf: new PrfInput
            {
                EvalByCredential = new Dictionary<string, PrfInputValues>
                { ["AQ"] = new() { First = PrfEvalFirst, Second = PrfEvalSecond } }
            })
        };
        var ct = TestContext.Current.CancellationToken;
        if (applicable && !verified)
        {
            var error = await Assert.ThrowsAsync<WebAuthnClientException>(() => client.GetAssertionAsync(requestOptions, cancellationToken: ct));
            Assert.Equal(WebAuthnClientErrorCode.InvalidState, error.Code);
            Assert.Equal(1, assertions);
            Assert.Equal(1, probes);
            await _backend.Received(1).EncapsulateAsync(Arg.Any<CancellationToken>());
            return;
        }
        var match = Assert.Single(await client.GetAssertionAsync(requestOptions, cancellationToken: ct));
        var response = await match.SelectAsync(ct);
        Assert.Equal(chosen.Id.ToArray(), response.CredentialId.ToArray());
        Assert.Equal(verified, response.AuthenticatorData.UserVerified);
        var result = response.ClientExtensionResults?.Prf?.Results;
        if (verified)
        {
            Assert.NotNull(result);
            Assert.Equal(Output1, result.First.ToArray());
            Assert.Equal(Output2, result.Second?.ToArray());
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(result.First.Span);
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(result.Second.GetValueOrDefault().Span);
        }
        else
            Assert.Null(result);
        Assert.Equal(1, assertions);
        Assert.Equal(applicable ? 1 : 2, probes);
        await _backend.Received(applicable ? 1 : 0).EncapsulateAsync(Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task Assertion_ReprobesHiddenCredentialOnlyWhenAllCandidatesEvaluatePrf(bool fallback, bool cancelAfterMiss)
    {
        _ = Context("hmac-secret");
        _backend.Protocol.Returns(_protocol);
        _backend.GetInfoAsync(Arg.Any<CancellationToken>()).Returns(
            MockCtap2Responses.CreateMockAuthenticatorInfo(clientPinSupported: true, extensions: ["hmac-secret"]));
        _backend.GetPinUvTokenAsync(Arg.Any<AuthenticatorInfo>(), PinUvAuthMethod.Pin, PinUvAuthTokenPermissions.GetAssertion, "example.com",
                Arg.Any<ReadOnlyMemory<byte>?>(), Arg.Any<CancellationToken>())
            .Returns(_ => new PinUvAuthTokenSession(_protocol, new byte[32]));
        var a = new PublicKeyCredentialDescriptor(new byte[] { 1 });
        var b = new PublicKeyCredentialDescriptor(new byte[] { 2 });
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        int silent = 0, verifiedSilent = 0, final = 0;
        _backend.GetAssertionAsync(Arg.Any<BackendGetAssertionRequest>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var request = call.Arg<BackendGetAssertionRequest>();
            var sent = Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<PublicKeyCredentialDescriptor>>(request.AllowList));
            if (request.Options?.GetValueOrDefault("up", true) == false)
            {
                Assert.Null(request.Extensions);
                if (!request.PinUvAuthParam.HasValue)
                {
                    if (++silent == 2 && cancelAfterMiss)
                        caller.Cancel(); // Last reply is still NoCredentials; no PIN attempt may follow cancellation.
                    throw new Ctap2.CtapException(Ctap2.CtapStatus.NoCredentials);
                }
                verifiedSilent++;
                Assert.Equal(a.Id.ToArray(), sent.Id.ToArray());
                return MockCtap2Responses.CreateMockGetAssertionResponse(a.Id.ToArray());
            }
            final++;
            if (!fallback)
            {
                Assert.Equal(new byte[] { 0 }, sent.Id.ToArray());
                Assert.Null(request.Extensions);
                Assert.Null(request.PinUvAuthParam);
                throw new Ctap2.CtapException(Ctap2.CtapStatus.NoCredentials);
            }
            Assert.Equal(a.Id.ToArray(), sent.Id.ToArray());
            Assert.NotNull(request.PinUvAuthParam);
            Assert.NotEmpty(ReadHmacSecretInput(Assert.IsType<ReadOnlyMemory<byte>>(request.Extensions)));
            return MockCtap2Responses.CreateMockGetAssertionResponse(a.Id.ToArray());
        });

        Assert.True(WebAuthnOrigin.TryParse("https://example.com", out var origin));
        await using var client = new WebAuthnClient(_backend, origin, new() { RpIdValidator = (_, rpId) => rpId == "example.com" });
        var options = new PublicKeyCredentialRequestOptions
        {
            RpId = "example.com",
            Challenge = new byte[32],
            AllowCredentials = [a, b],
            UserVerification = UserVerificationPreference.Discouraged,
            Extensions = new AuthenticationExtensionInputs(Prf: new PrfInput
            {
                First = fallback ? PrfEvalFirst.AsMemory() : (ReadOnlyMemory<byte>?)null,
                EvalByCredential = new Dictionary<string, PrfInputValues> { ["AQ"] = new() { First = PrfEvalFirst } }
            })
        };
        bool reprobed = fallback && !cancelAfterMiss;
        if (cancelAfterMiss)
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetAssertionAsync(options, "123456"u8.ToArray(), caller.Token));
        else
        {
            var matches = await client.GetAssertionAsync(options, "123456"u8.ToArray(), caller.Token);
            if (fallback)
                Assert.Equal(a.Id.ToArray(), (await Assert.Single(matches).SelectAsync(caller.Token)).CredentialId.ToArray());
            else
                Assert.Empty(matches);
        }
        Assert.Equal(2, silent);
        Assert.Equal(reprobed ? 1 : 0, verifiedSilent);
        Assert.Equal(cancelAfterMiss ? 0 : 1, final);
        await _backend.Received(reprobed ? 1 : 0).GetPinUvTokenAsync(Arg.Any<AuthenticatorInfo>(), PinUvAuthMethod.Pin, PinUvAuthTokenPermissions.GetAssertion,
            "example.com", Arg.Any<ReadOnlyMemory<byte>?>(), Arg.Any<CancellationToken>());
        await _backend.Received(reprobed ? 1 : 0).EncapsulateAsync(Arg.Any<CancellationToken>());
    }

    private static Dictionary<int, object?> ReadHmacSecretInput(ReadOnlyMemory<byte> extensionsCbor)
    {
        var reader = new CborReader(extensionsCbor, CborConformanceMode.Ctap2Canonical);
        Assert.Equal(1, reader.ReadStartMap());
        Assert.Equal("hmac-secret", reader.ReadTextString());
        var count = reader.ReadStartMap();
        var map = new Dictionary<int, object?>();
        for (var i = 0; i < count; i++)
        {
            var key = reader.ReadInt32();
            map[key] = reader.PeekState() switch
            {
                CborReaderState.ByteString => reader.ReadByteString(),
                CborReaderState.UnsignedInteger or CborReaderState.NegativeInteger => reader.ReadInt32(),
                CborReaderState.StartMap => ReadCoseKey(reader),
                _ => throw new InvalidOperationException(reader.PeekState().ToString())
            };
        }
        return map;
    }

    [Theory]
    [InlineData("common", false, false)]
    [InlineData("identical override", false, false)]
    [InlineData("override", false, false)]
    [InlineData("only A", true, false)]
    [InlineData("only A", false, true)]
    [InlineData("silent B", true, false)]
    public async Task TokenlessUv_PrfsAreBoundToActualSelection(string inputs, bool chooseB, bool cancelAfterSelection)
    {
        _ = Context("hmac-secret");
        _backend.Protocol.Returns(_protocol);
        _backend.GetInfoAsync(Arg.Any<CancellationToken>()).Returns(
            MockCtap2Responses.CreateMockAuthenticatorInfo(uvSupported: true, extensions: ["hmac-secret", "credBlob"], maxCredentialCountInList: 2));
        var a = new PublicKeyCredentialDescriptor(new byte[] { 1 });
        var b = new PublicKeyCredentialDescriptor(new byte[] { 2 });
        var chosen = chooseB ? b : a;
        bool common = inputs is "common" or "identical override";
        bool silentHit = inputs == "silent B";
        byte[]? credBlobOutput = chooseB ? Convert.FromHexString("A16863726564426C6F62412A") : null; // {"credBlob": h'2A'}
        var firstResponse = MockCtap2Responses.CreateMockGetAssertionResponse(chosen.Id.ToArray(), signature: [1],
            largeBlobKey: [9], authDataExtensionsCbor: credBlobOutput);
        var secondResponse = MockCtap2Responses.CreateMockGetAssertionResponse(chosen.Id.ToArray(), omitCredential: true, signature: [2]);
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        int silent = 0;
        var real = new List<BackendGetAssertionRequest>();
        _backend.GetAssertionAsync(Arg.Any<BackendGetAssertionRequest>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var request = call.Arg<BackendGetAssertionRequest>();
            if (request.Options?.GetValueOrDefault("up", true) == false)
            {
                silent++;
                Assert.Null(request.Extensions);
                if (silentHit)
                    return MockCtap2Responses.CreateMockGetAssertionResponse(b.Id.ToArray(), userVerified: false, userPresent: false);
                throw new Ctap2.CtapException(Ctap2.CtapStatus.NoCredentials);
            }

            real.Add(request);
            bool first = real.Count == 1;
            Assert.True(request.Options?.GetValueOrDefault("uv"));
            Assert.NotEqual(false, request.Options?.GetValueOrDefault("up", true));
            Assert.Null(request.PinUvAuthParam);
            Assert.Null(request.PinUvAuthProtocol);
            Assert.Equal(silentHit ? [b] : first ? [a, b] : new[] { a }, request.AllowList);
            if (!first || common)
            {
                var encoded = ReadHmacSecretInput(Assert.IsType<ReadOnlyMemory<byte>>(request.Extensions));
                Assert.Equal(Salt1, _protocol.Decrypt(SharedSecretV2, Assert.IsType<byte[]>(encoded[SaltEncKey])));
            }
            else if (chooseB)
                Assert.Equal(Convert.FromHexString("A16863726564426C6F62F5"), request.Extensions?.ToArray());
            else
                Assert.Null(request.Extensions);

            if (first && cancelAfterSelection)
                caller.Cancel();
            return first ? firstResponse : secondResponse;
        });

        Assert.True(WebAuthnOrigin.TryParse("https://example.com", out var origin));
        await using var client = new WebAuthnClient(_backend, origin, new() { RpIdValidator = (_, rpId) => rpId == "example.com" });
        var options = new PublicKeyCredentialRequestOptions
        {
            RpId = "example.com",
            Challenge = new byte[32],
            AllowCredentials = [a, b],
            UserVerification = UserVerificationPreference.Required,
            Extensions = new AuthenticationExtensionInputs(GetCredBlob: chooseB, Prf: new PrfInput
            {
                First = inputs switch
                {
                    "override" => PrfEvalSecond,
                    "only A" or "silent B" => (ReadOnlyMemory<byte>?)null,
                    _ => PrfEvalFirst
                },
                EvalByCredential = inputs == "common" ? null : new Dictionary<string, PrfInputValues> { ["AQ"] = new() { First = PrfEvalFirst } }
            })
        };

        bool needsSecond = !common && !chooseB && !cancelAfterSelection;
        if (cancelAfterSelection)
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetAssertionAsync(options, cancellationToken: caller.Token));
        else
        {
            var matches = await client.GetAssertionAsync(options, cancellationToken: caller.Token);
            var response = await Assert.Single(matches).SelectAsync(caller.Token);
            Assert.Equal(chosen.Id.ToArray(), response.CredentialId.ToArray());
            Assert.Equal(new byte[] { needsSecond ? (byte)2 : (byte)1 }, response.Signature.ToArray());
            if (chooseB)
                Assert.Equal(new byte[] { 0x2a }, response.ClientExtensionResults?.CredBlob?.Blob.ToArray());
            Assert.All(real, request => Assert.Equal(response.ClientData.Hash.ToArray(), request.ClientDataHash.ToArray()));
            Assert.Contains(response.ClientData.Hash.ToArray(), value => value != 0);
        }
        Assert.Equal(1, silent);
        Assert.Equal(needsSecond ? 2 : 1, real.Count);
        Assert.Equal(needsSecond || cancelAfterSelection, firstResponse.AuthenticatorDataRaw.Span.IndexOfAnyExcept((byte)0) < 0);
        Assert.Equal(new byte[1], firstResponse.LargeBlobKey?.ToArray());
        Assert.Equal(new byte[] { needsSecond || cancelAfterSelection ? (byte)0 : (byte)1 }, firstResponse.Signature.ToArray());
        Assert.Equal(new byte[] { 1 }, a.Id.ToArray());
        Assert.Equal(new byte[] { 2 }, b.Id.ToArray());
        await _backend.Received(common || needsSecond ? 1 : 0).EncapsulateAsync(Arg.Any<CancellationToken>());
    }

    private static Dictionary<int, object?> ReadCoseKey(CborReader reader)
    {
        var count = reader.ReadStartMap();
        var key = new Dictionary<int, object?>();
        for (var i = 0; i < count; i++)
        {
            var k = reader.ReadInt32();
            key[k] = reader.PeekState() == CborReaderState.ByteString ? reader.ReadByteString() : reader.ReadInt32();
        }
        reader.ReadEndMap();
        return key;
    }

    /// <summary>L3 §10.1.4 registration: "Set hmac-secret to true in the authenticator extensions input." No key agreement needed.</summary>
    [Fact]
    public async Task Registration_RequestsHmacSecretTrue_WithoutKeyAgreement()
    {
        var context = Context("hmac-secret");
        var session = RegistrationExtensionSession.Create(
            new RegistrationExtensionInputs(Prf: new PrfInput()), ExtensionSessionTests.CreateMockOptions(), requireResidentKey: false, context);

        await session.PrepareAsync(TestContext.Current.CancellationToken);
        var cbor = session.PrepareInputs(token: null);

        var reader = new CborReader(cbor!.Value, CborConformanceMode.Ctap2Canonical);
        Assert.Equal(1, reader.ReadStartMap());
        Assert.Equal("hmac-secret", reader.ReadTextString());
        Assert.True(reader.ReadBoolean());
        await _backend.DidNotReceive().EncapsulateAsync(Arg.Any<CancellationToken>());
    }

    /// <summary>Registration output: hmac-secret boolean → enabled (L3 §10.1.4).</summary>
    [Fact]
    public async Task Registration_HmacSecretTrueOutput_ReportsEnabled()
    {
        var context = Context("hmac-secret");
        var session = RegistrationExtensionSession.Create(
            new RegistrationExtensionInputs(Prf: new PrfInput()), ExtensionSessionTests.CreateMockOptions(), requireResidentKey: false, context);
        var outputs = new CborWriter(CborConformanceMode.Ctap2Canonical);
        outputs.WriteStartMap(1);
        outputs.WriteTextString("hmac-secret");
        outputs.WriteBoolean(true);
        outputs.WriteEndMap();
        var authData = WebAuthnAuthenticatorData.Decode(MockCtap2Responses.BuildAuthData(outputs.Encode()));

        var result = await session.PrepareOutputsAsync(
            MockCtap2Responses.CreateMockMakeCredentialResponse(), authData, token: null, TestContext.Current.CancellationToken);

        Assert.True(result?.Prf?.Enabled);
    }

    /// <summary>
    ///     L3 §10.1.4 authentication: salts from eval, one key agreement, CTAP §12.7 map {1: keyAgreement, 2: saltEnc,
    ///     3: saltAuth, 4: protocol}; saltEnc decrypts to salt1 || salt2 and saltAuth authenticates saltEnc.
    /// </summary>
    [Fact]
    public async Task Authentication_SendsEncryptedAndAuthenticatedSalts()
    {
        var context = Context("hmac-secret");
        var session = AuthenticationExtensionSession.Create(
            new AuthenticationExtensionInputs(Prf: new PrfInput { First = PrfEvalFirst, Second = PrfEvalSecond }),
            allowCredentials: null, context);

        await session.PrepareAsync(TestContext.Current.CancellationToken);
        var cbor = session.PrepareInputs(selected: null, token: null);

        await _backend.Received(1).EncapsulateAsync(Arg.Any<CancellationToken>());
        var input = ReadHmacSecretInput(cbor!.Value);
        Assert.Equal(2, ((Dictionary<int, object?>)input[KeyAgreementKey]!)[1]);
        var saltEnc = (byte[])input[SaltEncKey]!;
        Assert.Equal([.. Salt1, .. Salt2], _protocol.Decrypt(SharedSecretV2, saltEnc));
        Assert.Equal(_protocol.Authenticate(SharedSecretV2, saltEnc), (byte[])input[SaltAuthKey]!);
        Assert.Equal(2, input[PinUvAuthProtocolKey]);
    }

    /// <summary>The assertion's hmac-secret output is decrypted with the same shared secret and split into results.</summary>
    [Fact]
    public async Task Authentication_DecryptsResultsWithTheSessionSharedSecret()
    {
        var context = Context("hmac-secret");
        var session = AuthenticationExtensionSession.Create(
            new AuthenticationExtensionInputs(Prf: new PrfInput { First = PrfEvalFirst, Second = PrfEvalSecond }),
            allowCredentials: null, context);
        await session.PrepareAsync(TestContext.Current.CancellationToken);
        _ = session.PrepareInputs(selected: null, token: null);
        var outputs = new CborWriter(CborConformanceMode.Ctap2Canonical);
        outputs.WriteStartMap(1);
        outputs.WriteTextString("hmac-secret");
        outputs.WriteByteString(OutputEncV2Two);
        outputs.WriteEndMap();
        var authData = WebAuthnAuthenticatorData.Decode(MockCtap2Responses.BuildAuthData(outputs.Encode()));

        var result = await session.PrepareOutputsAsync(
            MockCtap2Responses.CreateMockGetAssertionResponse(), authData, token: null, TestContext.Current.CancellationToken);

        Assert.Equal(Output1, result?.Prf?.Results.First.ToArray());
        Assert.Equal(Output2, result?.Prf?.Results.Second?.ToArray());
    }

    /// <summary>evalByCredential keyed on the selected credential wins over eval (L3 §10.1.4 "let ev be the value of that entry").</summary>
    [Fact]
    public async Task Authentication_EvalByCredential_UsesTheSelectedCredentialsInputs()
    {
        var context = Context("hmac-secret");
        var selected = new PublicKeyCredentialDescriptor(new byte[] { 0x01, 0x02 });
        var other = new PublicKeyCredentialDescriptor(new byte[] { 0x03 });
        var input = new PrfInput
        {
            First = "fallback"u8.ToArray(),
            EvalByCredential = new Dictionary<string, PrfInputValues>
            {
                ["AQI"] = new() { First = PrfEvalFirst },      // base64url(0x0102)
                ["Aw"] = new() { First = "other"u8.ToArray() } // base64url(0x03)
            }
        };
        var session = AuthenticationExtensionSession.Create(
            new AuthenticationExtensionInputs(Prf: input), [other, selected], context);

        await session.PrepareAsync(TestContext.Current.CancellationToken, selected);
        var cbor = session.PrepareInputs(selected, token: null);

        var saltEnc = (byte[])ReadHmacSecretInput(cbor!.Value)[SaltEncKey]!;
        Assert.Equal(Salt1, _protocol.Decrypt(SharedSecretV2, saltEnc));
    }

    /// <summary>No evaluation requested at authentication: nothing to send, no key agreement.</summary>
    [Fact]
    public async Task Authentication_NoEval_SendsNothing()
    {
        var context = Context("hmac-secret");
        var session = AuthenticationExtensionSession.Create(
            new AuthenticationExtensionInputs(Prf: new PrfInput()), allowCredentials: null, context);

        await session.PrepareAsync(TestContext.Current.CancellationToken);

        Assert.Null(session.PrepareInputs(selected: null, token: null));
        await _backend.DidNotReceive().EncapsulateAsync(Arg.Any<CancellationToken>());
    }

    /// <summary>This undecryptable output is omitted under the SDK's current policy, not a §9.4 malformed-output mandate.</summary>
    [Fact]
    public async Task Authentication_UndecryptableOutput_OmitsPrfResult()
    {
        var context = Context("hmac-secret");
        var session = AuthenticationExtensionSession.Create(
            new AuthenticationExtensionInputs(Prf: new PrfInput { First = PrfEvalFirst }), allowCredentials: null, context);
        await session.PrepareAsync(TestContext.Current.CancellationToken);
        _ = session.PrepareInputs(selected: null, token: null);
        var outputs = new CborWriter(CborConformanceMode.Ctap2Canonical);
        outputs.WriteStartMap(1);
        outputs.WriteTextString("hmac-secret");
        outputs.WriteByteString(new byte[7]); // not even a whole AES block
        outputs.WriteEndMap();
        var authData = WebAuthnAuthenticatorData.Decode(MockCtap2Responses.BuildAuthData(outputs.Encode()));

        var result = await session.PrepareOutputsAsync(
            MockCtap2Responses.CreateMockGetAssertionResponse(), authData, token: null, TestContext.Current.CancellationToken);

        Assert.NotNull(result);
        Assert.Null(result.Prf);
    }

    // ---- L3 §10.1.4 validation of evalByCredential ----

    /// <summary>L3 §10.1.4 registration: "If evalByCredential is present, return a DOMException whose name is NotSupportedError".</summary>
    [Fact]
    [Trait("Audit", "YESDK-1634")]
    public void Registration_EvalByCredential_IsNotSupported()
    {
        var context = Context("hmac-secret");
        var input = new PrfInput { EvalByCredential = new Dictionary<string, PrfInputValues> { ["AQ"] = new() { First = PrfEvalFirst } } };

        var error = Assert.Throws<WebAuthnClientException>(() => RegistrationExtensionSession.Create(
            new RegistrationExtensionInputs(Prf: input), ExtensionSessionTests.CreateMockOptions(), requireResidentKey: false, context));

        Assert.Equal(WebAuthnClientErrorCode.NotSupported, error.Code);
    }

    /// <summary>L3 §10.1.4: "If evalByCredential is not empty but allowCredentials is empty, return ... NotSupportedError".</summary>
    [Fact]
    [Trait("Audit", "YESDK-1634")]
    public void Authentication_EvalByCredentialWithoutAllowList_IsNotSupported()
    {
        var context = Context("hmac-secret");
        var input = new PrfInput { EvalByCredential = new Dictionary<string, PrfInputValues> { ["AQ"] = new() { First = PrfEvalFirst } } };

        var error = Assert.Throws<WebAuthnClientException>(() => AuthenticationExtensionSession.Create(
            new AuthenticationExtensionInputs(Prf: input), allowCredentials: null, context));

        Assert.Equal(WebAuthnClientErrorCode.NotSupported, error.Code);
    }

    /// <summary>
    ///     L3 §10.1.4: "If any key in evalByCredential is the empty string, or is not a valid base64url encoding, or does
    ///     not equal the id of some element of allowCredentials ... return a DOMException whose name is SyntaxError".
    /// </summary>
    [Theory]
    [Trait("Audit", "YESDK-1634")]
    [InlineData("")]
    [InlineData("!!")]
    [InlineData("AQID")] // valid base64url, but 0x010203 is not in the allow list
    public void Authentication_EvalByCredentialKeyNotAnAllowedCredential_IsInvalidRequest(string key)
    {
        var context = Context("hmac-secret");
        var input = new PrfInput { EvalByCredential = new Dictionary<string, PrfInputValues> { [key] = new() { First = PrfEvalFirst } } };

        var error = Assert.Throws<WebAuthnClientException>(() => AuthenticationExtensionSession.Create(
            new AuthenticationExtensionInputs(Prf: input), [new PublicKeyCredentialDescriptor(new byte[] { 0x01 })], context));

        Assert.Equal(WebAuthnClientErrorCode.InvalidRequest, error.Code);
    }

    /// <summary>L3 §10.1.4: "If ev is null and eval is present, then let ev be the value of eval."</summary>
    [Fact]
    [Trait("Audit", "YESDK-1634")]
    public async Task Authentication_NoEntryForTheSelectedCredential_FallsBackToEval()
    {
        var context = Context("hmac-secret");
        var listed = new PublicKeyCredentialDescriptor(new byte[] { 0x01 });
        var selected = new PublicKeyCredentialDescriptor(new byte[] { 0x02 });
        var input = new PrfInput
        {
            First = PrfEvalFirst,
            EvalByCredential = new Dictionary<string, PrfInputValues> { ["AQ"] = new() { First = "listed"u8.ToArray() } }
        };
        var session = AuthenticationExtensionSession.Create(new AuthenticationExtensionInputs(Prf: input), [listed, selected], context);

        await session.PrepareAsync(TestContext.Current.CancellationToken);
        var cbor = session.PrepareInputs(selected, token: null);

        var saltEnc = (byte[])ReadHmacSecretInput(cbor!.Value)[SaltEncKey]!;
        Assert.Equal(Salt1, _protocol.Decrypt(SharedSecretV2, saltEnc));
    }

    // ---- enabled and registration-time evaluation ----

    /// <summary>L3 §10.1.4: enabled "If not present, set enabled to false" — the output is present, not null.</summary>
    [Fact]
    [Trait("Audit", "YESDK-1634")]
    public async Task Registration_NoHmacSecretOutput_ReportsEnabledFalse()
    {
        var context = Context("hmac-secret");
        var session = RegistrationExtensionSession.Create(
            new RegistrationExtensionInputs(Prf: new PrfInput()), ExtensionSessionTests.CreateMockOptions(), requireResidentKey: false, context);
        var authData = WebAuthnAuthenticatorData.Decode(MockCtap2Responses.BuildAuthData());

        var result = await session.PrepareOutputsAsync(
            MockCtap2Responses.CreateMockMakeCredentialResponse(), authData, token: null, TestContext.Current.CancellationToken);

        Assert.NotNull(result?.Prf);
        Assert.False(result.Prf.Enabled);
    }

    /// <summary>A non-boolean hmac-secret output reports disabled, never enabled, and does not fail the registration.</summary>
    [Fact]
    [Trait("Audit", "YESDK-1634")]
    public async Task Registration_NonBooleanHmacSecretOutput_ReportsEnabledFalse()
    {
        var context = Context("hmac-secret");
        var session = RegistrationExtensionSession.Create(
            new RegistrationExtensionInputs(Prf: new PrfInput()), ExtensionSessionTests.CreateMockOptions(), requireResidentKey: false, context);
        var outputs = new CborWriter(CborConformanceMode.Ctap2Canonical);
        outputs.WriteStartMap(1);
        outputs.WriteTextString("hmac-secret");
        outputs.WriteInt32(1);
        outputs.WriteEndMap();
        var authData = WebAuthnAuthenticatorData.Decode(MockCtap2Responses.BuildAuthData(outputs.Encode()));

        var result = await session.PrepareOutputsAsync(
            MockCtap2Responses.CreateMockMakeCredentialResponse(), authData, token: null, TestContext.Current.CancellationToken);

        Assert.NotNull(result?.Prf);
        Assert.False(result.Prf.Enabled);
    }

    /// <summary>
    ///     CTAP 2.2-2.3 §12.8 hmac-secret-mc: with eval at registration on an authenticator that advertises it, send
    ///     "hmac-secret": true plus "hmac-secret-mc" with the getAssertion input map, and decrypt the result.
    /// </summary>
    [Fact]
    [Trait("Audit", "YESDK-1634")]
    public async Task Registration_EvalOnAuthenticatorWithHmacSecretMc_SendsBothAndDecryptsResults()
    {
        var context = Context("hmac-secret", "hmac-secret-mc");
        var session = RegistrationExtensionSession.Create(
            new RegistrationExtensionInputs(Prf: new PrfInput { First = PrfEvalFirst, Second = PrfEvalSecond }),
            ExtensionSessionTests.CreateMockOptions(), requireResidentKey: false, context);

        await session.PrepareAsync(TestContext.Current.CancellationToken);
        var cbor = session.PrepareInputs(token: null);

        var reader = new CborReader(cbor!.Value, CborConformanceMode.Ctap2Canonical);
        Assert.Equal(2, reader.ReadStartMap());
        Assert.Equal("hmac-secret", reader.ReadTextString());
        Assert.True(reader.ReadBoolean());
        Assert.Equal("hmac-secret-mc", reader.ReadTextString());
        Assert.Equal(4, reader.ReadStartMap());

        var outputs = new CborWriter(CborConformanceMode.Ctap2Canonical);
        outputs.WriteStartMap(2);
        outputs.WriteTextString("hmac-secret"); outputs.WriteBoolean(true);
        outputs.WriteTextString("hmac-secret-mc"); outputs.WriteByteString(OutputEncV2Two);
        outputs.WriteEndMap();
        var authData = WebAuthnAuthenticatorData.Decode(MockCtap2Responses.BuildAuthData(outputs.Encode()));
        var result = await session.PrepareOutputsAsync(
            MockCtap2Responses.CreateMockMakeCredentialResponse(), authData, token: null, TestContext.Current.CancellationToken);

        Assert.NotNull(result?.Prf);
        Assert.True(result.Prf.Enabled);
        Assert.Equal(Output1, result.Prf.Results?.First.ToArray());
        Assert.Equal(Output2, result.Prf.Results?.Second?.ToArray());
    }

    /// <summary>Without hmac-secret-mc support, eval at registration sends only hmac-secret: true (L3: "a future extension ... permits").</summary>
    [Fact]
    [Trait("Audit", "YESDK-1634")]
    public async Task Registration_EvalWithoutHmacSecretMc_SendsOnlyHmacSecretTrue()
    {
        var context = Context("hmac-secret");
        var session = RegistrationExtensionSession.Create(
            new RegistrationExtensionInputs(Prf: new PrfInput { First = PrfEvalFirst }),
            ExtensionSessionTests.CreateMockOptions(), requireResidentKey: false, context);

        await session.PrepareAsync(TestContext.Current.CancellationToken);
        var cbor = session.PrepareInputs(token: null);

        var reader = new CborReader(cbor!.Value, CborConformanceMode.Ctap2Canonical);
        Assert.Equal(1, reader.ReadStartMap());
        Assert.Equal("hmac-secret", reader.ReadTextString());
        Assert.True(reader.ReadBoolean());
        await _backend.DidNotReceive().EncapsulateAsync(Arg.Any<CancellationToken>());
    }
}