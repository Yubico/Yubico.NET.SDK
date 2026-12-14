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
using Yubico.YubiKit.WebAuthn.Client;
using Yubico.YubiKit.WebAuthn.Client.UserVerification;
using Yubico.YubiKit.WebAuthn.Preferences;

namespace Yubico.YubiKit.WebAuthn.UnitTests.Client.UserVerification;

/// <summary>
/// Truth table for whether a ceremony needs a PIN/UV auth token.
/// </summary>
/// <remarks>
/// The case worth protecting is <see cref="UserVerificationPreference.Discouraged"/> on a key that
/// has a PIN set. Verification must be skipped when no authenticator or permission rule requires it,
/// and <c>preferred</c> must degrade cleanly when verification is not configured.
/// </remarks>
public class UvDecisionLogicTests
{
    private const PinUvAuthTokenPermissions MakeCredentialPermissions =
        PinUvAuthTokenPermissions.MakeCredential | PinUvAuthTokenPermissions.GetAssertion;

    private const PinUvAuthTokenPermissions GetAssertionPermissions =
        PinUvAuthTokenPermissions.GetAssertion;

    private const PinUvAuthTokenPermissions LargeBlobWritePermissions =
        PinUvAuthTokenPermissions.MakeCredential
        | PinUvAuthTokenPermissions.GetAssertion
        | PinUvAuthTokenPermissions.LargeBlobWrite;

    /// <summary>
    /// Builds authenticator info from the four options that drive the decision. A <c>null</c>
    /// argument means the authenticator does not advertise the option at all, which is a different
    /// state from advertising it as <c>false</c>.
    /// </summary>
    private static AuthenticatorInfo InfoWithOptions(
        bool? clientPin = null,
        bool? uv = null,
        bool? alwaysUv = null,
        bool? makeCredUvNotRqd = null,
        bool? bioEnroll = null,
        bool pinUvAuthToken = false)
    {
        var options = new Dictionary<string, bool>(StringComparer.Ordinal);

        if (clientPin is { } clientPinValue) options["clientPin"] = clientPinValue;
        if (uv is { } uvValue) options["uv"] = uvValue;
        if (alwaysUv is { } alwaysUvValue) options["alwaysUv"] = alwaysUvValue;
        if (makeCredUvNotRqd is { } makeCredValue) options["makeCredUvNotRqd"] = makeCredValue;
        if (bioEnroll is { } bioEnrollValue) options["bioEnroll"] = bioEnrollValue;
        if (pinUvAuthToken) options["pinUvAuthToken"] = true;

        return new AuthenticatorInfo { Options = options };
    }

    // ---------------------------------------------------------------------------------------
    // Discouraged
    // ---------------------------------------------------------------------------------------

    /// <summary>
    /// A relying party that discouraged verification gets none, even though the key has a PIN and
    /// the client could ask for it.
    /// </summary>
    [Fact]
    public void Decide_DiscouragedOnModernKeyWithPinSet_DoesNotRequestToken()
    {
        var info = InfoWithOptions(clientPin: true, uv: false, makeCredUvNotRqd: true);

        var decision = UvDecisionLogic.Decide(
            info,
            UserVerificationPreference.Discouraged,
            hasCallerPin: false,
            hasPrompt: true,
            MakeCredentialPermissions);

        Assert.False(decision.UseToken);
        Assert.False(decision.UseUv);
        Assert.Null(decision.UvOption);
        Assert.Null(decision.Method);
    }

