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

using System.Reflection;
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Sessions;
using Yubico.YubiKit.Tests.Shared;
using Yubico.YubiKit.YubiHsm.Backend;

namespace Yubico.YubiKit.YubiHsm.UnitTests;

/// <summary>
///     Pins the complete command data of every YubiHSM Auth command that carries TLVs, the clearing of
///     commands that carry secrets, and the parsing of LIST and SELECT responses. Headers and the
///     remaining TLV orders are covered in <see cref="HsmAuthSessionByteLevelTests" />.
/// </summary>
public class HsmAuthCommandBytesTests
{
    private static readonly FirmwareVersion AllFeatures = new(5, 8, 0);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task PutManagementKeyAsync_SendsCurrentAndNewKeyUnderTheSameTag()
    {
        using var connection = CreateInitializedConnection(OkResponse());
        await using var session = await CreateSessionAsync(connection);

        await session.PutManagementKeyAsync(Sequence(0x10, 16), Sequence(0x20, 16), Ct);

        Assert.Equal(0x08, LastCommand(connection)[1]);
        Assert.Equal([
            0x7B, 0x10, .. Sequence(0x10, 16),
            0x7B, 0x10, .. Sequence(0x20, 16)
        ], CommandData(LastCommand(connection)).ToArray());
    }

    [Fact]
    public async Task CalculateSessionKeysSymmetricAsync_WithoutCardCryptogram_OmitsTheResponseElement()
    {
        using var password = CredentialPassword.FromUtf8("pass"u8);
        using var connection = CreateInitializedConnection(SessionKeyResponse());
        await using var session = await CreateSessionAsync(connection);

        using var keys = await session.CalculateSessionKeysSymmetricAsync("cred", Sequence(0x40, 16), password,
            cancellationToken: Ct);

        Assert.Equal([
            0x71, 0x04, (byte)'c', (byte)'r', (byte)'e', (byte)'d',
            0x77, 0x10, .. Sequence(0x40, 16),
            0x73, 0x10, (byte)'p', (byte)'a', (byte)'s', (byte)'s', .. new byte[12]
        ], CommandData(LastCommand(connection)).ToArray());
    }

    [Fact]
    public async Task CalculateSessionKeysAsymmetricAsync_SendsContextWithLongFormLength()
    {
        using var password = CredentialPassword.FromUtf8("pass"u8);
        using var connection = CreateInitializedConnection(SessionKeyResponse());
        await using var session = await CreateSessionAsync(connection);
        var publicKey = HsmAuthSessionByteLevelTests.P256PublicKey();

        using var keys = await session.CalculateSessionKeysAsymmetricAsync("cred", Sequence(0x01, 130), publicKey,
            password, Sequence(0x50, 8), Ct);

        // CLA INS P1 P2 Lc, the command data, then Le.
        Assert.Equal([
            0x00, 0x03, 0x00, 0x00, 0xEA,
            0x71, 0x04, (byte)'c', (byte)'r', (byte)'e', (byte)'d',
            0x77, 0x81, 0x82, .. Sequence(0x01, 130),
            0x7C, 0x41, .. EcCurveTestVectors.P256Generator,
            0x78, 0x08, .. Sequence(0x50, 8),
            0x73, 0x10, (byte)'p', (byte)'a', (byte)'s', (byte)'s', .. new byte[12],
            0x00
        ], LastCommand(connection));
    }

    [Fact]
    public async Task PutCredentialAsymmetricAsync_SendsCredentialElementsInOrder()
    {
        using var password = CredentialPassword.FromUtf8("pass"u8);
        using var connection = CreateInitializedConnection(OkResponse());
        await using var session = await CreateSessionAsync(connection);
        using var privateKey = ECPrivateKey.CreateFromValue(Sequence(0x60, 32), KeyType.P256);

        await session.PutCredentialAsymmetricAsync(Sequence(0x10, 16), "cred", privateKey, password,
            requireTouch: false, Ct);

        // CLA INS P1 P2 Lc, the command data, then Le.
        Assert.Equal([
            0x00, 0x01, 0x00, 0x00, 0x52,
            0x7B, 0x10, .. Sequence(0x10, 16),
            0x71, 0x04, (byte)'c', (byte)'r', (byte)'e', (byte)'d',
            0x74, 0x01, (byte)HsmAuthAlgorithm.EcP256YubicoAuthentication,
            0x7D, 0x20, .. Sequence(0x60, 32),
            0x73, 0x10, (byte)'p', (byte)'a', (byte)'s', (byte)'s', .. new byte[12],
            0x7A, 0x01, 0x00,
            0x00
        ], LastCommand(connection));
        Assert.Equal(Sequence(0x60, 32), privateKey.Parameters.D);
    }

