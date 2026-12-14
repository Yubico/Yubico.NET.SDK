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

using Yubico.YubiKit.Ctap2;
using Yubico.YubiKit.Ctap2.Pin;
using Yubico.YubiKit.WebAuthn.Preferences;

namespace Yubico.YubiKit.WebAuthn.Client.UserVerification;

/// <summary>
/// Decision result for user verification (UV) handling.
/// </summary>
/// <param name="UseToken">Whether to obtain a PIN/UV auth token.</param>
/// <param name="UseUv">
/// Whether to use built-in user verification (biometric/etc). With a token the client may still fall
/// back to a PIN during acquisition; without one the ceremony sends the CTAP "uv" option.
/// </param>
/// <param name="UvOption">Value to send in the CTAP 'uv' option (true/false/null).</param>
/// <param name="Method">The PIN/UV authentication method to use, if a token is needed.</param>
/// <param name="Permissions">The permissions to request for the PIN/UV token.</param>
internal readonly record struct UvDecision(
    bool UseToken,
    bool UseUv,
    bool? UvOption,
    PinUvAuthMethod? Method,
    PinUvAuthTokenPermissions Permissions);

/// <summary>
/// User verification decision logic.
/// </summary>
/// <remarks>
/// First decides <em>whether</em> user verification is needed, then decides <em>which</em> method
/// satisfies it. "Configured" means the option is both advertised and enabled: a YubiKey with no
/// PIN set still advertises <c>clientPin: false</c>, and treating advertisement alone as available
/// verification would request a token from a key that has no enabled verification method.
/// </remarks>
internal static class UvDecisionLogic
{
    /// <summary>
    /// Permissions that are part of an ordinary registration or authentication ceremony. Anything
    /// beyond these (credential management, bio enrollment, large-blob write, authenticator config)
    /// requires user verification even when the relying party discouraged it.
    /// </summary>
    private const PinUvAuthTokenPermissions CeremonyPermissions =
        PinUvAuthTokenPermissions.MakeCredential | PinUvAuthTokenPermissions.GetAssertion;

    /// <summary>
    /// Determines how to handle user verification based on authenticator capabilities and preferences.
    /// </summary>
    /// <param name="info">The ceremony's authenticator info.</param>
    /// <param name="preference">The user verification preference from the request.</param>
    /// <param name="hasCallerPin">Whether the caller passed PIN bytes to the ceremony.</param>
    /// <param name="hasPrompt">Whether the client has an <c>ICredentialPrompt</c> that can supply a PIN.</param>
    /// <param name="requestedPermissions">The permissions needed for the operation.</param>
    /// <returns>The UV decision.</returns>
    /// <remarks>
    /// When verification is wanted, a caller-supplied PIN wins if the authenticator permits a PIN for
    /// the operation, then built-in verification, then a prompted PIN. A PIN awaiting a forced change
    /// is not usable. A built-in verification decision can still fall back to a PIN during token
    /// acquisition; that step belongs to the client, not to this pure decision.
    /// </remarks>
    /// <exception cref="WebAuthnClientException">
    /// Thrown when verification is required but no method can satisfy it.
    /// </exception>
    public static UvDecision Decide(
        AuthenticatorInfo info,
        UserVerificationPreference preference,
        bool hasCallerPin,
        bool hasPrompt,
        PinUvAuthTokenPermissions requestedPermissions)
    {
        ArgumentNullException.ThrowIfNull(info);

        var noUv = new UvDecision(
            UseToken: false,
            UseUv: false,
            UvOption: null,
            Method: null,
            Permissions: requestedPermissions);

        bool requiresPermissions = (requestedPermissions & ~CeremonyPermissions) != 0;
        if (!IsVerificationWanted(info, preference, requestedPermissions, requiresPermissions))
        {
            return noUv;
        }

        if (requiresPermissions && !IsOptionEnabled(info, "pinUvAuthToken"))
            throw new WebAuthnClientException(WebAuthnClientErrorCode.NotSupported,
                "The authenticator cannot issue a token with the requested permissions.");

        var pinAvailability = ClassifyPin(info, requestedPermissions);
        if (SelectMethod(info, pinAvailability, hasCallerPin, hasPrompt, noUv) is { } selected)
        {
            return selected;
        }

        // Wanted, but nothing can satisfy it. When the relying party did not require verification,
        // try the ceremony without it rather than failing on our own reading of the authenticator's
        // options. If the authenticator really does insist, it answers CTAP2_ERR_PUAT_REQUIRED and
        // WebAuthnClient retries the whole ceremony with Required.
        return preference == UserVerificationPreference.Required || requiresPermissions
            ? throw NoUsableMethod(pinAvailability)
            : noUv;
    }

    /// <summary>
    /// Picks a method once verification is wanted: a usable PIN the caller supplied, then built-in UV,
    /// then a usable prompted PIN; null when none applies.
    /// </summary>
    /// <remarks>
    /// A token carries the verification, so the "uv" option key stays absent with it: CTAP 2.1-2.3
    /// §6.1/§6.2 forbid "uv" together with pinUvAuthParam, and §6.1 forbids "uv" at all on an
    /// authenticator without built-in UV.
    /// </remarks>
    private static UvDecision? SelectMethod(
        AuthenticatorInfo info, PinAvailability pin, bool hasCallerPin, bool hasPrompt, UvDecision noUv)
    {
        var pinDecision = noUv with { UseToken = true, Method = PinUvAuthMethod.Pin };
        if (pin == PinAvailability.Usable && hasCallerPin)
            return pinDecision;

        if (IsOptionEnabled(info, "uv"))
            return IsOptionEnabled(info, "pinUvAuthToken")
                ? noUv with { UseToken = true, UseUv = true, Method = PinUvAuthMethod.Uv }
                : noUv with { UseUv = true, UvOption = true };

        return pin == PinAvailability.Usable && hasPrompt ? pinDecision : null;
    }

