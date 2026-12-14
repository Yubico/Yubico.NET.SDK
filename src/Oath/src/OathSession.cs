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
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Protocols.SmartCard.Scp;
using Yubico.YubiKit.Core.Sessions;
using Yubico.YubiKit.Core.Transports.SmartCard;
using Yubico.YubiKit.Core.Utilities;
using Yubico.YubiKit.Oath.Backend;

namespace Yubico.YubiKit.Oath;

/// <summary>
///     Manages an OATH applet session on a YubiKey device.
/// </summary>
public sealed class OathSession : ApplicationSession, IOathSession
{
    /// <summary>Firmware feature gates for <see cref="OathSession"/> operations.</summary>
    /// <remarks>
    ///     Pass a gate to <see cref="ApplicationSession.IsSupported(Feature)"/> to check known firmware
    ///     compatibility. A positive result does not guarantee the operation succeeds; operations enforce
    ///     their own prerequisites.
    /// </remarks>
    public static class Features
    {
        /// <summary>
        ///     Renaming a stored credential with <see cref="OathSession.RenameCredentialAsync"/>, from firmware 5.3.1.
        /// </summary>
        public static Feature RenameCredential { get; } = new("Rename Credential", 5, 3, 1);

        /// <summary>Opening an OATH session over a secure channel, from firmware 5.6.3.</summary>
        /// <remarks>
        ///     Session creation checks this gate whenever <see cref="SessionCreationOptions.ScpKeyParameters"/>
        ///     is set, for SCP11 as well as SCP03. SCP11 also requires firmware 5.7.2 or later.
        /// </remarks>
        public static Feature Scp03 { get; } = new("SCP03 for OATH", 5, 6, 3);
    }

    private readonly ILogger _logger;
    private readonly ProtocolConfiguration _configuration;
    private readonly FirmwareVersion? _firmwareVersionOverride;
    private readonly ScpKeyParameters? _scpKeyParameters;

    private IOathBackend _backend = null!;
    private byte[] _salt = [];
    private byte[] _challenge = [];
    private bool _isEndingAfterResetFailure;

    /// <inheritdoc />
    public string DeviceId { get; private set; } = string.Empty;

    /// <inheritdoc />
    public ReadOnlyMemory<byte> Salt => _salt;

    /// <inheritdoc />
    public bool IsLocked { get; private set; }

    /// <inheritdoc />
    public bool IsPasswordProtected { get; private set; }

    private OathSession(
        ISmartCardConnection connection,
        SessionCreationOptions? options)
        : base(connection, options?.UserPresencePrompt)
    {
        ArgumentNullException.ThrowIfNull(connection);

        _logger = Logger;
        _configuration = (options?.ProtocolConfiguration ?? default) with { InsSendRemaining = OathConstants.InsSendRemaining };
        _firmwareVersionOverride = options?.FirmwareVersionOverride;
        _scpKeyParameters = options?.ScpKeyParameters;
    }

    /// <summary>
    ///     Creates and initializes an OATH session.
    /// </summary>
    /// <param name="connection">The caller-owned SmartCard connection to borrow for the session lifetime.</param>
    /// <param name="options">
    ///     Optional session creation settings. If specified, <see cref="SessionCreationOptions.PreferredConnectionType" />
    ///     must match the supplied SmartCard connection; it does not select another connection.
    /// </param>
    /// <param name="cancellationToken">The cancellation token for initialization.</param>
    /// <returns>An initialized session that the caller must dispose with <c>await using</c>.</returns>
    /// <remarks>
    ///     Disposing the session leaves the borrowed connection open. Dispose the connection separately with
    ///     <c>await using</c>, after the session. Only one live session may use a connection; dispose it before
    ///     creating the next session on that connection.
    ///     SCP parameters are borrowed through the session lifetime so RESET can re-establish SCP.
    ///     Keep them alive and unchanged until the session is disposed.
    ///     SCP requires the firmware in <see cref="Features.Scp03" /> (5.6.3).
    /// </remarks>
    /// <exception cref="NotSupportedException">
    ///     <see cref="SessionCreationOptions.ScpKeyParameters" /> is set and the firmware is below 5.6.3.
    /// </exception>
    /// <exception cref="BadResponseException">
    ///     SELECT lacks required version or nonempty device-ID metadata, the version is not three bytes,
    ///     or a present authentication challenge is empty.
    /// </exception>
    public static Task<OathSession> CreateAsync(
        ISmartCardConnection connection,
        SessionCreationOptions? options = null,
        CancellationToken cancellationToken = default) =>
        ConstructInitializedAsync(
            connection,
            options,
            () => new OathSession(connection, options),
            (session, token) => session.InitializeAsync(token),
            cancellationToken);

