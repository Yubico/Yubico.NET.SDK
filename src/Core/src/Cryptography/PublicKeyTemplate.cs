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
/// Decodes the public-key template that PIV and OpenPGP cards return (ISO/IEC 7816-8 tag 7F49): RSA modulus 81
/// and public exponent 82, or the EC or Curve25519 public point 86.
/// </summary>
/// <remarks>
/// The card does not say which algorithm the fields belong to, so the caller supplies the key type from the slot's
/// metadata or algorithm attributes. A repeated field's last value wins and other fields are ignored.
/// </remarks>
internal static class PublicKeyTemplate
{
    private const int TagTemplate = 0x7F49;
    private const int TagRsaModulus = 0x81;
    private const int TagRsaExponent = 0x82;
    private const int TagPublicPoint = 0x86;

    /// <summary>Decodes a response that consists of exactly one 7F49 template.</summary>
    /// <exception cref="BadResponseException">The template is malformed or does not hold a <paramref name="keyType"/> key.</exception>
    /// <exception cref="NotSupportedException"><paramref name="keyType"/> is not an RSA or elliptic-curve key.</exception>
    internal static IPublicKey Decode(ReadOnlySpan<byte> template, KeyType keyType)
    {
        var reader = new TlvReader(template);
        ReadOnlySpan<byte> fields = reader.ReadValue(TagTemplate);
        reader.ThrowIfNotEmpty();
        return DecodeFields(fields, keyType);
    }

    /// <summary>Decodes the fields of a template without the 7F49 header, as PIV slot metadata stores them.</summary>
    /// <exception cref="BadResponseException">The fields are malformed or do not hold a <paramref name="keyType"/> key.</exception>
    /// <exception cref="NotSupportedException"><paramref name="keyType"/> is not an RSA or elliptic-curve key.</exception>
    internal static IPublicKey DecodeFields(ReadOnlySpan<byte> fields, KeyType keyType)
    {
        var reader = new TlvReader(fields, new TlvReaderOptions { AllowDuplicateTags = true });
        if (keyType.IsRsa())
        {
            var parameters = new RSAParameters
            {
                Modulus = reader.GetValue(TagRsaModulus).ToArray(),
                Exponent = reader.GetValue(TagRsaExponent).ToArray()
            };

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
            throw new NotSupportedException($"Key type {keyType} has no public-key template encoding.");

        byte[] point = reader.GetValue(TagPublicPoint).ToArray();
        try
        {
            return keyType.IsCurve25519()
                ? Curve25519PublicKey.CreateFromValue(point, keyType)
                : ECPublicKey.CreateFromValue(point, keyType);
        }
        catch (ArgumentException ex)
        {
            throw new BadResponseException($"The public point is not a valid {keyType} public key.", ex);
        }
    }
}