// Copyright 2025 Yubico AB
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
using System.Formats.Cbor;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Transports.SmartCard;
using Yubico.YubiKit.Ctap2.Backend;
using Yubico.YubiKit.Ctap2.Pin;

namespace Yubico.YubiKit.Ctap2.UnitTests.Pin;

/// <summary>
/// Unit tests for the <see cref="ClientPin"/> class.
/// </summary>
/// <remarks>
/// These tests use NSubstitute to mock the ICtap2Session.
/// The concrete FakePinUvAuthProtocol copies encryption/decryption inputs and always accepts Verify.
/// Send counts and non-null tokens do not establish cryptographic interoperability, RP binding,
/// permission fallback or secret clearing. The canonical retry-request cases separately decode
/// and assert the command, ordered keys, protocol version and subcommand.
/// </remarks>
public sealed class ClientPinTests : IDisposable
{
    private readonly ICtap2Session _mockSession;
    private readonly FakePinUvAuthProtocol _fakeProtocol;
    private bool _disposed;

    public ClientPinTests()
    {
        _mockSession = Substitute.For<ICtap2Session>();
        _fakeProtocol = new FakePinUvAuthProtocol();
    }

    private ClientPin CreateClientPin() => new(_mockSession, _fakeProtocol);

    [Fact]
    public void Constructor_WithNullCommands_ThrowsArgumentNullException()
    {
        var protocol = Substitute.For<IPinUvAuthProtocol>();
        Assert.Throws<ArgumentNullException>(() => new ClientPin((ICtap2Session)null!, protocol));
    }