    private async Task InitializeAsync(CancellationToken cancellationToken)
    {
        if (IsInitialized)
            return;

        var protocol = (ISmartCardProtocol)await PrepareProtocolAsync(_scpKeyParameters, cancellationToken)
            .ConfigureAwait(false);
        IOathBackend backend = new OathBackend(protocol);

        var initialization = await backend.ReadInitialStateAsync(cancellationToken).ConfigureAwait(false);
        ApplyInitialization(initialization, _firmwareVersionOverride);

        if (_scpKeyParameters is not null)
        {
            if (!IsSupported(Features.Scp03))
            {
                throw new NotSupportedException(
                    $"SCP03 for OATH requires firmware {Features.Scp03.Version}+, " +
                    $"but this device has {FirmwareVersion}.");
            }
        }

        var effectiveProtocol = (ISmartCardProtocol)await ConfigureProtocolAsync(
                protocol,
                FirmwareVersion,
                _configuration,
                _scpKeyParameters,
                cancellationToken)
            .ConfigureAwait(false);

        if (!ReferenceEquals(protocol, effectiveProtocol))
        {
            backend = new OathBackend(effectiveProtocol);
        }

        _backend = backend;

        _logger.LogDebug("OATH session initialized, DeviceId={DeviceId}, IsLocked={IsLocked}", DeviceId, IsLocked);
    }

    private void ApplyInitialization(OathInitialization initialization, FirmwareVersion? firmwareVersionOverride)
    {
        FirmwareVersion = firmwareVersionOverride ?? initialization.FirmwareVersion;

        CryptographicOperations.ZeroMemory(_salt);
        _salt = initialization.Salt;

        CryptographicOperations.ZeroMemory(_challenge);
        _challenge = initialization.Challenge;

        DeviceId = ComputeDeviceId(_salt);
        IsLocked = _challenge.Length > 0;
        IsPasswordProtected = IsLocked;
    }

    /// <summary>
    ///     A <see cref="Credential" /> names the device it was read from. Sending its ID to a different
    ///     device would act on whichever credential there happens to share the name.
    /// </summary>
    private void ThrowIfFromAnotherDevice(Credential credential)
    {
        if (credential.DeviceId != DeviceId)
        {
            throw new ArgumentException(
                $"The credential belongs to OATH device '{credential.DeviceId}', not to this session's device '{DeviceId}'.",
                nameof(credential));
        }
    }

