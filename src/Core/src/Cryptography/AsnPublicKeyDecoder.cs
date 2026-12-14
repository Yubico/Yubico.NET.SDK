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

using System.Formats.Asn1;
using System.Globalization;
using System.Security.Cryptography;

namespace Yubico.YubiKit.Core.Cryptography;

/// <summary>
/// A class that converts ASN.1 DER encoded X.509 SubjectPublicKeyInfo to instances of IPublicKey.
/// </summary>
/// <remarks>
/// The decoder rejects extra data after the SubjectPublicKeyInfo, inside its SEQUENCE, in the
/// AlgorithmIdentifier of a supported algorithm, and in or after the RSA public-key SEQUENCE. Point framing
/// and component widths do not establish full mathematical validity. Inputs remain borrowed and outputs own copies.
/// </remarks>
internal class AsnPublicKeyDecoder
{
    /// <summary>
    /// Creates an instance of <see cref="IPublicKey"/> from a
    /// ASN.1 DER-encoded SubjectPublicKeyInfo.
    /// </summary>
    /// <param name="subjectPublicKeyInfo">
    /// The ASN.1 DER-encoded SubjectPublicKeyInfo.
    /// </param>
    /// <param name="expectedAlgorithmOids">
    /// The key algorithm OIDs a concrete factory accepts, or none to accept every modeled algorithm.
    /// </param>
    /// <returns>
    /// A new instance of <see cref="IPublicKey"/>.
    /// </returns>
    /// <exception cref="CryptographicException">
    /// Thrown if public key does not match expected format, including an X25519 or Ed25519 value that is not
    /// 32 bytes, or its algorithm is not one of <paramref name="expectedAlgorithmOids"/>.
    /// </exception>
    /// <exception cref="AsnContentException">The ASN.1 structure or algorithm parameters are malformed.</exception>
    /// <exception cref="NotSupportedException">The algorithm or named curve is not modeled.</exception>
    public static IPublicKey CreatePublicKey(
        ReadOnlyMemory<byte> subjectPublicKeyInfo,
        params ReadOnlySpan<string> expectedAlgorithmOids)
    {
        var reader = new AsnReader(subjectPublicKeyInfo, AsnEncodingRules.DER);
        var seqSubjectPublicKeyInfo = reader.ReadSequence();
        reader.ThrowIfNotEmpty();
        var seqAlgorithmIdentifier = seqSubjectPublicKeyInfo.ReadSequence();

        var keyAlgorithmOid = seqAlgorithmIdentifier.ReadObjectIdentifier();
        ThrowIfUnexpectedAlgorithm(keyAlgorithmOid, expectedAlgorithmOids);
        var subjectPublicKey = seqSubjectPublicKeyInfo.ReadBitString(out var unusedBitCount);
        seqSubjectPublicKeyInfo.ThrowIfNotEmpty();
        if (unusedBitCount != 0)
        {
            throw new CryptographicException("Invalid subject public key encoding");
        }

        if (keyAlgorithmOid == Oids.Rsa && seqAlgorithmIdentifier.HasData)
        {
            // RFC 8017 specifies NULL; preserve the existing absent-parameter input tolerance.
            seqAlgorithmIdentifier.ReadNull();
        }

        // RFC 5480: one named-curve OID. RFC 8410: Ed/X parameters MUST be absent.
        var curveOid = keyAlgorithmOid == Oids.EcPublicKey ? seqAlgorithmIdentifier.ReadObjectIdentifier() : string.Empty;

        IPublicKey publicKey = keyAlgorithmOid switch
        {
            Oids.Rsa => CreateRSAPublicKey(subjectPublicKey),
            Oids.EcPublicKey => CreateECPublicKey(curveOid, subjectPublicKey),
            Oids.X25519 => CreateCurve25519PublicKey(subjectPublicKey, KeyType.X25519),
            Oids.Ed25519 => CreateCurve25519PublicKey(subjectPublicKey, KeyType.Ed25519),
            _ => throw new NotSupportedException($"Unsupported public key algorithm OID '{keyAlgorithmOid}'.")
        };

        // Enforce parameter rules only for supported algorithms, preserving the unsupported-OID exception.
        seqAlgorithmIdentifier.ThrowIfNotEmpty();
        return publicKey;
    }

