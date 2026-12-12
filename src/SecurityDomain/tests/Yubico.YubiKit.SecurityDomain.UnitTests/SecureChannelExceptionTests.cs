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

using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Protocols.SmartCard.Scp;
using Yubico.YubiKit.Core.Sessions;
using Yubico.YubiKit.Tests.Shared;

namespace Yubico.YubiKit.SecurityDomain.UnitTests;

/// <summary>
///     Checks selected SCP03 configuration failures during CreateAsync and ResetAsync reinitialization
///     surface as <see cref="SecureChannelException" />
///     with the original failure preserved as <see cref="Exception.InnerException" /> and, when
///     available, the ISO 7816 status word preserved on <see cref="SecureChannelException.StatusWord" />.
///     Also checks an unauthenticated malformed key-information response retains its original exception type.
/// </summary>
public class SecureChannelExceptionTests
{
    private static byte[] OkResponse() => [0x90, 0x00];

    [Fact]
    public async Task CreateAsync_Scp11bRejectsInvalidReceiptWithBadResponseCause()
    {
        // Standard P-256 generator point, not device material; the zero receipt is deliberately invalid.
        var point = Convert.FromHexString("046B17D1F2E12C4247F8BCE6E563A440F277037D812DEB33A0F4A13945D898C296" +
            "4FE342E2FE1A7F9B8EE7EB4A7C0F9E162BCE33576B315ECECBB6406837BF51F5");
        byte[] response = [0x5F, 0x49, 0x41, .. point, 0x86, 0x10, .. new byte[16], 0x90, 0x00];
        using var connection = new RecordingSmartCardConnection(OkResponse(), response, OkResponse());
        var publicKey = ECPublicKey.CreateFromValue(point, KeyType.P256);
        using var parameters = new Scp11KeyParameters(new KeyReference(0x13, 0xFF), publicKey);

        var error = await Assert.ThrowsAsync<SecureChannelException>(() => SecurityDomainSession.CreateAsync(connection,
            new SessionCreationOptions { ScpKeyParameters = parameters, FirmwareVersionOverride = new(5, 7, 2) },
            TestContext.Current.CancellationToken));

        Assert.Contains("Receipt does not match", Assert.IsType<BadResponseException>(error.InnerException).Message);
        Assert.Equal(0x88, connection.TransmittedCommands[1][1]);
        await using var reopened = await SecurityDomainSession.CreateAsync(connection,
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(reopened.IsAuthenticated);
    }

    [Fact]
    public async Task CreateAsync_AfterDisposingFirstSession_ReusesCallerOwnedParameters()
    {
        using var keys = Scp03KeyParameters.Default;
        using var first = new Scp03HandshakeFakeConnection();
        using var second = new Scp03HandshakeFakeConnection();
        var options = new SessionCreationOptions { ScpKeyParameters = keys };

        await using (var session = await SecurityDomainSession.CreateAsync(first, options,
                         TestContext.Current.CancellationToken))
        {
            Assert.True(session.IsAuthenticated);
        }

        await using var reopened = await SecurityDomainSession.CreateAsync(second, options,
            TestContext.Current.CancellationToken);
        Assert.True(reopened.IsAuthenticated);
    }

    [Fact]
    public async Task CreateAsync_Scp03ClaNotSupported_PreservesNestedStatusWithoutCopyingDetails()
    {
        using var connection = new RecordingSmartCardConnection(OkResponse(), [0x6E, 0x00]);
        using var keys = Scp03KeyParameters.Default;

        var exception = await Assert.ThrowsAsync<SecureChannelException>(() => SecurityDomainSession.CreateAsync(
            connection, new SessionCreationOptions { ScpKeyParameters = keys }, TestContext.Current.CancellationToken));

        var inner = Assert.IsType<NotSupportedException>(exception.InnerException);
        var apdu = Assert.IsType<ApduException>(inner.InnerException);
        Assert.Equal(unchecked((short)0x6E00), apdu.SW);
        Assert.Equal(apdu.SW, exception.StatusWord);
        Assert.Equal("Failed to establish a secure channel (SCP) with the Security Domain.", exception.Message);
    }

    [Fact]
    public async Task RawSmartCardSession_CreateWithScp_MarksSessionReadyAfterHandshake()
    {
        using var connection = new Scp03HandshakeFakeConnection();
        using var scpKeyParams = Scp03KeyParameters.Default;

        using (var raw = await RawSmartCardSession.CreateAsync(connection, TestContext.Current.CancellationToken))
        {
            Assert.True(raw.IsInitialized);
            await raw.SelectAsync(ApplicationIds.SecurityDomain, TestContext.Current.CancellationToken);
        }

        using var secured = await RawSmartCardSession.CreateAsync(
            connection,
            scpKeyParams,
            new FirmwareVersion(5, 7, 2),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(secured.IsInitialized);
        Assert.True(secured.IsAuthenticated);
        Assert.Equal(3, connection.TransmittedCommands.Count);
    }

    // APDU-level rejection supplied by the recording connection.

    [Fact]
    public async Task CreateAsync_Scp03InitializeUpdateRejectedByDevice_ThrowsSecureChannelExceptionWithStatusWordAndInnerApduException()
    {
        // Simulate INITIALIZE UPDATE rejection with SW=0x6982 (Security status not satisfied).
        var connection = new RecordingSmartCardConnection(
            OkResponse(), // SELECT
            [0x69, 0x82]); // INITIALIZE UPDATE rejected

        using var scpKeyParams = Scp03KeyParameters.Default;

        var ex = await Assert.ThrowsAsync<SecureChannelException>(() =>
            SecurityDomainSession.CreateAsync(
                connection,
                new SessionCreationOptions { ScpKeyParameters = scpKeyParams },
                cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(unchecked((short)0x6982), ex.StatusWord);
        var inner = Assert.IsType<ApduException>(ex.InnerException);
        Assert.Equal(unchecked((short)0x6982), inner.SW);
        Assert.Contains("INITIALIZE UPDATE", inner.Message);
    }

    // Local card-cryptogram verification failure.

    [Fact]
    public async Task CreateAsync_Scp03CardCryptogramMismatch_ThrowsSecureChannelExceptionWithInnerBadResponseException()
    {
        // A well-formed INITIALIZE UPDATE response (SW=9000) whose card cryptogram cannot match the
        // default static keys' derivation. This is the "wrong SCP03 key set" failure mode, detected
        // locally by comparing derived vs. returned cryptograms rather than via a bad status word.
        byte[] initializeUpdateResponse =
        [
            // 10 bytes diversification data
            0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A,
            // 3 bytes key info
            0xFF, 0x02, 0x00,
            // 8 bytes card challenge
            0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17, 0x18,
            // 8 bytes card cryptogram (will not match the derived value for the default keys)
            0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28,
            0x90, 0x00
        ];
        var connection = new RecordingSmartCardConnection(OkResponse(), initializeUpdateResponse);

        using var scpKeyParams = Scp03KeyParameters.Default;

        var ex = await Assert.ThrowsAsync<SecureChannelException>(() =>
            SecurityDomainSession.CreateAsync(
                connection,
                new SessionCreationOptions { ScpKeyParameters = scpKeyParams },
                cancellationToken: TestContext.Current.CancellationToken));

        Assert.Null(ex.StatusWord);
        var inner = Assert.IsType<BadResponseException>(ex.InnerException);
        Assert.Contains("SCP03 card cryptogram verification failed", inner.Message);
        Assert.Same(inner, ex.InnerException);
    }

    // Unsupported supplied firmware version.

    [Fact]
    public async Task CreateAsync_Scp03UnsupportedFirmware_ThrowsSecureChannelExceptionWithInnerNotSupportedException()
    {
        // Firmware below 5.3.0 fails the SCP03 feature check before any INITIALIZE UPDATE APDU is
        // transmitted, so only the SELECT response needs to be queued.
        var connection = new RecordingSmartCardConnection(OkResponse());

        using var scpKeyParams = Scp03KeyParameters.Default;

        var ex = await Assert.ThrowsAsync<SecureChannelException>(() =>
            SecurityDomainSession.CreateAsync(
                connection,
                new SessionCreationOptions
                {
                    ScpKeyParameters = scpKeyParams,
                    FirmwareVersionOverride = new FirmwareVersion(5, 2, 9)
                },
                cancellationToken: TestContext.Current.CancellationToken));

        Assert.Null(ex.StatusWord);
        Assert.IsType<NotSupportedException>(ex.InnerException);
        Assert.Contains("SCP03", ex.InnerException!.Message);
    }

    // Per-operation parsing failure without SCP.

    [Fact]
    public async Task ListKeyInformationAsync_MalformedResponse_DoesNotWrapAsSecureChannelException()
    {
        // No SCP parameters: assert that parsing the later malformed entry throws BadResponseException
        // directly, outside initialization's SecureChannelException catch.
        var connection = new RecordingSmartCardConnection(
            OkResponse(),
            [0xC0, 0x00, 0x90, 0x00]); // Key information entry advertises 0 bytes for its value
        using var session = await SecurityDomainSession.CreateAsync(
            connection,
            cancellationToken: TestContext.Current.CancellationToken);

        var ex = await Assert.ThrowsAsync<BadResponseException>(() =>
            session.ListKeyInformationAsync(TestContext.Current.CancellationToken));

        Assert.IsNotType<SecureChannelException>(ex);
    }

    // Reset reinitialization reaches the same selected configuration-error wrapper as creation.

    [Fact]
    public async Task ResetAsync_RefreshUsesDefaultReferenceAndKeepsSameSession()
    {
        using var connection = new Scp03HandshakeFakeConnection { AcceptReinitialization = true };
        using var parameters = new Scp03KeyParameters(new KeyReference(0x01, 0x22), StaticKeys.GetDefaultKeys());
        var firmware = new FirmwareVersion(5, 7, 2);
        await using var session = await SecurityDomainSession.CreateAsync(connection,
            new SessionCreationOptions { ScpKeyParameters = parameters, FirmwareVersionOverride = firmware },
            TestContext.Current.CancellationToken);

        await session.ResetAsync(TestContext.Current.CancellationToken);

        Assert.True(session.IsInitialized);
        Assert.True(session.IsAuthenticated);
        Assert.Equal(firmware, session.FirmwareVersion);
        Assert.Equal((byte)0x22, connection.TransmittedCommands[1][2]);
        Assert.Equal(KeyReference.Default.Kvn, connection.TransmittedCommands[6][2]);
        Assert.Single(await session.ListKeyInformationAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ResetAsync_ReinitializationRejectedAfterKeyBlocked_ThrowsSecureChannelExceptionWithInnerApduException()
    {
        // The fixture derives responses for initial SCP03 establishment and encrypted key enumeration,
        // reports a blocked status on the raw reset attempt, then rejects reinitialization. Assertions
        // check the wrapper, immediate status/inner exception and failed-session flags, not device reset
        // or complete SCP03 protocol verification.
        var connection = new Scp03HandshakeFakeConnection();
        using var scpKeyParams = Scp03KeyParameters.Default;

        using var session = await SecurityDomainSession.CreateAsync(
            connection,
            new SessionCreationOptions { ScpKeyParameters = scpKeyParams },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(session.IsAuthenticated);

        var ex = await Assert.ThrowsAsync<SecureChannelException>(() =>
            session.ResetAsync(TestContext.Current.CancellationToken));

        Assert.Equal(connection.ReinitRejectionStatusWord, ex.StatusWord);
        var inner = Assert.IsType<ApduException>(ex.InnerException);
        Assert.Equal(connection.ReinitRejectionStatusWord, inner.SW);
        Assert.Contains("INITIALIZE UPDATE", inner.Message);
        Assert.False(session.IsInitialized);
        Assert.False(session.IsAuthenticated);
    }
}
