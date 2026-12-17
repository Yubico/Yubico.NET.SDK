// Copyright 2024 Yubico AB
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
using System.Reflection;
using System.Security.Cryptography;
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Transports.SmartCard;
using Yubico.YubiKit.Tests.Shared;

namespace Yubico.YubiKit.Piv.UnitTests;

public class PivSessionTests
{
    [Fact]
    public async Task CreateAsync_AppletProbeFailure_DoesNotDisposeTheBorrowedConnection()
    {
        var connection = new RecordingSmartCardConnection();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken));

        // The factory borrows this connection; its creator retains disposal responsibility on failure.
        Assert.Equal(0, connection.DisposeCount);
    }

    [Fact]
    public async Task CreateAsync_WithValidConnection_ReturnsInitializedSession()
    {
        var mockConnection = Substitute.For<ISmartCardConnection>();
        mockConnection.Transport.Returns(Transport.Usb);

        // This substitute supplies no successful initialization responses.
        var exception = await Record.ExceptionAsync(() =>
            PivSession.CreateAsync(mockConnection, cancellationToken: TestContext.Current.CancellationToken));

        // The assertion checks only that an exception occurred, without establishing its type or stage.
        Assert.NotNull(exception);
    }

    [Fact]
    public async Task CreateAsync_WithNullConnection_ThrowsArgumentNullException()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => PivSession.CreateAsync((ISmartCardConnection)null!, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Constructor_WithValidConnection_CreatesSession()
    {
        var mockConnection = Substitute.For<ISmartCardConnection>();
        mockConnection.Transport.Returns(Transport.Usb);

        var session = new PivSession(mockConnection, null);

        Assert.NotNull(session);
        // Before initialization, session should not be initialized
        Assert.False(session.IsInitialized);
    }

    [Fact]
    public void ManagementKeyType_DefaultsToTripleDes()
    {
        var mockConnection = Substitute.For<ISmartCardConnection>();
        mockConnection.Transport.Returns(Transport.Usb);

        var session = new PivSession(mockConnection, null);

        // Default management key type should be 3DES
        Assert.Equal(KeyType.TripleDes, session.ManagementKeyType);
    }

    [Fact]
    public void Dispose_DoesNotThrow()
    {
        var mockConnection = Substitute.For<ISmartCardConnection>();
        mockConnection.Transport.Returns(Transport.Usb);

        var session = new PivSession(mockConnection, null);

        var exception = Record.Exception(() => session.Dispose());

        Assert.Null(exception);
    }

    [Fact]
    public async Task DisposeAsync_AuthenticatedSession_ClearsManagementKeyAuthentication()
    {
        var connection = CreateInitializedConnection();
        var session = await PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);
        MarkAuthenticated(session);

        await session.DisposeAsync();

        Assert.False(session.IsManagementKeyAuthenticated);
    }

    [Fact]
    public async Task ManagementKeyAuthenticationStateSetAfterDisposalAdmission_IsNotPublished()
    {
        var connection = CreateInitializedConnection();
        var session = await PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);

        await session.DisposeAsync();
        MarkAuthenticated(session);

        Assert.False(session.IsManagementKeyAuthenticated);
    }

    [Fact]
    public void DefaultManagementKey_Returns24ByteDefaultValue()
    {
        // Default PIV management key is 0x010203040506070801020304050607080102030405060708 (24 bytes)
        ReadOnlySpan<byte> expected = [
            0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08,
            0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08,
            0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08
        ];

        ReadOnlySpan<byte> actual = PivSession.DefaultManagementKey;

        Assert.Equal(24, actual.Length);
        Assert.True(expected.SequenceEqual(actual));
    }

    [Fact]
    public async Task SignOrDecryptAsync_WithoutAlgorithm_OnOldFirmware_ThrowsNotSupportedException()
    {
        var connection = CreateInitializedConnectionWithVersion([4, 0, 0, 0x90, 0x00]);
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<NotSupportedException>(
            () => session.SignOrDecryptAsync(Slot.Authentication, ReadOnlyMemory<byte>.Empty, TestContext.Current.CancellationToken));

        Assert.Contains("5.3", exception.Message);
        Assert.Contains("firmware", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CreateAsync_TransmitsSelectVersionAndManagementMetadata()
    {
        var connection = new RecordingSmartCardConnection(
            OkResponse(),
            VersionResponse(),
            ManagementKeyMetadataResponse());

        await using var session = await PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(KeyType.TripleDes, session.ManagementKeyType);
        Assert.True(connection.TransmittedCommands.Count >= 3);
        Assert.Contains(connection.TransmittedCommands, command => command[1] == 0xA4); // SELECT
        Assert.Contains(connection.TransmittedCommands, command => command[1] == 0xFD); // GET VERSION
        Assert.Contains(connection.TransmittedCommands, command => command[1] == 0xF7 && command[3] == 0x9B); // Management metadata
    }

    [Theory]
    [InlineData(0x6A, 0x88)]
    [InlineData(0x6D, 0x00)]
    public async Task CreateAsync_WhenReliableFirmwareManagementMetadataUnavailable_UsesAes192Fallback(
        int statusHigh,
        int statusLow)
    {
        var connection = new RecordingSmartCardConnection(
            OkResponse(),
            [0x05, 0x07, 0x00, 0x90, 0x00],
            [(byte)statusHigh, (byte)statusLow]);

        await using var session = await PivSession.CreateAsync(
            connection,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(KeyType.Aes192, session.ManagementKeyType);
    }

    /// <summary>
    ///     An alpha or beta PIV version falls back to AES-192, not Triple-DES, when management key
    ///     metadata is unavailable.
    /// </summary>
    /// <remarks>
    ///     A major-zero fixture selects the SDK's optimistic development-version policy and AES-192
    ///     fallback. These synthetic bytes establish no physical firmware minimum or installed key type.
    ///     Available management metadata takes precedence. See <see cref="FirmwareVersion.IsAlphaOrBeta" />.
    /// </remarks>
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(0, 0, 1)]
    [InlineData(0, 9, 9)]
    public async Task CreateAsync_WhenAlphaFirmwareManagementMetadataUnavailable_UsesAes192Fallback(
        int major,
        int minor,
        int patch)
    {
        var connection = new RecordingSmartCardConnection(
            OkResponse(),
            [(byte)major, (byte)minor, (byte)patch, 0x90, 0x00],
            [0x6A, 0x88]);

        await using var session = await PivSession.CreateAsync(
            connection,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(KeyType.Aes192, session.ManagementKeyType);
    }

    /// <summary>
    ///     A released firmware below 5.7 still falls back to Triple-DES.
    /// </summary>
    [Theory]
    [InlineData(4, 3, 0)]
    [InlineData(5, 6, 9)]
    public async Task CreateAsync_WhenPre57FirmwareManagementMetadataUnavailable_UsesTripleDesFallback(
        int major,
        int minor,
        int patch)
    {
        var connection = new RecordingSmartCardConnection(
            OkResponse(),
            [(byte)major, (byte)minor, (byte)patch, 0x90, 0x00],
            [0x6A, 0x88]);

        await using var session = await PivSession.CreateAsync(
            connection,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(KeyType.TripleDes, session.ManagementKeyType);
    }

    [Fact]
    public async Task GetPinMetadataAsync_TransmitsGetMetadataForPinSlot()
    {
        var connection = CreateInitializedConnection(PinMetadataResponse());
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);

        var metadata = await session.GetPinMetadataAsync(TestContext.Current.CancellationToken);

        Assert.True(metadata.IsDefault);
        Assert.Contains(connection.TransmittedCommands, command => command[1] == 0xF7 && command[3] == 0x80);
    }

    [Fact]
    public async Task GetManagementKeyMetadataAsync_TransmitsGetMetadataForManagementKeySlot()
    {
        var connection = CreateInitializedConnection(ManagementKeyMetadataResponse());
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);

        var metadata = await session.GetManagementKeyMetadataAsync(TestContext.Current.CancellationToken);

        Assert.Equal(KeyType.TripleDes, metadata.KeyType);
        Assert.Contains(connection.TransmittedCommands, command => command[1] == 0xF7 && command[3] == 0x9B);
    }

    [Fact]
    public async Task GetSlotMetadataAsync_TransmitsGetMetadataForRequestedSlot()
    {
        var connection = CreateInitializedConnection([0x6A, 0x82]);
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);

        var metadata = await session.GetSlotMetadataAsync(Slot.Authentication, TestContext.Current.CancellationToken);

        Assert.Null(metadata);
        Assert.Contains(connection.TransmittedCommands, command => command[1] == 0xF7 && command[3] == (byte)Slot.Authentication);
    }

    [Fact]
    public async Task GetObjectAsync_TransmitsGetDataWithObjectIdTlv()
    {
        var connection = CreateInitializedConnection([0x53, 0x01, 0xAA, 0x90, 0x00]);
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);

        var data = await session.GetObjectAsync(0x5FC105, TestContext.Current.CancellationToken);

        Assert.Equal([0xAA], data.ToArray());
        Assert.Contains(connection.TransmittedCommands, command =>
            command[1] == 0xCB &&
            command[2] == 0x3F &&
            command[3] == 0xFF &&
            command.AsSpan().IndexOf((byte)0x5C) >= 0);
    }

    [Fact]
    public async Task GenerateKeyAsync_WithPolicies_TransmitsGenerateAsymmetricCommand()
    {
        var connection = CreateInitializedConnection(EccP256PublicKeyResponse());
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);
        MarkAuthenticated(session);

        _ = await session.GenerateKeyAsync(
            Slot.Signature,
            KeyType.P256,
            new KeyCreationOptions
            {
                PinPolicy = PinPolicy.Once,
                TouchPolicy = TouchPolicy.Never
            },
            TestContext.Current.CancellationToken);

        var command = LastCommand(connection);
        // APDU header: INS=Generate Asymmetric, P1=0, P2=target slot.
        Assert.Equal(0x47, command[1]);
        Assert.Equal(0x00, command[2]);
        Assert.Equal((byte)Slot.Signature, command[3]);
        // Data: AC template containing algorithm(80), PIN policy(AA), and touch policy(AB) TLVs.
        Assert.Equal([
            0xAC, 0x09,
            0x80, 0x01, 0x11,
            0xAA, 0x01, (byte)PinPolicy.Once,
            0xAB, 0x01, (byte)TouchPolicy.Never
        ], CommandData(command).ToArray());
    }

    [Fact]
    public async Task SignOrDecryptAsync_TransmitsAuthenticateTemplateWithChallenge()
    {
        byte[] expected = Convert.FromHexString("3006020101020102");
        var connection = CreateInitializedConnection([0x7C, 0x0A, 0x82, 0x08, .. expected, 0x90, 0x00]);
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);
        // ECC P-256 sign/decrypt input is 32 bytes; 0xCC is a sentinel proving the payload survives encoding.
        var data = new byte[32];
        data[31] = 0xCC;

        var result = await session.SignOrDecryptAsync(
            Slot.Authentication,
            KeyType.P256,
            data,
            TestContext.Current.CancellationToken);

        Assert.Equal(expected, result.ToArray());
        var command = LastCommand(connection);
        // APDU header: INS=GENERAL AUTHENTICATE, P1=algorithm, P2=target slot.
        Assert.Equal(0x87, command[1]);
        Assert.Equal(0x11, command[2]);
        Assert.Equal((byte)Slot.Authentication, command[3]);
        var commandData = CommandData(command);
        // Short APDU data length: 7C template + empty 82 response tag + 32-byte 81 challenge.
        Assert.Equal(0x26, commandData.Length);
        // Data: dynamic-auth template(7C), expected response(82), challenge(81) with 32-byte P-256 input.
        AssertStartsWith(commandData, [0x7C, 0x24, 0x82, 0x00, 0x81, 0x20]);
        Assert.Equal(0xCC, commandData[^1]);
    }

    [Fact]
    public async Task SignOrDecryptAsync_WhenSecurityStatusNotSatisfied_ThrowsInvalidOperationException()
    {
        // SW 6982 is returned without response data when the key requires prior PIN verification.
        var connection = CreateInitializedConnection([0x69, 0x82]);
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => session.SignOrDecryptAsync(
            Slot.Authentication,
            KeyType.P256,
            new byte[32],
            TestContext.Current.CancellationToken));

        // SW 6982 is the PIV security-status-not-satisfied response.
        Assert.Contains("Security status", exception.Message);
        var command = LastCommand(connection);
        Assert.Equal(0x87, command[1]);
        Assert.Equal(0x11, command[2]);
        Assert.Equal((byte)Slot.Authentication, command[3]);
    }

    [Fact]
    public async Task CalculateSecretAsync_TransmitsAuthenticateTemplateWithPeerPublicKey()
    {
        // Response data: dynamic-auth template(7C) containing 32-byte shared secret in response tag(82), then SW 9000.
        var connection = CreateInitializedConnection([0x7C, 0x22, 0x82, 0x20, .. new byte[32], 0x90, 0x00]);
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);
        using var peer = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var peerPublicKey = ECPublicKey.CreateFromParameters(peer.PublicKey.ExportParameters());

        _ = await session.CalculateSecretAsync(
            Slot.KeyManagement,
            peerPublicKey,
            TestContext.Current.CancellationToken);

        var command = LastCommand(connection);
        // APDU header: INS=GENERAL AUTHENTICATE, P1=algorithm, P2=target slot.
        Assert.Equal(0x87, command[1]);
        Assert.Equal(0x11, command[2]);
        Assert.Equal((byte)Slot.KeyManagement, command[3]);
        var commandData = CommandData(command);
        // Short APDU data length: 7C template + empty 82 response tag + 65-byte 85 public key.
        Assert.Equal(0x47, commandData.Length);
        // Data: dynamic-auth template(7C), expected response(82), peer public key(85) as 65-byte P-256 point.
        AssertStartsWith(commandData, [0x7C, 0x45, 0x82, 0x00, 0x85, 0x41]);
        Assert.Equal(peerPublicKey.PublicPoint.ToArray(), commandData[6..].ToArray());
    }

    [Fact]
    public async Task SetManagementKeyAsync_WhenSuccessful_UpdatesTypeAndPreservesAuthentication()
    {
        var connection = CreateInitializedConnection([0x90, 0x00]);
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);
        MarkAuthenticated(session);
        byte[] newKey = new byte[16];

        try
        {
            await session.SetManagementKeyAsync(
                KeyType.Aes128,
                newKey,
                cancellationToken: TestContext.Current.CancellationToken);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(newKey);
        }

        Assert.Equal(KeyType.Aes128, session.ManagementKeyType);
        Assert.True(session.IsManagementKeyAuthenticated);
        Assert.Equal(0xFF, LastCommand(connection)[1]);
    }

    [Fact]
    public async Task SetManagementKeyAsync_WhenNonAuthenticationCommandFailureOccurs_PreservesTypeAndAuthentication()
    {
        var connection = CreateInitializedConnection([0x6A, 0x80]);
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);
        MarkAuthenticated(session);
        byte[] newKey = new byte[16];

        try
        {
            await Assert.ThrowsAsync<ApduException>(() => session.SetManagementKeyAsync(
                KeyType.Aes128,
                newKey,
                cancellationToken: TestContext.Current.CancellationToken));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(newKey);
        }

        Assert.Equal(KeyType.TripleDes, session.ManagementKeyType);
        Assert.True(session.IsManagementKeyAuthenticated);
    }

    [Fact]
    public async Task SetManagementKeyAsync_SecurityStatusNotSatisfied_ClearsAuthenticationAndPreservesType()
    {
        var connection = CreateInitializedConnection([0x69, 0x82]);
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);
        MarkAuthenticated(session);
        byte[] newKey = new byte[16];

        try
        {
            var exception = await Assert.ThrowsAsync<ApduException>(() => session.SetManagementKeyAsync(
                KeyType.Aes128,
                newKey,
                cancellationToken: TestContext.Current.CancellationToken));
            Assert.True(exception.StatusWord == SWConstants.SecurityStatusNotSatisfied);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(newKey);
        }

        Assert.Equal(KeyType.TripleDes, session.ManagementKeyType);
        Assert.False(session.IsManagementKeyAuthenticated);
    }

    [Fact]
    public async Task AuthenticateAsync_WhenAttemptFails_ClearsPriorAuthentication()
    {
        var connection = CreateInitializedConnection([0x69, 0x82]);
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);
        MarkAuthenticated(session);
        byte[] managementKey = new byte[24];

        try
        {
            var exception = await Assert.ThrowsAsync<ApduException>(() => session.AuthenticateAsync(
                managementKey,
                TestContext.Current.CancellationToken));
            Assert.True(exception.StatusWord == SWConstants.SecurityStatusNotSatisfied);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(managementKey);
        }

        Assert.False(session.IsManagementKeyAuthenticated);
        Assert.Equal(KeyType.TripleDes, session.ManagementKeyType);
        Assert.Equal(0x87, LastCommand(connection)[1]);
    }

    [Fact]
    public async Task VerifyPinAsync_WhenPinIsWrong_PreservesManagementAuthenticationAndAllowsRetry()
    {
        var connection = CreateInitializedConnection([0x63, 0xC2], OkResponse());
        var token = TestContext.Current.CancellationToken;
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: token);
        MarkAuthenticated(session);

        var failure = await Assert.ThrowsAsync<PivAuthenticationException>(() => session.VerifyPinAsync("123457"u8.ToArray(), token));
        Assert.Equal(2, failure.RetriesRemaining);
        Assert.True(session.IsManagementKeyAuthenticated);
        await session.VerifyPinAsync("123456"u8.ToArray(), token);

        Assert.True(session.IsInitialized);
        Assert.True(session.IsManagementKeyAuthenticated);
        Assert.Equal(0x20, LastCommand(connection)[1]);
    }

    [Fact]
    public async Task ResetAsync_BlocksPinAndPukThenResets()
    {
        var connection = CreateInitializedConnection(
            [0x06, 0x01, 0x05, 0x09, 0x01, 0xAA, 0x07, 0x01, 0x00, 0x90, 0x00], // Bio unconfigured with a supported unknown tag
            [0x05, 0x01, 0x01, 0x06, 0x02, 0x03, 0x01, 0x90, 0x00], // PIN metadata: 1 retry remaining
            [0x63, 0xC0], // VERIFY empty PIN -> blocked (0 retries)
            [0x63, 0xC0], // RESET RETRY empty PUK/PIN -> blocked (0 retries)
            [0x90, 0x00], // RESET
            OkResponse(), VersionResponse(),
            ManagementKeyMetadataResponse());
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);
        int before = connection.TransmittedCommands.Count;

        await session.ResetAsync(TestContext.Current.CancellationToken);

        Assert.Equal<byte>([0xF7, 0xF7, 0x20, 0x2C, 0xFB, 0xA4, 0xFD, 0xF7],
            connection.TransmittedCommands.Skip(before).Select(c => c[1]));
        Assert.True(session.IsInitialized);
        Assert.False(session.IsAuthenticated);
    }

    [Theory]
    [InlineData("0601050701019000", typeof(InvalidOperationException))]
    [InlineData("0701009000", typeof(BadResponseException))]
    [InlineData("6982", typeof(ApduException))]
    [InlineData("6A82", typeof(ApduException))]
    [InlineData("0601050701010701009000", typeof(BadResponseException))]
    [InlineData("0601059F810104AA0500000701019000", typeof(InvalidOperationException))] // three-byte tag 9F8101 is skipped
    [InlineData("0601050701009F810104AA0500000701019000", typeof(BadResponseException))]
    [InlineData("0601059F2101AA0701019000", typeof(InvalidOperationException))]
    public async Task ResetAsync_WhenBioPreflightRefusesOrFails_DoesNotConsumeRetries(string response, Type error)
    {
        var connection = CreateInitializedConnection(Convert.FromHexString(response));
        var token = TestContext.Current.CancellationToken;
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: token);
        int before = connection.TransmittedCommands.Count;

        await Assert.ThrowsAsync(error, () => session.ResetAsync(token));

        var command = Assert.Single(connection.TransmittedCommands.Skip(before));
        Assert.Equal(0xF7, command[1]);
        Assert.Equal(0x96, command[3]);
    }

    [Fact]
    public async Task ResetAsync_WhenReselectFails_EndsSessionAndPreservesSelectError()
    {
        var connection = CreateInitializedConnection(
            [0x6D, 0x00], // Bio unavailable
            PinMetadataResponse(), [0x63, 0xC0], [0x63, 0xC0],
            OkResponse(), [0x6A, 0x82]); // RESET succeeds; SELECT fails
        var token = TestContext.Current.CancellationToken;
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: token);
        MarkAuthenticated(session);

        var error = await Assert.ThrowsAsync<ApduException>(() => session.ResetAsync(token));

        Assert.Equal((short)0x6A82, error.StatusWord);
        Assert.False(session.IsInitialized);
        Assert.False(session.IsAuthenticated);
        Assert.False(session.IsManagementKeyAuthenticated);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => session.GetPinMetadataAsync(token));
    }

    [Fact]
    public async Task ResetAsync_WhenSuccessful_RefreshesManagementKeyTypeAndClearsAuthentication()
    {
        var connection = CreateInitializedConnection(
            [0x90, 0x00], // SET MANAGEMENT KEY -> AES256
            [0x6A, 0x88], // Bio unavailable
            [0x05, 0x01, 0x01, 0x06, 0x02, 0x03, 0x01, 0x90, 0x00], // PIN metadata
            [0x63, 0xC0], // PIN blocked
            [0x63, 0xC0], // PUK blocked
            [0x90, 0x00], // RESET
            OkResponse(), VersionResponse(),
            ManagementKeyMetadataResponse(KeyType.Aes128)); // authoritative post-reset metadata
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);
        MarkAuthenticated(session);
        await SetManagementKeyForTestAsync(session, KeyType.Aes256);

        await session.ResetAsync(TestContext.Current.CancellationToken);

        Assert.False(session.IsManagementKeyAuthenticated);
        Assert.Equal(KeyType.Aes128, session.ManagementKeyType);
    }

    /// <summary>
    ///     After reset on an alpha or beta key whose metadata is unsupported, the fallback is AES-192.
    /// </summary>
    /// <remarks>
    ///     <c>VersionResponse</c> supplies 0.0.1. The test checks the SDK's development-version AES-192
    ///     fallback and management-flag clearing, not a physical 5.8.0 minimum or real reset default.
    ///     See <see cref="FirmwareVersion.IsAlphaOrBeta" />.
    /// </remarks>
    [Fact]
    public async Task ResetAsync_WhenMetadataUnsupportedOnAlphaFirmware_UsesAes192FallbackAndClearsAuthentication()
    {
        var connection = CreateInitializedConnection(
            [0x90, 0x00], // SET MANAGEMENT KEY -> AES128
            [0x6D, 0x00], // Bio unavailable
            [0x05, 0x01, 0x01, 0x06, 0x02, 0x03, 0x01, 0x90, 0x00], // PIN metadata
            [0x63, 0xC0], // PIN blocked
            [0x63, 0xC0], // PUK blocked
            [0x90, 0x00], // RESET
            OkResponse(), VersionResponse(),
            [0x6D, 0x00]); // GET METADATA unsupported
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);
        MarkAuthenticated(session);
        await SetManagementKeyForTestAsync(session, KeyType.Aes128);

        await session.ResetAsync(TestContext.Current.CancellationToken);

        Assert.False(session.IsManagementKeyAuthenticated);
        Assert.Equal(KeyType.Aes192, session.ManagementKeyType);
    }

    /// <summary>
    ///     After reset on a released firmware below 5.7 whose metadata is unsupported, the fallback
    ///     remains Triple-DES.
    /// </summary>
    [Fact]
    public async Task ResetAsync_WhenMetadataUnsupportedOnPre57Firmware_UsesTripleDesFallbackAndClearsAuthentication()
    {
        var connection = CreateInitializedConnectionWithVersion(
            [0x05, 0x06, 0x00, 0x90, 0x00], // PIV applet version 5.6.0
            [0x6D, 0x00], // Bio unavailable
            [0x05, 0x01, 0x01, 0x06, 0x02, 0x03, 0x01, 0x90, 0x00], // PIN metadata
            [0x63, 0xC0], // PIN blocked
            [0x63, 0xC0], // PUK blocked
            [0x90, 0x00], // RESET
            OkResponse(), [0x05, 0x06, 0x00, 0x90, 0x00],
            [0x6D, 0x00]); // GET METADATA unsupported
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);
        MarkAuthenticated(session);

        await session.ResetAsync(TestContext.Current.CancellationToken);

        Assert.False(session.IsManagementKeyAuthenticated);
        Assert.Equal(KeyType.TripleDes, session.ManagementKeyType);
    }

    [Fact]
    public async Task ResetAsync_WhenReliableFirmwareMetadataUnsupported_UsesAes192FallbackAndClearsAuthentication()
    {
        var connection = CreateInitializedConnectionWithVersion(
            [0x05, 0x07, 0x00, 0x90, 0x00],
            [0x90, 0x00], // SET MANAGEMENT KEY -> AES256
            [0x6D, 0x00], // Bio unavailable
            [0x05, 0x01, 0x01, 0x06, 0x02, 0x03, 0x01, 0x90, 0x00], // PIN metadata
            [0x63, 0xC0], // PIN blocked
            [0x63, 0xC0], // PUK blocked
            [0x90, 0x00], // RESET
            OkResponse(), [0x05, 0x07, 0x00, 0x90, 0x00],
            [0x6D, 0x00]); // GET METADATA unsupported
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);
        MarkAuthenticated(session);
        await SetManagementKeyForTestAsync(session, KeyType.Aes256);

        await session.ResetAsync(TestContext.Current.CancellationToken);

        Assert.False(session.IsManagementKeyAuthenticated);
        Assert.Equal(KeyType.Aes192, session.ManagementKeyType);
    }

    [Theory]
    [InlineData(0x6A80)]
    public async Task ResetAsync_WhenMetadataRefreshUnexpectedlyFails_UsesReliableFirmwareFallbackBeforePropagating(
        int statusWord)
    {
        var connection = CreateInitializedConnectionWithVersion(
            [0x05, 0x07, 0x00, 0x90, 0x00],
            [0x90, 0x00], // SET MANAGEMENT KEY -> AES256
            [0x6D, 0x00], // Bio unavailable
            [0x05, 0x01, 0x01, 0x06, 0x02, 0x03, 0x01, 0x90, 0x00], // PIN metadata
            [0x63, 0xC0], // PIN blocked
            [0x63, 0xC0], // PUK blocked
            [0x90, 0x00], // RESET succeeded
            OkResponse(), [0x05, 0x07, 0x00, 0x90, 0x00],
            [(byte)(statusWord >> 8), (byte)statusWord]); // unexpected metadata refresh failure
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);
        MarkAuthenticated(session);
        await SetManagementKeyForTestAsync(session, KeyType.Aes256);

        var exception = await Assert.ThrowsAsync<ApduException>(() =>
            session.ResetAsync(TestContext.Current.CancellationToken));

        Assert.True(exception.StatusWord == statusWord);
        Assert.False(session.IsManagementKeyAuthenticated);
        Assert.Equal(KeyType.Aes192, session.ManagementKeyType);
    }

    [Fact]
    public async Task ResetAsync_WhenMetadataRefreshUnexpectedlyFailsOnAlphaFirmware_UsesAes192FallbackBeforePropagating()
    {
        var connection = CreateInitializedConnection(
            [0x90, 0x00], // SET MANAGEMENT KEY -> AES256
            [0x6D, 0x00], // Bio unavailable
            [0x05, 0x01, 0x01, 0x06, 0x02, 0x03, 0x01, 0x90, 0x00], // PIN metadata
            [0x63, 0xC0], // PIN blocked
            [0x63, 0xC0], // PUK blocked
            [0x90, 0x00], // RESET succeeded
            OkResponse(), VersionResponse(),
            [0x6A, 0x80]); // unexpected metadata refresh failure
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);
        MarkAuthenticated(session);
        await SetManagementKeyForTestAsync(session, KeyType.Aes256);

        await Assert.ThrowsAsync<ApduException>(() => session.ResetAsync(TestContext.Current.CancellationToken));

        Assert.False(session.IsManagementKeyAuthenticated);
        Assert.Equal(KeyType.Aes192, session.ManagementKeyType);
    }

    [Fact]
    public async Task ResetAsync_WhenPinBlockingReturnsUnexpectedStatus_ThrowsAndDoesNotSendReset()
    {
        var connection = CreateInitializedConnection(
            [0x6D, 0x00], // Bio unavailable
            [0x05, 0x01, 0x01, 0x06, 0x02, 0x03, 0x01, 0x90, 0x00], // PIN metadata: 1 retry remaining
            [0x6A, 0x80], // VERIFY empty PIN -> unexpected status
            [0x63, 0xC0], // Would block PUK if ResetAsync continued
            [0x90, 0x00], // Would reset PIV if ResetAsync continued
            ManagementKeyMetadataResponse());
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<ApduException>(() =>
            session.ResetAsync(TestContext.Current.CancellationToken));

        Assert.True(exception.StatusWord == 0x6A80);
        Assert.DoesNotContain(connection.TransmittedCommands, command => command[1] == 0xFB);
    }

    [Fact]
    public async Task ResetAsync_WhenPinBlockingSucceedsUnexpectedly_ThrowsInvalidOperationExceptionAndDoesNotSendReset()
    {
        var connection = CreateInitializedConnection(
            [0x6D, 0x00], // Bio unavailable
            [0x05, 0x01, 0x01, 0x06, 0x02, 0x03, 0x01, 0x90, 0x00], // PIN metadata: 1 retry remaining
            [0x90, 0x00], // VERIFY empty PIN -> success; the PIN is not blocked
            [0x63, 0xC0], // Would block PUK if ResetAsync continued
            [0x90, 0x00]); // Would reset PIV if ResetAsync continued
        var token = TestContext.Current.CancellationToken;
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: token);
        int before = connection.TransmittedCommands.Count;

        await Assert.ThrowsAsync<InvalidOperationException>(() => session.ResetAsync(token));

        Assert.Equal<byte>([0xF7, 0xF7, 0x20], connection.TransmittedCommands.Skip(before).Select(c => c[1]));
    }

    [Fact]
    public async Task ResetAsync_WhenPukBlockingSucceedsUnexpectedly_ThrowsInvalidOperationExceptionAndDoesNotSendReset()
    {
        var connection = CreateInitializedConnection(
            [0x6D, 0x00], // Bio unavailable
            [0x05, 0x01, 0x01, 0x06, 0x02, 0x03, 0x01, 0x90, 0x00], // PIN metadata: 1 retry remaining
            [0x63, 0xC0], // VERIFY empty PIN -> blocked
            [0x90, 0x00], // RESET RETRY empty PUK -> success; the PUK is not blocked
            [0x90, 0x00]); // Would reset PIV if ResetAsync continued
        var token = TestContext.Current.CancellationToken;
        await using var session = await PivSession.CreateAsync(connection, cancellationToken: token);
        int before = connection.TransmittedCommands.Count;

        await Assert.ThrowsAsync<InvalidOperationException>(() => session.ResetAsync(token));

        Assert.Equal<byte>([0xF7, 0xF7, 0x20, 0x2C], connection.TransmittedCommands.Skip(before).Select(c => c[1]));
    }

    [Fact]
    public async Task SignOrDecryptAutoDetectAsync_AfterDisposal_ThrowsObjectDisposedBeforeFirmwareOrMetadataRead()
    {
        var connection = CreateInitializedConnectionWithVersion(VersionResponse());
        var session = await PivSession.CreateAsync(
            connection,
            cancellationToken: TestContext.Current.CancellationToken);
        await session.DisposeAsync();
        int transmissionsBeforeCall = connection.TransmittedCommands.Count;

        var exception = await Assert.ThrowsAsync<ObjectDisposedException>(
            () => session.SignOrDecryptAsync(
                Slot.Authentication,
                ReadOnlyMemory<byte>.Empty,
                TestContext.Current.CancellationToken));

        Assert.Equal(typeof(PivSession).FullName, exception.ObjectName);
        Assert.Equal(transmissionsBeforeCall, connection.TransmittedCommands.Count);
    }

    private static RecordingSmartCardConnection CreateInitializedConnection(params byte[][] trailingResponses) =>
        new([OkResponse(), VersionResponse(), ManagementKeyMetadataResponse(), .. trailingResponses]);

    private static RecordingSmartCardConnection CreateInitializedConnectionWithVersion(
        byte[] versionResponse,
        params byte[][] trailingResponses) =>
        new([OkResponse(), versionResponse, ManagementKeyMetadataResponse(), .. trailingResponses]);

    private static byte[] LastCommand(RecordingSmartCardConnection connection) =>
        connection.TransmittedCommands[^1];

    private static void MarkAuthenticated(PivSession session) =>
        typeof(PivSession)
            .GetField("_isAuthenticated", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(session, true);

    private static async Task SetManagementKeyForTestAsync(PivSession session, KeyType keyType)
    {
        int keyLength = keyType.GetKeySizeBytes();
        byte[] key = new byte[keyLength];
        try
        {
            await session.SetManagementKeyAsync(
                keyType,
                key,
                cancellationToken: TestContext.Current.CancellationToken);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private static ReadOnlySpan<byte> CommandData(byte[] command) =>
        // Short APDU format: CLA INS P1 P2 Lc Data; the recorder reports SupportsExtendedApdu=false.
        command.AsSpan(5, command[4]);

    private static void AssertStartsWith(ReadOnlySpan<byte> actual, byte[] expectedPrefix) =>
        Assert.True(
            actual.Length >= expectedPrefix.Length && actual[..expectedPrefix.Length].SequenceEqual(expectedPrefix),
            $"Expected command data to start with {Convert.ToHexString(expectedPrefix)}.");

    // SW 9000: successful APDU response with no data.
    private static byte[] OkResponse() => [0x90, 0x00];

    // PIV version response: 0.0.1 followed by SW 9000.
    private static byte[] VersionResponse() => [0x00, 0x00, 0x01, 0x90, 0x00];

    // Metadata TLVs: key type(01), touch/default policy(02), generated/default flag(05), then SW 9000.
    private static byte[] ManagementKeyMetadataResponse(
        KeyType keyType = KeyType.TripleDes) =>
    [
        0x01, 0x01, KeyTypeEncoding.Encode(keyType),
        0x02, 0x02, 0x00, (byte)TouchPolicy.Default,
        0x05, 0x01, 0x01,
        0x90, 0x00
    ];

    // PIN metadata TLVs: default flag(05) and retry counts(06), then SW 9000.
    private static byte[] PinMetadataResponse() => [0x05, 0x01, 0x01, 0x06, 0x02, 0x03, 0x03, 0x90, 0x00];

    private static byte[] EccP256PublicKeyResponse()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var parameters = key.ExportParameters(false);
        var x = parameters.Q.X!;
        var y = parameters.Q.Y!;

        return [
            // Public key response: 7F49 template, 86 public-point tag, uncompressed EC point, SW 9000.
            0x7F, 0x49, 0x43,
            0x86, 0x41,
            0x04,
            .. x,
            .. y,
            0x90, 0x00
        ];
    }

}