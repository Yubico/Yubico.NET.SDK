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

using Yubico.YubiKit.Ctap2;

namespace Yubico.YubiKit.WebAuthn.Extensions.PreviewSign;

/// <summary>
/// Maps CTAP error codes to WebAuthn client errors for previewSign extension.
/// </summary>
internal static class PreviewSignErrors
{
    /// <summary>
    /// Maps a CTAP exception to a typed WebAuthn client error.
    /// </summary>
    /// <param name="ex">The CTAP exception.</param>
    /// <returns>
    /// A <see cref="WebAuthnClientException"/> with an appropriate error code and message.
    /// </returns>
    public static WebAuthnClientException MapCtapError(CtapException ex) =>
        ex.Status switch
        {
            CtapStatus.UnsupportedAlgorithm => new WebAuthnClientException(
                WebAuthnClientErrorCode.NotSupported,
                "previewSign: requested algorithm not supported by authenticator",
                ex),

            CtapStatus.InvalidOption => new WebAuthnClientException(
                WebAuthnClientErrorCode.InvalidState,
                "previewSign: invalid option (e.g. malformed flags)",
                ex),

            CtapStatus.UpRequired => new WebAuthnClientException(
                WebAuthnClientErrorCode.NotAllowed,
                "previewSign: user presence required but not provided",
                ex),

            CtapStatus.PuatRequired => new WebAuthnClientException(
                WebAuthnClientErrorCode.NotAllowed,
                "previewSign: PIN/UV auth token required",
                ex),

            CtapStatus.PinTokenExpired => new WebAuthnClientException(
                WebAuthnClientErrorCode.NotAllowed,
                "previewSign: PIN/UV auth token expired",
                ex),

            CtapStatus.InvalidCredential => new WebAuthnClientException(
                WebAuthnClientErrorCode.InvalidRequest,
                "previewSign: signByCredential references unknown credential",
                ex),

            CtapStatus.MissingParameter => new WebAuthnClientException(
                WebAuthnClientErrorCode.InvalidRequest,
                "previewSign: missing required parameter",
                ex),

            _ => new WebAuthnClientException(
                WebAuthnClientErrorCode.Unknown,
                $"previewSign CTAP error: {ex.Status}",
                ex)
        };
}