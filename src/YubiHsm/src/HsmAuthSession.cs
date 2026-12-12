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

using Microsoft.Extensions.Logging;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Protocols.SmartCard.Scp;
using Yubico.YubiKit.Core.Sessions;
using Yubico.YubiKit.Core.Transports.SmartCard;
using Yubico.YubiKit.Core.Utilities;
using Yubico.YubiKit.YubiHsm.Backend;

namespace Yubico.YubiKit.YubiHsm;

/// <summary>
///     Entry point for interacting with the YubiHSM Auth applet on a YubiKey.
///     Stores credentials used to authenticate to YubiHSM 2 hardware security modules.
/// </summary>
public sealed class HsmAuthSession : ApplicationSession, IHsmAuthSession
{
    /// <summary>Firmware feature gates for <see cref="HsmAuthSession"/> operations.</summary>
    /// <remarks>
    ///     Pass a gate to <see cref="ApplicationSession.IsSupported(Feature)"/> to check known firmware
    ///     compatibility. A positive result does not guarantee the operation succeeds; operations enforce
    ///     their own prerequisites.
    /// </remarks>
    public static class Features
    {
        /// <summary>Describes the base applet firmware floor, 5.4.3.</summary>
        public static Feature HsmAuth { get; } = new("YubiHSM Auth", 5, 4, 3);

        /// <summary>Gates asymmetric credential operations at version 5.6.0.</summary>
        public static Feature Asymmetric { get; } = new("Asymmetric credentials", 5, 6, 0);

        /// <summary>Gates challenge retrieval at version 5.6.0.</summary>
        public static Feature GetChallenge { get; } = new("Get challenge", 5, 6, 0);

        /// <summary>Gates user and administrator credential-password changes at version 5.8.0.</summary>
        public static Feature PasswordChange { get; } = new("Credential password change", 5, 8, 0);

        /// <summary>Controls transmission of a supplied challenge password from version 5.7.1.</summary>
        public static Feature GetChallengeWithPassword { get; } = new("Get challenge with password", 5, 7, 1);
    }

    // APDU instruction bytes
    internal const byte InsPut = 0x01;
    internal const byte InsDelete = 0x02;
    internal const byte InsCalculate = 0x03;
    internal const byte InsGetChallenge = 0x04;
    internal const byte InsList = 0x05;
    internal const byte InsReset = 0x06;
    internal const byte InsPutManagementKey = 0x08;
    internal const byte InsGetManagementKeyRetries = 0x09;
    internal const byte InsGetPublicKey = 0x0A;
    internal const byte InsChangeCredentialPassword = 0x0B;

    // TLV tags
    internal const byte TagLabel = 0x71;
    internal const byte TagLabelList = 0x72;
    internal const byte TagCredentialPassword = 0x73;
    internal const byte TagAlgorithm = 0x74;
    internal const byte TagKeyEnc = 0x75;
    internal const byte TagKeyMac = 0x76;
    internal const byte TagContext = 0x77;
    internal const byte TagResponse = 0x78;
    internal const byte TagVersion = 0x79;
    internal const byte TagTouch = 0x7A;
    internal const byte TagManagementKey = 0x7B;
    internal const byte TagPublicKey = 0x7C;
    internal const byte TagPrivateKey = 0x7D;

    // Reset P1/P2
    private const byte ResetP1 = 0xDE;
    private const byte ResetP2 = 0xAD;

    // Management key length
    internal const int ManagementKeyLength = 16;

    // EC P256 key lengths
    internal const int EcP256PublicKeyLength = 65; // 0x04 + x[32] + y[32]

    internal const int SymmetricContextLength = 16; // host challenge[8] + HSM challenge[8]
    internal const int AsymmetricContextLength = EcP256PublicKeyLength * 2;

    // Label constraints
    internal const int MinLabelLength = 1;
    internal const int MaxLabelLength = 64;

    // PBKDF2 derivation constants
    internal const int Pbkdf2Iterations = 10_000;
    internal static ReadOnlySpan<byte> Pbkdf2Salt => "Yubico"u8;
    internal const int Pbkdf2DerivedKeyLength = 32;

