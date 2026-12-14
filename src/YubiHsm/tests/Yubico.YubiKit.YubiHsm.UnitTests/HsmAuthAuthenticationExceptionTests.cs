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

using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Sessions;
using Yubico.YubiKit.Tests.Shared;
namespace Yubico.YubiKit.YubiHsm.UnitTests;

/// <summary>
///     Checks typed retry-count translation for nine enrollment, deletion, management-key,
///     password-change and calculation paths using recorded 0x63Cx responses.
///     GET_CHALLENGE uses the general APDU error path and is outside this suite's operation coverage.
/// </summary>
public class HsmAuthAuthenticationExceptionTests
{
    [Fact]
    public void HsmAuthAuthenticationException_IsApduException_ForBackwardCompatibleCatchSites()
    {
        var exception = new HsmAuthAuthenticationException(unchecked((short)0x63C3), 3, "test");

        Assert.IsAssignableFrom<ApduException>(exception);
    }

    [Fact]
    public void Constructor_CarriesStatusWordAndRetries()
    {
        var exception = new HsmAuthAuthenticationException(unchecked((short)0x63C3), 3, "test");

        Assert.Equal(unchecked((short)0x63C3), exception.StatusWord);
        Assert.Equal(3, exception.RetriesRemaining);
        Assert.Equal("test", exception.Message);
    }

