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
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Piv.Examples.PivTool.PivExamples.Results;
using PublicKey = System.Security.Cryptography.X509Certificates.PublicKey;

namespace Yubico.YubiKit.Piv.Examples.PivTool.PivExamples;

/// <summary>
/// Demonstrates PIV certificate operations using the YubiKey.
/// </summary>
/// <remarks>
/// <para>
/// This class provides examples for managing certificates in PIV slots:
/// reading, importing, exporting, deleting, and generating self-signed certificates.
/// </para>
/// <para>
/// Most write operations require management key authentication.
/// Certificate generation requires PIN if the slot's PIN policy requires it.
/// Callers dispose returned Certificate objects; result records themselves provide no disposal.
/// Examples borrow managementKey/pin buffers from the caller, which keeps them alive through each
/// awaited call and clears them afterward. Existing certificates and keys are separate resources.
/// </para>
/// </remarks>
public static class Certificates
{
    /// <summary>
    /// Gets the certificate from a PIV slot.
    /// </summary>
    /// <param name="session">A PIV session.</param>
    /// <param name="slot">The slot to read from.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Result containing the certificate or error information.</returns>
    /// <example>
    /// <code>
    /// await using var session = await device.CreatePivSessionAsync(cancellationToken: ct);
    /// 
    /// var result = await Certificates.GetCertificateAsync(session, Slot.Authentication, ct);
    /// using var certificate = result.Certificate;
    /// if (result.IsSuccess &amp;&amp; certificate is not null)
    /// {
    ///     Console.WriteLine($"Subject: {certificate.Subject}");
    /// }
    /// </code>
    /// </example>
    public static async Task<CertificateResult> GetCertificateAsync(
        IPivSession session,
        Slot slot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);

        try
        {
            var cert = await session.GetCertificateAsync(slot, cancellationToken);
            return cert is not null
                ? CertificateResult.Succeeded(cert)
                : CertificateResult.Failed($"Slot {slot} is empty.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return CertificateResult.Failed($"Failed to read certificate: {ex.Message}");
        }
    }

    /// <summary>
    /// Imports a certificate from PEM or DER format.
    /// </summary>
    /// <param name="session">An authenticated PIV session (management key verified).</param>
    /// <param name="slot">The target slot.</param>
    /// <param name="certificateData">Certificate data in PEM or DER format.</param>
    /// <param name="useCompression">True forces GZip; false selects SDK Automatic compression (GZip above 1856 DER bytes).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Result indicating success or error.</returns>
    /// <example>
    /// <code>
    /// await using var session = await device.CreatePivSessionAsync(cancellationToken: ct);
    /// await session.AuthenticateAsync(managementKey, ct);
    /// 
    /// var certData = await File.ReadAllBytesAsync("certificate.pem", ct);
    /// var result = await Certificates.ImportCertificateAsync(
    ///     session, Slot.Authentication, certData, useCompression: false, cancellationToken: ct);
    /// using var certificate = result.Certificate;
    /// </code>
    /// </example>
    public static async Task<CertificateResult> ImportCertificateAsync(
        IPivSession session,
        Slot slot,
        ReadOnlyMemory<byte> certificateData,
        bool useCompression = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);