    private IHsmAuthBackend _backend = null!;
    private readonly ProtocolConfiguration? _configuration;
    private readonly FirmwareVersion? _firmwareOverride;
    private readonly Func<DeviceInfo?>? _readCachedDeviceInfo;
    private readonly ScpKeyParameters? _scpKeyParameters;
    private bool _isEndingAfterRefreshFailure;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private HsmAuthSession(
        ISmartCardConnection connection,
        SessionCreationOptions? options,
        Func<DeviceInfo?>? readCachedDeviceInfo)
        : base(connection, options?.UserPresencePrompt)
    {
        ArgumentNullException.ThrowIfNull(connection);
        _configuration = options?.ProtocolConfiguration;
        _firmwareOverride = options?.FirmwareVersionOverride;
        _readCachedDeviceInfo = readCachedDeviceInfo;
        _scpKeyParameters = options?.ScpKeyParameters;
    }

    /// <summary>
    ///     Factory helper that creates and initializes a YubiHSM Auth session.
    /// </summary>
    /// <param name="connection">The borrowed SmartCard connection. The caller closes it after disposing the session.</param>
    /// <param name="options">
    ///     Optional session settings. A firmware override takes precedence over applet version detection.
    ///     Missing, unparseable or major-zero applet versions admit applet feature gates optimistically.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>An initialized <see cref="HsmAuthSession" />.</returns>
    /// <remarks>
    ///     An override does not skip required SELECT. Keep SCP parameters and their key/certificate owners alive through session disposal:
    ///     a confirmed reset uses them again to establish a new channel. Keep other borrowed inputs and
    ///     prompt services alive through complete public tasks,
    ///     including policy lookup, CALCULATE and callbacks, before disposing the session.
    /// </remarks>
    public static Task<HsmAuthSession> CreateAsync(
        ISmartCardConnection connection,
        SessionCreationOptions? options = null,
        CancellationToken cancellationToken = default) =>
        CreateAsync(connection, options, null, cancellationToken);

    internal static Task<HsmAuthSession> CreateAsync(
        ISmartCardConnection connection,
        SessionCreationOptions? options,
        Func<DeviceInfo?>? readCachedDeviceInfo,
        CancellationToken cancellationToken) =>
        ConstructInitializedAsync(
            connection,
            options,
            () => new HsmAuthSession(connection, options, readCachedDeviceInfo),
            (session, token) => session.InitializeAsync(token),
            cancellationToken);

    private async Task InitializeAsync(CancellationToken cancellationToken)
    {
        if (IsInitialized)
            return;

        var protocol = (ISmartCardProtocol)await PrepareProtocolAsync(_scpKeyParameters, cancellationToken)
            .ConfigureAwait(false);
        IHsmAuthBackend backend = new HsmAuthBackend(protocol);

        var selectResponse = await backend.SelectAsync(cancellationToken).ConfigureAwait(false);
        var (framingVersion, featureVersion) = ResolveFirmware(selectResponse);

        var effectiveProtocol = (ISmartCardProtocol)await ConfigureProtocolAsync(
                protocol,
                framingVersion,
                _configuration,
                _scpKeyParameters,
                cancellationToken,
                scpEligibilityFirmwareVersion: featureVersion)
            .ConfigureAwait(false);

        if (!ReferenceEquals(protocol, effectiveProtocol))
        {
            backend = new HsmAuthBackend(effectiveProtocol);
        }

        _backend = backend;
        FirmwareVersion = featureVersion;
    }

    private (FirmwareVersion Framing, FirmwareVersion FeatureVersion) ResolveFirmware(ReadOnlyMemory<byte> selectResponse)
    {
        var cachedInfo = ReadDeviceInfoWithoutOverride();
        var knownVersion = _firmwareOverride ?? cachedInfo?.FirmwareVersion;
        var knownFramingVersion = GetNumericVersion(knownVersion);
        var appletVersion = knownFramingVersion is null ? HsmAuthBackend.ReadVersion(selectResponse) : null;
        var version = knownVersion ?? appletVersion;
        var framing = knownFramingVersion ?? GetNumericVersion(appletVersion) ?? Features.HsmAuth.Version;
        var features = IsPrerelease(cachedInfo) ? new FirmwareVersion() : version ?? new FirmwareVersion();
        return (framing, features);
    }

    private static FirmwareVersion? GetNumericVersion(FirmwareVersion? version) =>
        version is { IsAlphaOrBeta: false } ? version : null;

