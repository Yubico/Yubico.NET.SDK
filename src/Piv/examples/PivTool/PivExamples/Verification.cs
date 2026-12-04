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

using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Yubico.YubiKit.Piv.Examples.PivTool.PivExamples.Results;

namespace Yubico.YubiKit.Piv.Examples.PivTool.PivExamples;

/// <summary>
/// Demonstrates signature verification using certificates from PIV slots.
/// </summary>
/// <remarks>
/// <para>
/// Signature verification uses the public key from a certificate stored in a PIV slot.
/// This operation does not require PIN or touch as it only uses the public key.
/// </para>
/// </remarks>
public static class Verification
{
    /// <summary>
    /// Verifies a signature using the certificate in a PIV slot.
    /// </summary>
    /// <param name="session">A PIV session (does not need PIN verification).</param>
    /// <param name="slot">The slot containing the certificate with public key.</param>
    /// <param name="originalData">The original data that was signed.</param>
    /// <param name="signature">The signature to verify.</param>
    /// <param name="hashAlgorithm">Hash algorithm used during signing.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Result indicating whether signature is valid.</returns>
    /// <example>
    /// <code>
    /// await using var session = await device.CreatePivSessionAsync(cancellationToken: ct);
    /// 
    /// var result = await Verification.VerifySignatureAsync(
    ///     session,
    ///     Slot.Signature,
    ///     originalData,
    ///     signatureBytes,
    ///     HashAlgorithmName.SHA256,
    ///     ct);
    /// 
    /// if (result.IsSuccess &amp;&amp; result.IsValid)
    /// {
    ///     Console.WriteLine("Signature is valid!");
    /// }
    /// </code>
    /// </example>
    public static async Task<VerificationResult> VerifySignatureAsync(
        IPivSession session,
        Slot slot,
        ReadOnlyMemory<byte> originalData,
        ReadOnlyMemory<byte> signature,
        HashAlgorithmName hashAlgorithm,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);

        try
        {
            using var cert = await session.GetCertificateAsync(slot, cancellationToken);
            if (cert is null)
            {
                return VerificationResult.Failed($"Slot {slot} has no certificate.");
            }

            var stopwatch = Stopwatch.StartNew();
            bool isValid;

            using var rsaKey = cert.GetRSAPublicKey();
            if (rsaKey is not null)
            {
                isValid = rsaKey.VerifyData(
                    originalData.Span,
                    signature.Span,
                    hashAlgorithm,
                    RSASignaturePadding.Pkcs1);
            }
            else
            {
                using var ecdsaKey = cert.GetECDsaPublicKey();
                if (ecdsaKey is not null)
                {
                    // YubiKey returns ECDSA signatures in DER format (RFC 3279 SEQUENCE).
                    // .NET's default VerifyData expects IEEE P1363 (raw r||s), so specify DER explicitly.
                    isValid = ecdsaKey.VerifyData(
                        originalData.Span,
                        signature.Span,
                        hashAlgorithm,
                        DSASignatureFormat.Rfc3279DerSequence);
                }
                else
                {
                    return VerificationResult.Failed(
                        "Certificate does not contain a supported public key type (RSA or ECDSA).");
                }
            }

            stopwatch.Stop();
            return isValid
                ? VerificationResult.Valid(stopwatch.ElapsedMilliseconds)
                : VerificationResult.Invalid(stopwatch.ElapsedMilliseconds);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return VerificationResult.Failed($"Verification failed: {ex.Message}");
        }
    }
}
