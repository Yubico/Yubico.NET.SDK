// Copyright 2026 Yubico AB
// Licensed under the Apache License, Version 2.0.

using System.Security.Cryptography;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Tests.Shared;
using Yubico.YubiKit.Tests.Shared.Infrastructure;
using Yubico.YubiKit.YubiHsm.IntegrationTests.TestExtensions;

namespace Yubico.YubiKit.YubiHsm.IntegrationTests;

/// <summary>
///     Integration tests for the YubiHSM Auth applet.
///     All tests require a physical YubiKey with firmware 5.4.3+.
/// </summary>
public class HsmAuthSessionTests
{
    // Each call creates an independent timeout so later operations start with their own deadline.
    private static CancellationToken NewToken(int timeoutSeconds = 30) =>
        new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds)).Token;

    // Default management key (all zeros after reset)
    private static ReadOnlyMemory<byte> DefaultManagementKey => new byte[16];

    // Fixed test fixture for management-key rotation. Device acceptance is established by the
    // operation in this test; firmware labels alone provide no key-complexity guarantee.
    private static ReadOnlyMemory<byte> ComplexManagementKey => new byte[]
    {
        0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08,
        0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08
    };

    private const string TestLabel = "test-credential";

    // ─── Reset and List ──────────────────────────────────────────────────────────

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard, MinFirmware = "5.4.3")]
    public async Task ResetAsync_ThenList_ReturnsEmptyList(YubiKeyTestState state) =>
        await state.WithHsmAuthSessionAsync(
            async session =>
            {
                var credentials = await session.ListCredentialsAsync(NewToken());
                Assert.Empty(credentials);
            },
            resetBeforeUse: true,
            cancellationToken: NewToken());

    // ─── Put Symmetric → List → Delete → List ───────────────────────────────────

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard, MinFirmware = "5.4.3")]
    public async Task PutSymmetric_ListDeleteList_RoundTrip(YubiKeyTestState state) =>
        await state.WithHsmAuthSessionAsync(
            async session =>
            {
                using var password = CredentialPassword.FromUtf8("password"u8);
                // Put a symmetric credential
                var keyEnc = RandomNumberGenerator.GetBytes(16);
                var keyMac = RandomNumberGenerator.GetBytes(16);

                try
                {
                    await session.PutCredentialSymmetricAsync(
                        DefaultManagementKey,
                        TestLabel,
                        keyEnc,
                        keyMac,
                        password,
                        cancellationToken: NewToken());

                    // List should contain exactly one credential
                    var credentials = await session.ListCredentialsAsync(NewToken());
                    Assert.Single(credentials);
                    Assert.Equal(TestLabel, credentials[0].Label);
                    Assert.Equal(HsmAuthAlgorithm.Aes128YubicoAuthentication, credentials[0].Algorithm);

                    // Delete it
                    await session.DeleteCredentialAsync(DefaultManagementKey, TestLabel, NewToken());

                    // List should now be empty
                    var credentialsAfterDelete = await session.ListCredentialsAsync(NewToken());
                    Assert.Empty(credentialsAfterDelete);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(keyEnc);
                    CryptographicOperations.ZeroMemory(keyMac);
                }
            },
            resetBeforeUse: true,
            cancellationToken: NewToken());

    // ─── Put Derived → Verify Algorithm ──────────────────────────────────────────

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard, MinFirmware = "5.4.3")]
    public async Task PutDerived_VerifyAlgorithm_IsAes128(YubiKeyTestState state) =>
        await state.WithHsmAuthSessionAsync(
            async session =>
            {
                using var password = CredentialPassword.FromUtf8("password"u8);
                await session.PutCredentialDerivedAsync(
                    DefaultManagementKey,
                    TestLabel,
                    "my-derivation-password"u8.ToArray(),
                    password,
                    cancellationToken: NewToken());

                var credentials = await session.ListCredentialsAsync(NewToken());
                Assert.Single(credentials);
                Assert.Equal(HsmAuthAlgorithm.Aes128YubicoAuthentication, credentials[0].Algorithm);
            },
            resetBeforeUse: true,
            cancellationToken: NewToken());

    // ─── Change Management Key Round-Trip ────────────────────────────────────────

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard, MinFirmware = "5.4.3")]
    public async Task PutManagementKey_RoundTrip_CanUseNewKey(YubiKeyTestState state) =>
        await state.WithHsmAuthSessionAsync(
            async session =>
            {
                using var password = CredentialPassword.FromUtf8("password"u8);
                // Use the fixed rotation fixture and verify that it authorizes the following PUT.
                var newKey = ComplexManagementKey.ToArray();
                try
                {
                    // Change from default to new key
                    await session.PutManagementKeyAsync(DefaultManagementKey, newKey, NewToken());

                    // Use the new key to store a credential (proves the key was changed)
                    var keyEnc = RandomNumberGenerator.GetBytes(16);
                    var keyMac = RandomNumberGenerator.GetBytes(16);
                    try
                    {
                        await session.PutCredentialSymmetricAsync(
                            newKey,
                            TestLabel,
                            keyEnc,
                            keyMac,
                            password,
                            cancellationToken: NewToken());

                        var credentials = await session.ListCredentialsAsync(NewToken());
                        Assert.Single(credentials);
                    }
                    finally
                    {
                        CryptographicOperations.ZeroMemory(keyEnc);
                        CryptographicOperations.ZeroMemory(keyMac);
                    }
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(newKey);
                }
            },
            resetBeforeUse: true,
            cancellationToken: NewToken());

    // ─── Get Retries == 8 After Reset ────────────────────────────────────────────

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard, MinFirmware = "5.4.3")]
    public async Task GetManagementKeyRetries_AfterReset_Returns8(YubiKeyTestState state) =>
        await state.WithHsmAuthSessionAsync(
            async session =>
            {
                var retries = await session.GetManagementKeyRetriesAsync(NewToken());
                Assert.Equal(8, retries);
            },
            resetBeforeUse: true,
            cancellationToken: NewToken());

    // ─── Calculate Session Keys Symmetric → 48 bytes ─────────────────────────────

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard, MinFirmware = "5.4.3")]
    public async Task CalculateSessionKeysSymmetric_Returns48Bytes(YubiKeyTestState state) =>
        await state.WithHsmAuthSessionAsync(
            async session =>
            {
                using var password = CredentialPassword.FromUtf8("password"u8);
                // Use synthetic context to exercise applet calculation and returned key lengths.
                // A live authenticated HSM flow additionally supplies its challenge and cryptogram.
                var keyEnc = RandomNumberGenerator.GetBytes(16);
                var keyMac = RandomNumberGenerator.GetBytes(16);
                var context = RandomNumberGenerator.GetBytes(16);

                try
                {
                    await session.PutCredentialSymmetricAsync(
                        DefaultManagementKey,
                        TestLabel,
                        keyEnc,
                        keyMac,
                        password,
                        cancellationToken: NewToken());

                    // Omit the optional card cryptogram for this isolated applet calculation.
                    using var keys = await session.CalculateSessionKeysSymmetricAsync(
                        TestLabel,
                        context,
                        password,
                        cancellationToken: NewToken());

                    // Each key is 16 bytes
                    Assert.Equal(16, keys.SEnc.Length);
                    Assert.Equal(16, keys.SMac.Length);
                    Assert.Equal(16, keys.SRmac.Length);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(keyEnc);
                    CryptographicOperations.ZeroMemory(keyMac);
                    CryptographicOperations.ZeroMemory(context);
                }
            },
            resetBeforeUse: true,
            cancellationToken: NewToken());

    // ─── Version-Gated: Generate Asymmetric + Get Public Key (5.6.0+) ────────────

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard, MinFirmware = "5.6.0")]
    public async Task GenerateAsymmetric_GetPublicKey_Returns65Bytes(YubiKeyTestState state) =>
        await state.WithHsmAuthSessionAsync(
            async session =>
            {
                using var password = CredentialPassword.FromUtf8("password"u8);
                await session.GenerateCredentialAsymmetricAsync(
                    DefaultManagementKey,
                    TestLabel,
                    password,
                    cancellationToken: NewToken());

                var credentials = await session.ListCredentialsAsync(NewToken());
                Assert.Single(credentials);
                Assert.Equal(HsmAuthAlgorithm.EcP256YubicoAuthentication, credentials[0].Algorithm);

                // Get public key - should be 65 bytes (uncompressed EC point)
                var publicKey = await session.GetPublicKeyAsync(TestLabel, NewToken());
                Assert.Equal(65, publicKey.PublicPoint.Length);
                Assert.Equal(0x04, publicKey.PublicPoint.Span[0]); // Uncompressed point marker
            },
            resetBeforeUse: true,
            cancellationToken: NewToken());

    // ─── Version-Gated: Change Credential Password (5.8.0+) ─────────────────────

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard, MinFirmware = "5.8.0")]
    public async Task ChangeCredentialPassword_ThenCalculate_Succeeds(YubiKeyTestState state) =>
        await state.WithHsmAuthSessionAsync(
            async session =>
            {
                using var password = CredentialPassword.FromUtf8("password"u8);
                // Store a credential with the original password
                var keyEnc = RandomNumberGenerator.GetBytes(16);
                var keyMac = RandomNumberGenerator.GetBytes(16);
                var context = RandomNumberGenerator.GetBytes(16);

                try
                {
                    await session.PutCredentialSymmetricAsync(
                        DefaultManagementKey,
                        TestLabel,
                        keyEnc,
                        keyMac,
                        password,
                        cancellationToken: NewToken());

                    // Device selection uses metadata; the operation also checks the session's
                    // resolved 5.8.0 feature policy. Preserve an applet rejection for diagnosis
                    // against the transmitted command and actual applet version.
                    using var newPassword = CredentialPassword.FromUtf8("new-password"u8);
                    await session.ChangeCredentialPasswordAsync(
                        TestLabel,
                        password,
                        newPassword,
                        NewToken());

                    // Assert that calculation with the replacement password returns a 16-byte S-ENC.
                    // The synthetic context and omitted cryptogram keep this an applet-only check.
                    using var keys = await session.CalculateSessionKeysSymmetricAsync(
                        TestLabel,
                        context,
                        newPassword,
                        cancellationToken: NewToken());

                    Assert.Equal(16, keys.SEnc.Length);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(keyEnc);
                    CryptographicOperations.ZeroMemory(keyMac);
                    CryptographicOperations.ZeroMemory(context);
                }
            },
            resetBeforeUse: true,
            cancellationToken: NewToken());

    // ─── Touch-Required Tests ────────────────────────────────────────────────────
    // This case reads the stored touch flag. Physical CALCULATE/touch enforcement needs a separate flow.

    [SkippableTheory]
    [WithYubiKey(ConnectionType = ConnectionType.SmartCard, MinFirmware = "5.4.3")]
    [Trait("Category", "RequiresUserPresence")]
    public async Task PutSymmetric_WithTouch_CredentialListShowsTouchRequired(YubiKeyTestState state) =>
        await state.WithHsmAuthSessionAsync(
            async session =>
            {
                using var password = CredentialPassword.FromUtf8("password"u8);
                var keyEnc = RandomNumberGenerator.GetBytes(16);
                var keyMac = RandomNumberGenerator.GetBytes(16);

                try
                {
                    await session.PutCredentialSymmetricAsync(
                        DefaultManagementKey,
                        TestLabel,
                        keyEnc,
                        keyMac,
                        password,
                        requireTouch: true,
                        cancellationToken: NewToken());

                    var credentials = await session.ListCredentialsAsync(NewToken());
                    Assert.Single(credentials);
                    Assert.True(credentials[0].IsTouchRequired);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(keyEnc);
                    CryptographicOperations.ZeroMemory(keyMac);
                }
            },
            resetBeforeUse: true,
            cancellationToken: NewToken());
}