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

using System.Buffers;
using Yubico.YubiKit.Core.Utilities;

namespace Yubico.YubiKit.Core.Credentials;

/// <summary>
/// Lets SDK components ask the application for two things during an operation: a secret (PIN,
/// password, key) through <see cref="RequestSecretAsync"/>, and approval to use the authenticator's
/// built-in user verification, such as a fingerprint, through <see cref="RequestUserVerificationAsync"/>.
/// </summary>
/// <remarks>
/// <para>
/// Implementations decide how a secret is obtained: console input, a graphical dialog, a secret
/// vault, or a test fake. The SDK asks for a secret only when it needs one it was not given
/// explicitly. It asks for approval only where the component supports built-in verification and
/// the authenticator has it configured. Components that adopt only the secret role never call
/// <see cref="RequestUserVerificationAsync"/>.
/// </para>
/// <para>
/// This is an SDK-to-application callback with protocol context and asynchronous cancellation.
/// It is distinct from <see cref="ISecureCredentialReader"/>, which is a synchronous,
/// application-initiated terminal input helper with display and encoding options. An implementation
/// may delegate to any credential acquisition mechanism, including a secure reader, provided it
/// returns promptly without blocking the calling thread and honors the cancellation token.
/// </para>
/// <para><b>Contract for <see cref="RequestSecretAsync"/></b></para>
/// <list type="bullet">
/// <item>
/// Returning <c>null</c> means exactly one thing: the user declined. It never
/// signals cancellation, an input error, or a retry request.
/// </item>
/// <item>
/// The method must return a <see cref="ValueTask{TResult}"/> promptly, must not block the calling
/// thread while obtaining the secret, and must honor the supplied cancellation token.
/// Cancellation is reported by throwing <see cref="OperationCanceledException"/>.
/// </item>
/// <item>
/// The returned <see cref="IMemoryOwner{T}"/> must expose a
/// <see cref="IMemoryOwner{T}.Memory"/> sized <b>exactly</b> to the secret.
/// Pool-rented buffers are frequently larger than requested, and the SDK
/// transmits the whole of <c>Memory</c>; an over-sized buffer therefore sends
/// trailing padding as part of the secret. Use
/// <see cref="DisposableArrayPoolBuffer.CreateFromSpan"/>, which slices to the
/// exact length, rather than handing back a raw rented buffer.
/// </item>
/// <item>
/// The implementation owns the buffer until the returned <see cref="ValueTask{TResult}"/>
/// completes successfully. At that point ownership transfers to the SDK. The implementation must
/// not access or dispose the buffer after successful completion. A null, faulted, or cancelled
/// result transfers no buffer ownership.
/// </item>
/// <item>
/// Implementations must not retry credential verification internally. The SDK component using the
/// prompt owns any retry policy so each authenticator submission is represented by a separate
/// prompt invocation and context.
/// </item>
/// </list>
/// <para><b>Example</b></para>
/// <code>
/// // The application supplies a nonblocking async callback that transfers an owned byte array.
/// internal sealed class DialogPrompt(
///     Func&lt;CredentialPromptContext, CancellationToken, ValueTask&lt;byte[]?&gt;&gt; acquire) : ICredentialPrompt
/// {
///     public async ValueTask&lt;IMemoryOwner&lt;byte&gt;?&gt; RequestSecretAsync(
///         CredentialPromptContext context, CancellationToken cancellationToken)
///     {
///         byte[]? entered = await acquire(context, cancellationToken);
///         if (entered is null)
///         {
///             cancellationToken.ThrowIfCancellationRequested();
///             return null;
///         }
///
///         try
///         {
///             cancellationToken.ThrowIfCancellationRequested();
///             // This example requires a nonempty secret; the pooled owner rejects an empty source.
///             return DisposableArrayPoolBuffer.CreateFromSpan(entered);
///         }
///         finally
///         {
///             System.Security.Cryptography.CryptographicOperations.ZeroMemory(entered);
///         }
///     }
/// }
/// </code>
/// </remarks>
public interface ICredentialPrompt
{
    /// <summary>
    /// Requests a secret from the user or another source.
    /// </summary>
    /// <param name="context">Describes what is being requested and why.</param>
    /// <param name="cancellationToken">Token that the implementation must monitor for cancellation requests.</param>
    /// <returns>
    /// The secret bytes in a buffer whose <see cref="IMemoryOwner{T}.Memory"/> is
    /// sized exactly to the secret, or <c>null</c> if the user declined to supply one. Ownership
    /// transfers to the caller only when the returned task completes successfully with a non-null
    /// owner.
    /// </returns>
    /// <exception cref="OperationCanceledException">
    /// Thrown when cancellation is requested through <paramref name="cancellationToken"/>.
    /// </exception>
    ValueTask<IMemoryOwner<byte>?> RequestSecretAsync(
        CredentialPromptContext context,
        CancellationToken cancellationToken);

    /// <summary>
    /// Asks whether to verify the user with the authenticator's built-in verification, such as a
    /// fingerprint, before the SDK falls back to a PIN.
    /// </summary>
    /// <param name="context">Describes the operation that needs verification.</param>
    /// <param name="cancellationToken">Token that the implementation must monitor for cancellation requests.</param>
    /// <returns>
    /// <c>true</c> to try built-in verification, or <c>false</c> to use the PIN instead. The default
    /// implementation returns <c>true</c>, so a prompt that implements only
    /// <see cref="RequestSecretAsync"/> tries built-in verification first; it returns a canceled task
    /// when <paramref name="cancellationToken"/> is already canceled.
    /// </returns>
    /// <remarks>
    /// <para>
    /// The SDK calls this at most once per operation, when the authenticator has built-in verification
    /// configured and no PIN the caller supplied directly can be used. A supplied PIN takes precedence
    /// when the authenticator permits a PIN for the operation; otherwise configured built-in
    /// verification may be requested. Returning <c>true</c> does not mean the user has been verified:
    /// the authenticator performs the verification afterwards, so show the instruction to use the
    /// fingerprint reader when this method is called. A component may fall back to the PIN through
    /// <see cref="RequestSecretAsync"/> when it asked the authenticator for a separate verification
    /// token and the authenticator rejected the verification, but only when the operation permits a
    /// PIN and one can be obtained. When built-in verification is carried by the operation itself and
    /// that operation fails, the failure is reported and the operation is not repeated with a PIN.
    /// </para>
    /// <para>
    /// The same nonblocking and cancellation rules as <see cref="RequestSecretAsync"/> apply. To abandon
    /// the operation, throw <see cref="OperationCanceledException"/>. Any other exception, including one
    /// of an SDK exception type, propagates unchanged to the caller of the SDK operation; the SDK never
    /// treats a failed callback as a request to use the PIN.
    /// An override must keep the same meaning for <c>true</c> and <c>false</c>.
    /// </para>
    /// </remarks>
    /// <exception cref="OperationCanceledException">
    /// Thrown when cancellation is requested through <paramref name="cancellationToken"/>, or when the
    /// user abandons the operation.
    /// </exception>
    ValueTask<bool> RequestUserVerificationAsync(
        UserVerificationContext context,
        CancellationToken cancellationToken) =>
        cancellationToken.IsCancellationRequested ? ValueTask.FromCanceled<bool>(cancellationToken) : new(true);
}