    [Fact]
    public async Task GenerateCredentialAsymmetricAsync_SendsAnEmptyPrivateKeyElement()
    {
        using var password = CredentialPassword.FromUtf8("pass"u8);
        using var connection = CreateInitializedConnection(OkResponse());
        await using var session = await CreateSessionAsync(connection);

        await session.GenerateCredentialAsymmetricAsync(Sequence(0x10, 16), "cred", password, requireTouch: true, Ct);

        var command = LastCommand(connection);
        Assert.Equal(0x01, command[1]);
        Assert.Equal([
            0x7B, 0x10, .. Sequence(0x10, 16),
            0x71, 0x04, (byte)'c', (byte)'r', (byte)'e', (byte)'d',
            0x74, 0x01, (byte)HsmAuthAlgorithm.EcP256YubicoAuthentication,
            0x7D, 0x00,
            0x73, 0x10, (byte)'p', (byte)'a', (byte)'s', (byte)'s', .. new byte[12],
            0x7A, 0x01, 0x01
        ], CommandData(command).ToArray());
    }

    [Fact]
    public async Task GetPublicKeyAsync_SendsOnlyTheLabel()
    {
        using var connection = CreateInitializedConnection([.. EcCurveTestVectors.P256Generator, 0x90, 0x00]);
        await using var session = await CreateSessionAsync(connection);

        await session.GetPublicKeyAsync("cred", Ct);

        Assert.Equal([0x00, 0x0A, 0x00, 0x00, 0x06, 0x71, 0x04, (byte)'c', (byte)'r', (byte)'e', (byte)'d', 0x00],
            LastCommand(connection));
    }

    [Fact]
    public async Task ChangeCredentialPasswordAsync_SendsLabelThenCurrentThenNewPassword()
    {
        using var current = CredentialPassword.FromUtf8("old"u8);
        using var replacement = CredentialPassword.FromUtf8("new"u8);
        using var connection = CreateInitializedConnection(OkResponse());
        await using var session = await CreateSessionAsync(connection);

        await session.ChangeCredentialPasswordAsync("cred", current, replacement, Ct);

        Assert.Equal([
            0x71, 0x04, (byte)'c', (byte)'r', (byte)'e', (byte)'d',
            0x73, 0x10, (byte)'o', (byte)'l', (byte)'d', .. new byte[13],
            0x73, 0x10, (byte)'n', (byte)'e', (byte)'w', .. new byte[13]
        ], CommandData(LastCommand(connection)).ToArray());
    }

    [Fact]
    public async Task ChangeCredentialPasswordAdminAsync_SendsLabelThenManagementKeyThenNewPassword()
    {
        using var replacement = CredentialPassword.FromUtf8("new"u8);
        using var connection = CreateInitializedConnection(OkResponse());
        await using var session = await CreateSessionAsync(connection);

        await session.ChangeCredentialPasswordAdminAsync(Sequence(0x10, 16), "cred", replacement, Ct);

        Assert.Equal([
            0x71, 0x04, (byte)'c', (byte)'r', (byte)'e', (byte)'d',
            0x7B, 0x10, .. Sequence(0x10, 16),
            0x73, 0x10, (byte)'n', (byte)'e', (byte)'w', .. new byte[13]
        ], CommandData(LastCommand(connection)).ToArray());
    }

