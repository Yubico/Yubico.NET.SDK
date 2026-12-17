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

using System.Formats.Cbor;
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Ctap2;
using Yubico.YubiKit.Ctap2.Cose;
using Yubico.YubiKit.Ctap2.Credentials;
using Yubico.YubiKit.Ctap2.Pin;
using Yubico.YubiKit.WebAuthn.Attestation;
using Yubico.YubiKit.WebAuthn.Client.Authentication;
using Yubico.YubiKit.WebAuthn.Client.Registration;
using Yubico.YubiKit.WebAuthn.Client.UserVerification;
using Yubico.YubiKit.WebAuthn.Cose;
using Yubico.YubiKit.WebAuthn.Extensions;
using Yubico.YubiKit.WebAuthn.Extensions.Processing;
using Yubico.YubiKit.WebAuthn.Preferences;

namespace Yubico.YubiKit.WebAuthn.Client;

/// <content>The MakeCredential (registration) ceremony.</content>
public sealed partial class WebAuthnClient
{
    /// <summary>
    /// Creates a new WebAuthn credential via CTAP2 MakeCredential.
    /// </summary>
    /// <param name="options">The registration options.</param>
    /// <param name="pinBytes">
    /// Optional PIN bytes (UTF-8 encoded). The caller owns and zeroes this memory. A supplied PIN takes
    /// precedence when the authenticator permits a PIN for the operation: the client sends it at most
    /// once and skips built-in verification, and a rejected PIN fails the operation without prompting.
    /// When the authenticator does not permit a PIN for the operation or has none set, the PIN is not
    /// sent and configured built-in verification may be requested instead. When omitted, the client
    /// uses built-in verification if the key has it configured, and asks the configured
    /// <see cref="ICredentialPrompt"/> for a PIN otherwise or as a fallback; if no PIN can be obtained the
    /// operation fails with <see cref="WebAuthnClientErrorCode.PinRequired"/>.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The registration response with credential details.</returns>
    /// <remarks>
    /// <para>
    /// The response must be verified by the RP server before registration is accepted. A failure during
    /// extension output processing can occur after the credential has been created; it does not roll
    /// creation back. The timeout signals cooperative cancellation, not a hard completion deadline;
    /// see <see cref="PublicKeyCredentialCreationOptions.Timeout"/>.
    /// </para>
    /// <para>
    /// When built-in verification is used without a token, a fitting exclude list is checked by the
    /// authenticator during credential creation. Larger lists can require interactive verification
    /// before the creation command; the SDK does not cache a user gesture across these commands.
    /// </para>
    /// <para>
    /// The client reads GetInfo once per call. When verification is needed and no supplied PIN can be
    /// used, it calls <see cref="ICredentialPrompt.RequestUserVerificationAsync"/> once before built-in
    /// verification; see <see cref="WebAuthnClientOptions.CredentialPrompt"/>.
    /// </para>
    /// <para>
    /// Capability discovery, PIN/UV token acquisition, transport operations, and extension output
    /// processing can propagate lower-level exceptions; not every failure is normalized to
    /// <see cref="WebAuthnClientException"/>.
    /// </para>
    /// </remarks>
    /// <exception cref="WebAuthnClientException">
    /// Request validation or a mapped ceremony failure occurred. A rejected or blocked PIN or built-in
    /// verification reports <see cref="WebAuthnClientErrorCode.NotAllowed"/> with
    /// <see cref="WebAuthnClientException.RetriesRemaining"/> when known.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// The operation observed caller cancellation, or the credential prompt abandoned built-in verification.
    /// </exception>
    /// <exception cref="BadResponseException">
    /// The authenticator returns a malformed response, including a malformed credential public key.
    /// </exception>
    public async Task<RegistrationResponse> MakeCredentialAsync(
        PublicKeyCredentialCreationOptions options,
        ReadOnlyMemory<byte>? pinBytes = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        ArgumentNullException.ThrowIfNull(options);

        // Validate before the timer starts (WebAuthn L3 §5.1.3 orders the checks before lifetimeTimer).
        ValidateRegistrationOptions(options);
        EnsureRpIdAuthorized(options.Rp.Id);

        if (options.ResidentKey == Preferences.ResidentKeyPreference.Discouraged
            && options.Extensions?.LargeBlob?.Support == Extensions.Inputs.LargeBlobSupport.Required)
        {
            throw new WebAuthnClientException(WebAuthnClientErrorCode.NotSupported,
                "Required largeBlob storage needs a discoverable credential.");
        }

        using var deadline = CeremonyDeadline.Start(options.Timeout, cancellationToken);
        try
        {
            return await MakeCredentialCoreAsync(options, pinBytes, deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (deadline.IsExpired)
        {
            throw CeremonyTimedOut(deadline.EffectiveTimeout, ex);
        }
    }

    /// <summary>
    /// Runs the MakeCredential ceremony: validation, UV/PIN decision, token acquisition,
    /// excludeList pre-flight, and CTAP execution.
    /// </summary>
    private async Task<RegistrationResponse> MakeCredentialCoreAsync(
        PublicKeyCredentialCreationOptions options,
        ReadOnlyMemory<byte>? callerPinBytes,
        CancellationToken cancellationToken)
    {
        // Build client data
        var clientData = WebAuthnClientData.Create(
            type: "webauthn.create",
            challenge: options.Challenge,
            origin: _origin,
            crossOrigin: options.CrossOrigin,
            topOrigin: options.TopOrigin);

        // Get authenticator info
        var info = await GetCeremonyInfoAsync(cancellationToken).ConfigureAwait(false);

        // Resolve the resident-key preference against the authenticator (WebAuthn L3 §5.4.6):
        // required → rk, preferred → rk only if the authenticator can, discouraged → omit.
        // An authenticator that cannot store discoverable credentials is skipped for "required" (L3 §5.1.3),
        // never downgraded to a non-discoverable credential.
        bool canResidentKey = info.Options.TryGetValue("rk", out var isRkSupported) && isRkSupported;
        bool requireResidentKey = options.ResidentKey switch
        {
            Preferences.ResidentKeyPreference.Required when !canResidentKey => throw new WebAuthnClientException(
                WebAuthnClientErrorCode.NotSupported,
                "Resident key required but the authenticator does not support discoverable credentials."),
            Preferences.ResidentKeyPreference.Required => true,
            Preferences.ResidentKeyPreference.Preferred => canResidentKey,
            _ => false
        };

        // Extension processors are created per attempt; their permissions join the token request.
        var context = new ExtensionContext(info, null, _backend);
        var permissions = PinUvAuthTokenPermissions.MakeCredential
            | (options.ExcludeCredentials is { Count: > 0 } ? PinUvAuthTokenPermissions.GetAssertion : PinUvAuthTokenPermissions.None)
            | RegistrationExtensionSession.Create(options.Extensions, options, requireResidentKey, context).Permissions;
        var uvPreference = Extensions.Processing.Processors.PrfProcessor.RequiresVerifiedCreationEvaluation(options.Extensions?.Prf, context)
            ? Preferences.UserVerificationPreference.Required : options.UserVerification;

        using var auth = new CeremonyAuth(this, info, options.Rp.Id, UserPresenceOperations.Ctap2.MakeCredential, callerPinBytes);
        IReadOnlyList<PublicKeyCredentialDescriptor>? probedExcludeList = null;
        bool isProbeVerified = false;

        var (ctapResponse, extensions) = await RunWithUvEscalationAsync(
            uvPreference, permissions, auth, AttemptAsync, cancellationToken)
            .ConfigureAwait(false);

        // Outputs are prepared outside the escalation scope, while the token is still live.
        using (extensions)
        {
            try
            {
                return await BuildRegistrationResponseAsync(ctapResponse, info, clientData, options, extensions, auth.Token, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch
            {
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(ctapResponse.AuthenticatorDataRaw.Span);
                throw;
            }
            finally
            {
                if (ctapResponse.LargeBlobKey is { } key)
                    System.Security.Cryptography.CryptographicOperations.ZeroMemory(key.Span);
                ClearUnsignedRegistrationOutputs(ctapResponse.UnsignedExtensionOutputs);
            }
        }

        async Task<(MakeCredentialResponse Response, RegistrationExtensionSession Extensions)> AttemptAsync(
            UvDecision decision, UserVerificationPreference preference, CancellationToken ct)
        {
            var extensions = RegistrationExtensionSession.Create(options.Extensions, options, requireResidentKey, context);
            try
            {
                return await AttemptWithAsync(extensions, decision, preference, ct).ConfigureAwait(false);
            }
            catch
            {
                extensions.Dispose();
                throw;
            }
        }

        async Task<(MakeCredentialResponse Response, RegistrationExtensionSession Extensions)> AttemptWithAsync(
            RegistrationExtensionSession extensions, UvDecision decision, UserVerificationPreference preference, CancellationToken ct)
        {
            await extensions.PrepareAsync(ct).ConfigureAwait(false);

            if (decision.UvOption is true && auth.Token is null && options.ExcludeCredentials is { Count: > 0 } original)
            {
                var eligible = CredentialFilter.Eligible(original, info);
                var tokenless = BuildMakeCredentialRequest(options, clientData, auth, decision, eligible,
                    requireResidentKey, info, extensions, out bool hasTokenlessPreviewSign);
                var created = await MakeCredentialWithTokenlessUvAsync(tokenless, eligible, info, clientData,
                    probedExcludeList, hasTokenlessPreviewSign, ct).ConfigureAwait(false);
                return (created, extensions);
            }

            // Exclude-list pre-flight: probe with up:false, with or without a token, and send only
            // the match so the authenticator never sees more than it can process. The final
            // makeCredential still requests user presence before reporting an excluded credential.
            // A match stays valid across a UV escalation. A miss without a token can hide a credential
            // that only answers a verified request (credProtect), so it is probed again once an
            // escalation provides a token.
            var excludeList = options.ExcludeCredentials;
            if (CanReuseExcludeProbe(probedExcludeList, isProbeVerified, auth.Token is not null))
            {
                excludeList = probedExcludeList;
            }
            else if (excludeList is { Count: > 0 })
            {
                // Registration token reuse: the probe below and the makeCredential that follows sign
                // with the same MC|GA token. This reuse is pending hardware qualification on firmware
                // 5.8: an earlier revision saw PinAuthInvalid on makeCredential after a probe with
                // the same token, while reusing a token across assertions is confirmed to work.
                isProbeVerified = auth.Token is not null;
                var matched = await ProbeCredentialsAsync(options.Rp.Id, excludeList, info, auth, ct)
                    .ConfigureAwait(false);
                excludeList = probedExcludeList = matched is null ? [] : [matched];
            }

            var request = BuildMakeCredentialRequest(options, clientData, auth, decision, excludeList,
                requireResidentKey, info, extensions, out bool hasPreviewSign);
            var response = await SendMakeCredentialAsync(request, preference, hasPreviewSign, ct).ConfigureAwait(false);
            return (response, extensions);
        }
    }

    /// <summary>
    /// Whether a cached exclude-list probe still answers for this attempt: a match always does, a
    /// miss only if it was verified or this attempt is still unverified.
    /// </summary>
    private static bool CanReuseExcludeProbe(
        IReadOnlyList<PublicKeyCredentialDescriptor>? cached, bool isCachedVerified, bool hasToken) =>
        cached is not null && (cached.Count > 0 || isCachedVerified || !hasToken);

    private async Task<MakeCredentialResponse> MakeCredentialWithTokenlessUvAsync(BackendMakeCredentialRequest request,
        IReadOnlyList<PublicKeyCredentialDescriptor> eligible, AuthenticatorInfo info, WebAuthnClientData clientData,
        IReadOnlyList<PublicKeyCredentialDescriptor>? probedExcludeList, bool hasPreviewSign, CancellationToken ct)
    {
        try
        {
            // CTAP §6.1.2 checks a fitting exclude list under the requested built-in UV policy.
            if (!FitsExcludeList(request, eligible, info))
            {
                var withoutExclusions = request with { ExcludeList = [] };
                if (!WebAuthnBackend.FitsMakeCredential(withoutExclusions, info))
                    throw OversizeMakeCredential();

                // A cached positive is useful; an unverified negative can hide credProtect level 3.
                var selected = probedExcludeList?.FirstOrDefault();
                selected ??= await CheckTokenlessUvExclusionsAsync(request.Rp.Id, eligible, info, clientData, ct).ConfigureAwait(false);
                request = selected is null ? withoutExclusions : request with { ExcludeList = [selected] };
                if (selected is not null && !WebAuthnBackend.FitsMakeCredential(request, info))
                    throw OversizeMakeCredential();
            }

            ct.ThrowIfCancellationRequested();
            // Use the Required error mapping; an already verified attempt must not replay MakeCredential.
            return await SendMakeCredentialAsync(request, UserVerificationPreference.Required, hasPreviewSign, ct).ConfigureAwait(false);
        }
        finally
        {
            Util.SensitiveMemory.Zero(request.Extensions);
        }
    }

    private static bool FitsExcludeList(BackendMakeCredentialRequest request,
        IReadOnlyList<PublicKeyCredentialDescriptor> eligible, AuthenticatorInfo info) =>
        (eligible.Count == 0 || eligible.Count <= CredentialFilter.MaxListCount(info))
        && WebAuthnBackend.FitsMakeCredential(request, info);

    private static WebAuthnClientException OversizeMakeCredential() => new(WebAuthnClientErrorCode.Constraint,
        "The makeCredential request exceeds the authenticator's maximum message size.");

    private async Task<PublicKeyCredentialDescriptor?> CheckTokenlessUvExclusionsAsync(string rpId,
        IReadOnlyList<PublicKeyCredentialDescriptor> eligible, AuthenticatorInfo info, WebAuthnClientData clientData, CancellationToken ct)
    {
        var match = await FindTokenlessUvCredentialAsync(eligible, info,
            chunk => CredentialFilter.SendChunkIfFitsAsync(_backend, BuildTokenlessUvAssertion(rpId, clientData, chunk), info, ct), ct)
            .ConfigureAwait(false);
        if (match is not { } found)
            return null;

        CredentialMatcher.ClearUnreturnedAssertion(found.Response);
        return found.Selected;
    }

    private async Task<MakeCredentialResponse> SendMakeCredentialAsync(
        BackendMakeCredentialRequest request, UserVerificationPreference preference, bool hasPreviewSign, CancellationToken ct)
    {
        try
        {
            return await _backend.MakeCredentialAsync(request, ct).ConfigureAwait(false);
        }
        catch (CtapException ex) when (!ShouldRetryWithRequiredUv(ex, preference))
        {
            throw MapCeremonyCtapException(ex, hasPreviewSign);
        }
        finally
        {
            Util.SensitiveMemory.Zero(request.Extensions);
        }
    }

    private static void ClearUnsignedRegistrationOutputs(IReadOnlyDictionary<string, Memory<byte>>? unsigned)
    {
        // PreviewSign decodes the byte-string payload into independent storage; no published output
        // retains any of these outer dictionary values. Run after the last processor has used them.
        if (unsigned is not null)
            foreach (var encoded in unsigned.Values)
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(encoded.Span);
    }

    private static BackendMakeCredentialRequest BuildMakeCredentialRequest(
        PublicKeyCredentialCreationOptions options,
        WebAuthnClientData clientData,
        CeremonyAuth auth,
        UvDecision decision,
        IReadOnlyList<PublicKeyCredentialDescriptor>? excludeList,
        bool requireResidentKey,
        AuthenticatorInfo info,
        RegistrationExtensionSession extensions,
        out bool hasPreviewSign)
    {
        var pubKeyCredParams = options.PubKeyCredParams
            .Select(alg => new PublicKeyCredentialParameters { Algorithm = alg })
            .ToList();

        // Extension inputs first: an input that cannot be built must fail before any pinUvAuthParam exists.
        var extensionsCbor = extensions.PrepareInputs(auth.Token, out hasPreviewSign);
        var (pinUvAuthParam, pinUvAuthProtocol) = auth.SignClientData(clientData.Hash.Span);

        return new BackendMakeCredentialRequest
        {
            ClientDataHash = clientData.Hash,
            Rp = options.Rp,
            User = options.User,
            PubKeyCredParams = pubKeyCredParams,
            ExcludeList = excludeList,
            Extensions = extensionsCbor,
            Options = CtapOptions(decision, requireResidentKey),
            EnterpriseAttestation = options.Attestation == Preferences.AttestationPreference.Enterprise
                && info.Options.TryGetValue("ep", out var ep) && ep ? 1 : null,
            PinUvAuthParam = pinUvAuthParam,
            PinUvAuthProtocol = pinUvAuthProtocol
        };
    }

    private static async Task<RegistrationResponse> BuildRegistrationResponseAsync(
        MakeCredentialResponse ctapResponse,
        AuthenticatorInfo info,
        WebAuthnClientData clientData,
        PublicKeyCredentialCreationOptions options,
        RegistrationExtensionSession extensions,
        PinUvAuthTokenSession? tokenSession,
        CancellationToken cancellationToken)
    {
        // Extract attested credential data from AuthenticatorData
        var attestedCred = ctapResponse.AuthenticatorData.AttestedCredentialData!;

        // Decode public key from COSE
        var publicKey = DecodeCredentialPublicKey(attestedCred.CredentialPublicKey);

        // Apply the attestation conveyance preference (WebAuthn L3 §5.4.7, §5.1.3). For "none" the
        // client replaces any statement that is not a self attestation with fmt "none" and an empty
        // attStmt, so the RP never sees the attestation certificate chain it declined. The AAGUID is
        // kept as the authenticator returned it, as L3 specifies. Indirect, Direct and
        // Enterprise pass the authenticator's statement through. Indirect has no anonymization service.
        var webAuthnStatement = ctapResponse.AttestationStatement;
        if (options.Attestation == Preferences.AttestationPreference.None
            && !IsSelfAttestation(attestedCred.Aaguid, webAuthnStatement))
        {
            webAuthnStatement = NoneAttestationStatement.Empty;
        }

        // Wrap authenticator data
        var webAuthnAuthData = WebAuthnAuthenticatorData.FromOwned(ctapResponse.AuthenticatorData);

        // Create attestation object from the (possibly replaced) statement so AttestationObject,
        // RawAttestationObject and AttestationStatement agree.
        var attestationObject = WebAuthnAttestationObject.Create(webAuthnAuthData, webAuthnStatement);
        RegistrationExtensionOutputs? extensionOutputs;
        try
        {
            extensionOutputs = await extensions.PrepareOutputsAsync(ctapResponse, webAuthnAuthData, tokenSession, cancellationToken)
                .ConfigureAwait(false);
        }
        catch
        {
            // Create made an independent, unpublished copy of the signed authenticator data.
            Util.SensitiveMemory.Zero(attestationObject.RawCbor);
            throw;
        }

        return new RegistrationResponse
        {
            CredentialId = attestedCred.CredentialId,
            AttestationObject = attestationObject,
            RawAttestationObject = attestationObject.RawCbor,
            AuthenticatorData = webAuthnAuthData,
            RawAuthenticatorData = ctapResponse.AuthenticatorDataRaw,
            AttestationStatement = webAuthnStatement,
            // Advertised hints, not the live connection: reuse the ceremony's GetInfo snapshot.
            Transports = Array.AsReadOnly(info.Transports
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .Select(WebAuthnTransport.FromValue)
                .ToArray()),
            PublicKey = publicKey,
            Aaguid = new Aaguid(attestedCred.Aaguid),
            SignCount = ctapResponse.AuthenticatorData.SignCount,
            ClientData = clientData,
            ClientExtensionResults = extensionOutputs
        };
    }

    // The key arrives in a successful device response, so malformed key data is the device's.
    private static CoseKey DecodeCredentialPublicKey(ReadOnlyMemory<byte> encoded)
    {
        try
        {
            return CoseKey.Decode(encoded);
        }
        catch (Exception ex) when (ex is CborContentException or OverflowException or ArgumentException
                                       or InvalidOperationException and not ObjectDisposedException)
        {
            throw new BadResponseException("The authenticator returned a malformed credential public key.", ex);
        }
    }

    /// <summary>
    /// WebAuthn L3 §5.1.3 ("none" branch): "If the aaguid in the attested credential data is 16 zero
    /// bytes, fmt is "packed", and "x5c" is absent ... then self attestation is being used and no
    /// further action is needed."
    /// </summary>
    private static bool IsSelfAttestation(Guid aaguid, AttestationStatement statement) =>
        statement is PackedAttestationStatement { X5c: null or { Count: 0 } }
        && aaguid == Guid.Empty;
}