    /// <summary>
    /// A pre-CTAP-2.1 authenticator does not advertise <c>makeCredUvNotRqd</c>, and refuses an
    /// unverified makeCredential once a PIN is set. Verification is required despite the
    /// preference.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    public void Decide_DiscouragedMakeCredentialWithoutMakeCredUvNotRqd_RequestsToken(
        bool? makeCredUvNotRqd)
    {
        var info = InfoWithOptions(clientPin: true, uv: false, makeCredUvNotRqd: makeCredUvNotRqd);

        var decision = UvDecisionLogic.Decide(
            info,
            UserVerificationPreference.Discouraged,
            hasCallerPin: false,
            hasPrompt: true,
            MakeCredentialPermissions);

        Assert.True(decision.UseToken);
        Assert.Equal(PinUvAuthMethod.Pin, decision.Method);
    }

    /// <summary>
    /// The same pre-CTAP-2.1 authenticator still allows an unverified getAssertion: the
    /// makeCredential-specific rule must not leak into authentication.
    /// </summary>
    [Fact]
    public void Decide_DiscouragedGetAssertionWithoutMakeCredUvNotRqd_DoesNotRequestToken()
    {
        var info = InfoWithOptions(clientPin: true, uv: false);

        var decision = UvDecisionLogic.Decide(
            info,
            UserVerificationPreference.Discouraged,
            hasCallerPin: false,
            hasPrompt: true,
            GetAssertionPermissions);

        Assert.False(decision.UseToken);
    }

    /// <summary>
    /// An authenticator configured to always verify outranks the relying party's preference.
    /// </summary>
    [Fact]
    public void Decide_DiscouragedButAlwaysUvEnabled_RequestsToken()
    {
        var info = InfoWithOptions(clientPin: true, uv: false, alwaysUv: true, makeCredUvNotRqd: true);

        var decision = UvDecisionLogic.Decide(
            info,
            UserVerificationPreference.Discouraged,
            hasCallerPin: false,
            hasPrompt: true,
            MakeCredentialPermissions);

        Assert.True(decision.UseToken);
    }

    /// <summary>
    /// <c>alwaysUv</c> cannot force verification that the key has no way to perform.
    /// </summary>
    [Fact]
    public void Decide_DiscouragedWithAlwaysUvButNothingConfigured_DoesNotRequestToken()
    {
        var info = InfoWithOptions(clientPin: false, alwaysUv: true, makeCredUvNotRqd: true);

        var decision = UvDecisionLogic.Decide(
            info,
            UserVerificationPreference.Discouraged,
            hasCallerPin: false,
            hasPrompt: true,
            MakeCredentialPermissions);

        Assert.False(decision.UseToken);
    }

    /// <summary>
    /// Permissions beyond an ordinary ceremony (here a large-blob write) require verification
    /// whatever the relying party asked for.
    /// </summary>
    [Fact]
    public void Decide_DiscouragedWithPrivilegedPermission_RequestsToken()
    {
        var info = InfoWithOptions(clientPin: true, uv: false, makeCredUvNotRqd: true, pinUvAuthToken: true);

        var decision = UvDecisionLogic.Decide(
            info,
            UserVerificationPreference.Discouraged,
            hasCallerPin: false,
            hasPrompt: true,
            LargeBlobWritePermissions);

        Assert.True(decision.UseToken);
    }

    /// <summary>
    /// A privileged permission still cannot conjure verification on a key that has none configured.
    /// </summary>
    [Fact]
    public void Decide_DiscouragedWithPrivilegedPermissionButNoUvConfigured_FailsClosed()
    {
        var info = InfoWithOptions(clientPin: false, makeCredUvNotRqd: true);

        var error = Assert.Throws<WebAuthnClientException>(() => UvDecisionLogic.Decide(
            info,
            UserVerificationPreference.Discouraged,
            hasCallerPin: false,
            hasPrompt: true,
            LargeBlobWritePermissions));

        Assert.Equal(WebAuthnClientErrorCode.NotSupported, error.Code);
    }

    /// <summary>
    /// A key with no PIN set still advertises <c>clientPin: false</c>. Reading that as "verification
    /// is available" is the classic misread; it must count as not configured.
    /// </summary>
    [Fact]
    public void Decide_DiscouragedOnKeyWithNoPinSet_DoesNotRequestToken()
    {
        var info = InfoWithOptions(clientPin: false, uv: false, makeCredUvNotRqd: true);

        var decision = UvDecisionLogic.Decide(
            info,
            UserVerificationPreference.Discouraged,
            hasCallerPin: false,
            hasPrompt: true,
            MakeCredentialPermissions);

        Assert.False(decision.UseToken);
    }

    // ---------------------------------------------------------------------------------------
    // Preferred
    // ---------------------------------------------------------------------------------------

    /// <summary>
    /// Preferred is the WebAuthn default. On a key with nothing configured it must degrade to an
    /// unverified credential rather than fail.
    /// </summary>
    [Fact]
    public void Decide_PreferredOnKeyWithNoUvConfigured_DegradesToNoUv()
    {
        var info = InfoWithOptions(clientPin: false, uv: false, makeCredUvNotRqd: true);

        var decision = UvDecisionLogic.Decide(
            info,
            UserVerificationPreference.Preferred,
            hasCallerPin: false,
            hasPrompt: true,
            MakeCredentialPermissions);

        Assert.False(decision.UseToken);
    }

    /// <summary>
    /// Preferred uses verification whenever the key actually has some.
    /// </summary>
    [Fact]
    public void Decide_PreferredOnKeyWithPinSet_RequestsToken()
    {
        var info = InfoWithOptions(clientPin: true, uv: false, makeCredUvNotRqd: true);

        var decision = UvDecisionLogic.Decide(
            info,
            UserVerificationPreference.Preferred,
            hasCallerPin: false,
            hasPrompt: true,
            MakeCredentialPermissions);

        Assert.True(decision.UseToken);
        Assert.Equal(PinUvAuthMethod.Pin, decision.Method);

        // The token carries verification; the CTAP 'uv' option stays absent, including for Required.
        Assert.Null(decision.UvOption);
    }

    /// <summary>
    /// With a PIN set but no way to obtain it, Preferred proceeds unverified instead of failing.
    /// </summary>
    [Fact]
    public void Decide_PreferredWithPinSetButUnobtainable_DegradesToNoUv()
    {
        var info = InfoWithOptions(clientPin: true, uv: false, makeCredUvNotRqd: true);

        var decision = UvDecisionLogic.Decide(
            info,
            UserVerificationPreference.Preferred,
            hasCallerPin: false,
            hasPrompt: false,
            MakeCredentialPermissions);

        Assert.False(decision.UseToken);
    }

    /// <summary>
    /// Built-in verification (biometrics) is used when no PIN can be obtained.
    /// </summary>
    [Fact]
    public void Decide_PreferredWithBuiltInUvAndNoPin_UsesBuiltInUv()
    {
        var info = InfoWithOptions(clientPin: false, uv: true, makeCredUvNotRqd: true, pinUvAuthToken: true);

        var decision = UvDecisionLogic.Decide(
            info,
            UserVerificationPreference.Preferred,
            hasCallerPin: false,
            hasPrompt: false,
            MakeCredentialPermissions);

        Assert.True(decision.UseToken);
        Assert.True(decision.UseUv);
        Assert.Equal(PinUvAuthMethod.Uv, decision.Method);
        Assert.Null(decision.UvOption); // token carries UV; CTAP §6.1 forbids "uv" next to pinUvAuthParam
    }

    // ---------------------------------------------------------------------------------------
    // Required
    // ---------------------------------------------------------------------------------------

    /// <summary>
    /// Required selects a PIN token and leaves the CTAP <c>uv</c> option absent.
    /// </summary>
    [Fact]
    public void Decide_RequiredWithPinSet_RequestsTokenWithoutUvOption()
    {
        var info = InfoWithOptions(clientPin: true, uv: false, makeCredUvNotRqd: true);

        var decision = UvDecisionLogic.Decide(
            info,
            UserVerificationPreference.Required,
            hasCallerPin: false,
            hasPrompt: true,
            MakeCredentialPermissions);

        Assert.True(decision.UseToken);
        Assert.Equal(PinUvAuthMethod.Pin, decision.Method);
        Assert.Null(decision.UvOption); // token carries UV; CTAP §6.1 forbids "uv" next to pinUvAuthParam
    }

    /// <summary>
    /// Required is the one preference that fails rather than degrading, because the relying party
    /// asked for a guarantee the authenticator cannot give. A PIN that is set but cannot be obtained
    /// reports PinRequired so the caller can retry with a PIN.
    /// </summary>
    [Theory]
    [InlineData(false, false, true, WebAuthnClientErrorCode.NotAllowed)]   // no PIN configured at all
    [InlineData(false, true, false, WebAuthnClientErrorCode.PinRequired)]  // PIN set but unobtainable
    public void Decide_RequiredWithNoUsableMethod_Throws(
        bool uv,
        bool clientPin,
        bool hasPrompt,
        WebAuthnClientErrorCode expected)
    {
        var info = InfoWithOptions(clientPin: clientPin, uv: uv, makeCredUvNotRqd: true);

        var error = Assert.Throws<WebAuthnClientException>(() => UvDecisionLogic.Decide(
            info,
            UserVerificationPreference.Required,
            hasCallerPin: false,
            hasPrompt,
            MakeCredentialPermissions));

        Assert.Equal(expected, error.Code);
        Assert.Null(error.RetriesRemaining);
    }

    /// <summary>
    /// Required is satisfied by built-in verification without any PIN.
    /// </summary>
    [Fact]
    public void Decide_RequiredWithBuiltInUvOnly_UsesBuiltInUv()
    {
        var info = InfoWithOptions(clientPin: false, uv: true, makeCredUvNotRqd: true, pinUvAuthToken: true);

        var decision = UvDecisionLogic.Decide(
            info,
            UserVerificationPreference.Required,
            hasCallerPin: false,
            hasPrompt: false,
            MakeCredentialPermissions);

        Assert.True(decision.UseToken);
        Assert.True(decision.UseUv);
        Assert.Equal(PinUvAuthMethod.Uv, decision.Method);
    }

    // ---------------------------------------------------------------------------------------
    // Escalation without a usable method
    // ---------------------------------------------------------------------------------------

    /// <summary>
    /// When an override wants verification but no method can supply it, a non-Required ceremony
    /// proceeds unverified rather than failing on the client's own reading of the options. If the
    /// authenticator truly insists it answers <c>CTAP2_ERR_PUAT_REQUIRED</c>, and the client retries
    /// with Required.
    /// </summary>
    [Fact]
    public void Decide_DiscouragedEscalatedButPinUnobtainable_ProceedsWithoutUv()
    {
        // bioEnroll makes verification "configured", and the missing makeCredUvNotRqd forces UV,
        // but there is no PIN to fetch and no built-in uv to fall back on.
        var info = InfoWithOptions(clientPin: true, uv: false, bioEnroll: true);

        var decision = UvDecisionLogic.Decide(
            info,
            UserVerificationPreference.Discouraged,
            hasCallerPin: false,
            hasPrompt: false,
            MakeCredentialPermissions);

        Assert.False(decision.UseToken);
        Assert.Null(decision.Method);
    }

    [Fact]
    public void Decide_NullInfo_Throws() =>
        Assert.Throws<ArgumentNullException>(() => UvDecisionLogic.Decide(
            info: null!,
            UserVerificationPreference.Preferred,
            hasCallerPin: false,
            hasPrompt: true,
            MakeCredentialPermissions));

    // ---------------------------------------------------------------------------------------
    // Built-in verification first
    // ---------------------------------------------------------------------------------------

    /// <summary>
    /// With a PIN set and a fingerprint enrolled, the ceremony tries built-in verification first
    /// whenever the caller did not pass a PIN, even though a prompt could supply one.
    /// </summary>
    [Theory]
    [InlineData(UserVerificationPreference.Required)]
    [InlineData(UserVerificationPreference.Preferred)]
    public void Decide_BuiltInUvWithPermissionTokensAndPrompt_PrefersBuiltInUv(UserVerificationPreference preference)
    {
        var info = InfoWithOptions(clientPin: true, uv: true, bioEnroll: true, makeCredUvNotRqd: true, pinUvAuthToken: true);

        var decision = UvDecisionLogic.Decide(info, preference, hasCallerPin: false, hasPrompt: true, GetAssertionPermissions);

        Assert.Equal((true, true, null, PinUvAuthMethod.Uv),
            (decision.UseToken, decision.UseUv, decision.UvOption, decision.Method));
    }

    /// <summary>A PIN the caller passed is used directly and skips built-in verification.</summary>
    [Fact]
    public void Decide_BuiltInUvWithCallerPin_UsesPin()
    {
        var info = InfoWithOptions(clientPin: true, uv: true, makeCredUvNotRqd: true, pinUvAuthToken: true);

        var decision = UvDecisionLogic.Decide(
            info, UserVerificationPreference.Required, hasCallerPin: true, hasPrompt: true, GetAssertionPermissions);

        Assert.Equal((true, false, PinUvAuthMethod.Pin), (decision.UseToken, decision.UseUv, decision.Method));
    }

    /// <summary>Without permission tokens, built-in verification rides on the command's uv option.</summary>
    [Fact]
    public void Decide_BuiltInUvWithoutPermissionTokens_SendsUvOptionWithoutToken()
    {
        var info = InfoWithOptions(clientPin: true, uv: true, makeCredUvNotRqd: true);

        var decision = UvDecisionLogic.Decide(
            info, UserVerificationPreference.Required, hasCallerPin: false, hasPrompt: true, GetAssertionPermissions);

        Assert.Equal((false, true, (bool?)true, (PinUvAuthMethod?)null),
            (decision.UseToken, decision.UseUv, decision.UvOption, decision.Method));
    }

    /// <summary>
    /// An authenticator that refuses makeCredential/getAssertion permissions on a PIN token
    /// (noMcGaPermissionsWithClientPin) ignores the caller's PIN and uses built-in verification.
    /// </summary>
    [Fact]
    public void Decide_NoMcGaPermissionsWithClientPinAndCallerPin_UsesBuiltInUv()
    {
        var info = new AuthenticatorInfo
        {
            Options = new Dictionary<string, bool>
            {
                ["clientPin"] = true, ["uv"] = true, ["pinUvAuthToken"] = true, ["noMcGaPermissionsWithClientPin"] = true
            }
        };

        var decision = UvDecisionLogic.Decide(
            info, UserVerificationPreference.Required, hasCallerPin: true, hasPrompt: true, GetAssertionPermissions);

        Assert.Equal(PinUvAuthMethod.Uv, decision.Method);
        Assert.False(UvDecisionLogic.CanUsePin(info, GetAssertionPermissions));
    }

    [Fact]
    public void Decide_NoMcGaPermissionsWithClientPinWithoutBuiltInUv_ThrowsNotSupported()
    {
        var info = new AuthenticatorInfo
        {
            Options = new Dictionary<string, bool>
            {
                ["clientPin"] = true, ["pinUvAuthToken"] = true, ["noMcGaPermissionsWithClientPin"] = true
            }
        };

        var error = Assert.Throws<WebAuthnClientException>(() => UvDecisionLogic.Decide(
            info, UserVerificationPreference.Required, hasCallerPin: true, hasPrompt: true, GetAssertionPermissions));

        Assert.Equal(WebAuthnClientErrorCode.NotSupported, error.Code);
    }

    [Theory]
    [InlineData(true, false, null, true)]
    [InlineData(false, false, null, false)]
    [InlineData(true, true, null, false)]
    [InlineData(true, false, true, false)]
    public void CanUsePin_RequiresConfiguredPermittedPinWithoutForcedChange(
        bool clientPin, bool noMcGa, bool? forcePinChange, bool expected)
    {
        var info = new AuthenticatorInfo
        {
            Options = new Dictionary<string, bool>
            {
                ["clientPin"] = clientPin, ["noMcGaPermissionsWithClientPin"] = noMcGa
            },
            ForcePinChange = forcePinChange
        };

        Assert.Equal(expected, UvDecisionLogic.CanUsePin(info, MakeCredentialPermissions));
    }
}