    [Fact]
    public void Constructor_WithNullProtocol_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new ClientPin(_mockSession, null!));
    }

    [Fact]
    public void Protocol_ReturnsProvidedProtocol()
    {
        using var clientPin = CreateClientPin();

        Assert.Same(_fakeProtocol, clientPin.Protocol);
    }

    [Fact]
    public async Task GetPinRetriesAsync_ReturnsCorrectRetries()
    {
        using var clientPin = CreateClientPin();

        // powerCycleState is omitted, not encoded as false.
        var responseData = CreatePinRetriesResponse(5, false);
        SetupMockResponse(responseData);

        var status = await clientPin.GetPinRetriesAsync(TestContext.Current.CancellationToken);

        Assert.Equal(5, status.RetriesRemaining);
        Assert.Null(status.IsPowerCycleRequired);
    }

    [Fact]
    public async Task GetPinRetriesAsync_WithPowerCycleRequired_ReturnsTrue()
    {
        using var clientPin = CreateClientPin();

        var responseData = CreatePinRetriesResponse(0, true);
        SetupMockResponse(responseData);

        var status = await clientPin.GetPinRetriesAsync(TestContext.Current.CancellationToken);

        Assert.Equal(0, status.RetriesRemaining);
        Assert.True(status.IsPowerCycleRequired);
    }

    [Fact]
    public async Task GetUvRetriesAsync_ReturnsCorrectRetries()
    {
        using var clientPin = CreateClientPin();

        var responseData = CreateUvRetriesResponse(3, false);
        // This fixture omits field 4; CTAP 2.1 defines no UV power-cycle signal.
        SetupMockResponse(responseData);

        var status = await clientPin.GetUvRetriesAsync(TestContext.Current.CancellationToken);

        Assert.Equal(3, status.RetriesRemaining);
        Assert.False(status.IsPowerCycleRequired);
    }

    [Theory]
    [InlineData(false, "A0")]
    [InlineData(false, "A10320")]
    [InlineData(false, "A1031A80000000")]
    [InlineData(false, "A1030000")]
    [InlineData(true, "A104F5")]
    [InlineData(true, "A10520")]
    [InlineData(true, "A1051A80000000")]
    [InlineData(true, "A1050000")]
    public async Task RetryQueries_RejectMalformedCountsInsteadOfReportingExhaustion(bool uv, string wireHex)
    {
        using var clientPin = CreateClientPin();
        SetupMockResponse(Convert.FromHexString(wireHex));
        var ct = TestContext.Current.CancellationToken;

        await Assert.ThrowsAsync<BadResponseException>(() => uv ? (Task)clientPin.GetUvRetriesAsync(ct) : clientPin.GetPinRetriesAsync(ct));
    }

    [Theory]
    [InlineData(false, "A1")] // Truncated map.
    [InlineData(false, "80")] // An array instead of a map.
    [InlineData(false, "A203030401")] // powerCycleState is an integer, not a boolean.
    [InlineData(true, "A105")] // Truncated map.
    public async Task RetryQueries_ReportMalformedCborAsBadResponse(bool uv, string wireHex)
    {
        using var clientPin = CreateClientPin();
        SetupMockResponse(Convert.FromHexString(wireHex));
        var ct = TestContext.Current.CancellationToken;

        var exception = await Assert.ThrowsAsync<BadResponseException>(
            () => uv ? (Task)clientPin.GetUvRetriesAsync(ct) : clientPin.GetPinRetriesAsync(ct));

        Assert.True(exception.InnerException is CborContentException or InvalidOperationException);
    }

    [Theory]
    [InlineData("A1")] // Truncated map.
    [InlineData("A10101")] // keyAgreement is an integer, not a COSE key map.
    [InlineData("A0")] // keyAgreement is missing.
    public async Task TokenRequest_WithMalformedKeyAgreementResponse_ThrowsBadResponseBeforeSendingPin(string wireHex)
    {
        var ct = TestContext.Current.CancellationToken;
        SetupMockResponse(Convert.FromHexString(wireHex));
        using var clientPin = CreateClientPin();

        await Assert.ThrowsAsync<BadResponseException>(() => clientPin.GetPinTokenAsync("1234"u8.ToArray(), ct));

        await _mockSession.ReceivedWithAnyArgs(1).SendCborRequestAsync(default, ct);
    }

    [Theory]
    [InlineData("missing coordinates")]
    [InlineData("wrong kty")]
    [InlineData("wrong alg")]
    [InlineData("wrong crv")]
    [InlineData("short x")]
    [InlineData("off curve")]
    public async Task TokenRequest_WithInvalidAuthenticatorKey_ThrowsBadResponseBeforeSendingPin(string defect)
    {
        var ct = TestContext.Current.CancellationToken;
        var key = CreateMockCoseKey();
        switch (defect)
        {
            case "missing coordinates":
                key.Remove(-2);
                key.Remove(-3);
                break;
            case "wrong kty": key[1] = 1; break;
            case "wrong alg": key[3] = -7; break;
            case "wrong crv": key[-1] = 2; break;
            case "short x": key[-2] = new byte[31]; break;
            default: key[-2] = new byte[32]; key[-3] = new byte[32]; break;
        }
        SetupMockResponse(CreateKeyAgreementResponse(key));
        // The fake protocol accepts any peer key, so the SDK's own device-boundary check must reject it.
        using var clientPin = CreateClientPin();

        var exception = await Assert.ThrowsAsync<BadResponseException>(() => clientPin.GetPinTokenAsync("1234"u8.ToArray(), ct));

        if (defect == "off curve")
            Assert.IsType<CryptographicException>(exception.InnerException);
        await _mockSession.ReceivedWithAnyArgs(1).SendCborRequestAsync(default, ct);
    }

    [Theory]
    [InlineData("A102")] // Truncated map.
    [InlineData("A10243")] // Truncated token byte string.
    [InlineData("A10205")] // pinUvAuthToken is an integer, not a byte string.
    public async Task TokenRequest_WithMalformedTokenResponse_ThrowsBadResponse(string wireHex)
    {
        var ct = TestContext.Current.CancellationToken;
        _mockSession.SendCborRequestAsync(default, ct).ReturnsForAnyArgs(
            CreateKeyAgreementResponse(CreateMockCoseKey()), Convert.FromHexString(wireHex));
        using var clientPin = CreateClientPin();

        var exception = await Assert.ThrowsAsync<BadResponseException>(() => clientPin.GetPinTokenAsync("1234"u8.ToArray(), ct));

        Assert.True(exception.InnerException is CborContentException or InvalidOperationException);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(1, 15)]
    [InlineData(2, 16)]
    [InlineData(2, 33)]
    public async Task TokenRequest_WithInvalidEncryptedTokenLength_ThrowsBadResponseBeforeDecrypting(int version, int length)
    {
        var ct = TestContext.Current.CancellationToken;
        _fakeProtocol.Version = version;
        _fakeProtocol.DecryptedOutput = new byte[32]; // A decrypt call would yield a valid token.
        _mockSession.SendCborRequestAsync(default, ct).ReturnsForAnyArgs(
            CreateKeyAgreementResponse(CreateMockCoseKey()), CreatePinTokenResponse(new byte[length]));
        using var clientPin = CreateClientPin();

        await Assert.ThrowsAsync<BadResponseException>(() => clientPin.GetPinTokenAsync("1234"u8.ToArray(), ct));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task TokenRequest_ProtocolFailuresSurfaceUnchanged(bool inDecrypt, bool isCryptographic)
    {
        var ct = TestContext.Current.CancellationToken;
        Exception failure = isCryptographic ? new CryptographicException("provider failed") : new ArgumentException("protocol bug");
        var protocol = new FakePinUvAuthProtocol
        {
            EncapsulateFailure = inDecrypt ? null : failure,
            DecryptFailure = inDecrypt ? failure : null
        };
        _mockSession.SendCborRequestAsync(default, ct).ReturnsForAnyArgs(
            CreateKeyAgreementResponse(CreateMockCoseKey()), CreatePinTokenResponse(new byte[48]));
        using var clientPin = new ClientPin(_mockSession, protocol);

        var actual = await Record.ExceptionAsync(() => clientPin.GetPinTokenAsync("1234"u8.ToArray(), ct));

        Assert.Same(failure, actual);
    }

    [Fact]
    public async Task UvRetryQuery_IgnoresPinPowerCycleField()
    {
        using var clientPin = CreateClientPin();
        SetupMockResponse(CreateUvRetriesResponse(0, true));

        var status = await clientPin.GetUvRetriesAsync(TestContext.Current.CancellationToken);

        Assert.Equal(0, status.RetriesRemaining);
        Assert.False(status.IsPowerCycleRequired);
    }

    // ─── PIN length validation and ParamName accuracy ──────────────────────────
    //
    // The length check lives in the private ValidatePin helper, but a caller filtering on
    // ArgumentException.ParamName only ever sees the public parameter it actually passed. The
    // public surface spells that parameter three different ways — pin, currentPin and newPin —
    // so every route below asserts its own name. A single hard-coded helper name cannot satisfy
    // all of them, and reporting one that names no public parameter is the defect these
    // assertions exist to catch.

    [Theory]
    [InlineData("")]
    [InlineData("a")]
    [InlineData("ab")]
    [InlineData("abc")]
    public async Task SetPinAsync_WithShortPin_ThrowsArgumentExceptionNamingNewPin(string shortPin)
    {
        using var clientPin = CreateClientPin();

        var exception = await Assert.ThrowsAsync<ArgumentException>(() => clientPin.SetPinAsync(Encoding.UTF8.GetBytes(shortPin), TestContext.Current.CancellationToken));

        Assert.Equal("newPin", exception.ParamName);
    }

    [Fact]
    public async Task SetPinAsync_WithEmptyPin_ThrowsArgumentExceptionNamingNewPin()
    {
        using var clientPin = CreateClientPin();

        var exception = await Assert.ThrowsAsync<ArgumentException>(() => clientPin.SetPinAsync(ReadOnlyMemory<byte>.Empty, TestContext.Current.CancellationToken));

        Assert.Equal("newPin", exception.ParamName);
    }

    [Fact]
    public async Task SetPinAsync_WithTooLongPin_ThrowsArgumentExceptionNamingNewPin()
    {
        using var clientPin = CreateClientPin();

        var longPin = new byte[64];
        var exception = await Assert.ThrowsAsync<ArgumentException>(() => clientPin.SetPinAsync(longPin, TestContext.Current.CancellationToken));

        Assert.Equal("newPin", exception.ParamName);
    }

    [Fact]
    public async Task SetPinAsync_WithValidPin_SendsCommand()
    {
        using var clientPin = CreateClientPin();

        // Setup mock responses
        var keyAgreementResponse = CreateKeyAgreementResponse(CreateMockCoseKey());
        var emptyResponse = CreateEmptyResponse();

        _mockSession.SendCborRequestAsync(default, TestContext.Current.CancellationToken).ReturnsForAnyArgs(keyAgreementResponse, emptyResponse);

        await clientPin.SetPinAsync(Encoding.UTF8.GetBytes("1234"), TestContext.Current.CancellationToken);

        // Count two sends; this assertion does not decode the GetKeyAgreement/SetPin fields.
        await _mockSession.ReceivedWithAnyArgs(2).SendCborRequestAsync(default, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("e\u0301abc", "éabc", 1)]
    [InlineData("e\u0301", "é", 31)] // 93 input bytes, 62 normalized bytes.
    [InlineData("😀abc", "😀abc", 1)]
    public async Task SetPinAsync_EncryptsPaddedNfcUtf8WithoutChangingCallerBytes(string input, string nfc, int repeats)
    {
        byte[] source = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat(input, repeats)));
        byte[] original = source.ToArray();
        byte[] expected = new byte[64];
        Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat(nfc, repeats)), expected);
        var ct = TestContext.Current.CancellationToken;
        _mockSession.SendCborRequestAsync(default, ct).ReturnsForAnyArgs(
            CreateKeyAgreementResponse(CreateMockCoseKey()), CreateEmptyResponse());
        using var clientPin = CreateClientPin();

        await clientPin.SetPinAsync(source, ct);

        Assert.Equal(expected, _fakeProtocol.LastEncryptionInput);
        Assert.Equal(original, source);
    }

    [Theory]
    [InlineData("😀ab")]
    [InlineData("e\u0301ab")]
    [InlineData("abcd\0")]
    public async Task SetPinAsync_RejectsInvalidNormalizedContentBeforeAnyWireCall(string pin)
    {
        using var clientPin = CreateClientPin();

        await Assert.ThrowsAsync<ArgumentException>(() => clientPin.SetPinAsync(Encoding.UTF8.GetBytes(pin), TestContext.Current.CancellationToken));

        Assert.Empty(_mockSession.ReceivedCalls());
    }

    [Fact]
    public async Task SetPinAsync_RejectsMalformedUtf8BeforeAnyWireCall()
    {
        using var clientPin = CreateClientPin();
        byte[] invalidUtf8 = [0x61, 0x62, 0x63, 0xC0, 0x80];

        await Assert.ThrowsAsync<ArgumentException>(() => clientPin.SetPinAsync(invalidUtf8, TestContext.Current.CancellationToken));

        Assert.Empty(_mockSession.ReceivedCalls());
    }

    [Fact]
    public async Task SetPinAsync_NonAsciiRequiresGlobalizationButAsciiDoesNot()
    {
        // Also run this test in an isolated unit-test process with DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1.
        bool invariant = Environment.GetEnvironmentVariable("DOTNET_SYSTEM_GLOBALIZATION_INVARIANT") == "1";
        var ct = TestContext.Current.CancellationToken;
        var keyAgreement = CreateKeyAgreementResponse(CreateMockCoseKey());
        var success = CreateEmptyResponse();
        _mockSession.SendCborRequestAsync(default, ct).ReturnsForAnyArgs(keyAgreement, success, keyAgreement, success);
        using var clientPin = CreateClientPin();
        byte[] nonAscii = "e\u0301abc"u8.ToArray();

        if (invariant)
        {
            await Assert.ThrowsAsync<NotSupportedException>(() => clientPin.SetPinAsync(nonAscii, ct));
            Assert.Empty(_mockSession.ReceivedCalls());
        }
        else
        {
            await clientPin.SetPinAsync(nonAscii, ct);
            Assert.Equal("éabc"u8.ToArray(), _fakeProtocol.LastEncryptionInput?[..5]);
        }

        await clientPin.SetPinAsync("1234"u8.ToArray(), ct);
        Assert.Equal("1234"u8.ToArray(), _fakeProtocol.LastEncryptionInput?[..4]);
    }

    [Fact]
    public async Task ChangePinAsync_WithValidPins_SendsCommand()
    {
        using var clientPin = CreateClientPin();

        // Setup mock responses
        var keyAgreementResponse = CreateKeyAgreementResponse(CreateMockCoseKey());
        var emptyResponse = CreateEmptyResponse();

        _mockSession.SendCborRequestAsync(default, TestContext.Current.CancellationToken).ReturnsForAnyArgs(keyAgreementResponse, emptyResponse);

        await clientPin.ChangePinAsync(Encoding.UTF8.GetBytes("oldpin1234"), Encoding.UTF8.GetBytes("newpin5678"), TestContext.Current.CancellationToken);

        // Count two sends; this assertion does not decode the GetKeyAgreement/ChangePin fields.
        await _mockSession.ReceivedWithAnyArgs(2).SendCborRequestAsync(default, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ChangePinAsync_WithMalformedCurrentPin_ThrowsArgumentExceptionNamingCurrentPin()
    {
        using var clientPin = CreateClientPin();

        var exception = await Assert.ThrowsAsync<ArgumentException>(() => clientPin.ChangePinAsync(new byte[] { 0xC0, 0x80, 0x61, 0x62 }, Encoding.UTF8.GetBytes("1234"), TestContext.Current.CancellationToken));

        Assert.Equal("currentPin", exception.ParamName);
    }

    [Fact]
    public async Task ChangePinAsync_WithShortNewPin_ThrowsArgumentExceptionNamingNewPin()
    {
        using var clientPin = CreateClientPin();

        var exception = await Assert.ThrowsAsync<ArgumentException>(() => clientPin.ChangePinAsync(Encoding.UTF8.GetBytes("1234"), Encoding.UTF8.GetBytes("ab"), TestContext.Current.CancellationToken));

        Assert.Equal("newPin", exception.ParamName);
    }

    [Fact]
    public async Task GetPinTokenAsync_WithMalformedPin_ThrowsArgumentExceptionNamingPin()
    {
        using var clientPin = CreateClientPin();

        var exception = await Assert.ThrowsAsync<ArgumentException>(() => clientPin.GetPinTokenAsync(new byte[] { 0xC0, 0x80, 0x61, 0x62 }, TestContext.Current.CancellationToken));

        Assert.Equal("pin", exception.ParamName);
    }

    [Fact]
    public async Task GetPinTokenAsync_ReturnsDecryptedToken()
    {
        using var clientPin = CreateClientPin();

        // Setup mock responses
        var keyAgreementResponse = CreateKeyAgreementResponse(CreateMockCoseKey());
        var encryptedToken = new byte[32];
        var tokenResponse = CreatePinTokenResponse(encryptedToken);

        _mockSession.SendCborRequestAsync(default, TestContext.Current.CancellationToken).ReturnsForAnyArgs(keyAgreementResponse, tokenResponse);

        var token = await clientPin.GetPinTokenAsync(Encoding.UTF8.GetBytes("1234"), TestContext.Current.CancellationToken);

        // Fake Decrypt copies bytes; these assertions check only presence and length.
        Assert.NotNull(token);
        Assert.Equal(encryptedToken.Length, token.Length);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    public async Task TokenAcquisition_ClearsConcreteRawResponseEvenOnDecodeFailure(int route, bool malformed)
    {
        var ct = TestContext.Current.CancellationToken;
        byte[] getInfo = Convert.FromHexString("A30181684649444F5F325F3003500000000000000000000000000000000004A16E70696E557641757468546F6B656EF5");
        using var connection = Substitute.For<ISmartCardConnection>();
        connection.Transport.Returns(Transport.Nfc);
        connection.TransmitAndReceiveAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>())
            .Returns((ReadOnlyMemory<byte>)new byte[] { 0x90, 0x00 }, (byte[])[0x00, .. getInfo, 0x90, 0x00]);
        await using var session = await Ctap2Session.CreateAsync(connection, cancellationToken: ct);

        byte[] encrypted = Enumerable.Repeat((byte)0xA5, 32).ToArray();
        var retained = MakeApduResponse(TokenResponse(encrypted, malformed));
        var protocol = Substitute.For<ISmartCardProtocol>();
        protocol.TransmitAndReceiveAsync(Arg.Any<ApduCommand>(), cancellationToken: ct).Returns(
            call => call.Arg<ApduCommand>().Data.Span[0] == CtapCommand.GetInfo ? MakeApduResponse(getInfo) :
                // Key agreement is the first PIN subcommand; token response must be the retained instance.
                call.Arg<ApduCommand>().Data.Span[5] == 0x02
                    ? MakeApduResponse(CreateKeyAgreementResponse(CreateMockCoseKey()).Span) : retained);
        // Keep the real session and backend, retaining the APDU owner that the PC/SC pipeline would hide.
        var field = typeof(Ctap2Session).GetField("_backend", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("The session backend field was not found.");
        field.SetValue(session, new SmartCardBackend(protocol));
        using var clientPin = new ClientPin(session, _fakeProtocol);

        await AssertTokenResponseAsync(clientPin, route, encrypted, malformed, ct);

        Assert.All(retained.Data.ToArray(), value => Assert.Equal(0, value));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TokenAcquisition_DoesNotClearCustomSessionResponse(bool malformed)
    {
        var ct = TestContext.Current.CancellationToken;
        byte[] encrypted = Enumerable.Repeat((byte)0xA5, 32).ToArray();
        byte[] borrowed = TokenResponse(encrypted, malformed);
        byte[] original = borrowed.ToArray();
        _mockSession.SendCborRequestAsync(default, ct).ReturnsForAnyArgs(
            CreateKeyAgreementResponse(CreateMockCoseKey()), borrowed);
        using var clientPin = CreateClientPin();

        await AssertTokenResponseAsync(clientPin, 0, encrypted, malformed, ct);

        Assert.Equal(original, borrowed);
    }

    private static async Task AssertTokenResponseAsync(ClientPin clientPin, int route, byte[] expected,
        bool malformed, CancellationToken ct)
    {
        byte[] pin = "1234"u8.ToArray();
        Task<byte[]> AcquireToken() => route switch
        {
            0 => clientPin.GetPinTokenAsync(pin, ct),
            1 => clientPin.GetPinUvAuthTokenUsingPinAsync(pin, PinUvAuthTokenPermissions.MakeCredential, "example.com", ct),
            _ => clientPin.GetPinUvAuthTokenUsingUvAsync(PinUvAuthTokenPermissions.BioEnrollment, cancellationToken: ct)
        };

        if (malformed)
            await Assert.ThrowsAsync<BadResponseException>(AcquireToken);
        else
            Assert.Equal(expected, await AcquireToken());
    }

    private static byte[] TokenResponse(byte[] encrypted, bool malformed) => malformed
        ? [.. CreatePinTokenResponse(encrypted).Span, 0x00] // An unexpected second CBOR item after the token map.
        : CreatePinTokenResponse(encrypted).ToArray();

    private static ApduResponse MakeApduResponse(ReadOnlySpan<byte> payload) =>
        new((byte[])[0x00, .. payload, 0x90, 0x00]);

    [Theory]
    [InlineData(0, 1, 16, true)]
    [InlineData(1, 1, 32, true)]
    [InlineData(2, 2, 32, true)]
    [InlineData(0, 1, 24, false)]
    [InlineData(1, 2, 16, false)]
    [InlineData(2, 2, 48, false)]
    public async Task TokenAcquisition_ValidatesDecryptedWidthAndClearsRejectedPlaintext(int route, int version, int width, bool accepted)
    {
        var ct = TestContext.Current.CancellationToken;
        _fakeProtocol.Version = version;
        byte[] plaintext = Enumerable.Repeat((byte)0x42, width).ToArray();
        _fakeProtocol.DecryptedOutput = plaintext;
        _mockSession.GetInfoAsync(ct).Returns(new AuthenticatorInfo
        {
            Options = new Dictionary<string, bool> { ["pinUvAuthToken"] = true }
        });
        _mockSession.SendCborRequestAsync(default, ct).ReturnsForAnyArgs(
            CreateKeyAgreementResponse(CreateMockCoseKey()), CreatePinTokenResponse(new byte[64]));
        using var clientPin = CreateClientPin();
        byte[] pin = "1234"u8.ToArray();

        Task<byte[]> AcquireToken() => route switch
        {
            0 => clientPin.GetPinTokenAsync(pin, ct),
            1 => clientPin.GetPinUvAuthTokenUsingPinAsync(pin, PinUvAuthTokenPermissions.MakeCredential, "example.com", ct),
            _ => clientPin.GetPinUvAuthTokenUsingUvAsync(PinUvAuthTokenPermissions.BioEnrollment, cancellationToken: ct)
        };

        if (accepted)
        {
            Assert.Same(plaintext, await AcquireToken());
            Assert.All(plaintext, value => Assert.Equal(0x42, value));
        }
        else
        {
            await Assert.ThrowsAsync<BadResponseException>(AcquireToken);
            Assert.All(plaintext, value => Assert.Equal(0, value));
        }
    }

    [Fact]
    public async Task GetPinUvAuthTokenUsingPinAsync_WithNoPermissions_ThrowsArgumentException()
    {
        using var clientPin = CreateClientPin();

        await Assert.ThrowsAsync<ArgumentException>(
            () => clientPin.GetPinUvAuthTokenUsingPinAsync(Encoding.UTF8.GetBytes("1234"), PinUvAuthTokenPermissions.None, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GetPinUvAuthTokenUsingPinAsync_WithMalformedPin_ThrowsArgumentExceptionNamingPin()
    {
        using var clientPin = CreateClientPin();

        // Permissions are valid here, so "permissions" is the name this must not report.
        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => clientPin.GetPinUvAuthTokenUsingPinAsync(new byte[] { 0xC0, 0x80, 0x61, 0x62 }, PinUvAuthTokenPermissions.MakeCredential, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal("pin", exception.ParamName);
    }

    [Fact]
    public async Task ChangePinAsync_HashesExactCurrentPinWithoutApplyingNewPinPolicy()
    {
        byte[] currentPin = "e\u0301"u8.ToArray(); // Valid UTF-8, but decomposed and fewer than four characters.
        var ct = TestContext.Current.CancellationToken;
        ReadOnlyMemory<byte> sent = default;
        ReadOnlyMemory<byte> snapshot = default;
        _mockSession.SendCborRequestAsync(default, ct).ReturnsForAnyArgs(
            _ => CreateKeyAgreementResponse(CreateMockCoseKey()),
            call =>
            {
                sent = call.ArgAt<ReadOnlyMemory<byte>>(0);
                snapshot = sent.ToArray();
                return CreateEmptyResponse();
            });
        using var clientPin = CreateClientPin();

        await clientPin.ChangePinAsync(currentPin, "5678"u8.ToArray(), ct);

        Assert.All(sent.ToArray(), b => Assert.Equal(0, b));
        var reader = new CborReader(snapshot[1..], CborConformanceMode.Ctap2Canonical);
        reader.ReadStartMap();
        while (reader.ReadInt32() != 6) // pinHashEnc; the fake encrypts by copying.
            reader.SkipValue();
        Assert.Equal(System.Security.Cryptography.SHA256.HashData(currentPin)[..16], reader.ReadByteString());
        Assert.Equal("e\u0301"u8.ToArray(), currentPin);
    }

    [Fact]
    public async Task GetPinUvAuthTokenUsingPinAsync_WithPermissions_ReturnsToken()
    {
        using var clientPin = CreateClientPin();

        // Setup mock responses
        var keyAgreementResponse = CreateKeyAgreementResponse(CreateMockCoseKey());
        var tokenResponse = CreatePinTokenResponse(new byte[32]);

        var authenticatorInfo = new AuthenticatorInfo
        {
            Options = new Dictionary<string, bool> { { "pinUvAuthToken", true } }
        };
        _mockSession.GetInfoAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(authenticatorInfo));
        _mockSession.SendCborRequestAsync(default, TestContext.Current.CancellationToken).ReturnsForAnyArgs(keyAgreementResponse, tokenResponse);

        var token = await clientPin.GetPinUvAuthTokenUsingPinAsync(Encoding.UTF8.GetBytes("1234"), PinUvAuthTokenPermissions.MakeCredential | PinUvAuthTokenPermissions.GetAssertion, "example.com", TestContext.Current.CancellationToken);

        Assert.NotNull(token);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    public async Task TokenRequests_SelectPermissionCommandByGetInfoNotProtocol(int version, bool permissionSupport)
    {
        var ct = TestContext.Current.CancellationToken;
        _fakeProtocol.Version = version;
        _mockSession.GetInfoAsync(ct).Returns(new AuthenticatorInfo
        {
            Options = new Dictionary<string, bool> { ["pinUvAuthToken"] = permissionSupport }
        });
        ReadOnlyMemory<byte> request = default;
        _mockSession.SendCborRequestAsync(default, ct).ReturnsForAnyArgs(
            _ => CreateKeyAgreementResponse(CreateMockCoseKey()),
            call =>
            {
                request = call.ArgAt<ReadOnlyMemory<byte>>(0).ToArray();
                return CreatePinTokenResponse(new byte[32]);
            });
        using var clientPin = CreateClientPin();

        await clientPin.GetPinUvAuthTokenUsingPinAsync("1234"u8.ToArray(), PinUvAuthTokenPermissions.MakeCredential, "example.com", ct);

        var reader = new CborReader(request[1..], CborConformanceMode.Ctap2Canonical);
        Assert.Equal(permissionSupport ? 6 : 4, reader.ReadStartMap());
        Assert.Equal(1, reader.ReadInt32());
        Assert.Equal(version, reader.ReadInt32());
        Assert.Equal(2, reader.ReadInt32());
        Assert.Equal(permissionSupport ? 0x09 : 0x05, reader.ReadInt32());
        Assert.Equal(3, reader.ReadInt32());
        reader.SkipValue();
        Assert.Equal(6, reader.ReadInt32());
        reader.SkipValue();
        if (permissionSupport)
        {
            Assert.Equal(9, reader.ReadInt32());
            Assert.Equal((int)PinUvAuthTokenPermissions.MakeCredential, reader.ReadInt32());
            Assert.Equal(10, reader.ReadInt32());
            Assert.Equal("example.com", reader.ReadTextString());
        }
        reader.ReadEndMap();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetPinUvAuthTokenUsingPinAsync_WithInfoSnapshot_SelectsCommandFromSnapshotWithoutGetInfo(bool permissionSupport)
    {
        var ct = TestContext.Current.CancellationToken;
        var snapshot = new AuthenticatorInfo
        {
            Options = new Dictionary<string, bool> { ["pinUvAuthToken"] = permissionSupport }
        };
        ReadOnlyMemory<byte> request = default;
        _mockSession.SendCborRequestAsync(default, ct).ReturnsForAnyArgs(
            _ => CreateKeyAgreementResponse(CreateMockCoseKey()),
            call =>
            {
                request = call.ArgAt<ReadOnlyMemory<byte>>(0).ToArray();
                return CreatePinTokenResponse(new byte[32]);
            });
        using var clientPin = CreateClientPin();

        await clientPin.GetPinUvAuthTokenUsingPinAsync(
            snapshot, "1234"u8.ToArray(), PinUvAuthTokenPermissions.MakeCredential, "example.com", ct);

        await _mockSession.DidNotReceiveWithAnyArgs().GetInfoAsync(ct);
        var reader = new CborReader(request[1..], CborConformanceMode.Ctap2Canonical);
        reader.ReadStartMap();
        reader.ReadInt32();
        reader.ReadInt32();
        Assert.Equal(2, reader.ReadInt32());
        Assert.Equal(permissionSupport ? 0x09 : 0x05, reader.ReadInt32());
    }

    [Fact]
    public async Task GetUvRetriesAsync_ProtocolTwo_SendsGetUvRetriesSubcommand()
    {
        var ct = TestContext.Current.CancellationToken;
        _fakeProtocol.Version = 2;
        ReadOnlyMemory<byte> request = default;
        _mockSession.SendCborRequestAsync(default, ct).ReturnsForAnyArgs(call =>
        {
            request = call.ArgAt<ReadOnlyMemory<byte>>(0).ToArray();
            return CreateUvRetriesResponse(3, false);
        });
        using var clientPin = CreateClientPin();

        await clientPin.GetUvRetriesAsync(ct);

        Assert.Equal("06A201020207", Convert.ToHexString(request.Span));
    }

    [Fact]
    public async Task GetPinRetriesAsync_ProtocolTwo_SendsGetPinRetriesSubcommand()
    {
        var ct = TestContext.Current.CancellationToken;
        _fakeProtocol.Version = 2;
        ReadOnlyMemory<byte> request = default;
        _mockSession.SendCborRequestAsync(default, ct).ReturnsForAnyArgs(call =>
        {
            request = call.ArgAt<ReadOnlyMemory<byte>>(0).ToArray();
            return CreatePinRetriesResponse(8, false);
        });
        using var clientPin = CreateClientPin();

        await clientPin.GetPinRetriesAsync(ct);

        Assert.Equal("06A201020201", Convert.ToHexString(request.Span));
    }

    [Fact]
    public async Task GetPinUvAuthTokenUsingUvAsync_WithNoPermissions_ThrowsArgumentException()
    {
        using var clientPin = CreateClientPin();

        await Assert.ThrowsAsync<ArgumentException>(
            () => clientPin.GetPinUvAuthTokenUsingUvAsync(PinUvAuthTokenPermissions.None, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GetPinUvAuthTokenUsingUvAsync_WithPermissions_ReturnsToken()
    {
        using var clientPin = CreateClientPin();

        // Setup mock responses
        var keyAgreementResponse = CreateKeyAgreementResponse(CreateMockCoseKey());
        var tokenResponse = CreatePinTokenResponse(new byte[32]);

        _mockSession.SendCborRequestAsync(default, TestContext.Current.CancellationToken).ReturnsForAnyArgs(keyAgreementResponse, tokenResponse);

        var token = await clientPin.GetPinUvAuthTokenUsingUvAsync(PinUvAuthTokenPermissions.BioEnrollment, null, TestContext.Current.CancellationToken);

        Assert.NotNull(token);
    }

    [Fact]
    public void Dispose_DisposesProtocol()
    {
        var clientPin = CreateClientPin();

        clientPin.Dispose();

        Assert.True(_fakeProtocol.IsDisposed);
    }

    [Fact]
    public void Dispose_CanBeCalledMultipleTimes()
    {
        var clientPin = CreateClientPin();

        clientPin.Dispose();
        var disposeCount = _fakeProtocol.DisposeCount;

        clientPin.Dispose();

        Assert.Equal(disposeCount, _fakeProtocol.DisposeCount);
    }

    [Fact]
    public async Task GetPinRetriesAsync_AfterDispose_ThrowsObjectDisposedException()
    {
        var clientPin = CreateClientPin();

        clientPin.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => clientPin.GetPinRetriesAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GetPinRetriesAsync_SendsCorrectProtocolVersion()
    {
        using var clientPin = CreateClientPin();

        var responseData = CreatePinRetriesResponse(8, false);
        SetupMockResponse(responseData);

        await clientPin.GetPinRetriesAsync(TestContext.Current.CancellationToken);

        // Count one send only; the next test, not this assertion, checks the encoded version.
        await _mockSession.ReceivedWithAnyArgs(1).SendCborRequestAsync(default, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task GetPinRetriesAsync_SendsCanonicalClientPinRequest()
    {
        using var clientPin = CreateClientPin();
        ReadOnlyMemory<byte> capturedRequest = default;

        _mockSession.SendCborRequestAsync(
                Arg.Do<ReadOnlyMemory<byte>>(request => capturedRequest = request),
                Arg.Any<CancellationToken>())
            .Returns(CreatePinRetriesResponse(8, false));

        await clientPin.GetPinRetriesAsync(TestContext.Current.CancellationToken);

        Assert.Equal(CtapCommand.ClientPin, capturedRequest.Span[0]);
        var reader = CborPayloadReader(capturedRequest);
        Assert.Equal(2, reader.ReadStartMap());
        Assert.Equal(ClientPinParam.PinUvAuthProtocol, reader.ReadInt32());
        Assert.Equal(_fakeProtocol.Version, reader.ReadInt32());
        Assert.Equal(ClientPinParam.SubCommand, reader.ReadInt32());
        Assert.Equal(ClientPinSubCommand.GetRetries, reader.ReadInt32());
        reader.ReadEndMap();
    }

    [Fact]
    public async Task GetUvRetriesAsync_SendsCanonicalClientPinRequest()
    {
        using var clientPin = CreateClientPin();
        ReadOnlyMemory<byte> capturedRequest = default;

        _mockSession.SendCborRequestAsync(
                Arg.Do<ReadOnlyMemory<byte>>(request => capturedRequest = request),
                Arg.Any<CancellationToken>())
            .Returns(CreateUvRetriesResponse(4, false));

        await clientPin.GetUvRetriesAsync(TestContext.Current.CancellationToken);

        Assert.Equal(CtapCommand.ClientPin, capturedRequest.Span[0]);
        var reader = CborPayloadReader(capturedRequest);
        Assert.Equal(2, reader.ReadStartMap());
        Assert.Equal(ClientPinParam.PinUvAuthProtocol, reader.ReadInt32());
        Assert.Equal(_fakeProtocol.Version, reader.ReadInt32());
        Assert.Equal(ClientPinParam.SubCommand, reader.ReadInt32());
        Assert.Equal(ClientPinSubCommand.GetUvRetries, reader.ReadInt32());
        reader.ReadEndMap();
    }

    // Helper methods

    private void SetupMockResponse(ReadOnlyMemory<byte> response)
    {
        _mockSession.SendCborRequestAsync(default, default)
            .ReturnsForAnyArgs(response);
    }

    private static ReadOnlyMemory<byte> CreatePinRetriesResponse(int retries, bool powerCycleRequired)
    {
        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(powerCycleRequired ? 2 : 1);

        writer.WriteInt32(0x03); // pinRetries
        writer.WriteInt32(retries);

        if (powerCycleRequired)
        {
            writer.WriteInt32(0x04); // powerCycleState
            writer.WriteBoolean(true);
        }

        writer.WriteEndMap();
        return writer.Encode();
    }

    private static ReadOnlyMemory<byte> CreateUvRetriesResponse(int retries, bool powerCycleRequired)
    {
        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(powerCycleRequired ? 2 : 1);

        writer.WriteInt32(0x05); // uvRetries
        writer.WriteInt32(retries);

        if (powerCycleRequired)
        {
            writer.WriteInt32(0x04); // powerCycleState
            writer.WriteBoolean(true);
        }

        writer.WriteEndMap();
        return writer.Encode();
    }

    private static ReadOnlyMemory<byte> CreateKeyAgreementResponse(Dictionary<int, object?> coseKey)
    {
        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(1);

        writer.WriteInt32(0x01); // keyAgreement
        WriteCoseKeyToWriter(writer, coseKey);

        writer.WriteEndMap();
        return writer.Encode();
    }

    private static ReadOnlyMemory<byte> CreatePinTokenResponse(byte[] encryptedToken)
    {
        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(1);

        writer.WriteInt32(0x02); // pinUvAuthToken
        writer.WriteByteString(encryptedToken);

        writer.WriteEndMap();
        return writer.Encode();
    }

    private static ReadOnlyMemory<byte> CreateEmptyResponse()
    {
        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(0);
        writer.WriteEndMap();
        return writer.Encode();
    }

    private static Dictionary<int, object?> CreateMockCoseKey()
    {
        return new Dictionary<int, object?>
        {
            [1] = 2,  // kty: EC2
            [3] = -25, // alg: ECDH-ES+HKDF-256
            [-1] = 1,  // crv: P-256
            // SEC 2 v2.0 §2.4.2 P-256 generator G: an on-curve point the key-agreement check accepts.
            [-2] = Convert.FromHexString("6B17D1F2E12C4247F8BCE6E563A440F277037D812DEB33A0F4A13945D898C296"),
            [-3] = Convert.FromHexString("4FE342E2FE1A7F9B8EE7EB4A7C0F9E162BCE33576B315ECECBB6406837BF51F5"),
        };
    }

    private static void WriteCoseKeyToWriter(CborWriter writer, Dictionary<int, object?> key)
    {
        var sortedKeys = key.Keys.OrderBy(k => k).ToList();

        writer.WriteStartMap(key.Count);

        foreach (var k in sortedKeys)
        {
            writer.WriteInt32(k);

            switch (key[k])
            {
                case int intVal:
                    writer.WriteInt32(intVal);
                    break;
                case byte[] bytes:
                    writer.WriteByteString(bytes);
                    break;
                case null:
                    writer.WriteNull();
                    break;
            }
        }

        writer.WriteEndMap();
    }

    private static CborReader CborPayloadReader(ReadOnlyMemory<byte> request) =>
        new(request.Slice(1), CborConformanceMode.Ctap2Canonical);

    public void Dispose()
    {
        if (_disposed)
            return;

        _fakeProtocol.Dispose();
        _disposed = true;
    }
}

/// <summary>
/// ClientPin test double with identity-copy encryption/decryption and no cryptographic verification.
/// </summary>
internal sealed class FakePinUvAuthProtocol : IPinUvAuthProtocol
{
    public int Version { get; set; } = 2;
    public byte[]? DecryptedOutput { get; set; }
    public byte[]? LastEncryptionInput { get; private set; }
    public Exception? EncapsulateFailure { get; init; }
    public Exception? DecryptFailure { get; init; }
    public int AuthenticationTagLength => 32;
    public bool IsDisposed { get; private set; }
    public int DisposeCount { get; private set; }

    public (Dictionary<int, object?> KeyAgreement, byte[] SharedSecret) Encapsulate(
        IReadOnlyDictionary<int, object?> peerCoseKey)
    {
        if (EncapsulateFailure is not null)
            throw EncapsulateFailure;

        var keyAgreement = new Dictionary<int, object?>
        {
            [1] = 2,
            [3] = -25,
            [-1] = 1,
            [-2] = new byte[32],
            [-3] = new byte[32],
        };

        return (keyAgreement, new byte[64]);
    }

    public byte[] Kdf(ReadOnlySpan<byte> z) => new byte[64];

    public byte[] Encrypt(ReadOnlySpan<byte> key, ReadOnlySpan<byte> plaintext)
    {
        LastEncryptionInput = plaintext.ToArray();
        return plaintext.ToArray();
    }

    public byte[] Decrypt(ReadOnlySpan<byte> key, ReadOnlySpan<byte> ciphertext)
        => DecryptFailure is not null ? throw DecryptFailure : DecryptedOutput ?? ciphertext.ToArray();

    public byte[] Authenticate(ReadOnlySpan<byte> key, ReadOnlySpan<byte> message)
        => new byte[32];

    public bool Verify(ReadOnlySpan<byte> key, ReadOnlySpan<byte> message, ReadOnlySpan<byte> signature)
        => true;

    public void Dispose()
    {
        if (!IsDisposed)
        {
            IsDisposed = true;
            DisposeCount++;
        }
    }
}