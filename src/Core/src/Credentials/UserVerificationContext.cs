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

namespace Yubico.YubiKit.Core.Credentials;

/// <summary>
/// Describes a request to verify the user with the authenticator's built-in verification, such as a
/// fingerprint, made through <see cref="ICredentialPrompt.RequestUserVerificationAsync"/>.
/// </summary>
/// <remarks>
/// <para>
/// The SDK creates one context per approval request. Use <see cref="Operation"/> and
/// <see cref="Scope"/> to tell the user what the fingerprint unlocks, and <see cref="CanUsePin"/>
/// to decide whether to offer a PIN instead.
/// </para>
/// <para>
/// This is a non-positional record so that optional properties can be added in later releases
/// without breaking implementations or callers. Implementations should ignore properties they do
/// not use.
/// </para>
/// </remarks>
public sealed record UserVerificationContext
{
    /// <summary>
    /// Gets the SDK operation that needs verification, one of the constants in
    /// <see cref="UserPresenceOperations"/>, such as <see cref="UserPresenceOperations.Ctap2.MakeCredential"/>
    /// or <see cref="UserPresenceOperations.Ctap2.GetAssertion"/>.
    /// </summary>
    /// <remarks>
    /// This is an open set: treat an unknown value as a generic verification request.
    /// </remarks>
    public required string Operation { get; init; }

    /// <summary>
    /// Gets a display-oriented description of what the verification unlocks, such as a
    /// relying-party identifier (<c>"example.com"</c>), or <c>null</c> when no meaningful scope exists.
    /// </summary>
    /// <remarks>
    /// The value can identify the site the user is signing in to, so it is excluded from
    /// <see cref="ToString"/>.
    /// </remarks>
    public string? Scope { get; init; }

    /// <summary>
    /// Gets a value indicating whether a PIN configured on the authenticator can authorize this
    /// operation instead, under the authenticator's current policy.
    /// </summary>
    /// <remarks>
    /// When <c>false</c>, declining built-in verification leaves no PIN alternative, so the operation
    /// fails. A prompt can use this to hide a "use PIN instead" choice.
    /// </remarks>
    public bool CanUsePin { get; init; }

    /// <summary>Returns <see cref="Operation"/> and <see cref="CanUsePin"/> for diagnostics, without <see cref="Scope"/>.</summary>
    public override string ToString() =>
        $"{nameof(UserVerificationContext)} {{ {nameof(Operation)} = {Operation}, {nameof(CanUsePin)} = {CanUsePin} }}";
}