    private DeviceInfo? ReadDeviceInfoWithoutOverride() =>
        _firmwareOverride is null ? _readCachedDeviceInfo?.Invoke() : null;

    private static bool IsPrerelease(DeviceInfo? deviceInfo) =>
        deviceInfo?.VersionQualifier is { Type: not VersionQualifierType.Final };

    /// <summary>
    ///     Validates and encodes a credential label to UTF-8 bytes.
    /// </summary>
    /// <param name="label">The label string.</param>
    /// <returns>The UTF-8 encoded label bytes.</returns>
    /// <exception cref="ArgumentException">Thrown when the label is empty or exceeds 64 UTF-8 bytes.</exception>
    internal static byte[] ValidateAndEncodeLabel(string label)
    {
        ArgumentException.ThrowIfNullOrEmpty(label);

        var encoded = Encoding.UTF8.GetBytes(label);

        if (encoded.Length > MaxLabelLength)
            throw new ArgumentException(
                $"Label UTF-8 encoding ({encoded.Length} bytes) exceeds maximum of {MaxLabelLength} bytes.",
                nameof(label));

        return encoded;
    }

    /// <summary>
    ///     Extracts the remaining management key retries from a 0x63Cx status word.
    /// </summary>
    /// <param name="sw">The status word from an APDU response.</param>
    /// <returns>The number of remaining retries, or <c>null</c> if the SW is not a retry indicator.</returns>
    internal static int? ExtractRetries(short sw) =>
        SWConstants.ExtractRetryCount(sw);

    // ─── IHsmAuthSession implementations ─────────────────────────────────────

