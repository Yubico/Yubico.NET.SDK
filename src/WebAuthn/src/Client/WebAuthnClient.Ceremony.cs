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

using System.Security.Cryptography;
using Yubico.YubiKit.Ctap2;
using Yubico.YubiKit.Ctap2.Credentials;
using Yubico.YubiKit.Ctap2.Pin;
using Yubico.YubiKit.WebAuthn.Client.UserVerification;
using Yubico.YubiKit.WebAuthn.Preferences;

namespace Yubico.YubiKit.WebAuthn.Client;

/// <content>
/// The frame both ceremonies share: token ownership, the single UV escalation, the up:false credential
/// probe, and the CTAP-to-WebAuthn error mapping.
/// </content>
public sealed partial class WebAuthnClient
{
    /// <summary>
    /// Owns the PIN/UV token for one ceremony and remembers how verification went, so a ceremony asks
    /// the application and tries built-in verification at most once, sends a caller-supplied PIN at
    /// most once, and shares one PIN prompt budget across escalation. A token is acquired again only
    /// while the ceremony is still unverified; the pinUvAuthParam it signs is zeroed when superseded or
    /// on dispose.
    /// </summary>
    private sealed class CeremonyAuth(
        WebAuthnClient client, AuthenticatorInfo info, string rpId, string operation, ReadOnlyMemory<byte>? callerPin) : IDisposable
    {
        private readonly VerificationState _state = new(client._options.MaxPromptAttempts);
        private byte[]? _lastAuthParam;

        public PinUvAuthTokenSession? Token { get; private set; }

        public bool HasCallerPin => callerPin is not null && !_state.HasUsedCallerPin;

        /// <summary>
        /// Whether an attempt under <paramref name="decision"/> requests verification: it carries a token,
        /// or it sends the CTAP "uv" option. This describes the request, not proof that the user was verified.
        /// </summary>
        public bool RequestsVerification(UvDecision decision) => Token is not null || decision.UvOption == true;

        /// <summary>Decides how this ceremony verifies the user under <paramref name="preference"/>.</summary>
        public UvDecision Decide(UserVerificationPreference preference, PinUvAuthTokenPermissions permissions) =>
            UvDecisionLogic.Decide(info, preference, HasCallerPin, client._options.CredentialPrompt is not null, permissions);

        /// <summary>
        /// Acquires the token the decision calls for and returns the decision actually in force: built-in
        /// verification that is declined or fails becomes a PIN decision.
        /// </summary>
        public async Task<UvDecision> AcquireAsync(UvDecision decision, CancellationToken cancellationToken)
        {
            ClearAuthParam();
            Token?.Dispose();
            Token = null;

            var (token, effective) = await client.AcquireTokenForDecisionAsync(
                info, decision, rpId, operation, callerPin, _state, cancellationToken).ConfigureAwait(false);
            Token = token;
            return effective;
        }

        /// <summary>
        /// Signs the client data hash with the current token (CTAP §6.1/§6.2 pinUvAuthParam), or returns
        /// nulls when the ceremony has no token. The returned buffer belongs to this object.
        /// </summary>
        public (ReadOnlyMemory<byte>? Param, byte? Protocol) SignClientData(ReadOnlySpan<byte> clientDataHash)
        {
            ClearAuthParam();
            if (Token is null)
            {
                return (null, null);
            }

            _lastAuthParam = Token.Protocol.Authenticate(Token.Token.Span, clientDataHash);
            return (_lastAuthParam, (byte)Token.Protocol.Version);
        }

        public void Dispose()
        {
            ClearAuthParam();
            Token?.Dispose();
            Token = null;
        }

        private void ClearAuthParam()
        {
            if (_lastAuthParam is not null)
            {
                CryptographicOperations.ZeroMemory(_lastAuthParam);
                _lastAuthParam = null;
            }
        }
    }

