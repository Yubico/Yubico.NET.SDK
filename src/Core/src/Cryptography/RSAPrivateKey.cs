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

using System.Security.Cryptography;

namespace Yubico.YubiKit.Core.Cryptography;

/// <summary>
/// Represents the parameters for an RSA private key.
/// </summary>
/// <remarks>
/// This class encapsulates the parameters specific to RSA private keys 
/// and provides factory methods for creating instances from RSA parameters
/// or DER-encoded data. Construction selects catalog metadata from the modulus byte width, ignoring
/// leading zero bytes, before checking selected RSA algebraic relations. CRT component storage widths
/// do not determine the key size; these checks are not a complete RSA key-validation procedure.
/// </remarks>
public sealed class RSAPrivateKey : AsymmetricPrivateKey
{
    private readonly RSAParameters _parameters;

    /// <summary>
    /// Gets the RSA cryptographic parameters required for the private key operations.
    /// </summary>
    /// <value>
    /// A structure containing the RSA parameters. The array fields are owned by this object, must
    /// not be modified or cleared by the caller, and are cleared when the object is disposed.
    /// </value>
    /// <remarks>
    /// This property provides access to the fundamental mathematical components needed for RSA private key operations.
    /// The parameters are used in cryptographic operations such as decryption and digital signature creation.
    /// </remarks>
    /// <exception cref="ObjectDisposedException">This object has been disposed.</exception>
    public RSAParameters Parameters
    {
        get
        {
            ThrowIfDisposed();
            return _parameters;
        }
    }

    /// <summary>
    /// Gets the metadata associated with this RSA private key.
    /// </summary>
    /// <value>
    /// A <see cref="KeyInfo"/> object that describes the key's representation.
    /// </value>
    public override KeyInfo KeyInfo { get; }

    /// <inheritdoc />
    public override KeyType KeyType => KeyInfo.KeyType;

    /// <exception cref="ArgumentException">A component is missing.</exception>
    /// <exception cref="CryptographicException">
    ///     Thrown when the RFC 8017 relations between <c>n, e, d, p, q, dP, dQ, qInv</c> do not hold.
    /// </exception>
    private RSAPrivateKey(
        RSAParameters parameters,
        Action<RSAParameters>? parametersCopied = null)
    {
        if (parameters.Modulus is null || parameters.Exponent is null || parameters.D is null ||
            parameters.P is null || parameters.Q is null || parameters.DP is null ||
            parameters.DQ is null || parameters.InverseQ is null)
        {
            throw new ArgumentException(
                "RSA private key parameters must contain the modulus, public exponent and every private component.",
                nameof(parameters));
        }

        var keyLengthBits = AsnUtilities.TrimLeadingZeroes(parameters.Modulus.AsSpan()).Length * 8;

        KeyInfo = CryptographicDefinitions.Keys.GetByRsaLength(keyLengthBits); // cheap gate first: unsupported sizes never reach arithmetic
        PrivateKeyConsistency.ThrowIfInconsistent(parameters);
        _parameters = parameters.NormalizeParameters(parametersCopied);
    }

    /// <summary>
    /// Exports the RSA private key in PKCS#8 DER encoded format.
    /// </summary>
    /// <returns>A byte array containing the DER encoded private key.</returns>
    public override byte[] ExportPkcs8PrivateKey()
    {
        ThrowIfDisposed();
        return AsnPrivateKeyEncoder.EncodeToPkcs8(_parameters);
    }

    private protected override void ClearKeyMaterial()
    {
        CryptographicOperations.ZeroMemory(_parameters.Modulus);
        CryptographicOperations.ZeroMemory(_parameters.Exponent);
        CryptographicOperations.ZeroMemory(_parameters.P);
        CryptographicOperations.ZeroMemory(_parameters.Q);
        CryptographicOperations.ZeroMemory(_parameters.D);
        CryptographicOperations.ZeroMemory(_parameters.DP);
        CryptographicOperations.ZeroMemory(_parameters.DQ);
        CryptographicOperations.ZeroMemory(_parameters.InverseQ);
    }

    /// <summary>
    /// Creates a new instance of <see cref="RSAPrivateKey"/> from a DER-encoded
    /// PKCS#8 private key.
    /// </summary>
    /// <param name="encodedKey">
    /// The borrowed DER-encoded PKCS#8 private key. This method copies the decoded key material and
    /// does not modify or clear the input.
    /// </param>
    /// <returns>
    /// A new disposable key that owns and clears its copied private-key material.
    /// </returns>
    /// <exception cref="CryptographicException">
    /// The private key is invalid, or <paramref name="encodedKey"/> holds a key of another algorithm.
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// When the RSA key length is not supported.
    /// </exception>
    /// <exception cref="System.Formats.Asn1.AsnContentException">The ASN.1 structure or algorithm parameters are malformed.</exception>
    /// <remarks>
    /// Accepts the typed decoder's attribute-free, version-0 PKCS#8 subset and version-0 RSA components.
    /// AlgorithmIdentifier consumption and selected algebraic relations are distinct from complete
    /// outer/nested input exhaustion and full mathematical key validation.
    /// </remarks>
    public static new RSAPrivateKey CreateFromPkcs8(ReadOnlyMemory<byte> encodedKey)
        => CreateFromPkcs8(encodedKey, parametersDecoded: null);

