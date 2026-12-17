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
using Yubico.YubiKit.WebAuthn.Client.Registration;
using Yubico.YubiKit.WebAuthn.Extensions.Processing.Processors;

namespace Yubico.YubiKit.WebAuthn.Extensions.Processing;

/// <summary>
/// The extension processors for one registration attempt. Created after GetInfo, consulted for the
/// token permissions, asked for inputs after any required token is acquired, and asked for outputs
/// once the response is in.
/// </summary>
internal sealed class RegistrationExtensionSession : IDisposable
{
    private readonly IReadOnlyList<IRegistrationExtensionProcessor> _processors;
    private readonly bool _isRequested;

    internal RegistrationExtensionSession(IReadOnlyList<IRegistrationExtensionProcessor> processors, bool isRequested)
    {
        _processors = processors;
        _isRequested = isRequested;
    }

    /// <summary>
    /// Creates the session for the extensions the relying party asked for and the authenticator
    /// advertises. Most unadvertised requests, including previewSign, are omitted. credProps is
    /// client-side; largeBlob uses separate capability checks and can report false or reject Required.
    /// credProtect with EnforceCredentialProtectionPolicy fails with NotSupported when the authenticator
    /// does not advertise credProtect; otherwise the request is forwarded and the returned policy is not
    /// compared with it. minPinLength is requested only when its input sets Requested.
    /// </summary>
    /// <param name="inputs">The relying party's extension inputs, or null.</param>
    /// <param name="options">The registration options (previewSign derives its flags from the UV preference).</param>
    /// <param name="requireResidentKey">The effective requireResidentKey the client resolved (credProps reports it).</param>
    /// <param name="context">GetInfo, PIN/UV protocol and backend for this ceremony.</param>
    public static RegistrationExtensionSession Create(
        RegistrationExtensionInputs? inputs,
        PublicKeyCredentialCreationOptions options,
        bool requireResidentKey,
        ExtensionContext context)
    {
        if (inputs is null)
        {
            return new RegistrationExtensionSession([], isRequested: false);
        }

        var processors = new List<IRegistrationExtensionProcessor>();
        if (CreateCredProtectProcessor(inputs.CredProtect, context) is { } credProtect) processors.Add(credProtect);
        if (inputs.CredBlob is not null && context.Supports(ExtensionIdentifiers.CredBlob)) processors.Add(new CredBlobProcessor(inputs.CredBlob));
        if (inputs.MinPinLength is { IsRequested: true } && context.Supports(ExtensionIdentifiers.MinPinLength)) processors.Add(new MinPinLengthProcessor());
        if (inputs.LargeBlob is not null && LargeBlobProcessor.ForRegistration(inputs.LargeBlob, requireResidentKey, context) is { } largeBlob) processors.Add(largeBlob);
        if (inputs.Prf is not null && context.Supports(ExtensionIdentifiers.HmacSecret)) processors.Add(PrfProcessor.ForRegistration(inputs.Prf, context));
        if (inputs.CredProps is not null) processors.Add(new CredPropsProcessor(requireResidentKey));
#pragma warning disable YKEXP001 // Bridge only explicitly requested previewSign inputs.
        if (inputs.PreviewSign is not null && context.Supports(ExtensionIdentifiers.PreviewSign)) processors.Add(new PreviewSignProcessor(inputs.PreviewSign, options.UserVerification));
#pragma warning restore YKEXP001
        return new RegistrationExtensionSession(processors, isRequested: true);
    }

    private static CredProtectProcessor? CreateCredProtectProcessor(Inputs.CredProtectInput? input, ExtensionContext context)
    {
        if (input is null)
            return null;
        if (context.Supports(ExtensionIdentifiers.CredProtect))
            return new CredProtectProcessor(input);
        if (input.EnforceCredentialProtectionPolicy)
            throw new WebAuthnClientException(WebAuthnClientErrorCode.NotSupported,
                "Credential protection is required but the authenticator does not advertise credProtect.");
        return null;
    }

    /// <summary>The union of the processors' token permissions.</summary>
    public PinUvAuthTokenPermissions Permissions =>
        _processors.Aggregate(PinUvAuthTokenPermissions.None, (acc, p) => acc | p.Permissions);

    /// <summary>Runs every processor's authenticator-dependent preparation (key agreement etc.).</summary>
    public async ValueTask PrepareAsync(CancellationToken cancellationToken)
    {
        try
        {
            foreach (var processor in _processors)
                await processor.PrepareAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (CtapException ex)
        {
            throw WebAuthnClient.MapCtapStatusToWebAuthnError(ex);
        }
    }

    /// <summary>Builds the CTAP2 extensions map, or null when no processor adds an input.</summary>
    public ReadOnlyMemory<byte>? PrepareInputs(PinUvAuthTokenSession? token) => PrepareInputs(token, out _);

    public ReadOnlyMemory<byte>? PrepareInputs(PinUvAuthTokenSession? token, out bool hasPreviewSign)
    {
        var builder = new ExtensionBuilder();
        foreach (var processor in _processors)
        {
            processor.PrepareInputs(builder, token);
        }

        hasPreviewSign = builder.HasPreviewSign;
        return builder.Build();
    }

    /// <summary>
    /// Derives the client extension outputs, or null when the relying party requested no extensions.
    /// CborContentException, BadResponseException or InvalidOperationException other than
    /// ObjectDisposedException from a processor omits that processor's output. Other errors,
    /// including explicit previewSign WebAuthnClientException failures, propagate.
    /// </summary>
    public async ValueTask<RegistrationExtensionOutputs?> PrepareOutputsAsync(
        MakeCredentialResponse response,
        WebAuthnAuthenticatorData authData,
        PinUvAuthTokenSession? token,
        CancellationToken cancellationToken)
    {
        if (!_isRequested)
        {
            return null;
        }

        var outputs = new RegistrationExtensionOutputsBuilder();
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
            Util.SensitiveMemory.ZeroPrf(outputs.Prf?.Results);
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