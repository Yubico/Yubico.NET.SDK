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
using Yubico.YubiKit.Core.Utilities;

namespace Yubico.YubiKit.Core.Cryptography;

/// <summary>
/// Decodes a public key from ISO/IEC 7816-8 public key data objects: RSA modulus (tag 81) and public exponent
/// (tag 82), or the EC public point (tag 86).
/// </summary>
/// <remarks>
/// <para>
/// ISO/IEC 7816-8 defines these public key data objects and the '7F49' interindustry template that nests them.
/// NIST SP 800-73 Part 2 (PIV) and the OpenPGP card specification both adopt the format. PIV key generation and
/// OpenPGP return the template; PIV slot metadata holds the data objects without it. On YubiKeys, Curve25519 keys
/// also use tag 86.
/// </para>
/// <para>
/// The data objects do not identify the algorithm, so the caller supplies the key type from the slot's metadata or
/// algorithm attributes. A repeated data object's last value wins and other data objects are ignored.
/// </para>
/// </remarks>
internal static class Iso7816PublicKeyDecoder
{
    private const int TagPublicKeyTemplate = 0x7F49;
    private const int TagRsaModulus = 0x81;
    private const int TagRsaExponent = 0x82;
    private const int TagPublicPoint = 0x86;

    /// <summary>
    /// Decodes data that consists of exactly one '7F49' template nesting the public key data objects, as PIV key
    /// generation and OpenPGP return it.
    /// </summary>
    /// <exception cref="BadResponseException">The data is malformed or does not hold a <paramref name="keyType"/> key.</exception>
    /// <exception cref="NotSupportedException"><paramref name="keyType"/> is not an RSA or elliptic-curve key.</exception>
    internal static IPublicKey DecodeTemplate(ReadOnlySpan<byte> data, KeyType keyType)
    {
        var reader = new TlvReader(data);
        ReadOnlySpan<byte> dataObjects = reader.ReadValue(TagPublicKeyTemplate);
        reader.ThrowIfNotEmpty();
        return DecodeDataObjects(dataObjects, keyType);
    }

    /// <summary>Decodes the bare public key data objects without the '7F49' template, as PIV slot metadata holds them.</summary>
    /// <exception cref="BadResponseException">The data objects are malformed or do not hold a <paramref name="keyType"/> key.</exception>
    /// <exception cref="NotSupportedException"><paramref name="keyType"/> is not an RSA or elliptic-curve key.</exception>
    internal static IPublicKey DecodeDataObjects(ReadOnlySpan<byte> dataObjects, KeyType keyType)
    {
        var reader = new TlvReader(dataObjects, new TlvReaderOptions { AllowDuplicateTags = true });
        if (keyType.IsRsa())
        {
            var parameters = new RSAParameters
            {
                Modulus = reader.GetValue(TagRsaModulus).ToArray(),
                Exponent = reader.GetValue(TagRsaExponent).ToArray()
            };

            // Compare values, not encoded lengths: leading zero bytes neither hide a short modulus nor change the
            // exponent.
            if (parameters.Modulus.AsSpan().TrimStart((byte)0).Length != keyType.GetKeyInfo().KeySizeBytes)
                throw new BadResponseException($"The RSA modulus is not a {keyType} modulus.");

            ReadOnlySpan<byte> exponent = parameters.Exponent.AsSpan().TrimStart((byte)0);
            if (exponent.IsEmpty || (exponent[^1] & 1) == 0 || exponent is [1])
                throw new BadResponseException("The RSA public exponent is not an odd integer greater than 1.");

            RSAPublicKey rsaKey;
            try
            {
                rsaKey = RSAPublicKey.CreateFromParameters(parameters);
            }
            catch (NotSupportedException ex)
            {
                throw new BadResponseException($"The RSA modulus is not a valid {keyType} modulus.", ex);
            }

            return rsaKey.KeyType == keyType
                ? rsaKey
                : throw new BadResponseException($"The RSA modulus is a {rsaKey.KeyType} modulus, not {keyType}.");
        }

        if (!keyType.IsEllipticCurve())
            throw new NotSupportedException($"Key type {keyType} has no public key data object encoding.");

        return DecodePublicPoint(reader.GetValue(TagPublicPoint).ToArray(), keyType);
    }

    private static IPublicKey DecodePublicPoint(byte[] point, KeyType keyType)
    {
        try
        {
            return keyType.IsCurve25519()
                ? Curve25519PublicKey.CreateFromValue(point, keyType)
                : ECPublicKey.CreateFromValue(point, keyType);
        }
        catch (Exception ex) when (ex is ArgumentException or CryptographicException)
        {
            throw new BadResponseException($"The public point is not a valid {keyType} public key.", ex);
        }
    }
}