    // Test-only observers may retain aliases to inspect clearing after the owner exits; never mutate live arrays.
    internal static RSAPrivateKey CreateFromPkcs8(
        ReadOnlyMemory<byte> encodedKey,
        Action<RSAParameters>? parametersDecoded)
    {
        var parameters = AsnPrivateKeyDecoder.CreateRSAParameters(encodedKey);
        try
        {
            parametersDecoded?.Invoke(parameters);
            return new RSAPrivateKey(parameters);
        }
        finally
        {
            // On success the constructor copied these values; on failure this factory is
            // unwinding. Either way, the decoder's temporary private arrays are factory-owned.
            // CreateFromParameters is deliberately different because its input remains caller-owned.
            CryptographicOperations.ZeroMemory(parameters.D);
            CryptographicOperations.ZeroMemory(parameters.P);
            CryptographicOperations.ZeroMemory(parameters.Q);
            CryptographicOperations.ZeroMemory(parameters.DP);
            CryptographicOperations.ZeroMemory(parameters.DQ);
            CryptographicOperations.ZeroMemory(parameters.InverseQ);
        }
    }

    /// <summary>
    /// Creates a new instance of <see cref="RSAPrivateKey"/> from the given
    /// <paramref name="parameters"/>.
    /// </summary>
    /// <param name="parameters">
    /// The borrowed RSA parameters to copy. The caller retains ownership of every input array and
    /// remains responsible for clearing sensitive arrays.
    /// </param>
    /// <returns>
    /// A new disposable key that owns and clears its copied private-key material.
    /// </returns>
    /// <exception cref="ArgumentException">
    /// The modulus, public exponent or a private component is missing.
    /// </exception>
    /// <exception cref="CryptographicException">
    /// The RFC 8017 relations between the components do not hold.
    /// </exception>
    /// <exception cref="NotSupportedException">The RSA key length is not supported.</exception>
    public static RSAPrivateKey CreateFromParameters(RSAParameters parameters) => new(parameters);

    // Test-only observers may retain aliases to inspect clearing after the owner exits; never mutate live arrays.
    internal static RSAPrivateKey CreateFromParameters(
        RSAParameters parameters,
        Action<RSAParameters>? parametersCopied) =>
        new(parameters, parametersCopied);

    /// <summary>
    /// Creates a new instance of <see cref="RSAPrivateKey"/> from an <see cref="RSA"/> instance.
    /// </summary>
    /// <param name="rsa">
    /// The borrowed <see cref="RSA"/> instance containing the private key. This method does not dispose it;
    /// the caller still owns it and disposes it.
    /// </param>
    /// <returns>
    /// A new disposable key that owns and clears its copied private-key material.
    /// </returns>
    /// <remarks>
    /// This method exports the private key parameters from <paramref name="rsa"/>, copies them into the new
    /// key, and clears the exported private components, including when construction fails.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="rsa"/> is null.</exception>
    /// <exception cref="CryptographicException">
    /// The key cannot be exported with its private components, or the RFC 8017 relations between the
    /// components do not hold.
    /// </exception>
    /// <exception cref="NotSupportedException">The RSA key length is not supported.</exception>
    public static RSAPrivateKey CreateFromRSA(RSA rsa)
        => CreateFromRSA(rsa, parametersExported: null);

    // Test-only observers may retain aliases to inspect clearing after the owner exits; never mutate live arrays.
    internal static RSAPrivateKey CreateFromRSA(
        RSA rsa,
        Action<RSAParameters>? parametersExported)
    {
        ArgumentNullException.ThrowIfNull(rsa);
        var parameters = rsa.ExportParameters(includePrivateParameters: true);
        try
        {
            parametersExported?.Invoke(parameters);
            return new RSAPrivateKey(parameters);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(parameters.D);
            CryptographicOperations.ZeroMemory(parameters.P);
            CryptographicOperations.ZeroMemory(parameters.Q);
            CryptographicOperations.ZeroMemory(parameters.DP);
            CryptographicOperations.ZeroMemory(parameters.DQ);
            CryptographicOperations.ZeroMemory(parameters.InverseQ);
        }
    }
}