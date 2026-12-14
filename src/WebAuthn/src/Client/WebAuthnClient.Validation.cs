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

using System.Text;
using Yubico.YubiKit.Ctap2;
using Yubico.YubiKit.WebAuthn.Client.Authentication;
using Yubico.YubiKit.WebAuthn.Client.Registration;

namespace Yubico.YubiKit.WebAuthn.Client;

/// <content>Request validation and the mapping from CTAP statuses to WebAuthn errors.</content>
public sealed partial class WebAuthnClient
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private void EnsureRpIdAuthorized(string rpId)
    {
        try
        {
            // CTAP text strings are UTF-8 (CBOR major type 3); never replace invalid UTF-16
            // while encoding/hashing an identifier, which would silently change its credential scope.
            _ = StrictUtf8.GetByteCount(rpId);
        }
        catch (EncoderFallbackException ex)
        {
            throw new WebAuthnClientException(WebAuthnClientErrorCode.InvalidRequest, "RP ID must be encodable as UTF-8 without replacement.", ex);
        }

        bool isAuthorized;
        try
        {
            isAuthorized = _rpIdValidator(_origin, rpId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new WebAuthnClientException(WebAuthnClientErrorCode.Security, "Application RP validation failed.", ex);
        }

        if (!isAuthorized)
        {
            throw new WebAuthnClientException(WebAuthnClientErrorCode.Security, "The application did not approve this origin/RP pair.");
        }
    }

    private static void ValidateRegistrationOptions(PublicKeyCredentialCreationOptions options)
    {
        if (options.Challenge.Length == 0)
        {
            throw new WebAuthnClientException(
                WebAuthnClientErrorCode.InvalidRequest,
                "Challenge cannot be empty");
        }

        if (string.IsNullOrEmpty(options.Rp.Id))
        {
            throw new WebAuthnClientException(
                WebAuthnClientErrorCode.InvalidRequest,
                "RP ID cannot be null or empty");
        }

        if (options.User.Id.Length is < 1 or > 64)
        {
            throw new WebAuthnClientException(
                WebAuthnClientErrorCode.InvalidRequest,
                $"User ID length must be 1-64 bytes, got {options.User.Id.Length}");
        }

        if (options.PubKeyCredParams.Count == 0)
        {
            throw new WebAuthnClientException(
                WebAuthnClientErrorCode.InvalidRequest,
                "At least one public key credential parameter is required");
        }

        if (options.PubKeyCredParams.Distinct().Count() != options.PubKeyCredParams.Count)
        {
            // CTAP 2.1-2.3 §6.1: pubKeyCredParams "MUST NOT include duplicate entries" (a platform requirement).
            throw new WebAuthnClientException(
                WebAuthnClientErrorCode.InvalidRequest,
                "PubKeyCredParams must not contain duplicate algorithms");
        }

        if (options.Timeout is { } timeout && timeout <= TimeSpan.Zero)
        {
            // A nonpositive timeout is malformed. Only oversized positive values are clamped.
            throw new WebAuthnClientException(
                WebAuthnClientErrorCode.InvalidRequest,
                "Timeout must be positive, or null for no deadline");
        }

        if (options.TopOrigin is not null && options.CrossOrigin != true)
        {
            // WebAuthn L3 §5.8.1: topOrigin "is set only if the call was made from a context that is not
            // same-origin with its ancestors, i.e. if crossOrigin is true."
            throw new WebAuthnClientException(
                WebAuthnClientErrorCode.InvalidRequest,
                "TopOrigin is only meaningful for a cross-origin request; set CrossOrigin = true or clear TopOrigin");
        }
    }

    private static void ValidateAuthenticationOptions(PublicKeyCredentialRequestOptions options)
    {
        if (options.Challenge.Length == 0)
        {
            throw new WebAuthnClientException(
                WebAuthnClientErrorCode.InvalidRequest,
                "Challenge cannot be empty");
        }

        if (string.IsNullOrEmpty(options.RpId))
        {
            throw new WebAuthnClientException(
                WebAuthnClientErrorCode.InvalidRequest,
                "RP ID cannot be null or empty");
        }

        // L3 §10.1.5 requires exactly one original entry. The SDK permits additional entries,
        // but never a discoverable write: the silent probe must bind storage to one credential.
        if (options.Extensions?.LargeBlob?.Write is not null && options.AllowCredentials is not { Count: > 0 })
        {
            throw new WebAuthnClientException(WebAuthnClientErrorCode.NotSupported,
                "A largeBlob write requires a nonempty allow list (WebAuthn L3 §10.1.5).");
        }

        if (options.TopOrigin is not null && options.CrossOrigin != true)
        {
            // WebAuthn L3 §5.8.1: topOrigin "is set only if the call was made from a context that is not
            // same-origin with its ancestors, i.e. if crossOrigin is true."
            throw new WebAuthnClientException(
                WebAuthnClientErrorCode.InvalidRequest,
                "TopOrigin is only meaningful for a cross-origin request; set CrossOrigin = true or clear TopOrigin");
        }

        if (options.Timeout is { } timeout && timeout <= TimeSpan.Zero)
        {
            // WebAuthn L3 §5.1.4 corrects an out-of-range timeout; this client does not clamp, so a
            // value that could never be waited for is a malformed request (null means no deadline).
            throw new WebAuthnClientException(
                WebAuthnClientErrorCode.InvalidRequest,
                "Timeout must be positive, or null for no deadline");
        }
    }

    /// <summary>
    /// WebAuthn L3 §5.1.3 / §5.1.4: "If lifetimeTimer expires ... invoke the authenticatorCancel operation
    /// ... Throw a "NotAllowedError" DOMException." The cancel was already signalled through the deadline
    /// token; this turns a resulting cancellation into the typed error. There is no final deadline check
    /// that rejects a successful response racing cancellation. Caller cancellation is not
    /// wrapped: an OperationCanceledException propagates unchanged when the caller's token is cancelled.
    /// </summary>
    private static WebAuthnClientException CeremonyTimedOut(TimeSpan? timeout, OperationCanceledException inner) =>
        new(WebAuthnClientErrorCode.NotAllowed, $"The ceremony did not complete within its timeout of {timeout}", inner);

    /// <summary>
    /// Maps a caught <see cref="CtapException"/> to a typed <see cref="WebAuthnClientException"/>, retaining
    /// the original exception as its cause. GetInfo and token failures use this general mapper;
    /// probe, credential-command and extension-output handling have separate contracts.
    /// During ceremonies, MapCeremonyCtapException handles CredentialExcluded and previewSign-specific
    /// mapping before delegating here.
    /// </summary>
    internal static WebAuthnClientException MapCtapStatusToWebAuthnError(CtapException ex) =>
        ex.Status switch
        {
            CtapStatus.PinBlocked
                => new WebAuthnClientException(WebAuthnClientErrorCode.NotAllowed, retriesRemaining: 0, ex.Message, ex),
            CtapStatus.PinAuthInvalid or CtapStatus.PinInvalid or CtapStatus.PinAuthBlocked
                or CtapStatus.PinPolicyViolation
                or CtapStatus.PuatRequired or CtapStatus.PinTokenExpired
                or CtapStatus.NotAllowed or CtapStatus.OperationDenied or CtapStatus.UvInvalid
                => new WebAuthnClientException(WebAuthnClientErrorCode.NotAllowed, ex.Message, ex),
            CtapStatus.UvBlocked
                => new WebAuthnClientException(WebAuthnClientErrorCode.NotAllowed, retriesRemaining: 0, ex.Message, ex),
            CtapStatus.KeyStoreFull or CtapStatus.LargeBlobStorageFull or CtapStatus.FpDatabaseFull
                or CtapStatus.LimitExceeded or CtapStatus.RequestTooLarge or CtapStatus.UserActionTimeout
                or CtapStatus.ActionTimeout or CtapStatus.Timeout
                => new WebAuthnClientException(WebAuthnClientErrorCode.Constraint, ex.Message, ex),
            CtapStatus.UnsupportedAlgorithm or CtapStatus.UnsupportedOption or CtapStatus.InvalidOption
                => new WebAuthnClientException(WebAuthnClientErrorCode.NotSupported, ex.Message, ex),
            CtapStatus.PinNotSet or CtapStatus.UpRequired
                => new WebAuthnClientException(WebAuthnClientErrorCode.Security, ex.Message, ex),
            CtapStatus.NoCredentials or CtapStatus.InvalidCredential
                => new WebAuthnClientException(WebAuthnClientErrorCode.InvalidState, ex.Message, ex),
            _ => new WebAuthnClientException(WebAuthnClientErrorCode.Unknown, ex.Message, ex),
        };

    private static bool ShouldRetryWithRequiredUv(
        CtapException ex,
        Preferences.UserVerificationPreference userVerification) =>
        ex.Status == CtapStatus.PuatRequired &&
        userVerification != Preferences.UserVerificationPreference.Required;
}