    /// <summary>
    /// Runs one ceremony attempt and, if the authenticator answers CTAP2_ERR_PUAT_REQUIRED to a
    /// request made without any verification, runs it once more with verification required. An
    /// attempt that already carried a token or the "uv" option is not escalated: its
    /// PUAT_REQUIRED maps to an error, and the ceremony state (the application's answer, the single
    /// built-in verification attempt, the caller's PIN and the prompt budget) carries over.
    /// Only the initial credential command leaves an eligible PUAT_REQUIRED unmapped. Preparation,
    /// probes and continuations handle their CTAP statuses separately and cannot retry that command.
    /// </summary>
    /// <remarks>
    /// The attempt must end at the authenticator's answer. Follow-up work that may itself fail with a
    /// CTAP status (extension output preparation) stays outside, so a failure there can never re-run
    /// the command and, for registration, create a second credential.
    /// </remarks>
    private async Task<TAttempt> RunWithUvEscalationAsync<TAttempt>(
        UserVerificationPreference preference,
        PinUvAuthTokenPermissions permissions,
        CeremonyAuth auth,
        Func<UvDecision, UserVerificationPreference, CancellationToken, Task<TAttempt>> attempt,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            var decision = await AcquireCeremonyTokenAsync(auth, auth.Decide(preference, permissions), cancellationToken)
                .ConfigureAwait(false);
            var attemptPreference = auth.RequestsVerification(decision) ? UserVerificationPreference.Required : preference;

            try
            {
                return await attempt(decision, attemptPreference, cancellationToken).ConfigureAwait(false);
            }
            catch (CtapException ex) when (ShouldRetryWithRequiredUv(ex, attemptPreference))
            {
                preference = UserVerificationPreference.Required;
            }
        }
    }

    /// <summary>
    /// Acquires the ceremony's token. Backend CTAP statuses are mapped where each backend call is made,
    /// so an exception from the application's prompt, including a <see cref="CtapException"/>, reaches
    /// the caller unchanged.
    /// </summary>
    private async Task<UvDecision> AcquireCeremonyTokenAsync(CeremonyAuth auth, UvDecision decision, CancellationToken ct)
    {
        if (decision.UseToken)
            _ = _backend.Protocol;
        return await auth.AcquireAsync(decision, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Probes <paramref name="candidates"/> with up:false (exclude-list pre-flight, allow-list selection).
    /// Probe CTAP failures other than "no match" map to <see cref="WebAuthnClientErrorCode.Unknown"/>.
    /// Unassociated successful responses fail with <see cref="WebAuthnClientErrorCode.InvalidState"/>.
    /// Neither failure can trigger verification escalation.
    /// </summary>
    /// <remarks>
    /// The ceremony's token is used as is and kept for the final command, which signs its own
    /// pinUvAuthParam over the real client data hash. Registration requests the token with both
    /// makeCredential and getAssertion permissions so one token serves the probe and the creation.
    /// This is the SDK's reuse choice, not a guarantee of authenticator acceptance; the
    /// authenticator's token state and expiry conditions (CTAP 2.1 §6.5.2) still apply.
    /// </remarks>
    private async Task<PublicKeyCredentialDescriptor?> ProbeCredentialsAsync(
        string rpId,
        IReadOnlyList<PublicKeyCredentialDescriptor> candidates,
        AuthenticatorInfo info,
        CeremonyAuth auth,
        CancellationToken cancellationToken)
    {
        try
        {
            return await CredentialFilter.SelectAsync(_backend, rpId, candidates, info, auth.Token, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (CtapException ex)
        {
            throw new WebAuthnClientException(
                WebAuthnClientErrorCode.Unknown,
                $"Pre-flight excludeList probe failed (device returned {ex.Status}). " +
                "This authenticator may not support silent excludeList probing.",
                ex);
        }
    }

    private async Task<AuthenticatorInfo> GetCeremonyInfoAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await _backend.GetInfoAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (CtapException ex)
        {
            throw MapCtapStatusToWebAuthnError(ex);
        }
    }

    private static BackendGetAssertionRequest BuildTokenlessUvAssertion(string rpId, WebAuthnClientData clientData,
        IReadOnlyList<PublicKeyCredentialDescriptor> chunk, ReadOnlyMemory<byte>? extensions = null) => new()
        {
            RpId = rpId,
            ClientDataHash = clientData.Hash,
            AllowList = chunk,
            Options = new Dictionary<string, bool> { ["uv"] = true, ["up"] = true },
            Extensions = extensions
        };

    private static async Task<(PublicKeyCredentialDescriptor Selected, GetAssertionResponse Response)?> FindTokenlessUvCredentialAsync(
        IReadOnlyList<PublicKeyCredentialDescriptor> eligible, AuthenticatorInfo info,
        Func<IReadOnlyList<PublicKeyCredentialDescriptor>, Task<(bool Fits, CtapStatus Status, GetAssertionResponse? Response)>> getAssertion, CancellationToken ct)
    {
        try
        {
            return await CredentialFilter.FindAsync(eligible, info, requireUvAndUp: true, getAssertion, ct).ConfigureAwait(false);
        }
        catch (CtapException ex)
        {
            // This branch already requested built-in UV: failure cannot cause UV escalation or PIN acquisition.
            throw MapCeremonyCtapException(ex, hasPreviewSign: false);
        }
    }

    /// <summary>CTAP "uv" option key from the decision, plus "rk" for registration; null when neither applies.</summary>
    private static IReadOnlyDictionary<string, bool>? CtapOptions(UvDecision decision, bool requireResidentKey = false)
    {
        var options = new Dictionary<string, bool>();
        if (requireResidentKey)
        {
            options["rk"] = true;
        }

        if (decision.UvOption is { } uv)
        {
            options["uv"] = uv;
        }

        return options.Count > 0 ? options : null;
    }

    /// <summary>
    /// Maps a caught CTAP failure of the ceremony attempt: CredentialExcluded
    /// is WebAuthn L3 §5.1.3's InvalidStateError; commands carrying previewSign use its mapper; the rest
    /// go through <see cref="MapCtapStatusToWebAuthnError"/>.
    /// </summary>
    private static WebAuthnClientException MapCeremonyCtapException(CtapException ex, bool hasPreviewSign)
    {
        if (ex.Status == CtapStatus.CredentialExcluded)
        {
            return new WebAuthnClientException(
                WebAuthnClientErrorCode.InvalidState,
                "A credential matching the exclude list already exists on this authenticator.",
                ex);
        }

        return hasPreviewSign
            ? Extensions.PreviewSign.PreviewSignErrors.MapCtapError(ex)
            : MapCtapStatusToWebAuthnError(ex);
    }
}