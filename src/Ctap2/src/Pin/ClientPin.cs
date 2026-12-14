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

using System.Buffers;
using System.Formats.Cbor;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Unicode;
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Ctap2.Cbor;
using static Yubico.YubiKit.Ctap2.Cbor.CoseKeyWriter;

namespace Yubico.YubiKit.Ctap2.Pin;

/// <summary>
/// Provides PIN and UV token management operations for CTAP2 authenticators.
/// </summary>
/// <remarks>
/// <para>
/// ClientPin handles the CTAP2 authenticatorClientPin command, which manages:
/// <list type="bullet">
///   <item><description>Setting and changing PINs</description></item>
///   <item><description>Getting PIN and UV retry counts</description></item>
///   <item><description>Obtaining PIN/UV auth tokens for credential operations</description></item>
/// </list>
/// </para>
/// <para>
/// Select a mutually supported protocol from authenticatorGetInfo's PinUvAuthProtocols before
/// constructing this helper. The helper does not negotiate V1/V2. It borrows the session but owns
/// disposal of the supplied protocol; keep the session open until all helper operations complete.
/// Each PIN set/change or token request performs fresh key agreement.
/// </para>
/// <para>
/// Supply unpadded UTF-8 PINs. New PINs are normalized to NFC and must then contain at least four
/// Unicode code points, fit in 63 UTF-8 bytes, and not end in 0x00. Non-ASCII new PINs require
/// functioning .NET globalization support for NFC. The authenticator applies its configured policy.
/// An existing PIN must be valid UTF-8 and is hashed exactly as supplied without applying new-PIN rules.
/// </para>
/// <para>
/// If GetInfo reports forcePINChange=true, change the PIN before requesting a PIN token.
/// Under original CTAP 2.1, after verifying the correct PIN, legacy getPinToken (0x05) returns
/// PIN_INVALID for forced change, while getPinUvAuthTokenUsingPinWithPermissions (0x09) returns
/// PIN_POLICY_VIOLATION. PIN_INVALID alone proves neither an incorrect PIN nor forced-change state.
/// This helper does not preflight forcePINChange or automatically retry PIN requests.
/// </para>
/// <para>
/// PIN arguments remain caller-owned. Keep them unchanged until the returned task completes,
/// faults or is canceled, then clear them when no longer needed. Returned tokens are separate
/// caller-owned secrets; clear them after their last use. The helper clears its named shared-secret,
/// PIN-hash and padded-PIN buffers in finally blocks, not every builder/request/response copy.
/// Disposal does not provide end-to-end secret erasure or invalidate tokens on the authenticator.
/// </para>
/// <para>
/// The authenticator enforces token scope and lifetime. Ordinary tokens can expire, lose permissions
/// after user-presence checks, or be invalidated by another token issuance, PIN change, power cycle
/// or reset. A host byte array remaining readable is not evidence that its token is still authorized.
/// When authorizing MakeCredential or GetAssertion with pinUvAuthParam, omit the uv option key,
/// even false. Inspect the returned authenticator data for the operation's verification result.
/// </para>
/// <para>
/// See: https://fidoalliance.org/specs/fido-v2.1-ps-20210615/fido-client-to-authenticator-protocol-v2.1-ps-errata-20220621.html#authenticatorClientPIN
/// </para>
/// </remarks>
public sealed class ClientPin : IDisposable
{
    private const int PinMinLength = 4;
    private static readonly bool SupportsNfc = CheckNfcSupport();
    private const int PinMaxLength = 63;
    private const int PinBlockSize = 64;

    private readonly ICtap2Session _session;
    private readonly IPinUvAuthProtocol _protocol;
    private bool _isDisposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="ClientPin"/> class.
    /// </summary>
    /// <param name="session">The borrowed CTAP2 session. This helper does not dispose it.</param>
    /// <param name="protocol">The caller-selected, mutually supported protocol. Disposing this helper disposes this supplied object; do not share it with a longer-lived consumer.</param>
    /// <exception cref="ArgumentNullException">If session or protocol is null.</exception>
    public ClientPin(ICtap2Session session, IPinUvAuthProtocol protocol)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(protocol);

