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

using System.Buffers;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Ctap2;
using Yubico.YubiKit.Ctap2.Pin;
using Yubico.YubiKit.WebAuthn.Client.UserVerification;

namespace Yubico.YubiKit.WebAuthn.Client;

/// <content>
/// PIN/UV auth token acquisition: built-in verification first, then the PIN, including the
/// prompt-driven PIN retry loop.
/// </content>
public sealed partial class WebAuthnClient
{
    /// <summary>CTAP 2.1 minimum PIN length in Unicode code points.</summary>
    private const int Ctap2MinPinLengthCodePoints = 4;

    /// <summary>CTAP 2.1 maximum PIN length in bytes.</summary>
    private const int Ctap2MaxPinLengthBytes = 63;

    /// <summary>
    /// How verification went in one ceremony: the application's answer, the single built-in
    /// verification attempt, whether the caller's PIN was already sent, and the PIN prompt budget.
    /// A UV escalation reads this state rather than starting over.
    /// </summary>
    private sealed class VerificationState(int maxPromptAttempts)
    {
        /// <summary>The application's answer, once asked.</summary>
        public bool? IsApproved { get; set; }

        /// <summary>The authenticator reported zero remaining built-in verification attempts.</summary>
        public bool IsBlocked { get; set; }

        /// <summary>The built-in verification token request was rejected with this status.</summary>
        public CtapException? Failure { get; set; }

        /// <summary>A built-in verification token was already requested in this ceremony.</summary>
        public bool HasAttempted { get; set; }

        /// <summary>The caller-supplied PIN was already sent in this ceremony.</summary>
        public bool HasUsedCallerPin { get; set; }

        /// <summary>PIN prompts left in this ceremony; never reset.</summary>
        public int PromptAttemptsRemaining { get; set; } = maxPromptAttempts;

        /// <summary>The prompt was already asked for a PIN in this ceremony.</summary>
        public bool HasPromptedPin { get; set; }

        /// <summary>The remaining PIN attempts read after the last incorrect prompted PIN.</summary>
        public int? PinRetriesRemaining { get; set; }

        public bool CanTry => IsApproved != false && !IsBlocked && !HasAttempted;
    }

    /// <summary>
    /// Acquires the token a decision calls for and returns the decision actually in force.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Built-in verification comes first unless a PIN the caller supplied can be used. With permission
    /// tokens the client reads the remaining built-in attempts, asks the application once through
    /// <see cref="ICredentialPrompt.RequestUserVerificationAsync"/>, then requests one token by built-in
    /// verification. Without permission tokens an approved ceremony sends the CTAP "uv" option instead.
    /// </para>
    /// <para>
    /// Only a declined request, zero remaining attempts, or a token request rejected with a
    /// verification status (see <see cref="IsUvRejection"/>) moves on to the PIN. A CTAP status from
    /// any other backend call maps through <see cref="MapCtapStatusToWebAuthnError"/>. Cancellation,
    /// transport errors, malformed responses and every exception thrown by the application's prompt,
    /// including a <see cref="CtapException"/>, propagate unchanged.
    /// </para>
    /// </remarks>
    private async Task<(PinUvAuthTokenSession? Token, UvDecision Decision)> AcquireTokenForDecisionAsync(
        AuthenticatorInfo info,
        UvDecision decision,
        string rpId,
        string operation,
        ReadOnlyMemory<byte>? callerPin,
        VerificationState state,
        CancellationToken cancellationToken)
    {
        var pinDecision = decision with { UseToken = true, UseUv = false, UvOption = null, Method = PinUvAuthMethod.Pin };

        if (decision.UseToken && decision.Method == PinUvAuthMethod.Pin)
        {
            var pinToken = await AcquirePinTokenAsync(info, decision.Permissions, rpId, callerPin, state, cancellationToken)
                .ConfigureAwait(false);
            return (pinToken, decision);
        }

        if (!decision.UseUv)
        {
            return (null, decision);
        }

        if (!decision.UseToken)
        {
            // Built-in UV without permission tokens: the credential command itself carries uv:true.
            if (await ShouldTryBuiltInUvAsync(info, decision.Permissions, rpId, operation, state, cancellationToken)
                    .ConfigureAwait(false))
            {
                return (null, decision);
            }

            var token = await AcquirePinTokenAsync(info, decision.Permissions, rpId, callerPin: null, state, cancellationToken)
                .ConfigureAwait(false);
            return (token, pinDecision);
        }

        if (state.CanTry && state.IsApproved is null)
        {
            int? retries = await TryGetUvRetriesAsync(cancellationToken).ConfigureAwait(false);
            state.IsBlocked = retries == 0;
        }

        if (await ShouldTryBuiltInUvAsync(info, decision.Permissions, rpId, operation, state, cancellationToken)
                .ConfigureAwait(false)
            && await TryBuiltInUvTokenAsync(info, decision.Permissions, rpId, state, cancellationToken)
                .ConfigureAwait(false) is { } uvToken)
        {
            return (uvToken, decision);
        }

        var fallback = await AcquirePinTokenAsync(info, decision.Permissions, rpId, callerPin: null, state, cancellationToken)
            .ConfigureAwait(false);
        return (fallback, pinDecision);
    }