    [Theory]
    [InlineData("PutSymmetric", 0x01)]
    [InlineData("PutAsymmetric", 0x01)]
    [InlineData("Generate", 0x01)]
    [InlineData("Delete", 0x02)]
    [InlineData("CalculateSymmetric", 0x03)]
    [InlineData("CalculateAsymmetric", 0x03)]
    [InlineData("GetChallenge", 0x04)]
    [InlineData("PutManagementKey", 0x08)]
    [InlineData("ChangePassword", 0x0B)]
    [InlineData("ChangePasswordAdmin", 0x0B)]
    public async Task SecretCarryingCommand_IsClearedAfterTheDeviceResponds(string operation, byte ins)
    {
        using var connection = CreateInitializedConnection();
        await using var session = await CreateSessionAsync(connection);
        var backend = new CapturingBackend(operation.StartsWith("Calculate", StringComparison.Ordinal)
            ? SessionKeyResponse()
            : OkResponse());
        SetBackend(session, backend);

        await RunAsync(session, operation);

        Assert.Equal(ins, backend.Ins);
        Assert.Contains(backend.SentData, value => value != 0);
        Assert.All(backend.Data.ToArray(), value => Assert.Equal(0, value));
    }

    [Fact]
    public async Task SecretCarryingCommand_IsClearedWhenTheDeviceRejectsIt()
    {
        using var connection = CreateInitializedConnection();
        await using var session = await CreateSessionAsync(connection);
        var backend = new CapturingBackend([0x63, 0xC2]);
        SetBackend(session, backend);

        await Assert.ThrowsAsync<HsmAuthAuthenticationException>(() => RunAsync(session, "PutSymmetric"));

        Assert.Contains(backend.SentData, value => value != 0);
        Assert.All(backend.Data.ToArray(), value => Assert.Equal(0, value));
    }

    [Fact]
    public async Task ListCredentialsAsync_EmptyResponse_ReturnsNoCredentials()
    {
        using var connection = CreateInitializedConnection(OkResponse());
        await using var session = await CreateSessionAsync(connection);

        Assert.Empty(await session.ListCredentialsAsync(Ct));
    }

    [Theory]
    [InlineData("72052601")] // Value shorter than its length.
    [InlineData("72")] // Missing length.
    [InlineData("7280")] // Indefinite length.
    public async Task ListCredentialsAsync_MalformedTlv_ThrowsBadResponseException(string malformedHex)
    {
        using var connection = CreateInitializedConnection([
            0x72, 0x04, 0x26, 0x01, (byte)'a', 8,
            .. Convert.FromHexString(malformedHex), 0x90, 0x00]);
        await using var session = await CreateSessionAsync(connection);

        var exception = await Assert.ThrowsAsync<BadResponseException>(() => session.ListCredentialsAsync(Ct));
        Assert.IsType<FormatException>(exception.InnerException);
    }

    [Theory]
    [InlineData("7A807903050800")] // Malformed element before the version.
    [InlineData("790305")] // Truncated version value.
    public async Task CreateAsync_MalformedSelectVersionMetadata_CreatesSession(string selectHex)
    {
        using var connection = new RecordingSmartCardConnection([
            [.. Convert.FromHexString(selectHex), 0x90, 0x00],
            OkResponse()]);
        await using var session = await HsmAuthSession.CreateAsync(connection, cancellationToken: Ct);

        Assert.Empty(await session.ListCredentialsAsync(Ct));
    }

    [Theory]
    [InlineData("7903050800", 5, 8, 0)]
    [InlineData("01010079030507017A00", 5, 7, 1)] // Other elements around the version.
    [InlineData("79030506007903050800", 5, 6, 0)] // The first version element wins.
    [InlineData("790305060072", 5, 6, 0)] // A malformed element after the version is not read.
    public void ReadVersion_ReturnsTheFirstThreeByteVersion(string selectHex, int major, int minor, int patch)
    {
        var version = HsmAuthBackend.ReadVersion(Convert.FromHexString(selectHex));

        Assert.Equal(new FirmwareVersion(major, minor, patch), version);
    }

    [Theory]
    [InlineData("")]
    [InlineData("7A0101")] // No version element.
    [InlineData("79020508")] // Wrong length.
    [InlineData("790305")] // Truncated value.
    [InlineData("7A807903050800")] // Malformed element before the version.
    public void ReadVersion_WithoutAReadableVersion_ReturnsNull(string selectHex)
    {
        Assert.Null(HsmAuthBackend.ReadVersion(Convert.FromHexString(selectHex)));
    }

