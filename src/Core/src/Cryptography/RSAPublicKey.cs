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
/// Represents an RSA public key.
/// </summary>
/// <remarks>
/// This sealed class encapsulates RSA public key parameters (Modulus and Exponent)
/// and provides factory methods for creating instances from RSA parameters or DER-encoded data.
/// </remarks>
public sealed class RSAPublicKey : AsymmetricPublicKey
{
    /// <summary>
    /// Gets the RSA modulus and public exponent.
    /// </summary>
    /// <value>
    /// A parameter structure containing Modulus and Exponent, with no private components.
    /// </value>
    /// <remarks>
    /// The structure contains references to key-owned mutable arrays. Treat them as borrowed and leave
    /// them unchanged; copying the structure does not copy the arrays. Construction copies the supplied
    /// arrays and selects a modeled modulus storage width, rather than performing full mathematical validation.
    /// </remarks>
    public RSAParameters Parameters { get; }

    /// <summary>
    /// Gets the metadata associated with this RSA public key.
    /// </summary>
    /// <value>
    /// A <see cref="KeyInfo"/> object that describes the key's representation.
    /// </value>
    public override KeyInfo KeyInfo { get; }

    /// <inheritdoc />
    public override KeyType KeyType => KeyInfo.KeyType;

    private RSAPublicKey(RSAParameters parameters, byte[] modulus)
    {
        KeyInfo = CryptographicDefinitions.Keys.GetByRsaLength(modulus.Length * 8);
        Parameters = parameters.DeepCopy();
    }

    /// <inheritdoc />
    public override byte[] ExportSubjectPublicKeyInfo() => AsnPublicKeyEncoder.EncodeToSubjectPublicKeyInfo(Parameters);

    /// <summary>
    /// Creates a new instance of <see cref="RSAPublicKey"/> from the given
    /// <paramref name="parameters"/>.
    /// </summary>
    /// <param name="parameters">
    /// The RSA parameters containing the public key data.
    /// </param>
    /// <returns>
    /// A new instance of <see cref="RSAPublicKey"/>.
    /// </returns>
    /// <exception cref="ArgumentException">
    /// The parameters are missing the modulus or public exponent, or contain private key data.
    /// </exception>
    /// <exception cref="NotSupportedException">The RSA modulus length is not supported.</exception>
    public static RSAPublicKey CreateFromParameters(RSAParameters parameters)
    {
        if (parameters.Modulus is not { } modulus || parameters.Exponent is null)
        {
            throw new ArgumentException("RSA public key parameters must contain the modulus and public exponent.",
                nameof(parameters));
        }

        if (parameters.D is not null ||
            parameters.P is not null ||
            parameters.Q is not null ||
            parameters.DP is not null ||
            parameters.DQ is not null ||
            parameters.InverseQ is not null
           )
        {
            throw new ArgumentException("RSA public key parameters must not contain private key data.", nameof(parameters));
        }

        return new RSAPublicKey(parameters, modulus);
    }

    /// <summary>
    /// Creates a new instance of <see cref="RSAPublicKey"/> from ASN.1 DER-encoded SubjectPublicKeyInfo.
    /// </summary>
    /// <param name="subjectPublicKeyInfo">The DER-encoded SubjectPublicKeyInfo.</param>
    /// <returns>A new instance of <see cref="RSAPublicKey"/>.</returns>
    /// <exception cref="CryptographicException">
    /// The public key is invalid, or <paramref name="subjectPublicKeyInfo"/> holds a key of another algorithm.
    /// </exception>
    /// <exception cref="NotSupportedException">The RSA modulus length is not supported.</exception>
    /// <exception cref="System.Formats.Asn1.AsnContentException">The ASN.1 structure or algorithm parameters are malformed.</exception>
    /// <remarks>
    /// Extra data in or after the encoding is rejected as malformed. The SDK copies the modulus and exponent
    /// without full RSA mathematical validation.
    /// </remarks>
    public static new RSAPublicKey CreateFromSubjectPublicKeyInfo(ReadOnlyMemory<byte> subjectPublicKeyInfo) =>
        (RSAPublicKey)AsnPublicKeyDecoder.CreatePublicKey(subjectPublicKeyInfo, Oids.Rsa);

    /// <summary>
    /// Creates an <see cref="RSA"/> object that holds this public key, for verifying signatures or encrypting on the host.
    /// </summary>
    /// <returns>
    /// A new <see cref="RSA"/> object containing only the modulus and public exponent. The caller owns it and disposes it.
    /// </returns>
    /// <remarks>Each call creates a separate object; this key does not track or dispose it.</remarks>
    /// <exception cref="CryptographicException">The host provider rejects the key parameters.</exception>
    public RSA ToRSA() => RSA.Create(Parameters);
}