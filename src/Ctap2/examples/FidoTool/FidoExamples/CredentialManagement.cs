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

using System.Security.Cryptography;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Ctap2.CredentialManagement;
using Yubico.YubiKit.Ctap2.Credentials;
using Yubico.YubiKit.Ctap2.Pin;

namespace Yubico.YubiKit.Ctap2.Examples.FidoTool.FidoExamples;

/// <summary>
/// Credential management operations: enumerate, delete, and update stored credentials.
/// Uses the standard credential-management command (credMgmt), not prototype fallback.
/// </summary>
/// <remarks>
/// Actual support/authorization is separate from firmware metadata. Helpers select protocol 2 without
/// negotiation, borrow PIN input and finally-clear tokens. CredentialManagement borrows the token and
/// does not privately clone it; after Dispose its operations throw ObjectDisposedException. General catches
/// flatten cancellation/transport/decode provenance and do not establish rollback. Coordinate complete
/// eager enumeration sequences without interleaving other authenticator operations.
/// </remarks>
public static class CredentialManagementExample
{
    /// <summary>
    /// Result of a credential metadata query.
    /// </summary>
    public sealed record MetadataResult
    {
        public bool IsSuccess { get; init; }
        public string? ErrorMessage { get; init; }
        public CredentialMetadata? Metadata { get; init; }

        public static MetadataResult Succeeded(CredentialMetadata metadata) =>
            new() { IsSuccess = true, Metadata = metadata };

        public static MetadataResult Failed(string error) =>
            new() { IsSuccess = false, ErrorMessage = error };
    }

    /// <summary>
    /// Result of enumerating relying parties.
    /// </summary>
    public sealed record EnumerateRpsResult
    {
        public bool IsSuccess { get; init; }
        public string? ErrorMessage { get; init; }
        public IReadOnlyList<RelyingPartyInfo> RelyingParties { get; init; } = [];

        public static EnumerateRpsResult Succeeded(IReadOnlyList<RelyingPartyInfo> rps) =>
            new() { IsSuccess = true, RelyingParties = rps };

        public static EnumerateRpsResult Failed(string error) =>
            new() { IsSuccess = false, ErrorMessage = error };
    }

    /// <summary>
    /// Result of enumerating credentials for a relying party.
    /// </summary>
    public sealed class EnumerateCredentialsResult : IDisposable
    {
        private bool _isDisposed;

        public bool IsSuccess { get; }
        public string? ErrorMessage { get; }
        public CredentialEnumerationResult? Result { get; }
        public IReadOnlyList<StoredCredentialInfo> Credentials => Result?.Credentials ?? [];

        private EnumerateCredentialsResult(
            bool isSuccess,
            string? errorMessage = null,
            CredentialEnumerationResult? result = null)
        {
            IsSuccess = isSuccess;
            ErrorMessage = errorMessage;
            Result = result;
        }

        public static EnumerateCredentialsResult Succeeded(CredentialEnumerationResult result) =>
            new(true, result: result);

