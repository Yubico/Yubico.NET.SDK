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

namespace Yubico.YubiKit.WebAuthn;

/// <summary>
/// Error codes for WebAuthn Client operations.
/// </summary>
public enum WebAuthnClientErrorCode
{
    /// <summary>
    /// The request is invalid or malformed.
    /// </summary>
    InvalidRequest,

    /// <summary>
    /// The operation cannot be performed in the current state (for example, an excluded credential exists).
    /// </summary>
    InvalidState,

    /// <summary>
    /// The operation is not allowed (for example, a rejected or blocked PIN or built-in verification,
    /// or a client ceremony timeout). <see cref="WebAuthnClientException.RetriesRemaining"/> reports the
    /// remaining attempts when known.
    /// </summary>
    NotAllowed,

    /// <summary>
    /// A constraint was violated (for example, an authenticator-reported timeout or credential limit).
    /// </summary>
    Constraint,

    /// <summary>
    /// The requested operation or feature is not supported.
    /// </summary>
    NotSupported,

    /// <summary>
    /// A security requirement was not met (for example, the application rejected the origin/RP pair).
    /// </summary>
    Security,

    /// <summary>
    /// A cancellation error code available to consumers. The client's ceremonies do not emit this code
    /// for caller-token cancellation; they propagate <see cref="OperationCanceledException"/> instead.
    /// </summary>
    Cancelled,

    /// <summary>
    /// An unknown or unclassified error occurred.
    /// </summary>
    Unknown,

    /// <summary>
    /// The operation needs a PIN, and no PIN was obtained for the current request: the caller supplied
    /// none, and either no credential prompt is configured or the prompt declined by returning
    /// <c>null</c>.
    /// </summary>
    /// <remarks>
    /// Retry the operation with a PIN, for example by passing <c>pinBytes</c>. The remaining PIN
    /// attempt count is not available with this code, so <see cref="WebAuthnClientException.RetriesRemaining"/>
    /// is <c>null</c>; if the prompt declined after an incorrect PIN, the count it was shown is in
    /// <see cref="Core.Credentials.CredentialPromptContext.RetriesRemaining"/>.
    /// </remarks>
    PinRequired = 8
}

/// <summary>
/// Exception thrown by WebAuthn Client operations.
/// </summary>
/// <remarks>
/// Inspect <see cref="Code"/> for the failure kind. For a missing PIN, retry with PIN bytes on
/// <see cref="WebAuthnClientErrorCode.PinRequired"/>; for a rejected PIN or built-in verification,
/// <see cref="RetriesRemaining"/> reports what the authenticator has left.
/// </remarks>
public sealed class WebAuthnClientException : Exception
{
    /// <summary>
    /// Gets the error code for this exception.
    /// </summary>
    public WebAuthnClientErrorCode Code { get; }

    /// <summary>
    /// Gets the number of PIN or built-in verification attempts the authenticator reports as
    /// remaining, or <c>null</c> when unknown or not applicable.
    /// </summary>
    /// <remarks>
    /// <c>0</c> means the PIN or built-in verification is blocked. The count is read from the
    /// authenticator after a rejection, never computed by the SDK; when that read fails it is
    /// <c>null</c>. Diagnose the cause before another verification attempt.
    /// </remarks>
    public int? RetriesRemaining { get; }

    /// <summary>
    /// Initializes a new instance of <see cref="WebAuthnClientException"/> with the specified error code and message.
    /// </summary>
    /// <param name="code">The error code.</param>
    /// <param name="message">The error message.</param>
    public WebAuthnClientException(WebAuthnClientErrorCode code, string message)
        : base(message)
    {
        Code = code;
    }

    /// <summary>
    /// Initializes a new instance of <see cref="WebAuthnClientException"/> with the specified error code, message, and inner exception.
    /// </summary>
    /// <param name="code">The error code.</param>
    /// <param name="message">The error message.</param>
    /// <param name="innerException">The inner exception.</param>
    public WebAuthnClientException(WebAuthnClientErrorCode code, string message, Exception innerException)
        : base(message, innerException)
    {
        Code = code;
    }

    /// <summary>
    /// Initializes a new instance of <see cref="WebAuthnClientException"/> with the specified error code,
    /// remaining attempt count, and message.
    /// </summary>
    /// <param name="code">The error code.</param>
    /// <param name="retriesRemaining">The reported remaining attempt count, or <c>null</c> if unknown.</param>
    /// <param name="message">The error message.</param>
    public WebAuthnClientException(WebAuthnClientErrorCode code, int? retriesRemaining, string message)
        : base(message)
    {
        Code = code;
        RetriesRemaining = retriesRemaining;
    }

    /// <summary>
    /// Initializes a new instance of <see cref="WebAuthnClientException"/> with the specified error code,
    /// remaining attempt count, message, and inner exception.
    /// </summary>
    /// <param name="code">The error code.</param>
    /// <param name="retriesRemaining">The reported remaining attempt count, or <c>null</c> if unknown.</param>
    /// <param name="message">The error message.</param>
    /// <param name="innerException">The inner exception.</param>
    public WebAuthnClientException(WebAuthnClientErrorCode code, int? retriesRemaining, string message, Exception innerException)
        : base(message, innerException)
    {
        Code = code;
        RetriesRemaining = retriesRemaining;
    }
}