        try
        {
            var text = Encoding.UTF8.GetString(certificateData.Span);
            using var cert = text.Contains("-----BEGIN CERTIFICATE-----")
                ? X509Certificate2.CreateFromPem(text)
                : X509CertificateLoader.LoadCertificate(certificateData.Span);

            await session.StoreCertificateAsync(
                slot,
                cert,
                useCompression ? CertificateCompression.Always : CertificateCompression.Automatic,
                cancellationToken);
            return CertificateResult.Stored();
        }
        catch (CryptographicException)
        {
            return CertificateResult.Failed("Certificate format not recognized. Expected PEM or DER.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return CertificateResult.Failed($"Import failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Exports a certificate in PEM format.
    /// </summary>
    /// <param name="session">A PIV session.</param>
    /// <param name="slot">The slot to export from.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Result containing a caller-owned certificate to export/dispose, or error.</returns>
    /// <example>
    /// <code>
    /// await using var session = await device.CreatePivSessionAsync(cancellationToken: ct);
    /// 
    /// var result = await Certificates.ExportCertificatePemAsync(session, Slot.Authentication, ct);
    /// using var certificate = result.Certificate;
    /// if (result.IsSuccess &amp;&amp; certificate is not null)
    /// {
    ///     var pem = certificate.ExportCertificatePem();
    ///     await File.WriteAllTextAsync("certificate.pem", pem, ct);
    /// }
    /// </code>
    /// </example>
    public static async Task<CertificateResult> ExportCertificatePemAsync(
        IPivSession session,
        Slot slot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);

        try
        {
            var cert = await session.GetCertificateAsync(slot, cancellationToken);
            if (cert is null)
            {
                return CertificateResult.Failed($"Slot {slot} is empty.");
            }

            return CertificateResult.Succeeded(cert);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return CertificateResult.Failed($"Export failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Deletes a certificate from a slot.
    /// </summary>
    /// <param name="session">An authenticated PIV session (management key verified).</param>
    /// <param name="slot">The slot to delete from.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Result indicating success or error.</returns>
    /// <example>
    /// <code>
    /// await using var session = await device.CreatePivSessionAsync(cancellationToken: ct);
    /// await session.AuthenticateAsync(managementKey, ct);
    /// 
    /// var result = await Certificates.DeleteCertificateAsync(session, Slot.Authentication, ct);
    /// </code>
    /// </example>
    public static async Task<CertificateResult> DeleteCertificateAsync(
        IPivSession session,
        Slot slot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);

        try
        {
            await session.DeleteCertificateAsync(slot, cancellationToken);
            return CertificateResult.Deleted();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return CertificateResult.Failed($"Delete failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Generates a self-signed certificate for an existing key.
    /// </summary>
    /// <param name="session">An authenticated PIV session (management key + PIN if required).</param>
    /// <param name="slot">The slot containing the key.</param>
    /// <param name="subject">Certificate subject (e.g., "CN=Test User").</param>
    /// <param name="validityDays">Number of days the certificate is valid.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Result containing the generated certificate or error.</returns>
    /// <example>
    /// <code>
    /// await using var session = await device.CreatePivSessionAsync(cancellationToken: ct);
    /// await session.AuthenticateAsync(managementKey, ct);
    /// await session.VerifyPinAsync(pin, ct);
    /// 
    /// var result = await Certificates.GenerateSelfSignedAsync(
    ///     session, Slot.Authentication, "CN=Test User", 365, ct);
    /// using var certificate = result.Certificate;
    /// </code>
    /// </example>
    public static async Task<CertificateResult> GenerateSelfSignedAsync(
        IPivSession session,
        Slot slot,
        string subject,
        int validityDays,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);

        try
        {
            var metadata = await session.GetSlotMetadataAsync(slot, cancellationToken);
            if (metadata is null)
            {
                return CertificateResult.Failed($"Slot {slot} is empty. Generate or import a key first.");
            }

            var slotMetadata = metadata.Value;
            if (slotMetadata.PublicKey.IsEmpty)
            {
                return CertificateResult.Failed($"Slot {slot} has no public key. Generate a key first.");
            }

            var keyType = slotMetadata.KeyType ?? throw new NotSupportedException($"Unknown PIV algorithm 0x{slotMetadata.RawAlgorithmId:X2}.");
            using var publicKey = keyType.IsRsa()
                ? (AsymmetricAlgorithm)slotMetadata.GetRsaPublicKey()
                : slotMetadata.GetECDsaPublicKey();

            if (publicKey is null)
            {
                return CertificateResult.Failed("Failed to extract public key from slot metadata.");
            }

            var subjectName = new X500DistinguishedName(subject);
            var hashAlgorithm = slotMetadata.KeyType == KeyType.P384
                ? HashAlgorithmName.SHA384
                : HashAlgorithmName.SHA256;

            CertificateRequest request;
            X509SignatureGenerator signatureGenerator;

            if (publicKey is RSA rsa)
            {
                request = new CertificateRequest(subjectName, rsa, hashAlgorithm, RSASignaturePadding.Pkcs1);
                signatureGenerator = new YubiKeyRsaSignatureGenerator(session, slot, keyType, rsa, cancellationToken);
            }
            else if (publicKey is ECDsa ecdsa)
            {
                request = new CertificateRequest(subjectName, ecdsa, hashAlgorithm);
                signatureGenerator = new YubiKeyEcdsaSignatureGenerator(session, slot, keyType, ecdsa, cancellationToken);
            }
            else
            {
                return CertificateResult.Failed($"Unsupported key type: {publicKey.GetType().Name}");
            }

            // Add basic constraints extension (this is a self-signed cert, not a CA)
            request.CertificateExtensions.Add(
                new X509BasicConstraintsExtension(false, false, 0, true));

            // Add key usage
            request.CertificateExtensions.Add(
                new X509KeyUsageExtension(
                    X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment,
                    true));

            // Generate serial number
            var serialNumber = new byte[20];
            RandomNumberGenerator.Fill(serialNumber);
            serialNumber[0] &= 0x7F; // Ensure positive

            // Create certificate using YubiKey for signing
            var newCert = request.Create(
                subjectName, // Self-signed: issuer = subject
                signatureGenerator,
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow.AddDays(validityDays),
                serialNumber);

            try
            {
                await session.StoreCertificateAsync(slot, newCert, CertificateCompression.Automatic, cancellationToken);
                return CertificateResult.Succeeded(newCert);
            }
            catch
            {
                newCert.Dispose();
                throw;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return CertificateResult.Failed($"Generation failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Generates a Certificate Signing Request (CSR).
    /// </summary>
    /// <param name="session">A PIV session.</param>
    /// <param name="slot">The slot containing the key.</param>
    /// <param name="subject">Certificate subject (e.g., "CN=Test User").</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Result containing the CSR in PEM format or error.</returns>
    /// <example>
    /// <code>
    /// await using var session = await device.CreatePivSessionAsync(cancellationToken: ct);
    /// await session.VerifyPinAsync(pin, ct); // Borrowed caller-owned PIN; required by the slot policy.
    ///
    /// var result = await Certificates.GenerateCsrAsync(
    ///     session, Slot.Authentication, "CN=Test User", ct);
    /// 
    /// using var certificate = result.Certificate;
    /// if (result.IsSuccess &amp;&amp; result.CsrPem is { } csrPem)
    /// {
    ///     await File.WriteAllTextAsync("request.csr", csrPem, ct);
    /// }
    /// </code>
    /// </example>
    public static async Task<CertificateResult> GenerateCsrAsync(
        IPivSession session,
        Slot slot,
        string subject,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);

        try
        {
            var metadata = await session.GetSlotMetadataAsync(slot, cancellationToken);
            if (metadata is null)
            {
                return CertificateResult.Failed($"Slot {slot} is empty. Generate or import a key first.");
            }

            var slotMetadata = metadata.Value;
            if (slotMetadata.PublicKey.IsEmpty)
            {
                return CertificateResult.Failed($"Slot {slot} has no public key. Generate a key first.");
            }

            var keyType = slotMetadata.KeyType ?? throw new NotSupportedException($"Unknown PIV algorithm 0x{slotMetadata.RawAlgorithmId:X2}.");
            using var publicKey = keyType.IsRsa()
                ? (AsymmetricAlgorithm)slotMetadata.GetRsaPublicKey()
                : slotMetadata.GetECDsaPublicKey();

            if (publicKey is null)
            {
                return CertificateResult.Failed("Failed to extract public key from slot metadata.");
            }

            var subjectName = new X500DistinguishedName(subject);
            var hashAlgorithm = slotMetadata.KeyType == KeyType.P384
                ? HashAlgorithmName.SHA384
                : HashAlgorithmName.SHA256;

            // CSR must be signed by the private key on the YubiKey.
            // Use the custom X509SignatureGenerator that delegates signing to the device.
            CertificateRequest request;
            X509SignatureGenerator signatureGenerator;

            if (publicKey is RSA rsa)
            {
                request = new CertificateRequest(subjectName, rsa, hashAlgorithm, RSASignaturePadding.Pkcs1);
                signatureGenerator = new YubiKeyRsaSignatureGenerator(session, slot, keyType, rsa, cancellationToken);
            }
            else if (publicKey is ECDsa ecdsa)
            {
                request = new CertificateRequest(subjectName, ecdsa, hashAlgorithm);
                signatureGenerator = new YubiKeyEcdsaSignatureGenerator(session, slot, keyType, ecdsa, cancellationToken);
            }
            else
            {
                return CertificateResult.Failed($"Unsupported key type: {publicKey.GetType().Name}");
            }

            // CreateSigningRequest(X509SignatureGenerator) returns DER-encoded PKCS#10 bytes.
            var derBytes = request.CreateSigningRequest(signatureGenerator);
            var pem = "-----BEGIN CERTIFICATE REQUEST-----\n"
                + Convert.ToBase64String(derBytes, Base64FormattingOptions.InsertLineBreaks)
                + "\n-----END CERTIFICATE REQUEST-----";

            return CertificateResult.CsrGenerated(pem);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return CertificateResult.Failed($"CSR generation failed: {ex.Message}");
        }
    }
}

/// <summary>
/// X509 signature generator that delegates RSA signing to the YubiKey.
/// </summary>
internal sealed class YubiKeyRsaSignatureGenerator(
    IPivSession session,
    Slot slot,
    KeyType keyType,
    RSA publicKey,
    CancellationToken cancellationToken) : X509SignatureGenerator
{
    public override byte[] GetSignatureAlgorithmIdentifier(HashAlgorithmName hashAlgorithm)
    {
        // RSA with PKCS#1 v1.5 signature algorithm identifiers
        // OID 1.2.840.113549.1.1.11 = sha256WithRSAEncryption
        // OID 1.2.840.113549.1.1.12 = sha384WithRSAEncryption
        // OID 1.2.840.113549.1.1.13 = sha512WithRSAEncryption
        if (hashAlgorithm == HashAlgorithmName.SHA256)
        {
            // SEQUENCE { OID sha256WithRSAEncryption, NULL }
            return [0x30, 0x0D, 0x06, 0x09, 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 0x01, 0x01, 0x0B, 0x05, 0x00];
        }
        else if (hashAlgorithm == HashAlgorithmName.SHA384)
        {
            // SEQUENCE { OID sha384WithRSAEncryption, NULL }
            return [0x30, 0x0D, 0x06, 0x09, 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 0x01, 0x01, 0x0C, 0x05, 0x00];
        }
        else if (hashAlgorithm == HashAlgorithmName.SHA512)
        {
            // SEQUENCE { OID sha512WithRSAEncryption, NULL }
            return [0x30, 0x0D, 0x06, 0x09, 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 0x01, 0x01, 0x0D, 0x05, 0x00];
        }

        throw new ArgumentOutOfRangeException(nameof(hashAlgorithm), $"Unsupported hash algorithm: {hashAlgorithm}");
    }

    public override byte[] SignData(byte[] data, HashAlgorithmName hashAlgorithm)
    {
        // Hash the data first
        byte[] hash = hashAlgorithm.Name switch
        {
            "SHA256" => SHA256.HashData(data),
            "SHA384" => SHA384.HashData(data),
            "SHA512" => SHA512.HashData(data),
            _ => throw new ArgumentException($"Unsupported hash algorithm: {hashAlgorithm}")
        };

        // Pad to key size with PKCS#1 v1.5 padding
        int keySize = publicKey.KeySize / 8;
        byte[] padded = EncodeSignatureInput(hash, hashAlgorithm, keySize);

        // X509SignatureGenerator is synchronous: wait for the full operation, not a separately cancelable wait.
        var signature = session.SignOrDecryptAsync(slot, keyType, padded, cancellationToken).GetAwaiter().GetResult();

        return signature.ToArray();
    }

    protected override PublicKey BuildPublicKey() => new(publicKey);

    internal static byte[] EncodeSignatureInput(byte[] digest, HashAlgorithmName hashAlgorithm, int keySize) =>
        ApplyPkcs1Padding(BuildDigestInfo(digest, hashAlgorithm), keySize);

    private static byte[] BuildDigestInfo(byte[] hash, HashAlgorithmName hashAlgorithm)
    {
        // DigestInfo DER encoding
        byte[] algorithmOid = hashAlgorithm.Name switch
        {
            // OID 2.16.840.1.101.3.4.2.1 = SHA-256
            "SHA256" => [0x30, 0x31, 0x30, 0x0D, 0x06, 0x09, 0x60, 0x86, 0x48, 0x01, 0x65, 0x03, 0x04, 0x02, 0x01, 0x05, 0x00, 0x04, 0x20],
            // OID 2.16.840.1.101.3.4.2.2 = SHA-384
            "SHA384" => [0x30, 0x41, 0x30, 0x0D, 0x06, 0x09, 0x60, 0x86, 0x48, 0x01, 0x65, 0x03, 0x04, 0x02, 0x02, 0x05, 0x00, 0x04, 0x30],
            // OID 2.16.840.1.101.3.4.2.3 = SHA-512  
            "SHA512" => [0x30, 0x51, 0x30, 0x0D, 0x06, 0x09, 0x60, 0x86, 0x48, 0x01, 0x65, 0x03, 0x04, 0x02, 0x03, 0x05, 0x00, 0x04, 0x40],
            _ => throw new ArgumentException($"Unsupported hash algorithm: {hashAlgorithm}")
        };

        byte[] result = new byte[algorithmOid.Length + hash.Length];
        algorithmOid.CopyTo(result, 0);
        hash.CopyTo(result, algorithmOid.Length);
        return result;
    }

    private static byte[] ApplyPkcs1Padding(byte[] digestInfo, int keySize)
    {
        // PKCS#1 v1.5 padding: 0x00 0x01 [0xFF padding] 0x00 [digestInfo]
        if (digestInfo.Length > keySize - 11)
        {
            throw new ArgumentException("Data too long for key size");
        }

        byte[] padded = new byte[keySize];
        padded[0] = 0x00;
        padded[1] = 0x01;

        int paddingLength = keySize - digestInfo.Length - 3;
        for (int i = 0; i < paddingLength; i++)
        {
            padded[2 + i] = 0xFF;
        }

        padded[2 + paddingLength] = 0x00;
        digestInfo.CopyTo(padded, 3 + paddingLength);

        return padded;
    }
}

/// <summary>
/// X509 signature generator that delegates ECDSA signing to the YubiKey.
/// </summary>
internal sealed class YubiKeyEcdsaSignatureGenerator(
    IPivSession session,
    Slot slot,
    KeyType keyType,
    ECDsa publicKey,
    CancellationToken cancellationToken) : X509SignatureGenerator
{
    public override byte[] GetSignatureAlgorithmIdentifier(HashAlgorithmName hashAlgorithm)
    {
        // ECDSA signature algorithm identifiers
        // OID 1.2.840.10045.4.3.2 = ecdsa-with-SHA256
        // OID 1.2.840.10045.4.3.3 = ecdsa-with-SHA384
        if (hashAlgorithm == HashAlgorithmName.SHA256)
        {
            // SEQUENCE { OID ecdsa-with-SHA256 }
            return [0x30, 0x0A, 0x06, 0x08, 0x2A, 0x86, 0x48, 0xCE, 0x3D, 0x04, 0x03, 0x02];
        }
        else if (hashAlgorithm == HashAlgorithmName.SHA384)
        {
            // SEQUENCE { OID ecdsa-with-SHA384 }
            return [0x30, 0x0A, 0x06, 0x08, 0x2A, 0x86, 0x48, 0xCE, 0x3D, 0x04, 0x03, 0x03];
        }

        throw new ArgumentOutOfRangeException(nameof(hashAlgorithm), $"Unsupported hash algorithm: {hashAlgorithm}");
    }

    public override byte[] SignData(byte[] data, HashAlgorithmName hashAlgorithm)
    {
        // Hash the data first - ECDSA signs the hash directly
        byte[] hash = hashAlgorithm.Name switch
        {
            "SHA256" => SHA256.HashData(data),
            "SHA384" => SHA384.HashData(data),
            _ => throw new ArgumentException($"Unsupported hash algorithm: {hashAlgorithm}")
        };

        // Sign using YubiKey (blocking call - this is sync API required by X509SignatureGenerator)
        // YubiKey returns ECDSA signatures in DER format (RFC 3279 SEQUENCE { INTEGER r, INTEGER s }).
        // X.509 CSR signature fields also expect DER, so no conversion is needed.
        var signatureMemory = session.SignOrDecryptAsync(slot, keyType, hash, cancellationToken).GetAwaiter().GetResult();
        return signatureMemory.ToArray();
    }

    protected override PublicKey BuildPublicKey() => new(publicKey);
}