        public static EnumerateCredentialsResult Failed(string error) =>
            new(false, error);

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            Result?.Dispose();
            _isDisposed = true;
        }
    }

    /// <summary>
    /// Result of a credential management operation (delete, update).
    /// </summary>
    public sealed record CredMgmtResult
    {
        public bool IsSuccess { get; init; }
        public string? ErrorMessage { get; init; }

        public static CredMgmtResult Succeeded() => new() { IsSuccess = true };
        public static CredMgmtResult Failed(string error) => new() { IsSuccess = false, ErrorMessage = error };
    }

    /// <summary>
    /// Gets credential storage metadata (existing count and estimated remaining capacity).
    /// </summary>
    public static async Task<MetadataResult> GetMetadataAsync(
        IYubiKey yubiKey,
        ReadOnlyMemory<byte> pin,
        CancellationToken cancellationToken = default)
    {
        byte[]? pinToken = null;
        try
        {
            await using var session = await yubiKey.CreateCtap2SessionAsync(
                cancellationToken: cancellationToken);

            using var protocol = new PinUvAuthProtocolV2();
            using var clientPin = new ClientPin(session, protocol);

            pinToken = await clientPin.GetPinUvAuthTokenUsingPinAsync(
                pin,
                PinUvAuthTokenPermissions.CredentialManagement,
                cancellationToken: cancellationToken);

            var credMgmt = new Yubico.YubiKit.Ctap2.CredentialManagement.CredentialManagement(
                session, protocol, pinToken);

            var metadata = await credMgmt.GetCredentialsMetadataAsync(cancellationToken);

            return MetadataResult.Succeeded(metadata);
        }
        catch (CtapException ex)
        {
            return MetadataResult.Failed(MapCtapError(ex));
        }
        catch (Exception ex)
        {
            return MetadataResult.Failed($"Failed to get credential metadata: {ex.Message}");
        }
        finally
        {
            if (pinToken is not null)
            {
                CryptographicOperations.ZeroMemory(pinToken);
            }
        }
    }

    /// <summary>
    /// Enumerates relying parties with stored credentials; it does not enumerate their credentials.
    /// </summary>
    public static async Task<EnumerateRpsResult> EnumerateRelyingPartiesAsync(
        IYubiKey yubiKey,
        ReadOnlyMemory<byte> pin,
        CancellationToken cancellationToken = default)
    {
        byte[]? pinToken = null;
        try
        {
            await using var session = await yubiKey.CreateCtap2SessionAsync(
                cancellationToken: cancellationToken);

            using var protocol = new PinUvAuthProtocolV2();
            using var clientPin = new ClientPin(session, protocol);

            pinToken = await clientPin.GetPinUvAuthTokenUsingPinAsync(
                pin,
                PinUvAuthTokenPermissions.CredentialManagement,
                cancellationToken: cancellationToken);

            var credMgmt = new Yubico.YubiKit.Ctap2.CredentialManagement.CredentialManagement(
                session, protocol, pinToken);

            var result = await credMgmt.EnumerateRelyingPartiesAsync(cancellationToken);

            return EnumerateRpsResult.Succeeded(result.RelyingParties);
        }
        catch (CtapException ex)
        {
            return EnumerateRpsResult.Failed(MapCtapError(ex));
        }
        catch (Exception ex)
        {
            return EnumerateRpsResult.Failed($"Failed to enumerate relying parties: {ex.Message}");
        }
        finally
        {
            if (pinToken is not null)
            {
                CryptographicOperations.ZeroMemory(pinToken);
            }
        }
    }

    /// <summary>
    /// Enumerates all credentials for a specific relying party.
    /// </summary>
    /// <remarks>
    /// Pass the returned RpIdHash unchanged, not a hash of potentially truncated RP display text.
    /// Dispose the successful result to clear owned secret-bearing credential envelopes; independent
    /// decoded fields and the underlying response buffers are not all cleared by that disposal.
    /// </remarks>
    public static async Task<EnumerateCredentialsResult> EnumerateCredentialsAsync(
        IYubiKey yubiKey,
        ReadOnlyMemory<byte> pin,
        ReadOnlyMemory<byte> rpIdHash,
        CancellationToken cancellationToken = default)
    {
        byte[]? pinToken = null;
        CredentialEnumerationResult? result = null;
        try
        {
            {
                await using var session = await yubiKey.CreateCtap2SessionAsync(
                    cancellationToken: cancellationToken);

                using var protocol = new PinUvAuthProtocolV2();
                using var clientPin = new ClientPin(session, protocol);

                pinToken = await clientPin.GetPinUvAuthTokenUsingPinAsync(
                    pin,
                    PinUvAuthTokenPermissions.CredentialManagement,
                    cancellationToken: cancellationToken);

                using var credMgmt = new Yubico.YubiKit.Ctap2.CredentialManagement.CredentialManagement(
                    session, protocol, pinToken);

                result = await credMgmt.EnumerateCredentialsAsync(rpIdHash, cancellationToken);
            }

            EnumerateCredentialsResult success = EnumerateCredentialsResult.Succeeded(result);
            result = null;
            return success;
        }
        catch (CtapException ex)
        {
            return EnumerateCredentialsResult.Failed(MapCtapError(ex));
        }
        catch (Exception ex)
        {
            return EnumerateCredentialsResult.Failed($"Failed to enumerate credentials: {ex.Message}");
        }
        finally
        {
            result?.Dispose();
            if (pinToken is not null)
            {
                CryptographicOperations.ZeroMemory(pinToken);
            }
        }
    }

    /// <summary>
    /// Deletes a credential by its ID.
    /// </summary>
    /// <remarks>No undo or automatic associated-large-blob cleanup is performed.</remarks>
    public static async Task<CredMgmtResult> DeleteCredentialAsync(
        IYubiKey yubiKey,
        ReadOnlyMemory<byte> pin,
        ReadOnlyMemory<byte> credentialId,
        CancellationToken cancellationToken = default)
    {
        byte[]? pinToken = null;
        try
        {
            await using var session = await yubiKey.CreateCtap2SessionAsync(
                cancellationToken: cancellationToken);

            using var protocol = new PinUvAuthProtocolV2();
            using var clientPin = new ClientPin(session, protocol);

            pinToken = await clientPin.GetPinUvAuthTokenUsingPinAsync(
                pin,
                PinUvAuthTokenPermissions.CredentialManagement,
                cancellationToken: cancellationToken);

            var credMgmt = new Yubico.YubiKit.Ctap2.CredentialManagement.CredentialManagement(
                session, protocol, pinToken);

            var descriptor = new PublicKeyCredentialDescriptor(credentialId);
            await credMgmt.DeleteCredentialAsync(descriptor, cancellationToken);

            return CredMgmtResult.Succeeded();
        }
        catch (CtapException ex)
        {
            return CredMgmtResult.Failed(MapCtapError(ex));
        }
        catch (Exception ex)
        {
            return CredMgmtResult.Failed($"Failed to delete credential: {ex.Message}");
        }
        finally
        {
            if (pinToken is not null)
            {
                CryptographicOperations.ZeroMemory(pinToken);
            }
        }
    }

    /// <summary>
    /// Updates user information on an existing credential.
    /// </summary>
    /// <remarks>
    /// Supply its existing userId; names change, not credential/account binding or the RP database.
    /// The canonical writer automatically sorts encoded user-map keys when the map is completed.
    /// </remarks>
    public static async Task<CredMgmtResult> UpdateUserInfoAsync(
        IYubiKey yubiKey,
        ReadOnlyMemory<byte> pin,
        ReadOnlyMemory<byte> credentialId,
        string userName,
        string displayName,
        ReadOnlyMemory<byte> userId,
        CancellationToken cancellationToken = default)
    {
        byte[]? pinToken = null;
        try
        {
            await using var session = await yubiKey.CreateCtap2SessionAsync(
                cancellationToken: cancellationToken);

            using var protocol = new PinUvAuthProtocolV2();
            using var clientPin = new ClientPin(session, protocol);

            pinToken = await clientPin.GetPinUvAuthTokenUsingPinAsync(
                pin,
                PinUvAuthTokenPermissions.CredentialManagement,
                cancellationToken: cancellationToken);

            var credMgmt = new Yubico.YubiKit.Ctap2.CredentialManagement.CredentialManagement(
                session, protocol, pinToken);

            var descriptor = new PublicKeyCredentialDescriptor(credentialId);
            var user = new PublicKeyCredentialUserEntity(userId, userName, displayName);
            await credMgmt.UpdateUserInformationAsync(descriptor, user, cancellationToken);

            return CredMgmtResult.Succeeded();
        }
        catch (CtapException ex)
        {
            return CredMgmtResult.Failed(MapCtapError(ex));
        }
        catch (Exception ex)
        {
            return CredMgmtResult.Failed($"Failed to update user info: {ex.Message}");
        }
        finally
        {
            if (pinToken is not null)
            {
                CryptographicOperations.ZeroMemory(pinToken);
            }
        }
    }

    /// <summary>
    /// Returns the credMgmt boolean from a successful query, or false for any caught failure/cancellation.
    /// </summary>
    public static async Task<bool> IsSupported(
        IYubiKey yubiKey,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var session = await yubiKey.CreateCtap2SessionAsync(
                cancellationToken: cancellationToken);
            var info = await session.GetInfoAsync(cancellationToken);
            return info.Options.TryGetValue("credMgmt", out var isSupported) && isSupported;
        }
        catch
        {
            return false;
        }
    }

    private static string MapCtapError(CtapException ex) =>
        ex.Status switch
        {
            CtapStatus.NoCredentials => "No credentials found on this authenticator.",
            CtapStatus.PinInvalid => "The PIN is incorrect.",
            CtapStatus.PinBlocked => "The PIN is blocked. The authenticator must be reset.",
            CtapStatus.PinAuthInvalid => "PIN authentication failed.",
            CtapStatus.PinNotSet => "No PIN is set. Set a PIN first.",
            CtapStatus.NotAllowed => "Operation not allowed. Credential management may not be supported.",
            CtapStatus.KeyStoreFull => "The authenticator's credential storage is full.",
            _ => $"CTAP error: {ex.Message} (0x{(byte)ex.Status:X2})"
        };
}