    /// <summary>
    /// Makes the ceremony's one built-in verification token request. Returns null, recording the
    /// failure, when the authenticator rejects the verification.
    /// </summary>
    private async Task<PinUvAuthTokenSession?> TryBuiltInUvTokenAsync(
        AuthenticatorInfo info,
        PinUvAuthTokenPermissions permissions,
        string rpId,
        VerificationState state,
        CancellationToken cancellationToken)
    {
        state.HasAttempted = true;
        try
        {
            return await _backend.GetPinUvTokenAsync(info, PinUvAuthMethod.Uv, permissions, rpId, pinBytes: null, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (CtapException ex) when (IsUvRejection(ex.Status))
        {
            state.Failure = ex;
            return null;
        }
        catch (CtapException ex)
        {
            throw MapCtapStatusToWebAuthnError(ex);
        }
    }

    /// <summary>
    /// The token request statuses that mean built-in verification did not verify the user, so a PIN
    /// may follow: an unmatched sample or a blocked sensor. Moving to the PIN right after one
    /// UV_INVALID, instead of letting the user try the fingerprint again, is SDK policy.
    /// OPERATION_DENIED is not here: it means the user refused the requested permissions before any
    /// verification (CTAP 2.2 §6.5.5.7.3), so it maps to NotAllowed.
    /// </summary>
    private static bool IsUvRejection(CtapStatus status) =>
        status is CtapStatus.UvInvalid or CtapStatus.UvBlocked;

    /// <summary>
    /// Asks the application, at most once per ceremony, whether to try built-in verification.
    /// </summary>
    private async Task<bool> ShouldTryBuiltInUvAsync(
        AuthenticatorInfo info,
        PinUvAuthTokenPermissions permissions,
        string rpId,
        string operation,
        VerificationState state,
        CancellationToken cancellationToken)
    {
        if (!state.CanTry)
        {
            return false;
        }

        if (state.IsApproved is null)
        {
            var context = new UserVerificationContext
            {
                Operation = operation,
                Scope = rpId,
                CanUsePin = UvDecisionLogic.CanUsePin(info, permissions)
            };

            cancellationToken.ThrowIfCancellationRequested();
            state.IsApproved = _options.CredentialPrompt is { } prompt
                ? await prompt.RequestUserVerificationAsync(context, cancellationToken).AsTask()
                    .WaitAsync(cancellationToken).ConfigureAwait(false)
                : true;
        }

        return state.IsApproved == true;
    }

    /// <summary>
    /// Acquires a token with the PIN: the caller's PIN once if supplied, otherwise a prompted PIN.
    /// </summary>
    /// <remarks>
    /// Before any PIN is requested or sent, the authenticator must have a PIN set that may carry these
    /// permissions and must not be waiting for a forced PIN change. When it has none, an earlier built-in
    /// verification failure is reported rather than replaced. A caller-supplied PIN is sent at most once
    /// per ceremony because the SDK has no replacement value to submit.
    /// </remarks>
    private async Task<PinUvAuthTokenSession> AcquirePinTokenAsync(
        AuthenticatorInfo info,
        PinUvAuthTokenPermissions permissions,
        string rpId,
        ReadOnlyMemory<byte>? callerPin,
        VerificationState state,
        CancellationToken cancellationToken)
    {
        if (!UvDecisionLogic.IsPinConfigured(info) || !UvDecisionLogic.IsPinPermitted(info, permissions))
        {
            throw await NoPinAvailableAsync(info, state, cancellationToken).ConfigureAwait(false);
        }

        if (info.ForcePinChange == true)
        {
            const string forcedChange = "The authenticator requires a PIN change before the PIN can be used.";
            throw state.Failure is { } uvFailure
                ? new WebAuthnClientException(WebAuthnClientErrorCode.NotAllowed, forcedChange, uvFailure)
                : new WebAuthnClientException(WebAuthnClientErrorCode.NotAllowed, forcedChange);
        }

        if (callerPin is { } pin)
        {
            return await AcquireCallerPinTokenAsync(info, permissions, rpId, pin, state, cancellationToken)
                .ConfigureAwait(false);
        }

        if (_options.CredentialPrompt is null)
        {
            throw PinRequired(state.Failure);
        }

        return await AcquireTokenViaPromptAsync(info, permissions, rpId, state, cancellationToken).ConfigureAwait(false);
    }

    private async Task<WebAuthnClientException> NoPinAvailableAsync(
        AuthenticatorInfo info, VerificationState state, CancellationToken cancellationToken)
    {
        if (state.Failure is { } failure)
            return await MapUvRejectionAsync(failure, cancellationToken).ConfigureAwait(false);
        if (state.IsBlocked)
            return new WebAuthnClientException(WebAuthnClientErrorCode.NotAllowed, retriesRemaining: 0,
                "Built-in user verification is blocked, and no PIN can authorize this operation.");
        if (UvDecisionLogic.IsPinConfigured(info))
            return new WebAuthnClientException(WebAuthnClientErrorCode.NotSupported,
                "The authenticator does not accept a PIN for this operation.");
        return new WebAuthnClientException(WebAuthnClientErrorCode.NotAllowed,
            state.IsApproved == false
                ? "Built-in user verification was declined, and no PIN is set on the authenticator."
                : "User verification is required but no PIN is set on the authenticator.");
    }

    private async Task<PinUvAuthTokenSession> AcquireCallerPinTokenAsync(
        AuthenticatorInfo info,
        PinUvAuthTokenPermissions permissions,
        string rpId,
        ReadOnlyMemory<byte> pin,
        VerificationState state,
        CancellationToken cancellationToken)
    {
        if (state.HasUsedCallerPin)
        {
            throw new WebAuthnClientException(WebAuthnClientErrorCode.NotAllowed,
                "The supplied PIN was already used in this request and is not sent again.");
        }

        state.HasUsedCallerPin = true;
        try
        {
            return await _backend.GetPinUvTokenAsync(info, PinUvAuthMethod.Pin, permissions, rpId, pin, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (CtapException ex) when (IsPinRejection(ex.Status))
        {
            throw await MapPinRejectionAsync(ex, cancellationToken).ConfigureAwait(false);
        }
        catch (CtapException ex)
        {
            throw MapCtapStatusToWebAuthnError(ex);
        }
    }

    private static WebAuthnClientException PinRequired(CtapException? uvFailure)
    {
        const string message = "A PIN is required for this operation, but no PIN was obtained for the current request.";
        return uvFailure is null
            ? new WebAuthnClientException(WebAuthnClientErrorCode.PinRequired, message)
            : new WebAuthnClientException(WebAuthnClientErrorCode.PinRequired, message, uvFailure);
    }

    /// <summary>
    /// Acquires a PIN/UV auth token by asking <see cref="WebAuthnClientOptions.CredentialPrompt"/>
    /// for the PIN, re-prompting after a rejected attempt.
    /// </summary>
    /// <remarks>
    /// Every attempt comes from a fresh prompt call; each secret is zeroed as soon as its token request
    /// completes and is never resubmitted. The loop stops when the prompt declines, when the
    /// authenticator reports a terminal PIN state, or when the ceremony's share of
    /// <see cref="WebAuthnClientOptions.MaxPromptAttempts"/> is used up.
    /// </remarks>
    private async Task<PinUvAuthTokenSession> AcquireTokenViaPromptAsync(
        AuthenticatorInfo info,
        PinUvAuthTokenPermissions permissions,
        string rpId,
        VerificationState state,
        CancellationToken cancellationToken)
    {
        var prompt = _options.CredentialPrompt ?? throw new InvalidOperationException("No credential prompt configured.");
        var minPinLength = info.MinPinLength ?? Ctap2MinPinLengthCodePoints;

        while (state.PromptAttemptsRemaining > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var context = new CredentialPromptContext
            {
                Kind = CredentialKind.Pin,
                Scope = rpId,
                IsRetry = state.HasPromptedPin,
                RetriesRemaining = state.PinRetriesRemaining,
                MinLengthCodePoints = minPinLength,
                MaxLengthBytes = Ctap2MaxPinLengthBytes
            };

            state.PromptAttemptsRemaining--;
            state.HasPromptedPin = true;
            var secret = await RequestPinAsync(prompt, context, cancellationToken).ConfigureAwait(false)
                ?? throw PinRequired(state.Failure);

            var token = await TryPromptedPinAsync(info, permissions, rpId, secret, state, cancellationToken)
                .ConfigureAwait(false);
            if (token is not null)
            {
                return token;
            }
        }

        throw new WebAuthnClientException(
            WebAuthnClientErrorCode.NotAllowed,
            "PIN authentication did not complete within the prompt-attempt limit.");
    }

    private static async Task<IMemoryOwner<byte>?> RequestPinAsync(
        ICredentialPrompt prompt, CredentialPromptContext context, CancellationToken cancellationToken)
    {
        var promptTask = prompt.RequestSecretAsync(context, cancellationToken).AsTask();
        try
        {
            return await promptTask.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _ = DisposeLatePromptResultAsync(promptTask);
            throw;
        }
    }

    /// <summary>
    /// Sends one prompted PIN and takes ownership of <paramref name="secret"/>, releasing it exactly once.
    /// Returns null when the PIN was incorrect and another prompt may follow.
    /// </summary>
    /// <remarks>
    /// The token stays in a local until the secret is released; if that release fails the token is
    /// disposed and the release failure is reported. When the token request itself fails, a release
    /// failure is ignored so it never replaces the request's exception.
    /// </remarks>
    private async Task<PinUvAuthTokenSession?> TryPromptedPinAsync(
        AuthenticatorInfo info,
        PinUvAuthTokenPermissions permissions,
        string rpId,
        IMemoryOwner<byte> secret,
        VerificationState state,
        CancellationToken cancellationToken)
    {
        // Reading the application's buffer is application code: its failure propagates unchanged.
        ReadOnlyMemory<byte> pin;
        try
        {
            pin = secret.Memory;
        }
        catch
        {
            ReleaseQuietly(secret);
            throw;
        }

        PinUvAuthTokenSession token;
        try
        {
            token = await _backend.GetPinUvTokenAsync(
                info, PinUvAuthMethod.Pin, permissions, rpId, pin, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            ReleaseQuietly(secret);
            if (primary is not CtapException ex)
                throw;
            if (!IsPinRejection(ex.Status))
                throw MapCtapStatusToWebAuthnError(ex);
            if (ex.Status != CtapStatus.PinInvalid)
                throw MapPinRejection(ex, retriesRemaining: null);

            state.PinRetriesRemaining = await TryGetPinRetriesAsync(cancellationToken).ConfigureAwait(false);
            if (state.PromptAttemptsRemaining == 0 || state.PinRetriesRemaining == 0)
                throw MapPinRejection(ex, state.PinRetriesRemaining);
            return null;
        }

        try
        {
            ZeroAndDispose(secret);
        }
        catch
        {
            token.Dispose();
            throw;
        }

        return token;
    }

    private static void ReleaseQuietly(IMemoryOwner<byte> owner)
    {
        try
        {
            ZeroAndDispose(owner);
        }
        catch
        {
            // The token request's own failure is the one to report.
        }
    }

    private static async Task DisposeLatePromptResultAsync(Task<IMemoryOwner<byte>?> promptTask)
    {
        IMemoryOwner<byte>? owner;
        try
        {
            owner = await promptTask.ConfigureAwait(false);
        }
        catch
        {
            // Observe a fault from work that completed after the operation was cancelled.
            return;
        }

        try
        {
            ZeroAndDispose(owner);
        }
        catch
        {
            // Cleanup cannot be surfaced because the cancelled operation has already returned.
        }
    }

    /// <summary>
    /// Reads the authenticator's remaining PIN attempts for a retry prompt or a rejection.
    /// </summary>
    /// <remarks>
    /// Purely informational: a failure to read the counter must not replace the PIN rejection
    /// the caller is actually dealing with, so failures collapse to <c>null</c>. Cancellation
    /// propagates whichever token raised it.
    /// </remarks>
    private async Task<int?> TryGetPinRetriesAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await _backend.GetPinRetriesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>
    /// Reads the remaining built-in verification attempts. An authenticator that reports the query as
    /// unsupported gives an unknown count, which still allows one attempt; other failures propagate.
    /// </summary>
    private async Task<int?> TryGetUvRetriesAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await _backend.GetUvRetriesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (CtapException ex) when (ex.Status is CtapStatus.InvalidCommand or CtapStatus.InvalidSubcommand
                                           or CtapStatus.UnsupportedOption)
        {
            return null;
        }
        catch (CtapException ex)
        {
            throw MapCtapStatusToWebAuthnError(ex);
        }
    }

    private static bool IsPinRejection(CtapStatus status) =>
        status is CtapStatus.PinInvalid
            or CtapStatus.PinBlocked
            or CtapStatus.PinAuthInvalid
            or CtapStatus.PinAuthBlocked;

    private async Task<WebAuthnClientException> MapPinRejectionAsync(CtapException ex, CancellationToken cancellationToken) =>
        MapPinRejection(ex, ex.Status == CtapStatus.PinInvalid
            ? await TryGetPinRetriesAsync(cancellationToken).ConfigureAwait(false)
            : null);

    /// <summary>
    /// Maps the PIN rejection statuses recognized by IsPinRejection onto the client's error vocabulary,
    /// retaining the CTAP exception as the cause. Other token-acquisition failures are not mapped here.
    /// </summary>
    /// <param name="ex">The rejection.</param>
    /// <param name="retriesRemaining">The count read from the authenticator after an incorrect PIN.</param>
    private static WebAuthnClientException MapPinRejection(CtapException ex, int? retriesRemaining) => ex.Status switch
    {
        CtapStatus.PinInvalid => new WebAuthnClientException(
            WebAuthnClientErrorCode.NotAllowed, retriesRemaining, "PIN was incorrect.", ex),
        CtapStatus.PinBlocked => new WebAuthnClientException(
            WebAuthnClientErrorCode.NotAllowed, retriesRemaining: 0,
            "PIN is blocked. The authenticator must be reset before it can be used again.", ex),
        CtapStatus.PinAuthBlocked => new WebAuthnClientException(
            WebAuthnClientErrorCode.NotAllowed,
            "PIN authentication is blocked until the authenticator is power-cycled.", ex),
        _ => new WebAuthnClientException(
            WebAuthnClientErrorCode.NotAllowed, "PIN authentication failed.", ex)
    };

    /// <summary>
    /// Maps a built-in verification failure that no PIN can follow. An incorrect verification reports
    /// the remaining attempts read from the authenticator; a blocked one reports zero.
    /// </summary>
    private async Task<WebAuthnClientException> MapUvRejectionAsync(CtapException ex, CancellationToken cancellationToken)
    {
        if (ex.Status != CtapStatus.UvInvalid)
        {
            return MapCtapStatusToWebAuthnError(ex);
        }

        int? retriesRemaining;
        try
        {
            retriesRemaining = await _backend.GetUvRetriesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception readFailure) when (readFailure is not OperationCanceledException)
        {
            retriesRemaining = null;
        }

        return new WebAuthnClientException(
            WebAuthnClientErrorCode.NotAllowed, retriesRemaining, "Built-in user verification failed.", ex);
    }
}