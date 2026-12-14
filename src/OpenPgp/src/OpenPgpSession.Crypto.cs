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

using Microsoft.Extensions.Logging;
using System.Formats.Asn1;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Utilities;

namespace Yubico.YubiKit.OpenPgp;

public sealed partial class OpenPgpSession
{
    /// <inheritdoc />
    public async Task<ReadOnlyMemory<byte>> SignAsync(
        ReadOnlyMemory<byte> message,
        HashAlgorithmName hashAlgorithm,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        _logger.LogDebug("Signing with {Hash}", hashAlgorithm.Name);

        var sigAttrs = _appData.Discretionary.AlgorithmAttributesSig;
        var payload = FormatSignPayload(sigAttrs, message.Span, hashAlgorithm);
        try
        {
            // PSO: COMPUTE DIGITAL SIGNATURE — INS=0x2A, P1=0x9E, P2=0x9A
            var command = new ApduCommand(0x00, (int)Ins.Pso, 0x9E, 0x9A, payload);
            return await TransmitSignatureCommandAsync(
                    command, sigAttrs, KeyRef.Sig, UserPresenceOperations.OpenPgp.Sign, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(payload);
        }
    }

    /// <inheritdoc />
    public async Task<ReadOnlyMemory<byte>> SignDigestAsync(
        ReadOnlyMemory<byte> digest,
        HashAlgorithmName hashAlgorithm,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        _logger.LogDebug("Signing a precomputed {Hash} digest", hashAlgorithm.Name);

        var sigAttrs = _appData.Discretionary.AlgorithmAttributesSig;
        var payload = FormatDigestSignPayload(sigAttrs, digest.Span, hashAlgorithm);
        try
        {
            // PSO: COMPUTE DIGITAL SIGNATURE — INS=0x2A, P1=0x9E, P2=0x9A
            var command = new ApduCommand(0x00, (int)Ins.Pso, 0x9E, 0x9A, payload);
            return await TransmitSignatureCommandAsync(
                    command, sigAttrs, KeyRef.Sig, UserPresenceOperations.OpenPgp.Sign, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(payload);
        }
    }

    /// <inheritdoc />
    public async Task<Memory<byte>> DecryptAsync(
        ReadOnlyMemory<byte> ciphertext,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        _logger.LogDebug("Decrypting ({Length} bytes)", ciphertext.Length);

        var decAttrs = _appData.Discretionary.AlgorithmAttributesDec;
        var payload = FormatDecryptPayload(decAttrs, ciphertext.Span);
        try
        {
            UserPresenceNotification userPresenceNotification = CreateUserPresenceNotification(
                await GetUserPresenceContextAsync(KeyRef.Dec, UserPresenceOperations.OpenPgp.Decrypt, cancellationToken).ConfigureAwait(false));

            // PSO: DECIPHER — INS=0x2A, P1=0x80, P2=0x86
            var command = new ApduCommand(0x00, (int)Ins.Pso, 0x80, 0x86, payload);
            return await RunWithUserPresenceNotificationAsync(
                    userPresenceNotification,
                    async token =>
                    {
                        var response = await TransmitNoThrowAsync(command, token).ConfigureAwait(false);
                        return await ResolveAndCopyDecipherResponseAsync(response, command,
                            () => userPresenceNotification.ResolveAsync(UserPresenceOutcome.Completed)).ConfigureAwait(false);
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(payload);
        }
    }

    internal static async Task<Memory<byte>> ResolveAndCopyDecipherResponseAsync(
        ApduResponse response, ApduCommand command, Func<ValueTask> resolveCompleted)
    {
        try
        {
            if (!response.IsOK())
                throw ApduException.FromResponse(response, command, "DECIPHER failed");

            await resolveCompleted().ConfigureAwait(false);
            return response.Data.ToArray();
        }
        finally
        {
            response.Clear();
        }
    }

    /// <inheritdoc />
    public async Task<ReadOnlyMemory<byte>> AuthenticateAsync(
        ReadOnlyMemory<byte> data,
        HashAlgorithmName hashAlgorithm,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        _logger.LogDebug("Authenticating with {Hash}", hashAlgorithm.Name);

        var autAttrs = _appData.Discretionary.AlgorithmAttributesAut;
        var payload = FormatSignPayload(autAttrs, data.Span, hashAlgorithm);
        try
        {
            // INTERNAL AUTHENTICATE — INS=0x88, P1=0x00, P2=0x00
            var command = new ApduCommand(0x00, (int)Ins.InternalAuthenticate, 0x00, 0x00, payload);
            return await TransmitSignatureCommandAsync(
                    command, autAttrs, KeyRef.Aut, UserPresenceOperations.OpenPgp.Authenticate, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(payload);
        }
    }

    /// <inheritdoc />
    public async Task<ReadOnlyMemory<byte>> AuthenticateDigestAsync(
        ReadOnlyMemory<byte> digest,
        HashAlgorithmName hashAlgorithm,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        _logger.LogDebug("Authenticating a precomputed {Hash} digest", hashAlgorithm.Name);

        var autAttrs = _appData.Discretionary.AlgorithmAttributesAut;
        var payload = FormatDigestSignPayload(autAttrs, digest.Span, hashAlgorithm);
        try
        {
            // INTERNAL AUTHENTICATE — INS=0x88, P1=0x00, P2=0x00
            var command = new ApduCommand(0x00, (int)Ins.InternalAuthenticate, 0x00, 0x00, payload);
            return await TransmitSignatureCommandAsync(
                    command, autAttrs, KeyRef.Aut, UserPresenceOperations.OpenPgp.Authenticate, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(payload);
        }
    }

    // ── Private Helpers ───────────────────────────────────────────────

    /// <summary>
    ///     Sends a Sign or Authenticate command with user-presence notification and formats the signature.
    ///     The caller owns and clears the command payload.
    /// </summary>
    private async Task<ReadOnlyMemory<byte>> TransmitSignatureCommandAsync(
        ApduCommand command,
        AlgorithmAttributes attrs,
        KeyRef keyRef,
        string operation,
        CancellationToken cancellationToken)
    {
        UserPresenceNotification userPresenceNotification = CreateUserPresenceNotification(
            await GetUserPresenceContextAsync(keyRef, operation, cancellationToken).ConfigureAwait(false));

        return await RunWithUserPresenceNotificationAsync(
                userPresenceNotification,
                async token =>
                {
                    var response = await TransmitWithResponseAsync(command, token).ConfigureAwait(false);
                    return await FormatResolveAndTransferSignatureAsync(
                            attrs,
                            MemoryMarshal.AsMemory(response.RawData),
                            () => userPresenceNotification.ResolveAsync(UserPresenceOutcome.Completed))
                        .ConfigureAwait(false);
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Formats the payload for Sign and Authenticate operations based on the key algorithm.
    /// </summary>
    private static byte[] FormatSignPayload(
        AlgorithmAttributes attrs,
        ReadOnlySpan<byte> message,
        HashAlgorithmName hashAlgorithm)
    {
        return attrs switch
        {
            EcAttributes { AlgorithmId: EcAttributes.EddsaAlgorithmId } => message.ToArray(),
            RsaAttributes or EcAttributes => FormatHashedSignPayload(attrs, message, hashAlgorithm),
            _ => throw new NotSupportedException($"Unsupported algorithm: {attrs.AlgorithmId}"),
        };
    }

    /// <summary>
    ///     RSA/ECDSA message signing: hashes the message once, then uses the digest encoder.
    /// </summary>
    private static byte[] FormatHashedSignPayload(
        AlgorithmAttributes attrs,
        ReadOnlySpan<byte> message,
        HashAlgorithmName hashAlgorithm)
    {
        var hashSize = GetHashSize(hashAlgorithm);
        Span<byte> hash = stackalloc byte[hashSize];
        try
        {
            HashMessage(hashAlgorithm, message, hash);
            return EncodeDigestPayload(attrs, hash, hashAlgorithm);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(hash);
        }
    }

    /// <summary>
    ///     Validates a caller-supplied digest and formats it for RSA or ECDSA (algorithm ID 0x13) keys.
    ///     Raises before any user-presence request or APDU; the caller's digest is copied, never modified.
    /// </summary>
    private static byte[] FormatDigestSignPayload(
        AlgorithmAttributes attrs,
        ReadOnlySpan<byte> digest,
        HashAlgorithmName hashAlgorithm)
    {
        if (attrs is not RsaAttributes and not EcAttributes { AlgorithmId: EcAttributes.EcdsaAlgorithmId })
        {
            throw new NotSupportedException(
                $"Digest signing requires an RSA or ECDSA key; algorithm {attrs.AlgorithmId} is not supported.");
        }

        var hashSize = GetHashSize(hashAlgorithm);
        if (digest.Length != hashSize)
        {
            throw new ArgumentException(
                $"The {hashAlgorithm.Name} digest must be {hashSize} bytes; got {digest.Length}.",
                nameof(digest));
        }

        return EncodeDigestPayload(attrs, digest, hashAlgorithm);
    }

    /// <summary>
    ///     RSA: DigestInfo header (PKCS#1 v1.5) + digest; the card applies padding.
    ///     ECDSA: the complete digest, without truncation or padding.
    /// </summary>
    private static byte[] EncodeDigestPayload(
        AlgorithmAttributes attrs,
        ReadOnlySpan<byte> digest,
        HashAlgorithmName hashAlgorithm) =>
        attrs is RsaAttributes ? DigestInfo.Build(hashAlgorithm, digest) : digest.ToArray();

    /// <summary>
    ///     Formats an owned Sign or Authenticate response, resolves completion, and transfers the signature.
    ///     ECDSA signatures are DER-encoded from raw (r || s); RSA/EdDSA transfer successful raw storage.
    ///     Abandoned buffers are cleared after formatting or completion-resolution failure.
    /// </summary>
    internal static async Task<ReadOnlyMemory<byte>> FormatResolveAndTransferSignatureAsync(
        AlgorithmAttributes attrs,
        Memory<byte> ownedRawResponse,
        Func<ValueTask> resolveCompleted)
    {
        ArgumentNullException.ThrowIfNull(attrs);
        ArgumentNullException.ThrowIfNull(resolveCompleted);

        byte[]? formattedSignature = null;
        bool wasRawResponseTransferred = false;
        try
        {
            ReadOnlyMemory<byte> rawSignature = ownedRawResponse[..^2];
            ReadOnlyMemory<byte> signature;
            if (attrs is not EcAttributes || attrs.AlgorithmId == EcAttributes.EddsaAlgorithmId)
            {
                // RSA and EdDSA: raw signature bytes
                signature = rawSignature;
            }
            else
            {
                // ECDSA: card returns r || s concatenated, encode as DER
                formattedSignature = EncodeDerSignature(rawSignature.Span);
                signature = formattedSignature;
            }

            await resolveCompleted().ConfigureAwait(false);

            if (formattedSignature is null)
            {
                wasRawResponseTransferred = true;
            }
            else
            {
                formattedSignature = null;
            }

            return signature;
        }
        finally
        {
            if (formattedSignature is not null)
            {
                CryptographicOperations.ZeroMemory(formattedSignature);
            }

            if (!wasRawResponseTransferred)
            {
                CryptographicOperations.ZeroMemory(ownedRawResponse.Span);
            }
        }
    }

    /// <summary>
    ///     Formats the payload for Decrypt operations based on the key algorithm.
    /// </summary>
    private static byte[] FormatDecryptPayload(
        AlgorithmAttributes attrs,
        ReadOnlySpan<byte> ciphertext)
    {
        // Card §7.2.11: wrap the peer public point in A6 { 7F49 { 86 point } }.
        return attrs switch
        {
            RsaAttributes => FormatRsaDecryptPayload(ciphertext),
            EcAttributes => FormatEcDecryptPayload(ciphertext),
            _ => throw new NotSupportedException($"Unsupported algorithm: {attrs.AlgorithmId}"),
        };
    }

    /// <summary>
    ///     RSA decrypt: prepend 0x00 padding indicator byte.
    /// </summary>
    private static byte[] FormatRsaDecryptPayload(ReadOnlySpan<byte> ciphertext)
    {
        var result = new byte[1 + ciphertext.Length];
        result[0] = 0x00;
        ciphertext.CopyTo(result.AsSpan(1));
        return result;
    }

    /// <summary>
    ///     EC decrypt (ECDH): wrap in TLV(0xA6, TLV(0x7F49, TLV(0x86, publicKey))).
    /// </summary>
    private static byte[] FormatEcDecryptPayload(ReadOnlySpan<byte> ephemeralPublicKey)
    {
        using var writer = new TlvWriter();
        using (writer.PushNested(0xA6))
        using (writer.PushNested(0x7F49))
        {
            writer.Write(0x86, ephemeralPublicKey);
        }

        return writer.Encode();
    }

    /// <summary>
    ///     DER-encodes an ECDSA signature from raw (r || s) concatenation to ASN.1 SEQUENCE.
    /// </summary>
    /// <exception cref="BadResponseException">The raw signature is shorter than two bytes.</exception>
    private static byte[] EncodeDerSignature(ReadOnlySpan<byte> rawSignature)
    {
        if (rawSignature.Length < 2)
            throw new BadResponseException("The ECDSA signature from the card is too short.");

        var half = rawSignature.Length / 2;
        var writer = new AsnWriter(AsnEncodingRules.DER);
        try
        {
            using (writer.PushSequence())
            {
                writer.WriteIntegerUnsigned(TrimLeadingZeros(rawSignature[..half]));
                writer.WriteIntegerUnsigned(TrimLeadingZeros(rawSignature[half..]));
            }

            return writer.Encode();
        }
        finally
        {
            writer.Reset();
        }
    }

    // WriteIntegerUnsigned rejects redundant leading zero bytes; keep at least one byte.
    private static ReadOnlySpan<byte> TrimLeadingZeros(ReadOnlySpan<byte> value)
    {
        var start = 0;
        while (start < value.Length - 1 && value[start] == 0)
        {
            start++;
        }

        return value[start..];
    }

    private static int GetHashSize(HashAlgorithmName hashAlgorithm) =>
        hashAlgorithm.Name switch
        {
            "SHA1" => 20,
            "SHA256" => 32,
            "SHA384" => 48,
            "SHA512" => 64,
            _ => throw new NotSupportedException($"Unsupported hash algorithm: {hashAlgorithm.Name}"),
        };

    private static void HashMessage(HashAlgorithmName hashAlgorithm, ReadOnlySpan<byte> message, Span<byte> destination)
    {
        var wasHashed = hashAlgorithm.Name switch
        {
            "SHA1" => SHA1.TryHashData(message, destination, out _),
            "SHA256" => SHA256.TryHashData(message, destination, out _),
            "SHA384" => SHA384.TryHashData(message, destination, out _),
            "SHA512" => SHA512.TryHashData(message, destination, out _),
            _ => throw new NotSupportedException($"Unsupported hash algorithm: {hashAlgorithm.Name}"),
        };

        if (!wasHashed)
        {
            throw new CryptographicException("Hash computation failed.");
        }
    }
}