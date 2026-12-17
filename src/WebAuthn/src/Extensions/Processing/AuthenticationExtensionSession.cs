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
using Yubico.YubiKit.Ctap2;
using Yubico.YubiKit.Ctap2.Credentials;
using Yubico.YubiKit.Ctap2.Extensions;
using Yubico.YubiKit.Ctap2.Pin;
using Yubico.YubiKit.WebAuthn.Client;
using Yubico.YubiKit.WebAuthn.Extensions.Processing.Processors;

namespace Yubico.YubiKit.WebAuthn.Extensions.Processing;

/// <summary>
/// The extension processors for one authentication attempt. See <see cref="RegistrationExtensionSession"/>.
/// </summary>
internal sealed class AuthenticationExtensionSession : IDisposable
{
    private readonly IReadOnlyList<IAuthenticationExtensionProcessor> _processors;
    private readonly bool _isRequested;

    internal AuthenticationExtensionSession(IReadOnlyList<IAuthenticationExtensionProcessor> processors, bool isRequested)
    {
        _processors = processors;
        _isRequested = isRequested;
    }

    /// <summary>
    /// Creates the session for the extensions the relying party asked for and the authenticator
    /// advertises; see <see cref="RegistrationExtensionSession.Create"/>.
    /// The client requires a nonempty original allow list for writes but deliberately accepts more than one entry.
    /// </summary>
    /// <param name="inputs">The relying party's extension inputs, or null.</param>
    /// <param name="allowCredentials">The relying party's allow list; per-credential inputs are validated against it.</param>
    /// <param name="context">GetInfo, PIN/UV protocol and backend for this ceremony.</param>
    public static AuthenticationExtensionSession Create(
        AuthenticationExtensionInputs? inputs,
        IReadOnlyList<PublicKeyCredentialDescriptor>? allowCredentials,
        ExtensionContext context)
    {
        if (inputs is null)
        {
            return new AuthenticationExtensionSession([], isRequested: false);
        }

        var processors = new List<IAuthenticationExtensionProcessor>();
        if (inputs.GetCredBlob && context.Supports(ExtensionIdentifiers.CredBlob)) processors.Add(new CredBlobProcessor(input: null));
        if (inputs.LargeBlob is not null && LargeBlobProcessor.ForAuthentication(inputs.LargeBlob, context) is { } largeBlob) processors.Add(largeBlob);
        if (inputs.Prf is not null && context.Supports(ExtensionIdentifiers.HmacSecret)) processors.Add(PrfProcessor.ForAuthentication(inputs.Prf, allowCredentials, context));
#pragma warning disable YKEXP001 // Bridge only explicitly requested previewSign inputs.
        if (inputs.PreviewSign is not null && context.Supports(ExtensionIdentifiers.PreviewSign)) processors.Add(PreviewSignProcessor.ForAuthentication(inputs.PreviewSign, allowCredentials));
#pragma warning restore YKEXP001
        return new AuthenticationExtensionSession(processors, isRequested: true);
    }

    /// <summary>The union of the processors' token permissions.</summary>
    public PinUvAuthTokenPermissions Permissions =>
        _processors.Aggregate(PinUvAuthTokenPermissions.None, (acc, p) => acc | p.Permissions);

    /// <summary>Runs every processor's authenticator-dependent preparation (key agreement etc.).</summary>
    public async ValueTask PrepareAsync(CancellationToken cancellationToken, PublicKeyCredentialDescriptor? selected = null,
        bool deferPrf = false)
    {
        try
        {
            foreach (var processor in _processors)
            {
                if (deferPrf && processor is PrfProcessor)
                    continue;
                await processor.PrepareAsync(selected, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (CtapException ex)
        {
            throw WebAuthnClient.MapCtapStatusToWebAuthnError(ex);
        }
    }

    /// <summary>Builds the CTAP2 extensions map, or null when no processor adds an input.</summary>
    public ReadOnlyMemory<byte>? PrepareInputs(PublicKeyCredentialDescriptor? selected, PinUvAuthTokenSession? token) =>
        PrepareInputs(selected, token, out _);

    public ReadOnlyMemory<byte>? PrepareInputs(PublicKeyCredentialDescriptor? selected, PinUvAuthTokenSession? token,
        out bool hasPreviewSign, bool deferPrf = false, bool deferPreviewSign = false)
    {
        var builder = new ExtensionBuilder();
        foreach (var processor in _processors)
        {
            if (processor is PrfProcessor prf && deferPrf)
                prf.PrepareAssertionInputs(builder, selected, omitInputs: true);
            else if (!(deferPreviewSign && IsPreviewSign(processor)))
                processor.PrepareInputs(builder, selected, token);
        }

        hasPreviewSign = builder.HasPreviewSign;
        return builder.Build();
    }

    internal bool PrfInputsDiffer(IReadOnlyList<PublicKeyCredentialDescriptor> chunk) =>
        _processors.OfType<PrfProcessor>().Any(p => p.InputsDiffer(chunk));

    internal bool HasPrfInput(PublicKeyCredentialDescriptor selected) =>
        _processors.OfType<PrfProcessor>().Any(p => p.HasInput(selected));

    // The previewSign processor validates that each allow-list entry has signing parameters.
    internal bool HasPreviewSign => _processors.Any(IsPreviewSign);

#pragma warning disable YKEXP001 // Only processors created for an explicitly requested previewSign input.
    private static bool IsPreviewSign(IAuthenticationExtensionProcessor processor) => processor is PreviewSignProcessor;
#pragma warning restore YKEXP001

    /// <summary>
    /// Derives the client extension outputs for one assertion, or null when the relying party requested
    /// no extensions. CborContentException, BadResponseException or InvalidOperationException other than
    /// ObjectDisposedException from a processor omits that processor's output. A requested largeBlob
    /// read keeps its output present with a null Blob when
    /// the storage route is unsupported, the key or data is unavailable, or a known storage or inflation
    /// failure prevents the read. Cancellation and other unhandled errors propagate even when the
    /// assertion itself succeeded.
    /// </summary>
    public async ValueTask<AuthenticationExtensionOutputs?> PrepareOutputsAsync(
        GetAssertionResponse response,
        WebAuthnAuthenticatorData authData,
        PinUvAuthTokenSession? token,
        CancellationToken cancellationToken)
    {
        if (!_isRequested)
        {
            return null;
        }

        var outputs = new AuthenticationExtensionOutputsBuilder();
        try
        {
            foreach (var processor in _processors)
            {
                try
                {
                    await processor.PrepareOutputsAsync(response, authData, token, outputs, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (IsOptionalOutputFailure(ex))
                {
                    // SDK policy: omit malformed optional processor output, not cancellation or explicit client errors.
                }
            }
            return outputs.Build();
        }
        catch
        {
            Util.SensitiveMemory.Zero(outputs.CredBlob?.Blob);
            Util.SensitiveMemory.ZeroPrf(outputs.Prf?.Results);
            if (outputs.LargeBlob?.Blob is { } blob)
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(blob.Span);
            throw;
        }
    }

    private static bool IsOptionalOutputFailure(Exception ex) =>
        ex is CborContentException or BadResponseException
            or InvalidOperationException and not ObjectDisposedException;

    /// <summary>Releases per-attempt secrets held by processors (shared secrets).</summary>
    public void Dispose()
    {
        foreach (var processor in _processors)
        {
            (processor as IDisposable)?.Dispose();
        }
    }
}