    /// <inheritdoc />
    public async Task<IReadOnlyList<HsmAuthCredential>> ListCredentialsAsync(
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        var command = new ApduCommand { Ins = InsList };
        var response = await _backend.SendAsync(command, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return ParseCredentialList(response.Data.Span);
    }

    private static List<HsmAuthCredential> ParseCredentialList(ReadOnlySpan<byte> data)
    {
        var credentials = new List<HsmAuthCredential>();
        var reader = new TlvReader(data);
        while (reader.TryRead(out var element))
        {
            if (element.Tag != TagLabelList)
                continue;

            var value = element.Value;
            if (value.Length is < (MinLabelLength + 3) or > (MaxLabelLength + 3))
                throw new BadResponseException("LIST returned a credential record with an invalid label length.");

            var algorithm = (HsmAuthAlgorithm)value[0];
            var touchByte = value[1];
            bool? isTouchRequired = touchByte switch
            {
                0x00 => false,
                0x01 => true,
                _ => null
            };
            var labelBytes = value[2..^1]; // Everything except algorithm, touch, and retries-remaining
            var retriesRemaining = value[^1];
            var label = DecodeListedLabel(labelBytes);

            credentials.Add(new HsmAuthCredential(label, algorithm, retriesRemaining, isTouchRequired));
        }

        return credentials;
    }

    private static string DecodeListedLabel(ReadOnlySpan<byte> label)
    {
        try
        {
            return StrictUtf8.GetString(label);
        }
        catch (DecoderFallbackException)
        {
            throw new BadResponseException("LIST returned a credential label that is not valid UTF-8.");
        }
    }

    /// <inheritdoc />
    public async Task PutCredentialSymmetricAsync(
        ReadOnlyMemory<byte> managementKey,
        string label,
        ReadOnlyMemory<byte> keyEnc,
        ReadOnlyMemory<byte> keyMac,
        CredentialPassword credentialPassword,
        bool requireTouch = false,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ValidateManagementKey(managementKey.Span);
        var labelBytes = ValidateAndEncodeLabel(label);

        if (keyEnc.Length != HsmAuthAlgorithm.Aes128YubicoAuthentication.KeyLength)
            throw new ArgumentException(
                $"Encryption key must be {HsmAuthAlgorithm.Aes128YubicoAuthentication.KeyLength} bytes.",
                nameof(keyEnc));

        if (keyMac.Length != HsmAuthAlgorithm.Aes128YubicoAuthentication.KeyLength)
            throw new ArgumentException(
                $"MAC key must be {HsmAuthAlgorithm.Aes128YubicoAuthentication.KeyLength} bytes.",
                nameof(keyMac));

        ArgumentNullException.ThrowIfNull(credentialPassword);
        using var writer = new TlvWriter();
        writer.Write(TagManagementKey, managementKey.Span);
        writer.Write(TagLabel, labelBytes);
        writer.Write(TagAlgorithm, [(byte)HsmAuthAlgorithm.Aes128YubicoAuthentication]);
        writer.Write(TagKeyEnc, keyEnc.Span);
        writer.Write(TagKeyMac, keyMac.Span);
        writer.Write(TagCredentialPassword, credentialPassword.Bytes);
        writer.Write(TagTouch, [requireTouch ? (byte)0x01 : (byte)0x00]);

        var command = new ApduCommand { Ins = InsPut, Data = writer.WrittenMemory };
        await TransmitWithRetryCheckAsync(
            command, ThrowOnManagementKeyFailure, "PUT credential", cancellationToken);
    }

    /// <inheritdoc />
    public async Task PutCredentialDerivedAsync(
        ReadOnlyMemory<byte> managementKey,
        string label,
        ReadOnlyMemory<byte> derivationPassword,
        CredentialPassword credentialPassword,
        bool requireTouch = false,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        if (derivationPassword.IsEmpty)
            throw new ArgumentException(
                "Derivation password must not be empty.",
                nameof(derivationPassword));

        byte[]? derivedKey = null;
        try
        {
            derivedKey = DeriveKeys(derivationPassword);

            await PutCredentialSymmetricAsync(
                    managementKey,
                    label,
                    derivedKey.AsMemory(0, 16),
                    derivedKey.AsMemory(16, 16),
                    credentialPassword,
                    requireTouch,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            if (derivedKey is not null)
                CryptographicOperations.ZeroMemory(derivedKey);
        }
    }

    /// <inheritdoc />
    public async Task DeleteCredentialAsync(
        ReadOnlyMemory<byte> managementKey,
        string label,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ValidateManagementKey(managementKey.Span);
        var labelBytes = ValidateAndEncodeLabel(label);

        using var writer = new TlvWriter();
        writer.Write(TagManagementKey, managementKey.Span);
        writer.Write(TagLabel, labelBytes);

        var command = new ApduCommand { Ins = InsDelete, Data = writer.WrittenMemory };
        await TransmitWithRetryCheckAsync(
            command, ThrowOnManagementKeyFailure, "DELETE credential", cancellationToken);
    }

    /// <inheritdoc />
    public async Task<SessionKeys> CalculateSessionKeysSymmetricAsync(
        string label,
        ReadOnlyMemory<byte> context,
        CredentialPassword credentialPassword,
        ReadOnlyMemory<byte>? cardCryptogram = null,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(credentialPassword);
        ValidateContextLength(context, SymmetricContextLength);
        var labelBytes = ValidateAndEncodeLabel(label);

        UserPresenceNotification userPresenceNotification = CreateUserPresenceNotification(
            await GetUserPresenceContextAsync(label, UserPresenceOperations.YubiHsmAuth.CalculateSessionKeysSymmetric, cancellationToken).ConfigureAwait(false));

        using var writer = new TlvWriter();
        writer.Write(TagLabel, labelBytes);
        writer.Write(TagContext, context.Span);
        if (cardCryptogram is { } cc)
            writer.Write(TagResponse, cc.Span);
        writer.Write(TagCredentialPassword, credentialPassword.Bytes);

        var command = new ApduCommand { Ins = InsCalculate, Data = writer.WrittenMemory };
        return await CalculateSessionKeysAsync(
                command,
                userPresenceNotification,
                "CALCULATE symmetric session keys",
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<int> GetManagementKeyRetriesAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        var command = new ApduCommand { Ins = InsGetManagementKeyRetries };
        var response = await _backend.SendAsync(command, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        var data = response.Data.Span;
        return data.Length switch
        {
            1 => data[0],
            2 => BinaryPrimitives.ReadUInt16BigEndian(data),
            _ => throw new InvalidOperationException(
                $"Unexpected response length {data.Length} for GET_MANAGEMENT_KEY_RETRIES.")
        };
    }

    /// <inheritdoc />
    public async Task PutManagementKeyAsync(
        ReadOnlyMemory<byte> currentManagementKey,
        ReadOnlyMemory<byte> newManagementKey,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ValidateManagementKey(currentManagementKey.Span);
        ValidateManagementKey(newManagementKey.Span);

        // The applet expects the current key and then the new key, both under the management-key tag.
        using var writer = new TlvWriter();
        writer.Write(TagManagementKey, currentManagementKey.Span);
        writer.Write(TagManagementKey, newManagementKey.Span);

        var command = new ApduCommand { Ins = InsPutManagementKey, Data = writer.WrittenMemory };
        await TransmitWithRetryCheckAsync(
            command, ThrowOnManagementKeyFailure, "PUT management key", cancellationToken);
    }

    /// <inheritdoc />
    public async Task ResetAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        var command = new ApduCommand { Ins = InsReset, P1 = ResetP1, P2 = ResetP2 };
        await _backend.SendAsync(command, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        // The applet reset does not reset Security Domain keys. Retire the old protocol graph and
        // reselect/re-handshake on the same connection using the caller's original SCP parameters.
        var previousProtocol = Protocol;
        Protocol = null;
        _backend = null!; // Published only after successful reinitialization.
        IsInitialized = false;
        IsAuthenticated = false;
        FirmwareVersion = new FirmwareVersion();
        try
        {
            previousProtocol?.Dispose();
            await InitializeSessionAsync(InitializeAsync, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            _isEndingAfterRefreshFailure = true;
            await DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <inheritdoc />
    protected override async ValueTask DisposeAsyncCore()
    {
        try
        {
            await base.DisposeAsyncCore().ConfigureAwait(false);
        }
        catch when (_isEndingAfterRefreshFailure)
        {
            // Do not cache a cleanup failure in the disposal gate or mask the refresh error.
        }
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        try
        {
            base.Dispose(disposing);
        }
        catch when (_isEndingAfterRefreshFailure)
        {
            // The refresh exception is the primary error, including for implicit disposal.
        }
    }

    /// <inheritdoc />
    public async Task<SessionKeys> CalculateSessionKeysAsymmetricAsync(
        string label,
        ReadOnlyMemory<byte> context,
        ECPublicKey publicKey,
        CredentialPassword credentialPassword,
        ReadOnlyMemory<byte> cardCryptogram,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        EnsureSupports(Features.Asymmetric);
        ValidateContextLength(context, AsymmetricContextLength);
        ArgumentNullException.ThrowIfNull(publicKey);
        if (publicKey.KeyType != KeyType.P256)
            throw new ArgumentException("The HSM public key must be a P-256 key.", nameof(publicKey));

        try
        {
            ThrowIfNotOnCurve(publicKey);
        }
        catch (CryptographicException ex)
        {
            throw new ArgumentException("The HSM public key must be a point on the P-256 curve.", nameof(publicKey), ex);
        }
        var labelBytes = ValidateAndEncodeLabel(label);

        UserPresenceNotification userPresenceNotification = CreateUserPresenceNotification(
            await GetUserPresenceContextAsync(label, UserPresenceOperations.YubiHsmAuth.CalculateSessionKeysAsymmetric, cancellationToken).ConfigureAwait(false));

        ArgumentNullException.ThrowIfNull(credentialPassword);

        // Keep the handshake inputs in wire order: label, context, HSM static public key,
        // HSM cryptogram, then credential password.
        using var writer = new TlvWriter();
        writer.Write(TagLabel, labelBytes);
        writer.Write(TagContext, context.Span);
        writer.Write(TagPublicKey, publicKey.PublicPoint.Span);
        writer.Write(TagResponse, cardCryptogram.Span);
        writer.Write(TagCredentialPassword, credentialPassword.Bytes);

        var command = new ApduCommand { Ins = InsCalculate, Data = writer.WrittenMemory };
        return await CalculateSessionKeysAsync(
                command,
                userPresenceNotification,
                "CALCULATE asymmetric session keys",
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static void ValidateContextLength(ReadOnlyMemory<byte> context, int expectedLength)
    {
        if (context.Length != expectedLength)
        {
            throw new ArgumentException(
                $"Context must be exactly {expectedLength} bytes.",
                nameof(context));
        }
    }

    /// <inheritdoc />
    public async Task<ReadOnlyMemory<byte>> GetChallengeAsync(
        string label,
        CredentialPassword? credentialPassword = null,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        EnsureSupports(Features.GetChallenge);
        var labelBytes = ValidateAndEncodeLabel(label);

        using var writer = new TlvWriter();
        writer.Write(TagLabel, labelBytes);
        if (credentialPassword is not null && IsSupported(Features.GetChallengeWithPassword))
            writer.Write(TagCredentialPassword, credentialPassword.Bytes);

        var command = new ApduCommand { Ins = InsGetChallenge, Data = writer.WrittenMemory };
        var response = await _backend.SendAsync(
                command, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return response.Data;
    }

    /// <inheritdoc />
    public async Task PutCredentialAsymmetricAsync(
        ReadOnlyMemory<byte> managementKey,
        string label,
        ECPrivateKey privateKey,
        CredentialPassword credentialPassword,
        bool requireTouch = false,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        EnsureSupports(Features.Asymmetric);
        ValidateManagementKey(managementKey.Span);
        var labelBytes = ValidateAndEncodeLabel(label);
        ArgumentNullException.ThrowIfNull(privateKey);
        if (privateKey.KeyType != KeyType.P256)
            throw new ArgumentException("The private key must be a P-256 key.", nameof(privateKey));

        ArgumentNullException.ThrowIfNull(credentialPassword);
        // The writer copies the scalar out of the borrowed key and clears that copy when disposed.
        using var writer = new TlvWriter();
        writer.Write(TagManagementKey, managementKey.Span);
        writer.Write(TagLabel, labelBytes);
        writer.Write(TagAlgorithm, [(byte)HsmAuthAlgorithm.EcP256YubicoAuthentication]);
        writer.Write(TagPrivateKey, privateKey.Parameters.D);
        writer.Write(TagCredentialPassword, credentialPassword.Bytes);
        writer.Write(TagTouch, [requireTouch ? (byte)0x01 : (byte)0x00]);

        var command = new ApduCommand { Ins = InsPut, Data = writer.WrittenMemory };
        await TransmitWithRetryCheckAsync(
            command, ThrowOnManagementKeyFailure, "PUT asymmetric credential", cancellationToken);
    }

    /// <inheritdoc />
    public async Task GenerateCredentialAsymmetricAsync(
        ReadOnlyMemory<byte> managementKey,
        string label,
        CredentialPassword credentialPassword,
        bool requireTouch = false,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        EnsureSupports(Features.Asymmetric);
        ValidateManagementKey(managementKey.Span);
        var labelBytes = ValidateAndEncodeLabel(label);

        ArgumentNullException.ThrowIfNull(credentialPassword);

        // TAG_PRIVATE_KEY with empty value signals on-device key generation.
        using var writer = new TlvWriter();
        writer.Write(TagManagementKey, managementKey.Span);
        writer.Write(TagLabel, labelBytes);
        writer.Write(TagAlgorithm, [(byte)HsmAuthAlgorithm.EcP256YubicoAuthentication]);
        writer.Write(TagPrivateKey, []);
        writer.Write(TagCredentialPassword, credentialPassword.Bytes);
        writer.Write(TagTouch, [requireTouch ? (byte)0x01 : (byte)0x00]);

        var command = new ApduCommand { Ins = InsPut, Data = writer.WrittenMemory };
        await TransmitWithRetryCheckAsync(
            command, ThrowOnManagementKeyFailure, "GENERATE asymmetric credential", cancellationToken);
    }

    /// <inheritdoc />
    public async Task<ECPublicKey> GetPublicKeyAsync(
        string label,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        EnsureSupports(Features.Asymmetric);
        var labelBytes = ValidateAndEncodeLabel(label);

        using var writer = new TlvWriter(TagLabel, labelBytes);

        var command = new ApduCommand { Ins = InsGetPublicKey, Data = writer.WrittenMemory };
        var response = await _backend.SendAsync(
                command, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        try
        {
            var publicKey = ECPublicKey.CreateFromValue(response.Data, KeyType.P256);
            ThrowIfNotOnCurve(publicKey);
            return publicKey;
        }
        catch (Exception ex) when (ex is ArgumentException or CryptographicException)
        {
            throw new BadResponseException("GET PUBLIC KEY did not return an uncompressed P-256 point.", ex);
        }
    }

    // ECPublicKey checks the point framing and coordinate widths; importing the point rejects one off the curve.
    private static void ThrowIfNotOnCurve(ECPublicKey publicKey)
    {
        using var key = ECDiffieHellman.Create(publicKey.Parameters);
    }

    /// <inheritdoc />
    public async Task ChangeCredentialPasswordAsync(
        string label,
        CredentialPassword currentPassword,
        CredentialPassword newPassword,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        EnsureSupports(Features.PasswordChange);
        var labelBytes = ValidateAndEncodeLabel(label);

        ArgumentNullException.ThrowIfNull(currentPassword);
        ArgumentNullException.ThrowIfNull(newPassword);
        using var writer = new TlvWriter();
        writer.Write(TagLabel, labelBytes);
        writer.Write(TagCredentialPassword, currentPassword.Bytes);
        writer.Write(TagCredentialPassword, newPassword.Bytes);

        var command = new ApduCommand { Ins = InsChangeCredentialPassword, P1 = 0x00, Data = writer.WrittenMemory };
        await TransmitWithRetryCheckAsync(
            command, ThrowOnCredentialPasswordFailure, "CHANGE credential password", cancellationToken);
    }

    /// <inheritdoc />
    public async Task ChangeCredentialPasswordAdminAsync(
        ReadOnlyMemory<byte> managementKey,
        string label,
        CredentialPassword newPassword,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        EnsureSupports(Features.PasswordChange);
        ValidateManagementKey(managementKey.Span);
        var labelBytes = ValidateAndEncodeLabel(label);

        ArgumentNullException.ThrowIfNull(newPassword);
        using var writer = new TlvWriter();
        writer.Write(TagLabel, labelBytes);
        writer.Write(TagManagementKey, managementKey.Span);
        writer.Write(TagCredentialPassword, newPassword.Bytes);

        var command = new ApduCommand { Ins = InsChangeCredentialPassword, P1 = 0x01, Data = writer.WrittenMemory };
        await TransmitWithRetryCheckAsync(
            command, ThrowOnManagementKeyFailure, "CHANGE credential password (admin)", cancellationToken);
    }

    // ─── Private helpers ───────────────────────────────────────────────────────

    /// <summary>
    ///     Derives AES-128 key pair (K-ENC, K-MAC) from a password using PBKDF2-HMAC-SHA256.
    /// </summary>
    /// <param name="derivationPassword">The UTF-8 encoded derivation password.</param>
    /// <returns>
    ///     A newly allocated 32-byte array: K-ENC in <c>[0..16]</c>, K-MAC in <c>[16..32]</c>.
    ///     The caller owns the buffer and must zero it.
    /// </returns>
    /// <remarks>
    ///     The caller owns <paramref name="derivationPassword" /> and is responsible for
    ///     zeroing it. This helper passes its span directly to PBKDF2 and creates no explicit input copy;
    ///     the returned derived-key array has its own clearing obligation.
    /// </remarks>
    internal static byte[] DeriveKeys(ReadOnlyMemory<byte> derivationPassword) =>
        Rfc2898DeriveBytes.Pbkdf2(
            derivationPassword.Span,
            Pbkdf2Salt,
            Pbkdf2Iterations,
            HashAlgorithmName.SHA256,
            Pbkdf2DerivedKeyLength);

    /// <summary>
    ///     Transmits an APDU command with <c>throwOnError: false</c>, checks for retry failures
    ///     using the specified checker, and throws <see cref="ApduException" /> if the response
    ///     does not indicate success.
    /// </summary>
    private async Task<ApduResponse> TransmitWithRetryCheckAsync(
        ApduCommand command,
        Action<ApduResponse, ApduCommand> retryChecker,
        string operationName,
        CancellationToken cancellationToken)
    {
        var response = await _backend.SendAsync(
                command, throwOnError: false, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        retryChecker(response, command);
        if (!response.IsOK())
            throw ApduException.FromResponse(response, command, $"{operationName} failed");

        return response;
    }

    private async Task<UserPresenceContext?> GetUserPresenceContextAsync(
        string label,
        string operation,
        CancellationToken cancellationToken)
    {
        if (!IsUserPresenceNotificationEnabled)
            return null;

        IReadOnlyList<HsmAuthCredential> credentials;
        try
        {
            credentials = await ListCredentialsAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Logger.LogDebug(
                ex, "YubiHSM Auth: failed to query credential list for touch policy, notifying conservatively");
            return CreateUserPresenceContext(label, UserPresenceBasis.PolicyMayRequire, operation);
        }

        var credential = credentials.FirstOrDefault(
            c => string.Equals(c.Label, label, StringComparison.Ordinal));

        if (credential is null)
            return null;

        UserPresenceBasis? basis = credential.IsTouchRequired switch
        {
            true => UserPresenceBasis.PolicyRequires,
            false => null,
            null => UserPresenceBasis.PolicyMayRequire
        };

        return basis is { } value ? CreateUserPresenceContext(label, value, operation) : null;
    }

    private static UserPresenceContext CreateUserPresenceContext(string label, UserPresenceBasis basis, string operation) =>
        new()
        {
            Basis = basis,
            Application = UserPresenceApplications.YubiHsmAuth,
            Operation = operation,
            Scope = label
        };

    private async Task<SessionKeys> CalculateSessionKeysAsync(
        ApduCommand command,
        UserPresenceNotification userPresenceNotification,
        string operationName,
        CancellationToken cancellationToken)
    {
        return await RunWithUserPresenceNotificationAsync(
                userPresenceNotification,
                async token =>
                {
                    var response = await TransmitWithRetryCheckAsync(
                            command,
                            ThrowOnCredentialPasswordFailure,
                            operationName,
                            token)
                        .ConfigureAwait(false);

                    // This is the final successful response owner. Earlier transport, fragment and
                    // decrypted copies, and errors before the send returns, are outside this scope.
                    try
                    {
                        int length = response.Data.Length;
                        if (length < SessionKeys.ExpectedResponseLength)
                            throw new BadResponseException(
                                $"CALCULATE returned {length} bytes; expected at least {SessionKeys.ExpectedResponseLength}.");

                        if (length > SessionKeys.ExpectedResponseLength)
                            Logger.LogDebug("CALCULATE returned {Length} bytes", length);

                        SessionKeys sessionKeys = SessionKeys.Parse(response.Data.Span[..SessionKeys.ExpectedResponseLength]);
                        try
                        {
                            await userPresenceNotification.ResolveAsync(UserPresenceOutcome.Completed)
                                .ConfigureAwait(false);
                            return sessionKeys;
                        }
                        catch
                        {
                            sessionKeys.Dispose();
                            throw;
                        }
                    }
                    finally
                    {
                        response.Clear();
                    }
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static void ValidateManagementKey(ReadOnlySpan<byte> managementKey)
    {
        if (managementKey.Length != ManagementKeyLength)
            throw new ArgumentException(
                $"Management key must be exactly {ManagementKeyLength} bytes, got {managementKey.Length}.",
                nameof(managementKey));
    }

    /// <summary>
    ///     Checks an APDU response for the 0x63Cx retry failure pattern and throws
    ///     <see cref="HsmAuthRetryException" /> with retry information if detected.
    /// </summary>
    private static void ThrowOnRetryFailure(ApduResponse response, ApduCommand command, string errorContext)
    {
        var retries = ExtractRetries(response.SW);
        if (retries is null)
            return;

        throw new HsmAuthRetryException(
            retries.Value,
            $"{errorContext}, {retries} attempt(s) remaining (SW=0x{response.SW:X4})")
        {
            SW = response.SW,
            Cla = command.Cla,
            Ins = command.Ins,
            P1 = command.P1,
            P2 = command.P2
        };
    }

    /// <summary>
    ///     Checks an APDU response for the 0x63Cx management key verification failure pattern.
    ///     Throws <see cref="HsmAuthRetryException" /> with retry information if detected.
    /// </summary>
    private static void ThrowOnManagementKeyFailure(ApduResponse response, ApduCommand command) =>
        ThrowOnRetryFailure(response, command, "Management key verification failed");

    /// <summary>
    ///     Checks an APDU response for the 0x63Cx credential password verification failure pattern.
    ///     Throws <see cref="HsmAuthRetryException" /> with retry information if detected.
    /// </summary>
    private static void ThrowOnCredentialPasswordFailure(ApduResponse response, ApduCommand command) =>
        ThrowOnRetryFailure(response, command, "Invalid credential password");
}