    [Fact]
    public void Constructor_SuccessStatusWord_ThrowsArgumentOutOfRangeException()
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() =>
            new HsmAuthAuthenticationException(SWConstants.Success, 3, "test"));

        Assert.Equal("sw", error.ParamName);
    }

    [Fact]
    public async Task PutCredentialSymmetricAsync_WhenManagementKeyRetryFailure_ExposesRetriesRemainingWithoutMessageParsing()
    {
        using var password = CredentialPassword.FromUtf8("pass"u8);
        // SW 63C4: management-key verification failed for a credential operation,
        // 4 attempts remaining.
        var connection = CreateInitializedConnection([0x63, 0xC4]);
        await using var session = await HsmAuthSession.CreateAsync(
            connection,
            options: new SessionCreationOptions { FirmwareVersionOverride = new FirmwareVersion(5, 4, 3) },
            cancellationToken: TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<HsmAuthAuthenticationException>(() => session.PutCredentialSymmetricAsync(
            Sequence(0x10, 16),
            "cred",
            Sequence(0x20, 16),
            Sequence(0x30, 16),
            password,
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(4, exception.RetriesRemaining);
        Assert.Equal(unchecked((short)0x63C4), exception.StatusWord);
    }

    [Fact]
    public async Task PutManagementKeyAsync_WhenCurrentManagementKeyRetryFailure_ExposesRetriesRemaining()
    {
        // SW 63C1: management-key rotation failed, 1 attempt left.
        var connection = CreateInitializedConnection([0x63, 0xC1]);
        await using var session = await HsmAuthSession.CreateAsync(
            connection,
            options: new SessionCreationOptions { FirmwareVersionOverride = new FirmwareVersion(5, 4, 3) },
            cancellationToken: TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<HsmAuthAuthenticationException>(() => session.PutManagementKeyAsync(
            Sequence(0x10, 16),
            Sequence(0x20, 16),
            TestContext.Current.CancellationToken));

        Assert.Equal(1, exception.RetriesRemaining);
        Assert.Equal(unchecked((short)0x63C1), exception.StatusWord);
    }

    [Fact]
    public async Task CalculateSessionKeysSymmetricAsync_WhenCredentialPasswordRetryFailure_ExposesRetriesRemaining()
    {
        using var password = CredentialPassword.FromUtf8("pass"u8);
        // SW 63C6: credential-password verification failed calculating session keys,
        // 6 attempts remaining.
        var connection = CreateInitializedConnection([0x63, 0xC6]);
        await using var session = await HsmAuthSession.CreateAsync(
            connection,
            options: new SessionCreationOptions { FirmwareVersionOverride = new FirmwareVersion(5, 4, 3) },
            cancellationToken: TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<HsmAuthAuthenticationException>(() => session.CalculateSessionKeysSymmetricAsync(
            "cred",
            Sequence(0x40, 16),
            password,
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(6, exception.RetriesRemaining);
        Assert.Equal(unchecked((short)0x63C6), exception.StatusWord);
    }

    [Fact]
    public async Task ChangeCredentialPasswordAsync_WhenCurrentPasswordRetryFailure_ExposesRetriesRemaining()
    {
        using var newPassword = CredentialPassword.FromUtf8("newpass"u8);
        using var currentPassword = CredentialPassword.FromUtf8("oldpass"u8);
        // SW 63C0: credential password change failed, 0 attempts remaining.
        var connection = CreateInitializedConnection([0x63, 0xC0]);
        await using var session = await HsmAuthSession.CreateAsync(
            connection,
            options: new SessionCreationOptions { FirmwareVersionOverride = new FirmwareVersion(5, 8, 0) },
            cancellationToken: TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<HsmAuthAuthenticationException>(() => session.ChangeCredentialPasswordAsync(
            "cred",
            currentPassword,
            newPassword,
            TestContext.Current.CancellationToken));

        Assert.Equal(0, exception.RetriesRemaining);
        Assert.Equal(unchecked((short)0x63C0), exception.StatusWord);
    }

    [Fact]
    public async Task PutCredentialAsymmetricAsync_WhenManagementKeyRetryFailure_ExposesRetriesRemaining()
    {
        using var password = CredentialPassword.FromUtf8("pass"u8);
        // SW 63C3: management-key verification failed for an asymmetric PUT, 3 attempts remaining.
        var connection = CreateInitializedConnection([0x63, 0xC3]);
        await using var session = await HsmAuthSession.CreateAsync(
            connection,
            options: new SessionCreationOptions { FirmwareVersionOverride = new FirmwareVersion(5, 6, 0) },
            cancellationToken: TestContext.Current.CancellationToken);
        using var privateKey = ECPrivateKey.CreateFromValue(Sequence(0x20, 32), KeyType.P256);

        var exception = await Assert.ThrowsAsync<HsmAuthAuthenticationException>(() => session.PutCredentialAsymmetricAsync(
            Sequence(0x10, 16),
            "cred",
            privateKey,
            password,
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(3, exception.RetriesRemaining);
        Assert.Equal(unchecked((short)0x63C3), exception.StatusWord);
        Assert.Contains("Management key verification failed", exception.Message);
    }

    [Fact]
    public async Task GenerateCredentialAsymmetricAsync_WhenManagementKeyRetryFailure_ExposesRetriesRemaining()
    {
        using var password = CredentialPassword.FromUtf8("pass"u8);
        // SW 63C7: management-key verification failed for asymmetric GENERATE, 7 attempts remaining.
        var connection = CreateInitializedConnection([0x63, 0xC7]);
        await using var session = await HsmAuthSession.CreateAsync(
            connection,
            options: new SessionCreationOptions { FirmwareVersionOverride = new FirmwareVersion(5, 6, 0) },
            cancellationToken: TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<HsmAuthAuthenticationException>(() => session.GenerateCredentialAsymmetricAsync(
            Sequence(0x10, 16),
            "cred",
            password,
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(7, exception.RetriesRemaining);
        Assert.Equal(unchecked((short)0x63C7), exception.StatusWord);
        Assert.Contains("Management key verification failed", exception.Message);
    }

    [Fact]
    public async Task ChangeCredentialPasswordAdminAsync_WhenManagementKeyRetryFailure_ExposesRetriesRemaining()
    {
        using var newPassword = CredentialPassword.FromUtf8("newpass"u8);
        // SW 63C2: management-key verification failed for admin password change, 2 attempts remaining.
        var connection = CreateInitializedConnection([0x63, 0xC2]);
        await using var session = await HsmAuthSession.CreateAsync(
            connection,
            options: new SessionCreationOptions { FirmwareVersionOverride = new FirmwareVersion(5, 8, 0) },
            cancellationToken: TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<HsmAuthAuthenticationException>(() => session.ChangeCredentialPasswordAdminAsync(
            Sequence(0x10, 16),
            "cred",
            newPassword,
            TestContext.Current.CancellationToken));

        Assert.Equal(2, exception.RetriesRemaining);
        Assert.Equal(unchecked((short)0x63C2), exception.StatusWord);
        Assert.Contains("Management key verification failed", exception.Message);
    }

    [Fact]
    public async Task CalculateSessionKeysAsymmetricAsync_WhenCredentialPasswordRetryFailure_ExposesRetriesRemaining()
    {
        using var password = CredentialPassword.FromUtf8("pass"u8);
        // SW 63C5: credential-password verification failed calculating asymmetric session keys
        // with 5 attempts remaining.
        var connection = CreateInitializedConnection([0x63, 0xC5]);
        await using var session = await HsmAuthSession.CreateAsync(
            connection,
            options: new SessionCreationOptions { FirmwareVersionOverride = new FirmwareVersion(5, 6, 0) },
            cancellationToken: TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<HsmAuthAuthenticationException>(() => session.CalculateSessionKeysAsymmetricAsync(
            "cred",
            Sequence(0x40, 130),
            HsmAuthSessionByteLevelTests.P256PublicKey(),
            password,
            Sequence(0x70, 8),
            TestContext.Current.CancellationToken));

        Assert.Equal(5, exception.RetriesRemaining);
        Assert.Equal(unchecked((short)0x63C5), exception.StatusWord);
        Assert.Contains("Invalid credential password", exception.Message);
    }

    [Fact]
    public async Task PutCredentialDerivedAsync_WhenManagementKeyRetryFailure_ExposesRetriesRemaining()
    {
        using var password = CredentialPassword.FromUtf8("pass"u8);
        // Synthetic SW 63C9 exercises nibble extraction beyond the applet's documented eight initial
        // retries. The derived operation delegates to the symmetric PUT path after deriving keys;
        // this assertion checks that the delegation preserves typed retry information.
        var connection = CreateInitializedConnection([0x63, 0xC9]);
        await using var session = await HsmAuthSession.CreateAsync(
            connection,
            options: new SessionCreationOptions { FirmwareVersionOverride = new FirmwareVersion(5, 4, 3) },
            cancellationToken: TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<HsmAuthAuthenticationException>(() => session.PutCredentialDerivedAsync(
            Sequence(0x10, 16),
            "cred",
            "derivationPassword"u8.ToArray(),
            password,
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(9, exception.RetriesRemaining);
        Assert.Equal(unchecked((short)0x63C9), exception.StatusWord);
        Assert.Contains("Management key verification failed", exception.Message);
    }

    private static RecordingSmartCardConnection CreateInitializedConnection(params byte[][] trailingResponses) =>
        new([[0x90, 0x00], .. trailingResponses]);

    private static byte[] Sequence(byte start, int length)
    {
        var bytes = new byte[length];
        for (var i = 0; i < bytes.Length; i++)
            bytes[i] = (byte)(start + i);

        return bytes;
    }
}