    private static void ThrowIfUnexpectedAlgorithm(string keyAlgorithmOid, ReadOnlySpan<string> expectedAlgorithmOids)
    {
        if (!expectedAlgorithmOids.IsEmpty && !expectedAlgorithmOids.Contains(keyAlgorithmOid))
        {
            throw new CryptographicException(
                string.Format(
                    CultureInfo.CurrentCulture,
                    "The SubjectPublicKeyInfo holds a key of another algorithm (OID '{0}').",
                    keyAlgorithmOid));
        }
    }

    private static RSAPublicKey CreateRSAPublicKey(byte[] subjectPublicKey)
    {
        var subjectPublicKeyReader = new AsnReader(subjectPublicKey, AsnEncodingRules.DER);
        var seqSubjectPublicKey = subjectPublicKeyReader.ReadSequence();
        subjectPublicKeyReader.ThrowIfNotEmpty();
        var modulusBigInt = seqSubjectPublicKey.ReadIntegerBytes();
        var exponentBigInt = seqSubjectPublicKey.ReadIntegerBytes();

        seqSubjectPublicKey.ThrowIfNotEmpty();

        var modulus = AsnUtilities.TrimLeadingZeroes(modulusBigInt.Span);
        var exponent = AsnUtilities.TrimLeadingZeroes(exponentBigInt.Span);
        var rsaParameters = new RSAParameters
        {
            Modulus = modulus.ToArray(),
            Exponent = exponent.ToArray()
        };

        return RSAPublicKey.CreateFromParameters(rsaParameters);
    }

    private static Curve25519PublicKey CreateCurve25519PublicKey(byte[] subjectPublicKey, KeyType keyType)
    {
        try
        {
            return Curve25519PublicKey.CreateFromValue(subjectPublicKey, keyType);
        }
        catch (ArgumentException e)
        {
            // The value came from encoded key material, not from the caller's arguments.
            throw new CryptographicException("Invalid subject public key: the 25519 public value has the wrong length.", e);
        }
    }

    private static ECPublicKey CreateECPublicKey(string curveOid, byte[] subjectPublicKey)
    {
        if (!CryptographicDefinitions.Curves.TryGetByOid(curveOid, out var curveInfo)
            || curveInfo.Form != CurveForm.ShortWeierstrass)
        {
            throw new NotSupportedException(
                string.Format(
                    CultureInfo.CurrentCulture,
                    "Unsupported EC curve OID '{0}'.",
                    curveOid));
        }

        // For PKCS EC keys, the bit string contains the EC point in uncompressed form:
        // 0x04 || X coordinate || Y coordinate.
        AsnUtilities.ValidateDecodedEcPoint(subjectPublicKey, curveOid);

        var coordinateLengthBytes = AsnUtilities.GetDecodedCoordinateLengthBytes(curveOid);
        var xCoordinate = new byte[coordinateLengthBytes];
        var yCoordinate = new byte[coordinateLengthBytes];

        // Skip the first byte (0x04 indicating uncompressed point)
        Buffer.BlockCopy(subjectPublicKey, 1, xCoordinate, 0, coordinateLengthBytes);
        Buffer.BlockCopy(subjectPublicKey, 1 + coordinateLengthBytes, yCoordinate, 0, coordinateLengthBytes);

        var curve = ECCurve.CreateFromValue(curveOid);
        var ecParams = new ECParameters
        {
            Curve = curve,
            Q = new ECPoint
            {
                X = xCoordinate,
                Y = yCoordinate
            }
        };

        return ECPublicKey.CreateFromParameters(ecParams);
    }
}