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

namespace Yubico.YubiKit.Core.Cryptography;

/// <summary>
/// Abstract base class for public key implementations.
/// </summary>
/// <remarks>
/// This class provides common structure for public key types, requiring derived classes
/// to implement key type identification and X.509 export operations.
/// <para>
/// Concrete implementations include <see cref="ECPublicKey"/>, <see cref="RSAPublicKey"/> and <see cref="Curve25519PublicKey"/>, each providing
/// algorithm-specific public key handling and export mechanisms.
/// </para>
/// </remarks>
public abstract class AsymmetricPublicKey : IPublicKey
{
    /// <inheritdoc />
    public abstract KeyInfo KeyInfo { get; }

    /// <inheritdoc />
    public abstract KeyType KeyType { get; }

    /// <inheritdoc />
    public abstract byte[] ExportSubjectPublicKeyInfo();

    /// <summary>
    /// Creates a public key of the type that an X.509 SubjectPublicKeyInfo encodes.
    /// </summary>
    /// <param name="subjectPublicKeyInfo">
    /// The borrowed DER-encoded SubjectPublicKeyInfo. This method copies the decoded key and does not modify the input.
    /// </param>
    /// <returns>A new <see cref="ECPublicKey"/>, <see cref="RSAPublicKey"/> or <see cref="Curve25519PublicKey"/>.</returns>
    /// <remarks>
    /// The algorithm identifier selects the type: rsaEncryption, id-ecPublicKey with a modeled named curve,
    /// X25519 or Ed25519. Extra data in or after the encoding is rejected as malformed. For an EC key, the SDK
    /// checks that the point is uncompressed, has the curve's coordinate width and is on the curve, the same
    /// checks as <see cref="ECPublicKey.CreateFromParameters"/>. Use a concrete
    /// type's <c>CreateFromSubjectPublicKeyInfo</c> factory instead when your code accepts only one key type.
    /// </remarks>
    /// <exception cref="NotSupportedException">
    /// The algorithm identifier names an algorithm other than RSA, EC, X25519 or Ed25519, an EC key uses a curve
    /// the SDK does not model, or the RSA modulus length is not supported.
    /// </exception>
    /// <exception cref="System.Security.Cryptography.CryptographicException">
    /// The public-key encoding is invalid, or an EC point is not on its curve.
    /// </exception>
    /// <exception cref="ArgumentException">An X25519 or Ed25519 public value is not 32 bytes.</exception>
    /// <exception cref="System.Formats.Asn1.AsnContentException">The ASN.1 structure or algorithm parameters are malformed.</exception>
    public static IPublicKey CreateFromSubjectPublicKeyInfo(ReadOnlyMemory<byte> subjectPublicKeyInfo) =>
        AsnPublicKeyDecoder.CreatePublicKey(subjectPublicKeyInfo);
}