    internal static string ComputeDeviceId(ReadOnlySpan<byte> salt)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(salt, hash);
        return Convert.ToBase64String(hash[..16]).TrimEnd('=');
    }

    /// <summary>
    ///     Sends a command through the backend, translating a "security status not satisfied"
    ///     APDU failure into a dedicated <see cref="OathException" /> with
    ///     <see cref="OathFailureReason.Locked" /> so callers do not need to interpret raw status words.
    /// </summary>
    private async Task<ApduResponse> SendAsync(ApduCommand command, CancellationToken cancellationToken)
    {
        try
        {
            return await _backend.SendAsync(command, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (ApduException ex) when (ex.StatusWord == SWConstants.SecurityStatusNotSatisfied)
        {
            throw new OathException(OathFailureReason.Locked, ex.StatusWord, ex);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Credential>> ListCredentialsAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        var command = new ApduCommand(0x00, OathConstants.InsList, 0x00, 0x00);
        var response = await SendAsync(command, cancellationToken).ConfigureAwait(false);
        return ParseListResponse(response.Data.Span);
    }

    private List<Credential> ParseListResponse(ReadOnlySpan<byte> data)
    {
        var credentials = new List<Credential>();
        try
        {
            var reader = new TlvReader(data);
            while (reader.TryRead(out TlvElement element))
            {
                if (element.Tag != OathConstants.TagNameList)
                    continue;

                var value = element.Value;
                if (value.Length < 2)
                    throw new BadResponseException("LIST entry requires a type/algorithm byte and a credential ID.");

                byte typeByte = value[0];
                var oathType = (OathType)(typeByte & OathConstants.MaskType);
                var credentialId = value[1..].ToArray();

                if (!TryParseCredentialId(credentialId, oathType, "LIST", out var issuer, out var name, out var period))
                    continue;

                credentials.Add(new Credential(
                    DeviceId,
                    credentialId,
                    issuer,
                    name,
                    oathType,
                    period,
                    isTouchRequired: null)
                {
                    HashAlgorithm = (OathHashAlgorithm)(typeByte & OathConstants.MaskAlgorithm)
                });
            }
        }
        catch (FormatException ex)
        {
            throw new BadResponseException("LIST returned malformed TLV data.", ex);
        }

        return credentials;
    }

    /// <inheritdoc />
    public async Task PutCredentialAsync(
        CredentialData credentialData,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(credentialData);

        credentialData.ValidateRequest();
        byte[] credId = credentialData.GetId();
        byte[] secret = credentialData.GetProcessedSecret();

        byte typeByte = (byte)((byte)credentialData.OathType | (byte)credentialData.HashAlgorithm);

        try
        {
            using var writer = new TlvWriter();
            WritePutCredentialPayload(
                writer,
                credId,
                typeByte,
                (byte)credentialData.Digits,
                secret,
                credentialData.RequireTouch,
                credentialData.OathType == OathType.Hotp ? credentialData.Counter : 0);
            var command = new ApduCommand(0x00, OathConstants.InsPut, 0x00, 0x00, writer.WrittenMemory);
            await SendAsync(command, cancellationToken).ConfigureAwait(false);

            _logger.LogDebug("Credential stored: {CredentialIdLength} bytes", credId.Length);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
        }
    }

    private static void WritePutCredentialPayload(
        TlvWriter writer,
        ReadOnlySpan<byte> credentialId,
        byte typeByte,
        byte digits,
        ReadOnlySpan<byte> secret,
        bool requireTouch,
        int hotpCounter)
    {
        writer.Write(OathConstants.TagName, credentialId);

        // TAG_KEY value: [type_byte][digits_byte][secret...]
        writer.WriteHeader(OathConstants.TagKey, 2 + secret.Length);
        writer.WriteRaw([typeByte, digits]);
        writer.WriteRaw(secret);

        // TAG_PROPERTY is raw bytes [tag, value], NOT TLV-encoded.
        // This matches ykman Python: struct.pack(">BB", TAG_PROPERTY, PROP_REQUIRE_TOUCH).
        if (requireTouch)
            writer.WriteRaw([OathConstants.TagProperty, OathConstants.PropRequireTouch]);

        if (hotpCounter > 0)
        {
            Span<byte> imfBytes = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(imfBytes, hotpCounter);
            writer.Write(OathConstants.TagImf, imfBytes);
        }
    }

    /// <inheritdoc />
    public async Task DeleteCredentialAsync(
        Credential credential,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(credential);
        ThrowIfFromAnotherDevice(credential);

        using var writer = new TlvWriter(OathConstants.TagName, credential.Id.Span);
        var command = new ApduCommand(0x00, OathConstants.InsDelete, 0x00, 0x00, writer.WrittenMemory);
        await SendAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<Credential> RenameCredentialAsync(
        Credential credential,
        string? newIssuer,
        string newName,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(credential);
        ThrowIfFromAnotherDevice(credential);
        EnsureSupports(Features.RenameCredential);

        byte[] newId = Credential.FormatCredentialId(newIssuer, newName, credential.OathType, credential.Period);

        using var writer = new TlvWriter();
        writer.Write(OathConstants.TagName, credential.Id.Span);
        writer.Write(OathConstants.TagName, newId);

        var command = new ApduCommand(0x00, OathConstants.InsRename, 0x00, 0x00, writer.WrittenMemory);
        await SendAsync(command, cancellationToken).ConfigureAwait(false);

        return new Credential(
            DeviceId,
            newId,
            newIssuer,
            newName,
            credential.OathType,
            credential.Period,
            credential.IsTouchRequired)
        {
            HashAlgorithm = credential.HashAlgorithm,
            Digits = credential.Digits
        };
    }

    /// <inheritdoc />
    public async Task<Memory<byte>> CalculateAsync(
        Credential credential,
        ReadOnlyMemory<byte> challenge,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(credential);
        ThrowIfFromAnotherDevice(credential);

        using var writer = new TlvWriter();
        writer.Write(OathConstants.TagName, credential.Id.Span);
        writer.Write(OathConstants.TagChallenge, challenge.Span);

        UserPresenceNotification userPresenceNotification =
            CreateUserPresenceNotification(CreateUserPresenceContext(credential, UserPresenceOperations.Oath.Calculate));
        return await RunWithUserPresenceNotificationAsync(
                userPresenceNotification,
                async token =>
                {
                    var command = new ApduCommand(0x00, OathConstants.InsCalculate, 0x00, 0x00, writer.WrittenMemory);
                    var response = await SendAsync(command, token).ConfigureAwait(false);
                    byte[] hmac;
                    try
                    {
                        hmac = ParseCalculateResponse(response.Data.Span);
                    }
                    finally
                    {
                        CryptographicOperations.ZeroMemory(MemoryMarshal.AsMemory(response.RawData).Span);
                    }

                    try
                    {
                        await userPresenceNotification.ResolveAsync(UserPresenceOutcome.Completed)
                            .ConfigureAwait(false);
                        return hmac;
                    }
                    catch
                    {
                        CryptographicOperations.ZeroMemory(hmac);
                        throw;
                    }
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Returns a copy of the HMAC from the first full response; the caller owns and clears it.</summary>
    private static byte[] ParseCalculateResponse(ReadOnlySpan<byte> data)
    {
        if (!TryFindFirstValue(data, OathConstants.TagResponse, out ReadOnlySpan<byte> value))
            throw new BadResponseException("No TAG_RESPONSE in CALCULATE response.");

        // YKOATH full response: [digits][HMAC]. Credential.HashAlgorithm may be absent or a value the SDK
        // does not name, so validate structure, not a fixed digest size.
        if (value.Length < 2)
            throw new BadResponseException("CALCULATE response requires a digit header and HMAC payload.");

        return value[1..].ToArray();
    }

    /// <inheritdoc />
    public async Task<Code> CalculateCodeAsync(
        Credential credential,
        long? timestamp = null,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(credential);
        ThrowIfFromAnotherDevice(credential);

        long ts = timestamp ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        ArgumentOutOfRangeException.ThrowIfNegative(ts, nameof(timestamp));
        byte[] challenge;

        if (credential.OathType == OathType.Totp)
        {
            // RFC 6238 §4.2: T = floor((now - T0) / X). Credentials read from the device are already
            // validated; this guards a Credential built by the caller.
            if (credential.Period <= 0)
                throw new ArgumentException("TOTP credential period must be positive (RFC 6238 §4.1).", nameof(credential));

            _ = Code.GetTotpWindow(ts, credential.Period);
            long timeStep = ts / credential.Period;
            challenge = new byte[OathConstants.ChallengeLength];
            BinaryPrimitives.WriteInt64BigEndian(challenge, timeStep);
        }
        else
        {
            challenge = [];
        }

        using var writer = new TlvWriter();
        writer.Write(OathConstants.TagName, credential.Id.Span);
        writer.Write(OathConstants.TagChallenge, challenge);

        UserPresenceNotification userPresenceNotification =
            CreateUserPresenceNotification(CreateUserPresenceContext(credential, UserPresenceOperations.Oath.CalculateCode));
        return await RunWithUserPresenceNotificationAsync(
                userPresenceNotification,
                async token =>
                {
                    // P2=0x01 requests truncated response
                    var command = new ApduCommand(0x00, OathConstants.InsCalculate, 0x00, 0x01, writer.WrittenMemory);
                    var response = await SendAsync(command, token).ConfigureAwait(false);
                    Code.ParsedCode parsedCode;
                    try
                    {
                        parsedCode = ParseCalculateCodeResponse(credential, response.Data.Span);
                    }
                    finally
                    {
                        CryptographicOperations.ZeroMemory(MemoryMarshal.AsMemory(response.RawData).Span);
                    }

                    await userPresenceNotification.ResolveAsync(UserPresenceOutcome.Completed)
                        .ConfigureAwait(false);
                    return Code.FormatCode(credential, ts, parsedCode);
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static Code.ParsedCode ParseCalculateCodeResponse(Credential credential, ReadOnlySpan<byte> data)
    {
        if (!TryFindFirstValue(data, OathConstants.TagTruncated, out ReadOnlySpan<byte> value))
            throw new BadResponseException("No TAG_TRUNCATED in CALCULATE response.");

        return Code.ParseCode(credential, value);
    }

    /// <summary>
    ///     Finds the first element with <paramref name="tag"/>. Every element is read, so malformed data anywhere
    ///     in <paramref name="data"/> throws <see cref="BadResponseException"/>, even after the element found.
    /// </summary>
    private static bool TryFindFirstValue(ReadOnlySpan<byte> data, int tag, out ReadOnlySpan<byte> value)
    {
        bool found = false;
        value = default;
        try
        {
            var reader = new TlvReader(data);
            while (reader.TryRead(out TlvElement element))
            {
                if (!found && element.Tag == tag)
                {
                    value = element.Value;
                    found = true;
                }
            }
        }
        catch (FormatException ex)
        {
            throw new BadResponseException("The OATH response is not valid BER-TLV.", ex);
        }

        return found;
    }

    private UserPresenceContext? CreateUserPresenceContext(Credential credential, string operation)
    {
        if (!IsUserPresenceNotificationEnabled || credential.IsTouchRequired is not true)
            return null;

        return new UserPresenceContext
        {
            Application = UserPresenceApplications.Oath,
            Operation = operation,
            Scope = credential.Issuer is not null
                ? $"{credential.Issuer}:{credential.Name}"
                : credential.Name,
            Basis = UserPresenceBasis.PolicyRequires
        };
    }

    /// <summary>
    ///     Parses a credential ID from a device response. A recognized ASCII-digit TOTP period prefix
    ///     that is zero or exceeds Int32.MaxValue is logged by ID length and skipped, so that entry
    ///     does not hide the rest of the device's credentials. This is not general raw-ID validation.
    /// </summary>
    private bool TryParseCredentialId(
        byte[] credentialId,
        OathType oathType,
        string instruction,
        out string? issuer,
        out string name,
        out int period)
    {
        try
        {
            (issuer, name, period) = Credential.ParseCredentialId(credentialId, oathType);
            return true;
        }
        catch (ArgumentException ex)
        {
            _logger.LogWarning(ex,
                "Skipping credential with malformed ID (length {Length}) in {Instruction} response",
                credentialId.Length, instruction);
            issuer = null;
            name = string.Empty;
            period = 0;
            return false;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<Credential, Code?>> CalculateAllAsync(
        long? timestamp = null,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        long ts = timestamp ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        _ = Code.GetTotpWindow(ts, OathConstants.DefaultPeriod);
        long timeStep = ts / OathConstants.DefaultPeriod;

        byte[] challenge = new byte[OathConstants.ChallengeLength];
        BinaryPrimitives.WriteInt64BigEndian(challenge, timeStep);

        using var challengeWriter = new TlvWriter(OathConstants.TagChallenge, challenge);

        // P2=0x01 requests truncated responses
        var command = new ApduCommand(0x00, OathConstants.InsCalculateAll, 0x00, 0x01, challengeWriter.WrittenMemory);
        var response = await SendAsync(command, cancellationToken).ConfigureAwait(false);
        try
        {
            // Every entry, including its time window, is validated before any follow-up CALCULATE is sent.
            List<(Credential Credential, Code.ParsedCode? ParsedCode)> entries;
            try
            {
                entries = ParseCalculateAllResponse(response.Data.Span, ts);
            }
            catch (FormatException ex)
            {
                throw new BadResponseException("CALCULATE ALL returned malformed TLV data.", ex);
            }

            var result = new Dictionary<Credential, Code?>();
            foreach (var (credential, parsedCode) in entries)
            {
                Code? code = null;
                if (parsedCode is { } parsed)
                {
                    code = credential.Period != OathConstants.DefaultPeriod
                        ? await CalculateCodeAsync(credential, ts, cancellationToken).ConfigureAwait(false)
                        : Code.FormatCode(credential, ts, parsed);
                }

                result[credential] = code;
            }

            return result;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsMemory(response.RawData).Span);
        }
    }

    private static ReadOnlySpan<int> NonResultTags => [OathConstants.TagName, OathConstants.TagNameList,
        OathConstants.TagKey, OathConstants.TagChallenge, OathConstants.TagResponse,
        OathConstants.TagProperty, OathConstants.TagVersion, OathConstants.TagImf, OathConstants.TagAlgorithm];

    private List<(Credential Credential, Code.ParsedCode? ParsedCode)> ParseCalculateAllResponse(
        ReadOnlySpan<byte> data,
        long timestamp)
    {
        var entries = new List<(Credential, Code.ParsedCode?)>();
        var reader = new TlvReader(data);
        while (reader.TryRead(out TlvElement nameElement))
        {
            if (nameElement.Tag != OathConstants.TagName)
            {
                // Unknown standalone metadata must not shift the following name/response pair.
                ThrowIfMisplacedEntryElement(nameElement.Tag);
                continue;
            }

            if (nameElement.Value.IsEmpty || !reader.TryRead(out TlvElement resultElement))
                throw new BadResponseException("CALCULATE ALL entry requires a credential ID and response.");

            var (parsedCode, digits) = DecodeCalculateAllResult(resultElement);

            // TAG_NAME contains the raw ID, unlike LIST's [type/algorithm][ID].
            // Preserve the existing unknown-result behavior; only known results produce codes.
            var credentialId = nameElement.Value.ToArray();
            var oathType = resultElement.Tag == OathConstants.TagHotp ? OathType.Hotp : OathType.Totp;
            if (!TryParseCredentialId(credentialId, oathType, "CALCULATE ALL", out var issuer, out var name, out var period))
                continue;

            bool isTouchRequired = resultElement.Tag == OathConstants.TagTouch;
            var credential = new Credential(DeviceId, credentialId, issuer, name, oathType, period, isTouchRequired)
            {
                Digits = digits
            };

            // A custom period needs a follow-up CALCULATE. Check its window now, so that no follow-up is
            // sent when any entry's window does not fit in Int64.
            if (parsedCode is not null && period != OathConstants.DefaultPeriod)
                _ = Code.GetTotpWindow(timestamp, period);

            entries.Add((credential, parsedCode));
        }

        return entries;
    }

    /// <summary>A known entry tag outside its name/response pair means the credential ID is missing.</summary>
    private static void ThrowIfMisplacedEntryElement(int tag)
    {
        if (NonResultTags.Contains(tag) || tag is OathConstants.TagTruncated or OathConstants.TagHotp or OathConstants.TagTouch)
            throw new BadResponseException("CALCULATE ALL response is missing its credential ID.");
    }

    /// <summary>
    /// Decodes one CALCULATE ALL result element into its code (truncated responses only) and digit count.
    /// </summary>
    /// <remarks>
    /// P2=1 requests truncated values. A known full-response or metadata tag is not an unknown future
    /// marker, regardless of whether its value is well formed. Required wire structure is independent of
    /// the host's credential-name grammar.
    /// </remarks>
    private static (Code.ParsedCode? Code, int? Digits) DecodeCalculateAllResult(TlvElement result)
    {
        if (NonResultTags.Contains(result.Tag))
            throw new BadResponseException("CALCULATE ALL entry requires a truncated response or marker.");

        if (result.Tag != OathConstants.TagTruncated)
            return (null, GetMarkerDigits(result));

        var parsed = Code.ParseTruncatedResponse(result.Value);
        return (parsed, parsed.Digits);
    }

    /// <summary>An HOTP or touch marker may carry one digit-count byte; anything else reports no digits.</summary>
    private static int? GetMarkerDigits(TlvElement element) =>
        element.Tag is OathConstants.TagHotp or OathConstants.TagTouch
            && element.Value is [var digits and >= 6 and <= 8]
            ? digits
            : null;

    /// <inheritdoc />
    public async Task ResetAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        var command = new ApduCommand(0x00, OathConstants.InsReset, 0xDE, 0xAD);
        await SendAsync(command, cancellationToken).ConfigureAwait(false);

        // Once RESET is confirmed, finish reinitialization even if the caller cancelled during the exchange.
        // Retire the original protocol before SELECT so SELECT cannot use the old secure channel.
        IsInitialized = false;
        IsAuthenticated = false;
        IsLocked = false;
        IsPasswordProtected = false;
        FirmwareVersion = new FirmwareVersion();
        DeviceId = string.Empty;
        CryptographicOperations.ZeroMemory(_salt);
        CryptographicOperations.ZeroMemory(_challenge);
        _salt = [];
        _challenge = [];

        try
        {
            if (Protocol is IAsyncDisposable asyncProtocol)
                await asyncProtocol.DisposeAsync().ConfigureAwait(false);
            else
                Protocol?.Dispose();
            Protocol = null;
            await InitializeSessionAsync(InitializeAsync, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _isEndingAfterResetFailure = true;
            await DisposeAsync().ConfigureAwait(false);
            throw new InvalidOperationException("OATH reset succeeded, but reinitialization failed and the session ended.", exception);
        }
    }

    /// <inheritdoc />
    public byte[] DeriveKey(ReadOnlyMemory<byte> password)
    {
        ThrowIfDisposed();

        return Rfc2898DeriveBytes.Pbkdf2(
            password.Span,
            _salt,
            iterations: 1000,
            HashAlgorithmName.SHA1,
            outputLength: OathConstants.AccessKeyLength);
    }

    /// <inheritdoc />
    public async Task ValidateAsync(ReadOnlyMemory<byte> key, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        if (key.Length != OathConstants.AccessKeyLength)
            throw new ArgumentException("Access key must be 16 bytes.", nameof(key));

        if (_challenge.Length == 0)
            throw new InvalidOperationException("Device is not locked; no challenge to validate against.");

        byte[]? clientResponse = null;
        byte[] clientChallenge = new byte[OathConstants.ChallengeLength];

        try
        {
            clientResponse = HMACSHA1.HashData(key.Span, _challenge);
            RandomNumberGenerator.Fill(clientChallenge);

            using var writer = new TlvWriter();
            writer.Write(OathConstants.TagResponse, clientResponse);
            writer.Write(OathConstants.TagChallenge, clientChallenge);
            try
            {
                var command = new ApduCommand(0x00, OathConstants.InsValidate, 0x00, 0x00, writer.WrittenMemory);
                var response = await SendAsync(command, cancellationToken).ConfigureAwait(false);

                // Verify device's response
                byte[] expectedResponse = HMACSHA1.HashData(key.Span, clientChallenge);
                try
                {
                    VerifyValidateResponse(response.Data.Span, expectedResponse);

                    IsLocked = false;
                    CryptographicOperations.ZeroMemory(_challenge);
                    _challenge = [];
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(MemoryMarshal.AsMemory(response.RawData).Span);
                    CryptographicOperations.ZeroMemory(expectedResponse);
                }
            }
            catch (ApduException ex) when (
                ex.StatusWord == SWConstants.ReferenceDataUnusable ||
                ex.StatusWord == SWConstants.InvalidCommandDataParameter)
            {
                // Preserve the existing rejection category and raw status. These statuses
                // do not by themselves prove that a user supplied an incorrect password.
                throw new OathException(OathFailureReason.WrongPassword, ex.StatusWord, ex);
            }
        }
        finally
        {
            if (clientResponse is not null)
                CryptographicOperations.ZeroMemory(clientResponse);
            CryptographicOperations.ZeroMemory(clientChallenge);
        }
    }

    private static void VerifyValidateResponse(ReadOnlySpan<byte> data, ReadOnlySpan<byte> expectedResponse)
    {
        if (!TryFindFirstValue(data, OathConstants.TagResponse, out ReadOnlySpan<byte> deviceResponse))
            throw new BadResponseException("No TAG_RESPONSE in VALIDATE response.");

        if (!CryptographicOperations.FixedTimeEquals(expectedResponse, deviceResponse))
            throw new BadResponseException("The OATH device authentication response did not match verification.");
    }

    /// <inheritdoc />
    public async Task SetKeyAsync(ReadOnlyMemory<byte> key, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        if (key.Length != OathConstants.AccessKeyLength)
            throw new ArgumentException("Access key must be 16 bytes.", nameof(key));

        byte[] clientChallenge = new byte[OathConstants.ChallengeLength];
        byte[]? clientResponse = null;

        try
        {
            RandomNumberGenerator.Fill(clientChallenge);
            clientResponse = HMACSHA1.HashData(key.Span, clientChallenge);

            using var writer = new TlvWriter();

            // TAG_KEY value: [type_byte][key...]
            writer.WriteHeader(OathConstants.TagKey, 1 + key.Length);
            writer.WriteRaw([(byte)((byte)OathType.Totp | (byte)OathHashAlgorithm.Sha1)]);
            writer.WriteRaw(key.Span);
            writer.Write(OathConstants.TagChallenge, clientChallenge);
            writer.Write(OathConstants.TagResponse, clientResponse);

            var command = new ApduCommand(0x00, OathConstants.InsSetCode, 0x00, 0x00, writer.WrittenMemory);
            await SendAsync(command, cancellationToken).ConfigureAwait(false);
            IsPasswordProtected = true;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clientChallenge);
            if (clientResponse is not null)
                CryptographicOperations.ZeroMemory(clientResponse);
        }
    }

    /// <inheritdoc />
    public async Task UnsetKeyAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        // Send SET CODE with empty key TLV to clear the access key
        using var writer = new TlvWriter(OathConstants.TagKey, ReadOnlySpan<byte>.Empty);
        var command = new ApduCommand(0x00, OathConstants.InsSetCode, 0x00, 0x00, writer.WrittenMemory);
        await SendAsync(command, cancellationToken).ConfigureAwait(false);
        IsPasswordProtected = false;
    }

    /// <inheritdoc />
    // Generic and non-generic forms preserve the established task-operation ergonomics.
#pragma warning disable RS0026
    public async Task<T> AuthenticateAndRetryAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        Func<CancellationToken, Task<ReadOnlyMemory<byte>>> passwordProvider,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(passwordProvider);

        try
        {
            return await operation(cancellationToken).ConfigureAwait(false);
        }
        catch (OathException ex) when (ex.Reason == OathFailureReason.Locked)
        {
            cancellationToken.ThrowIfCancellationRequested();

            ReadOnlyMemory<byte> password = await passwordProvider(cancellationToken).ConfigureAwait(false);
            byte[] key = DeriveKey(password);
            await AuthenticateWithDerivedKeyAsync(key, cancellationToken).ConfigureAwait(false);

            return await operation(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Validates an already-derived access key and unconditionally zeroes it once the attempt
    ///     completes, whether validation succeeds or fails (e.g. with
    ///     <see cref="OathFailureReason.WrongPassword" />).
    /// </summary>
    /// <remarks>
    ///     Extracted from <see cref="AuthenticateAndRetryAsync{T}" /> and kept <c>internal</c> rather
    ///     than a private local step so the zeroing guarantee on the wrong-password failure branch —
    ///     not just the success branch — can be exercised directly by unit tests with a caller-owned
    ///     key array. Not part of the public API.
    /// </remarks>
    internal async Task AuthenticateWithDerivedKeyAsync(byte[] key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);

        try
        {
            await ValidateAsync(key, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <inheritdoc />
    public async Task AuthenticateAndRetryAsync(
        Func<CancellationToken, Task> operation,
        Func<CancellationToken, Task<ReadOnlyMemory<byte>>> passwordProvider,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(operation);

        _ = await AuthenticateAndRetryAsync(
            async ct =>
            {
                await operation(ct).ConfigureAwait(false);
                return true;
            },
            passwordProvider,
            cancellationToken).ConfigureAwait(false);
    }
#pragma warning restore RS0026

    protected override async ValueTask DisposeAsyncCore()
    {
        try
        {
            await base.DisposeAsyncCore().ConfigureAwait(false);
        }
        catch when (_isEndingAfterResetFailure)
        {
            // ResetAsync already has a primary failure. Keep the disposal gate from replaying a
            // secondary failure when the caller's await using disposes the terminal session again.
        }
    }

    protected override void Dispose(bool disposing)
    {
        try
        {
            if (disposing)
            {
                CryptographicOperations.ZeroMemory(_salt);
                CryptographicOperations.ZeroMemory(_challenge);
            }
        }
        finally
        {
            base.Dispose(disposing);
        }
    }
}