    private static Task RunAsync(HsmAuthSession session, string operation)
    {
        byte[] managementKey = Sequence(0x10, 16);
        var password = CredentialPassword.FromUtf8("pass"u8);
        return operation switch
        {
            "PutSymmetric" => session.PutCredentialSymmetricAsync(managementKey, "cred", Sequence(0x20, 16),
                Sequence(0x30, 16), password, cancellationToken: Ct),
            "PutAsymmetric" => PutAsymmetricAsync(session, managementKey, password),
            "Generate" => session.GenerateCredentialAsymmetricAsync(managementKey, "cred", password,
                cancellationToken: Ct),
            "Delete" => session.DeleteCredentialAsync(managementKey, "cred", Ct),
            "CalculateSymmetric" => DisposeKeysAsync(session.CalculateSessionKeysSymmetricAsync("cred",
                Sequence(0x40, 16), password, Sequence(0x50, 8), Ct)),
            "CalculateAsymmetric" => DisposeKeysAsync(session.CalculateSessionKeysAsymmetricAsync("cred",
                Sequence(0x01, 130), HsmAuthSessionByteLevelTests.P256PublicKey(), password, Sequence(0x50, 8), Ct)),
            "GetChallenge" => session.GetChallengeAsync("cred", password, Ct),
            "PutManagementKey" => session.PutManagementKeyAsync(managementKey, Sequence(0x20, 16), Ct),
            "ChangePassword" => session.ChangeCredentialPasswordAsync("cred", password,
                CredentialPassword.FromUtf8("new"u8), Ct),
            "ChangePasswordAdmin" => session.ChangeCredentialPasswordAdminAsync(managementKey, "cred", password, Ct),
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, null)
        };
    }

    private static async Task DisposeKeysAsync(Task<SessionKeys> calculation) => (await calculation).Dispose();

    private static async Task PutAsymmetricAsync(HsmAuthSession session, byte[] managementKey, CredentialPassword password)
    {
        using var privateKey = ECPrivateKey.CreateFromValue(Sequence(0x60, 32), KeyType.P256);
        await session.PutCredentialAsymmetricAsync(managementKey, "cred", privateKey, password, cancellationToken: Ct);
    }

    private static Task<HsmAuthSession> CreateSessionAsync(RecordingSmartCardConnection connection) =>
        HsmAuthSession.CreateAsync(connection, new SessionCreationOptions { FirmwareVersionOverride = AllFeatures }, Ct);

    private static void SetBackend(HsmAuthSession session, IHsmAuthBackend backend)
    {
        var field = typeof(HsmAuthSession).GetField("_backend", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Missing applet backend.");
        field.SetValue(session, backend);
    }

    private static RecordingSmartCardConnection CreateInitializedConnection(params byte[][] trailingResponses) =>
        new([OkResponse(), .. trailingResponses]);

    private static byte[] LastCommand(RecordingSmartCardConnection connection) =>
        connection.TransmittedCommands[^1];

    // Short APDU format: CLA INS P1 P2 Lc Data; the recorder reports SupportsExtendedApdu=false.
    private static ReadOnlySpan<byte> CommandData(byte[] command) => command.AsSpan(5, command[4]);

    private static byte[] OkResponse() => [0x90, 0x00];

    private static byte[] SessionKeyResponse() =>
        [.. Sequence(0xA0, 16), .. Sequence(0xB0, 16), .. Sequence(0xC0, 16), 0x90, 0x00];

    private static byte[] Sequence(byte start, int length)
    {
        var bytes = new byte[length];
        for (var i = 0; i < bytes.Length; i++)
            bytes[i] = (byte)(start + i);

        return bytes;
    }

    /// <summary>Keeps the command data the session sent, to check that the session clears it afterward.</summary>
    private sealed class CapturingBackend(byte[] response) : IHsmAuthBackend
    {
        public byte Ins { get; private set; }

        public ReadOnlyMemory<byte> Data { get; private set; }

        public byte[] SentData { get; private set; } = [];

        public Task<ReadOnlyMemory<byte>> SelectAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The operation must not reinitialize the applet.");

        public Task<ApduResponse> SendAsync(ApduCommand command, bool throwOnError, CancellationToken cancellationToken)
        {
            Ins = command.Ins;
            Data = command.Data;
            SentData = command.Data.ToArray();
            var apduResponse = new ApduResponse(response.ToArray());
            if (throwOnError && !apduResponse.IsOK())
                throw ApduException.FromResponse(apduResponse, command, "Scripted failure");

            return Task.FromResult(apduResponse);
        }
    }
}