        _session = session;
        _protocol = protocol;
    }

    /// <summary>
    /// Gets the PIN/UV auth protocol used by this instance.
    /// </summary>
    /// <remarks>This property remains readable after disposal and returns the same, then-disposed protocol reference. It does not extend that protocol's usable lifetime.</remarks>
    public IPinUvAuthProtocol Protocol => _protocol;

    /// <summary>
    /// Reads a snapshot of the PIN retry count and optional power-cycle state.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The authenticator's current PIN retry status.</returns>
    /// <remarks>
    /// Omitted power-cycle state is unknown, and a snapshot does not prove another attempt is safe.
    /// PIN_AUTH_BLOCKED indicates a
    /// temporary block requiring a power cycle, whereas PIN_BLOCKED indicates exhausted retries
    /// requiring reset. Do not blindly retry an incorrect PIN.
    /// </remarks>
    /// <exception cref="BadResponseException">The retry response is malformed or lacks the retry count.</exception>
    public async Task<PinRetryStatus> GetPinRetriesAsync(
        CancellationToken cancellationToken = default)
    {
        EnsureNotDisposed();

        var request = CtapRequestBuilder.Create(CtapCommand.ClientPin)
            .WithInt(ClientPinParam.PinUvAuthProtocol, _protocol.Version)
            .WithInt(ClientPinParam.SubCommand, ClientPinSubCommand.GetRetries)
            .Build();

        var response = await _session.SendCborRequestAsync(request, cancellationToken)
            .ConfigureAwait(false);

        var (retriesRemaining, isPowerCycleRequired) = DecodeResponse(
            response, data => ParseRetriesResponse(data, ClientPinResponse.PinRetries));
        return new PinRetryStatus(retriesRemaining, isPowerCycleRequired);
    }

    /// <summary>
    /// Reads a snapshot of the built-in user-verification retry count (CTAP 2.1).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The authenticator's current user-verification retry status.</returns>
    /// <remarks>
    /// The count must be present. CTAP defines no power-cycle field for this response.
    /// Exhausted built-in UV retries
    /// can be re-enabled by reset or a successful configured ClientPIN token request. This method
    /// does not attempt recovery or decide whether the caller should fall back to PIN.
    /// </remarks>
    /// <exception cref="BadResponseException">The retry response is malformed or lacks the retry count.</exception>
    public async Task<UserVerificationRetryStatus> GetUvRetriesAsync(
        CancellationToken cancellationToken = default)
    {
        EnsureNotDisposed();

        var request = CtapRequestBuilder.Create(CtapCommand.ClientPin)
            .WithInt(ClientPinParam.PinUvAuthProtocol, _protocol.Version)
            .WithInt(ClientPinParam.SubCommand, ClientPinSubCommand.GetUvRetries)
            .Build();

        var response = await _session.SendCborRequestAsync(request, cancellationToken)
            .ConfigureAwait(false);

        var (retriesRemaining, _) = DecodeResponse(
            response, data => ParseRetriesResponse(data, ClientPinResponse.UvRetries));
        return new UserVerificationRetryStatus(retriesRemaining);
    }

    /// <summary>
    /// Sets a new PIN on the authenticator (first-time setup).
    /// </summary>
    /// <param name="newPin">
    ///     The borrowed, unpadded UTF-8 new PIN, normalized to NFC by the SDK. Meet the current device
    ///     minimum in code points and additional policy. Keep the buffer
    ///     unchanged through task completion and clear it after its last use, including on failure.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="ArgumentException">The PIN is malformed UTF-8 or violates the normalized PIN constraints.</exception>
    /// <exception cref="NotSupportedException">The runtime cannot normalize a non-ASCII new PIN.</exception>
    /// <exception cref="CtapException">If the authenticator rejects setup, for example because a PIN is already set or device PIN policy is not met.</exception>
    /// <exception cref="BadResponseException">The key-agreement response is malformed or carries an invalid key.</exception>
    /// <remarks>The PIN must not end in 0x00. This method right-zero-pads it to exactly 64 bytes before encryption; AES adds no padding.</remarks>
    public async Task SetPinAsync(ReadOnlyMemory<byte> newPin, CancellationToken cancellationToken = default)
    {
        EnsureNotDisposed();
        byte[] pinBytes = NormalizeAndPadNewPin(newPin.Span, nameof(newPin));
        byte[]? sharedSecret = null;
        byte[]? newPinEnc = null;
        byte[]? pinUvAuthParam = null;
        try
        {
            var authenticatorKey = await GetKeyAgreementAsync(cancellationToken).ConfigureAwait(false);
            var (platformKey, secret) = _protocol.Encapsulate(authenticatorKey);
            sharedSecret = secret;
            newPinEnc = _protocol.Encrypt(sharedSecret, pinBytes);

            // Compute pinUvAuthParam = authenticate(sharedSecret, newPinEnc)
            pinUvAuthParam = _protocol.Authenticate(sharedSecret, newPinEnc);

            using var builder = CtapRequestBuilder.Create(CtapCommand.ClientPin);
            builder
                .WithInt(ClientPinParam.PinUvAuthProtocol, _protocol.Version)
                .WithInt(ClientPinParam.SubCommand, ClientPinSubCommand.SetPin)
                .WithMap(ClientPinParam.KeyAgreement, writer => WriteCoseKey(writer, platformKey))
                .WithBytes(ClientPinParam.NewPinEnc, newPinEnc)
                .WithBytes(ClientPinParam.PinUvAuthParam, pinUvAuthParam);

            await SendClearableRequestAsync(builder.Build(), cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            if (sharedSecret is not null) CryptographicOperations.ZeroMemory(sharedSecret);
            CryptographicOperations.ZeroMemory(pinBytes);
            if (newPinEnc is not null) CryptographicOperations.ZeroMemory(newPinEnc);
            if (pinUvAuthParam is not null) CryptographicOperations.ZeroMemory(pinUvAuthParam);
        }
    }

    /// <summary>
    /// Changes the existing PIN on the authenticator.
    /// </summary>
    /// <param name="currentPin">
    ///     The borrowed, unpadded UTF-8 bytes of the current PIN, hashed unchanged.
    ///     Keep it unchanged through task completion and clear it after its last use, including on failure.
    /// </param>
    /// <param name="newPin">
    ///     The borrowed, unpadded UTF-8 new PIN, normalized to NFC by the SDK. Meet the current
    ///     device minimum in code points and additional policy. Keep it unchanged through task
    ///     completion and clear it after its last use.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="ArgumentException">Either PIN is malformed UTF-8 or the normalized new PIN violates its constraints.</exception>
    /// <exception cref="NotSupportedException">The runtime cannot normalize a non-ASCII new PIN.</exception>
    /// <exception cref="CtapException">If the authenticator rejects the change, including an incorrect/blocked current PIN or a new PIN that violates policy.</exception>
    /// <exception cref="BadResponseException">The key-agreement response is malformed or carries an invalid key.</exception>
    /// <remarks>
    /// A successful change invalidates existing authenticator tokens. This helper does not retain
    /// authorization state or roll the change back; a failed or canceled call is not proof that
    /// the device PIN remained unchanged.
    /// </remarks>
    public async Task ChangePinAsync(
        ReadOnlyMemory<byte> currentPin,
        ReadOnlyMemory<byte> newPin,
        CancellationToken cancellationToken = default)
    {
        EnsureNotDisposed();
        ValidateExistingPin(currentPin.Span, nameof(currentPin));
        byte[] newPinBytes = NormalizeAndPadNewPin(newPin.Span, nameof(newPin));
        byte[]? sharedSecret = null;
        byte[]? pinHashEnc = null;
        byte[]? newPinEnc = null;
        byte[]? message = null;
        byte[]? currentPinHash = null;
        byte[]? pinUvAuthParam = null;
        try
        {
            var authenticatorKey = await GetKeyAgreementAsync(cancellationToken).ConfigureAwait(false);
            var (platformKey, secret) = _protocol.Encapsulate(authenticatorKey);
            sharedSecret = secret;
            // Compute PIN hash for current PIN: LEFT(SHA-256(currentPin), 16)
            currentPinHash = ComputePinHash(currentPin.Span);
            pinHashEnc = _protocol.Encrypt(sharedSecret, currentPinHash);

            newPinEnc = _protocol.Encrypt(sharedSecret, newPinBytes);

            // Compute pinUvAuthParam = authenticate(sharedSecret, newPinEnc || pinHashEnc)
            message = new byte[newPinEnc.Length + pinHashEnc.Length];
            newPinEnc.CopyTo(message.AsSpan());
            pinHashEnc.CopyTo(message.AsSpan(newPinEnc.Length));

            pinUvAuthParam = _protocol.Authenticate(sharedSecret, message);

            using var builder = CtapRequestBuilder.Create(CtapCommand.ClientPin);
            builder
                .WithInt(ClientPinParam.PinUvAuthProtocol, _protocol.Version)
                .WithInt(ClientPinParam.SubCommand, ClientPinSubCommand.ChangePin)
                .WithMap(ClientPinParam.KeyAgreement, writer => WriteCoseKey(writer, platformKey))
                .WithBytes(ClientPinParam.PinHashEnc, pinHashEnc)
                .WithBytes(ClientPinParam.NewPinEnc, newPinEnc)
                .WithBytes(ClientPinParam.PinUvAuthParam, pinUvAuthParam);

            await SendClearableRequestAsync(builder.Build(), cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            if (sharedSecret is not null) CryptographicOperations.ZeroMemory(sharedSecret);
            if (currentPinHash is not null) CryptographicOperations.ZeroMemory(currentPinHash);
            if (pinHashEnc is not null) CryptographicOperations.ZeroMemory(pinHashEnc);
            if (newPinEnc is not null) CryptographicOperations.ZeroMemory(newPinEnc);
            if (message is not null) CryptographicOperations.ZeroMemory(message);
            CryptographicOperations.ZeroMemory(newPinBytes);
            if (pinUvAuthParam is not null) CryptographicOperations.ZeroMemory(pinUvAuthParam);
        }
    }

    /// <summary>
    /// Requests a token with the legacy getPinToken subcommand using the PIN.
    /// </summary>
    /// <param name="pin">
    ///     The borrowed, unpadded UTF-8 bytes of the existing PIN. Keep them unchanged through task
    ///     completion and clear them after their last use.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A new caller-owned decrypted token. Clear it after its last use, including if a subsequent operation fails. V1 tokens are 16 or 32 bytes; V2 tokens are 32 bytes.</returns>
    /// <exception cref="BadResponseException">The key-agreement or token response is malformed, the authenticator's
    /// key-agreement key is not a valid P-256 key, or the encrypted or decrypted token has an invalid length for
    /// protocol 1 or 2.</exception>
    /// <exception cref="ArgumentException">If the PIN is not valid UTF-8.</exception>
    /// <exception cref="CtapException">If the PIN is incorrect.</exception>
    /// <remarks>
    /// Use <see cref="IPinUvAuthProtocol.Authenticate"/> to compute pinUvAuthParam, not to
    /// establish device authorization. Under CTAP 2.1, legacy tokens receive default MakeCredential
    /// and GetAssertion permissions and bind to the RP on first use, unless
    /// noMcGaPermissionsWithClientPin suppresses those permissions. This command sends no explicit
    /// permissions or RP ID; it does not grant arbitrary administrative permissions. PIN token
    /// issuance does not itself establish user presence.
    /// </remarks>
    public async Task<byte[]> GetPinTokenAsync(
        ReadOnlyMemory<byte> pin,
        CancellationToken cancellationToken = default)
    {
        EnsureNotDisposed();
        ValidateExistingPin(pin.Span, nameof(pin));

        // Get authenticator's key agreement key
        var authenticatorKey = await GetKeyAgreementAsync(cancellationToken)
            .ConfigureAwait(false);

        // Perform ECDH key agreement
        var (platformKey, sharedSecret) = _protocol.Encapsulate(authenticatorKey);

        byte[]? pinHashEnc = null;
        byte[]? pinHash = null;
        try
        {
            // Compute PIN hash: LEFT(SHA-256(pin), 16)
            pinHash = ComputePinHash(pin.Span);
            pinHashEnc = _protocol.Encrypt(sharedSecret, pinHash);

            using var builder = CtapRequestBuilder.Create(CtapCommand.ClientPin);
            builder
                .WithInt(ClientPinParam.PinUvAuthProtocol, _protocol.Version)
                .WithInt(ClientPinParam.SubCommand, ClientPinSubCommand.GetPinToken)
                .WithMap(ClientPinParam.KeyAgreement, writer => WriteCoseKey(writer, platformKey))
                .WithBytes(ClientPinParam.PinHashEnc, pinHashEnc);

            return await SendTokenRequestAsync(builder.Build(), sharedSecret, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(sharedSecret);
            if (pinHash is not null) CryptographicOperations.ZeroMemory(pinHash);
            if (pinHashEnc is not null) CryptographicOperations.ZeroMemory(pinHashEnc);
        }
    }

    /// <summary>
    /// Requests a PIN/UV auth token using PIN, with explicit permissions when supported.
    /// </summary>
    /// <param name="pin">
    ///     The borrowed, unpadded UTF-8 bytes of the existing PIN. Keep them unchanged through task
    ///     completion and clear them after their last use.
    /// </param>
    /// <param name="permissions">The nonzero permissions to request. The caller must choose a valid combination supported by the authenticator; only None is locally rejected.</param>
    /// <param name="rpId">Required for MakeCredential/GetAssertion permissions; optional to restrict CredentialManagement to one RP; ignored for BioEnrollment, LargeBlobWrite, AuthenticatorConfig and CredentialManagementRO. Null or empty omits the field.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A new caller-owned decrypted token. Clear it after its last use, including on subsequent failure. V1 tokens are 16 or 32 bytes; V2 tokens are 32 bytes. The array carries no permission, RP, expiry or persistence metadata.</returns>
    /// <exception cref="BadResponseException">The key-agreement or token response is malformed, the authenticator's
    /// key-agreement key is not a valid P-256 key, or the encrypted or decrypted token has an invalid length for
    /// protocol 1 or 2.</exception>
    /// <exception cref="ArgumentException">If the PIN is not valid UTF-8 or permissions is None.</exception>
    /// <exception cref="CtapException">If the PIN is incorrect or permissions are invalid.</exception>
    /// <remarks>
    /// <para>
    /// This method calls the supplied session's GetInfoAsync. With a concrete Ctap2Session,
    /// that is a fresh authenticator query. If and only if options contains pinUvAuthToken=true,
    /// it sends getPinUvAuthTokenUsingPinWithPermissions (0x09). Otherwise it calls legacy
    /// getPinToken (0x05), dropping the requested permissions and RP ID. The supplied protocol
    /// version is unchanged, and a failed 0x09 exchange is not retried with 0x05.
    /// </para>
    /// <para>
    /// Permission-token issuance requires a configured clientPin and pinUvAuthToken=true.
    /// The authenticator also checks operation capabilities and noMcGaPermissionsWithClientPin;
    /// this helper does not preflight these checks or enforce RP requirements. PIN acquisition
    /// does not establish user presence, and no PIN retry loop is performed.
    /// </para>
    /// <para>
    /// CredentialManagementRO is CTAP 2.2's persistent read-only permission (pcmr). Request it
    /// alone, only with perCredMgmtRO=true; the authenticator ignores RP ID. Ordinary token timers
    /// are not its lifetime contract. This helper does not check those conditions or model persistent
    /// token identity; legacy fallback cannot request pcmr.
    /// </para>
    /// </remarks>
    public async Task<byte[]> GetPinUvAuthTokenUsingPinAsync(
        ReadOnlyMemory<byte> pin,
        PinUvAuthTokenPermissions permissions,
        string? rpId = null,
        CancellationToken cancellationToken = default)
    {
        EnsureNotDisposed();
        ValidateExistingPin(pin.Span, nameof(pin));

        if (permissions == PinUvAuthTokenPermissions.None)
        {
            throw new ArgumentException("At least one permission must be specified.", nameof(permissions));
        }

        // Choose the subcommand from GetInfo, not the protocol version. Concrete Ctap2Session
        // queries fresh info; absent/false pinUvAuthToken drops permissions and RP on legacy 0x05.
        var info = await _session.GetInfoAsync(cancellationToken).ConfigureAwait(false);
        return await GetPinUvAuthTokenUsingPinAsync(info, pin, permissions, rpId, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Requests a PIN/UV auth token using PIN, choosing the subcommand from a GetInfo snapshot the
    /// caller already holds instead of querying the authenticator again.
    /// </summary>
    /// <remarks>
    /// For callers that read GetInfo once per operation, such as one WebAuthn ceremony. Otherwise
    /// identical to the public overload.
    /// </remarks>
    internal async Task<byte[]> GetPinUvAuthTokenUsingPinAsync(
        AuthenticatorInfo info,
        ReadOnlyMemory<byte> pin,
        PinUvAuthTokenPermissions permissions,
        string? rpId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(info);
        EnsureNotDisposed();
        ValidateExistingPin(pin.Span, nameof(pin));

        if (permissions == PinUvAuthTokenPermissions.None)
        {
            throw new ArgumentException("At least one permission must be specified.", nameof(permissions));
        }

        bool supportsTokenWithPermissions = info.Options.TryGetValue("pinUvAuthToken", out var isSupported) && isSupported;

        if (!supportsTokenWithPermissions)
        {
            return await GetPinTokenAsync(pin, cancellationToken).ConfigureAwait(false);
        }

        // Get authenticator's key agreement key
        var authenticatorKey = await GetKeyAgreementAsync(cancellationToken)
            .ConfigureAwait(false);

        // Perform ECDH key agreement
        var (platformKey, sharedSecret) = _protocol.Encapsulate(authenticatorKey);

        byte[]? pinHashEnc = null;
        byte[]? pinHash = null;
        try
        {
            // Compute PIN hash: LEFT(SHA-256(pin), 16)
            pinHash = ComputePinHash(pin.Span);
            pinHashEnc = _protocol.Encrypt(sharedSecret, pinHash);

            using var builder = CtapRequestBuilder.Create(CtapCommand.ClientPin);
            builder
                .WithInt(ClientPinParam.PinUvAuthProtocol, _protocol.Version)
                .WithInt(ClientPinParam.SubCommand, ClientPinSubCommand.GetPinUvAuthTokenUsingPinWithPermissions)
                .WithMap(ClientPinParam.KeyAgreement, writer => WriteCoseKey(writer, platformKey))
                .WithBytes(ClientPinParam.PinHashEnc, pinHashEnc)
                .WithUInt(ClientPinParam.Permissions, (uint)permissions);

            if (!string.IsNullOrEmpty(rpId))
            {
                builder.WithString(ClientPinParam.RpId, rpId);
            }

            return await SendTokenRequestAsync(builder.Build(), sharedSecret, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(sharedSecret);
            if (pinHash is not null) CryptographicOperations.ZeroMemory(pinHash);
            if (pinHashEnc is not null) CryptographicOperations.ZeroMemory(pinHashEnc);
        }
    }

    /// <summary>
    /// Requests a permission token using the authenticator's configured built-in user verification.
    /// </summary>
    /// <param name="permissions">The nonzero permissions to request. Choose a valid, supported combination; CredentialManagementRO must be requested alone.</param>
    /// <param name="rpId">Required for MakeCredential/GetAssertion; optional to scope CredentialManagement; ignored for BioEnrollment, LargeBlobWrite, AuthenticatorConfig and CredentialManagementRO. Null or empty omits the field.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A new caller-owned decrypted token. Clear it after its last use, including on subsequent failure. V1 tokens are 16 or 32 bytes; V2 tokens are 32 bytes. No scope or persistence metadata accompanies the array.</returns>
    /// <exception cref="BadResponseException">The key-agreement or token response is malformed, the authenticator's
    /// key-agreement key is not a valid P-256 key, or the encrypted or decrypted token has an invalid length for
    /// protocol 1 or 2.</exception>
    /// <exception cref="ArgumentException">If permissions is None.</exception>
    /// <exception cref="CtapException">If UV fails or permissions are invalid.</exception>
    /// <remarks>
    /// <para>
    /// Use this method when GetInfo reports both uv=true and pinUvAuthToken=true and built-in
    /// UV, such as biometrics, is configured. CTAP 2.1 requires the authenticator to implement
    /// this subcommand when both option IDs are true; it does not require the caller to invoke it.
    /// Operation capabilities also apply; BioEnrollment and AuthenticatorConfig additionally
    /// require uvBioEnroll and uvAcfg respectively. This helper checks only nonzero permissions;
    /// it does not query GetInfo or preflight these capabilities, configuration or RP requirements.
    /// </para>
    /// <para>
    /// The authenticator performs the verification interaction and may establish user presence.
    /// This helper uses generic CBOR exchange, so no operation-specific SDK touch notification is
    /// guaranteed. It performs one token request without an automatic UV retry or PIN fallback;
    /// the caller or higher-level client decides recovery from UV errors.
    /// </para>
    /// <para>
    /// CredentialManagementRO requests CTAP 2.2's persistent read-only token only when
    /// perCredMgmtRO=true and no other permission is requested. RP ID is ignored. The helper
    /// does not enforce those conditions or manage the persistent token's lifetime.
    /// </para>
    /// </remarks>
    public async Task<byte[]> GetPinUvAuthTokenUsingUvAsync(
        PinUvAuthTokenPermissions permissions,
        string? rpId = null,
        CancellationToken cancellationToken = default)
    {
        EnsureNotDisposed();

        if (permissions == PinUvAuthTokenPermissions.None)
        {
            throw new ArgumentException("At least one permission must be specified.", nameof(permissions));
        }

        // Get authenticator's key agreement key
        var authenticatorKey = await GetKeyAgreementAsync(cancellationToken)
            .ConfigureAwait(false);

        return await GetPinUvAuthTokenUsingUvAsync(authenticatorKey, permissions, rpId, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Requests a permission token by built-in user verification with a key-agreement key the caller
    /// already read through <see cref="GetKeyAgreementAsync"/>.
    /// </summary>
    /// <remarks>
    /// Lets a caller tell a failed key agreement apart from a rejected verification: a
    /// <see cref="CtapException"/> from this overload comes from the token request itself.
    /// </remarks>
    internal async Task<byte[]> GetPinUvAuthTokenUsingUvAsync(
        Dictionary<int, object?> authenticatorKey,
        PinUvAuthTokenPermissions permissions,
        string? rpId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(authenticatorKey);
        EnsureNotDisposed();

        if (permissions == PinUvAuthTokenPermissions.None)
        {
            throw new ArgumentException("At least one permission must be specified.", nameof(permissions));
        }

        // Perform ECDH key agreement
        var (platformKey, sharedSecret) = _protocol.Encapsulate(authenticatorKey);

        try
        {
            using var builder = CtapRequestBuilder.Create(CtapCommand.ClientPin)
                .WithInt(ClientPinParam.PinUvAuthProtocol, _protocol.Version)
                .WithInt(ClientPinParam.SubCommand, ClientPinSubCommand.GetPinUvAuthTokenUsingUvWithPermissions)
                .WithMap(ClientPinParam.KeyAgreement, writer => WriteCoseKey(writer, platformKey))
                .WithUInt(ClientPinParam.Permissions, (uint)permissions);

            if (!string.IsNullOrEmpty(rpId))
            {
                builder.WithString(ClientPinParam.RpId, rpId);
            }

            return await SendTokenRequestAsync(builder.Build(), sharedSecret, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(sharedSecret);
        }
    }

    private async Task<byte[]> SendTokenRequestAsync(byte[] request, byte[] sharedSecret,
        CancellationToken cancellationToken)
    {
        try
        {
            if (_session is Ctap2Session ownedSession)
            {
                return await ownedSession.DecodePinTokenResponseAsync(request,
                    response => DecodePinToken(response, sharedSecret), cancellationToken).ConfigureAwait(false);
            }

            // A custom session may be lending arbitrary memory; decode without mutating its response.
            var borrowedResponse = await _session.SendCborRequestAsync(request, cancellationToken).ConfigureAwait(false);
            return DecodePinToken(borrowedResponse, sharedSecret);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(request);
        }
    }

    private async Task<ReadOnlyMemory<byte>> SendClearableRequestAsync(byte[] request, CancellationToken cancellationToken)
    {
        try
        {
            return await _session.SendCborRequestAsync(request, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(request);
        }
    }

    /// <summary>
    /// Gets the authenticator's key agreement public key.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The COSE public key as a dictionary.</returns>
    internal async Task<Dictionary<int, object?>> GetKeyAgreementAsync(
        CancellationToken cancellationToken = default)
    {
        EnsureNotDisposed();

        var request = CtapRequestBuilder.Create(CtapCommand.ClientPin)
            .WithInt(ClientPinParam.PinUvAuthProtocol, _protocol.Version)
            .WithInt(ClientPinParam.SubCommand, ClientPinSubCommand.GetKeyAgreement)
            .Build();

        var response = await _session.SendCborRequestAsync(request, cancellationToken)
            .ConfigureAwait(false);

        var authenticatorKey = DecodeResponse(response, ParseKeyAgreementResponse);
        ThrowIfInvalidAuthenticatorKey(authenticatorKey);
        return authenticatorKey;
    }

    // CTAP 2.1 §6.5.6: getKeyAgreement returns an EC2 ECDH-ES+HKDF-256 P-256 public key. Validating it here
    // keeps the protocol's own argument errors from being reported as device errors.
    private static void ThrowIfInvalidAuthenticatorKey(IReadOnlyDictionary<int, object?> key)
    {
        if (key.GetValueOrDefault(1) is not 2 || key.GetValueOrDefault(3) is not -25 || key.GetValueOrDefault(-1) is not 1
            || key.GetValueOrDefault(-2) is not byte[] { Length: 32 } x
            || key.GetValueOrDefault(-3) is not byte[] { Length: 32 } y)
        {
            throw new BadResponseException(
                "The authenticator's key-agreement key is not an ECDH-ES+HKDF-256 P-256 key with 32-byte coordinates.");
        }

        try
        {
            EcCurvePoint.ThrowIfNotOnCurve(Oids.P256, x, y);
        }
        catch (CryptographicException ex)
        {
            throw new BadResponseException("The authenticator's key-agreement key is not a point on P-256.", ex);
        }
    }

    private static T DecodeResponse<T>(ReadOnlyMemory<byte> response, Func<ReadOnlyMemory<byte>, T> decode)
    {
        try
        {
            return decode(response);
        }
        catch (Exception ex) when (ex is CborContentException or OverflowException
                                       or InvalidOperationException and not ObjectDisposedException)
        {
            throw new BadResponseException("The authenticator returned a malformed ClientPIN response.", ex);
        }
    }

    private static void ValidateExistingPin(ReadOnlySpan<byte> pin, string paramName)
    {
        if (!Utf8.IsValid(pin))
            throw new ArgumentException("PIN must be valid UTF-8.", paramName);
    }

    private static bool CheckNfcSupport()
    {
        // Invariant mode accepts the operation but leaves decomposed text unchanged.
        Span<char> probe = stackalloc char[2];
        try
        {
            return "e\u0301".AsSpan().TryNormalize(probe, out int written) && written == 1 && probe[0] == '\u00E9';
        }
        catch (PlatformNotSupportedException)
        {
            return false;
        }
    }

    private static byte[] NormalizeAndPadNewPin(ReadOnlySpan<byte> pin, string paramName)
    {
        ValidateExistingPin(pin, paramName);
        if (Ascii.IsValid(pin))
        {
            ValidateNewPin(pin.Length, pin.Length, !pin.IsEmpty && pin[^1] == 0, paramName);
            byte[] padded = new byte[PinBlockSize];
            pin.CopyTo(padded);
            return padded;
        }

        if (!SupportsNfc)
            throw new NotSupportedException("Non-ASCII CTAP PINs require .NET globalization support for NFC normalization.");

        return NormalizeNonAsciiPin(pin, paramName);
    }

    private static byte[] NormalizeNonAsciiPin(ReadOnlySpan<byte> pin, string paramName)
    {
        int charCount = Encoding.UTF8.GetCharCount(pin);
        char[]? rented = null;
        Span<char> decoded = charCount <= 192 ? stackalloc char[charCount] : (rented = ArrayPool<char>.Shared.Rent(charCount)).AsSpan(0, charCount);
        // For well-formed text UTF-8 length is always at least the UTF-16 length.
        Span<char> normalized = stackalloc char[PinMaxLength];
        Span<byte> padded = stackalloc byte[PinBlockSize];
        padded.Clear();
        try
        {
            Encoding.UTF8.GetChars(pin, decoded);
            if (!((ReadOnlySpan<char>)decoded).TryNormalize(normalized, out int written))
                throw new ArgumentException("The normalized PIN must not exceed 63 UTF-8 bytes.", paramName);

            var text = normalized[..written];
            int runeCount = 0;
            foreach (var _ in text.EnumerateRunes())
                runeCount++;

            ValidateNewPin(runeCount, Encoding.UTF8.GetByteCount(text), !text.IsEmpty && text[^1] == '\0', paramName);
            Encoding.UTF8.GetBytes(text, padded);
            return padded.ToArray();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(decoded));
            if (rented is not null)
                ArrayPool<char>.Shared.Return(rented);
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(normalized));
            CryptographicOperations.ZeroMemory(padded);
        }
    }

    private static void ValidateNewPin(int codePoints, int bytes, bool endsInNull, string paramName)
    {
        if (codePoints < PinMinLength || bytes > PinMaxLength || endsInNull)
            throw new ArgumentException("The normalized PIN must have at least four Unicode code points, at most 63 UTF-8 bytes, and no trailing NUL.", paramName);
    }

    private static byte[] ComputePinHash(ReadOnlySpan<byte> pin)
    {
        Span<byte> hash = stackalloc byte[32];
        try
        {
            SHA256.HashData(pin, hash);
            return hash[..16].ToArray();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(hash);
        }
    }

    private static (int Retries, bool? PowerCycleRequired) ParseRetriesResponse(ReadOnlyMemory<byte> data, int retryKey)
    {
        var reader = new CborReader(data, CborConformanceMode.Ctap2Canonical);
        var mapLength = reader.ReadStartMap();
        int? retries = null;
        bool? isPowerCycleRequired = null;

        for (var i = 0; i < mapLength; i++)
        {
            var key = reader.ReadInt32();

            if (key == retryKey)
            {
                if (reader.PeekState() != CborReaderState.UnsignedInteger)
                    throw new BadResponseException("The ClientPIN retry count is not a nonnegative Int32.");

                ulong count = reader.ReadUInt64();
                if (count > int.MaxValue)
                    throw new BadResponseException("The ClientPIN retry count exceeds Int32.MaxValue.");

                retries = (int)count;
            }
            else if (retryKey == ClientPinResponse.PinRetries && key == ClientPinResponse.PowerCycleState)
            {
                isPowerCycleRequired = reader.ReadBoolean();
            }
            else
            {
                reader.SkipValue();
            }
        }

        reader.ReadEndMap();
        if (reader.BytesRemaining != 0 || retries is null)
            throw new BadResponseException("The ClientPIN retry response must contain the retry count in one complete map.");

        return (retries.Value, isPowerCycleRequired);
    }

    private static Dictionary<int, object?> ParseKeyAgreementResponse(ReadOnlyMemory<byte> data)
    {
        var reader = new CborReader(data, CborConformanceMode.Ctap2Canonical);
        var mapLength = reader.ReadStartMap();

        Dictionary<int, object?>? keyAgreement = null;

        for (var i = 0; i < mapLength; i++)
        {
            var key = reader.ReadInt32();

            if (key == ClientPinResponse.KeyAgreement)
            {
                keyAgreement = ParseCoseKey(reader);
            }
            else
            {
                reader.SkipValue();
            }
        }

        reader.ReadEndMap();

        return keyAgreement ?? throw new BadResponseException(
            "The ClientPIN key-agreement response is missing its keyAgreement field.");
    }

    private byte[] DecodePinToken(ReadOnlyMemory<byte> data, ReadOnlySpan<byte> sharedSecret)
    {
        byte[] encryptedToken = DecodeResponse(data, ParsePinTokenResponse);
        byte[]? token = null;
        try
        {
            ThrowIfInvalidEncryptedTokenLength(encryptedToken.Length);
            token = _protocol.Decrypt(sharedSecret, encryptedToken);
            bool isValidLength = _protocol.Version switch
            {
                1 => token.Length is 16 or 32,
                2 => token.Length == 32,
                _ => true // This SDK does not define the token shape for other protocol versions.
            };
            if (!isValidLength)
                throw new BadResponseException("The decrypted PIN/UV token has an invalid length for its protocol.");

            byte[] result = token;
            token = null;
            return result;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(encryptedToken);
            if (token is not null)
                CryptographicOperations.ZeroMemory(token);
        }
    }

    // Protocol 1 ciphertext is AES-CBC blocks; protocol 2 prefixes a 16-byte IV to at least one block.
    private void ThrowIfInvalidEncryptedTokenLength(int length)
    {
        bool isValidLength = _protocol.Version switch
        {
            1 => length > 0 && length % 16 == 0,
            2 => length >= 32 && length % 16 == 0,
            _ => true // This SDK does not define the ciphertext shape for other protocol versions.
        };
        if (!isValidLength)
            throw new BadResponseException("The encrypted PIN/UV token has an invalid length for its protocol.");
    }

    private static byte[] ParsePinTokenResponse(ReadOnlyMemory<byte> data)
    {
        var reader = new CborReader(data, CborConformanceMode.Ctap2Canonical);
        var mapLength = reader.ReadStartMap();
        ReadOnlyMemory<byte> encodedToken = default;

        for (var i = 0; i < mapLength; i++)
        {
            var key = reader.ReadInt32();

            if (key == ClientPinResponse.PinUvAuthToken)
            {
                encodedToken = reader.ReadEncodedValue();
            }
            else
            {
                reader.SkipValue();
            }
        }

        reader.ReadEndMap();

        if (reader.BytesRemaining != 0 || encodedToken.IsEmpty)
            throw new BadResponseException("The ClientPIN token response must contain pinUvAuthToken in one complete map.");

        return new CborReader(encodedToken, CborConformanceMode.Ctap2Canonical).ReadByteString();
    }

    private static Dictionary<int, object?> ParseCoseKey(CborReader reader)
    {
        var mapLength = reader.ReadStartMap();
        var result = new Dictionary<int, object?>((int)mapLength!);

        for (var i = 0; i < mapLength; i++)
        {
            var key = reader.ReadInt32();

            switch (reader.PeekState())
            {
                case CborReaderState.UnsignedInteger:
                case CborReaderState.NegativeInteger:
                    result[key] = reader.ReadInt32();
                    break;
                case CborReaderState.ByteString:
                    result[key] = reader.ReadByteString();
                    break;
                case CborReaderState.TextString:
                    result[key] = reader.ReadTextString();
                    break;
                case CborReaderState.Null:
                    reader.ReadNull();
                    result[key] = null;
                    break;
                default:
                    reader.SkipValue();
                    break;
            }
        }

        reader.ReadEndMap();
        return result;
    }

    private void EnsureNotDisposed()
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
    }

    /// <summary>Disposes the supplied protocol and marks this helper disposed, without disposing the borrowed session.</summary>
    /// <remarks>Repeated disposal has no effect. Operations reject subsequent use; Protocol remains readable. Caller PINs and returned tokens are not cleared by this method.</remarks>
    public void Dispose()
    {
        if (_isDisposed)
            return;

        _protocol.Dispose();
        _isDisposed = true;
    }
}