    private static WebAuthnClientException NoUsableMethod(PinAvailability pin) => pin switch
    {
        PinAvailability.ForcedChange => new WebAuthnClientException(WebAuthnClientErrorCode.NotAllowed,
            "The authenticator requires a PIN change before the PIN can be used."),
        PinAvailability.Prohibited => new WebAuthnClientException(WebAuthnClientErrorCode.NotSupported,
            "User verification is required, but the authenticator does not accept a PIN for this " +
            "operation and has no built-in verification configured."),
        PinAvailability.Usable => new WebAuthnClientException(WebAuthnClientErrorCode.PinRequired,
            "A PIN is required for this operation, but none was supplied and no credential prompt is configured."),
        _ => new WebAuthnClientException(WebAuthnClientErrorCode.NotAllowed,
            "User verification is required but the authenticator does not support UV " +
            "and no PIN is available (or PIN is not set on the authenticator).")
    };

    /// <summary>Whether and how a PIN set on the authenticator can authorize an operation.</summary>
    internal enum PinAvailability
    {
        /// <summary>No PIN is set.</summary>
        Unset,

        /// <summary>A PIN is set, but the authenticator does not let a PIN token carry these permissions.</summary>
        Prohibited,

        /// <summary>A PIN is set and permitted, but must be changed before use.</summary>
        ForcedChange,

        /// <summary>A PIN is set, permitted and usable.</summary>
        Usable
    }

    /// <summary>Classifies the PIN for <paramref name="permissions"/> under the authenticator's current policy.</summary>
    public static PinAvailability ClassifyPin(AuthenticatorInfo info, PinUvAuthTokenPermissions permissions) =>
        !IsPinConfigured(info) ? PinAvailability.Unset
        : !IsPinPermitted(info, permissions) ? PinAvailability.Prohibited
        : info.ForcePinChange == true ? PinAvailability.ForcedChange
        : PinAvailability.Usable;

    /// <summary>Whether a PIN is set on the authenticator.</summary>
    public static bool IsPinConfigured(AuthenticatorInfo info) => IsOptionEnabled(info, "clientPin");

    /// <summary>
    /// Whether the authenticator lets a PIN token carry <paramref name="permissions"/>. With
    /// <c>noMcGaPermissionsWithClientPin</c> (CTAP 2.1 §6.4) only built-in verification can grant
    /// makeCredential or getAssertion.
    /// </summary>
    public static bool IsPinPermitted(AuthenticatorInfo info, PinUvAuthTokenPermissions permissions) =>
        (permissions & CeremonyPermissions) == 0 || !IsOptionEnabled(info, "noMcGaPermissionsWithClientPin");

    /// <summary>
    /// Whether a configured PIN can authorize the operation under the authenticator's current policy:
    /// set, permitted for these permissions, and not waiting for a forced change.
    /// </summary>
    public static bool CanUsePin(AuthenticatorInfo info, PinUvAuthTokenPermissions permissions) =>
        ClassifyPin(info, permissions) == PinAvailability.Usable;

    /// <summary>
    /// Decides whether verification is wanted at all, before any question of which method would provide it.
    /// Extra permissions always need it.
    /// </summary>
    private static bool IsVerificationWanted(
        AuthenticatorInfo info,
        UserVerificationPreference preference,
        PinUvAuthTokenPermissions requestedPermissions,
        bool requiresPermissions)
    {
        if (requiresPermissions)
            return true;

        bool isUvConfigured = IsOptionEnabled(info, "clientPin") || IsOptionEnabled(info, "uv") || IsOptionEnabled(info, "bioEnroll");
        return preference switch
        {
            UserVerificationPreference.Required => true,

            // WebAuthn L2 §5.8.6 (UserVerificationRequirement) prefers UV if possible without failing
            // solely because UV is absent. This SDK first checks enabled methods, then chooses a
            // usable PIN or built-in UV; a configured but unobtainable PIN can still yield no UV.
            UserVerificationPreference.Preferred => isUvConfigured,

            UserVerificationPreference.Discouraged =>
                RequiresUvDespiteDiscouraged(info, requestedPermissions, isUvConfigured),

            _ => false
        };
    }

    /// <summary>
    /// The relying party discouraged user verification, but the authenticator or the request may
    /// still force it.
    /// </summary>
    private static bool RequiresUvDespiteDiscouraged(
        AuthenticatorInfo info,
        PinUvAuthTokenPermissions requestedPermissions,
        bool isUvConfigured)
    {
        // Every override below presupposes that verification is actually configured. A key with no
        // PIN and no biometrics has nothing to force.
        if (!isUvConfigured)
        {
            return false;
        }

        // The authenticator is configured to always verify, which outranks the relying party.
        if (IsOptionEnabled(info, "alwaysUv"))
        {
            return true;
        }

        // Pre-CTAP-2.1 authenticators with verification configured refuse an unverified
        // makeCredential. CTAP 2.1 authenticators advertise makeCredUvNotRqd to opt out of that.
        bool isMakeCredential = (requestedPermissions & PinUvAuthTokenPermissions.MakeCredential) != 0;
        if (isMakeCredential && !IsOptionEnabled(info, "makeCredUvNotRqd"))
        {
            return true;
        }

        // Privileged permissions always need verification, whatever the relying party asked for.
        return (requestedPermissions & ~CeremonyPermissions) != 0;
    }

    /// <summary>
    /// Returns true only when the option is both advertised and enabled.
    /// </summary>
    private static bool IsOptionEnabled(AuthenticatorInfo info, string option) =>
        info.Options.TryGetValue(option, out bool isEnabled) && isEnabled;
}