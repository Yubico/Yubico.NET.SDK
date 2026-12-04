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

using System.Buffers.Binary;
using Yubico.YubiKit.Core.Cryptography;

namespace Yubico.YubiKit.OpenPgp;

/// <summary>
///     Base class for OpenPGP key algorithm attributes. Dispatches parsing to
///     <see cref="RsaAttributes" /> or <see cref="EcAttributes" /> based on the algorithm ID.
/// </summary>
/// <remarks>
///     Prefer the concrete Create factories for request construction: direct property initialization leaves
///     the algorithm identifier at its default unless set by a derived type. Unmodeled response attributes
///     preserve their wire bytes for inspection but cannot be sent by typed key-management methods.
/// </remarks>
public abstract class AlgorithmAttributes
{
    /// <summary>
    ///     The algorithm identifier byte.
    ///     RSA = 0x01, ECDH = 0x12, ECDSA = 0x13, EdDSA = 0x16.
    /// </summary>
    public int AlgorithmId { get; protected init; }

    /// <summary>
    ///     Serializes the algorithm attributes to their wire format.
    /// </summary>
    public abstract byte[] ToBytes();

    /// <summary>
    ///     Parses algorithm attributes from the encoded wire format.
    /// </summary>
    /// <param name="encoded">The raw algorithm attributes bytes.</param>
    /// <exception cref="ArgumentException">Thrown when known fields are malformed.</exception>
    public static AlgorithmAttributes Parse(ReadOnlySpan<byte> encoded)
    {
        if (encoded.IsEmpty || encoded[0] == 0)
            throw new ArgumentException("Missing or reserved algorithm identifier.", nameof(encoded));

        var algorithmId = encoded[0];
        var data = encoded[1..];

        return algorithmId switch
        {
            RsaAttributes.RsaAlgorithmId => RsaAttributes.ParseData(algorithmId, data),
            EcAttributes.EcdhAlgorithmId or
            EcAttributes.EcdsaAlgorithmId or
            EcAttributes.EddsaAlgorithmId => EcAttributes.ParseData(algorithmId, data),
            _ => new UnmodeledAttributes(algorithmId, encoded),
        };
    }

    internal sealed class UnmodeledAttributes : AlgorithmAttributes
    {
        private readonly byte[] _encoded;

        internal UnmodeledAttributes(int algorithmId, ReadOnlySpan<byte> encoded)
        {
            AlgorithmId = algorithmId;
            _encoded = encoded.ToArray();
        }

        public override byte[] ToBytes() => [.. _encoded];
    }
}

/// <summary>
///     RSA algorithm attributes containing modulus length, exponent length, and import format.
/// </summary>
public sealed class RsaAttributes : AlgorithmAttributes
{
    internal const int RsaAlgorithmId = 0x01;

    /// <summary>
    ///     RSA modulus length in bits (e.g., 2048, 3072, 4096).
    /// </summary>
    public int NLen { get; init; }

    /// <summary>
    ///     RSA public exponent length in bits (typically 17, meaning e=65537).
    /// </summary>
    public int ELen { get; init; }

    /// <summary>
    ///     The import format for this RSA key.
    /// </summary>
    public RsaImportFormat ImportFormat { get; init; }

    /// <summary>
    ///     Creates RSA attributes with the specified key size and import format.
    /// </summary>
    public static RsaAttributes Create(
        RsaSize keySize,
        RsaImportFormat importFormat = RsaImportFormat.Standard) =>
        new()
        {
            AlgorithmId = RsaAlgorithmId,
            NLen = (int)keySize,
            ELen = 17,
            ImportFormat = importFormat,
        };

    internal static RsaAttributes ParseData(int algorithmId, ReadOnlySpan<byte> data)
    {
        // Format: 2 bytes nLen + 2 bytes eLen + 1 byte importFormat
        if (data.Length != 5)
            throw new ArgumentException("RSA attributes require five bytes after the algorithm identifier.", nameof(data));

        var nLen = BinaryPrimitives.ReadUInt16BigEndian(data[..2]);
        var eLen = BinaryPrimitives.ReadUInt16BigEndian(data[2..4]);
        var importFormat = (RsaImportFormat)data[4];

        return new RsaAttributes
        {
            AlgorithmId = algorithmId,
            NLen = nLen,
            ELen = eLen,
            ImportFormat = importFormat,
        };
    }

    /// <inheritdoc />
    public override byte[] ToBytes()
    {
        var result = new byte[6];
        result[0] = (byte)AlgorithmId;
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(1, 2), (ushort)NLen);
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(3, 2), (ushort)ELen);
        result[5] = (byte)ImportFormat;
        return result;
    }
}

/// <summary>
///     Elliptic curve algorithm attributes containing the curve OID and import format.
/// </summary>
public sealed class EcAttributes : AlgorithmAttributes
{
    internal const int EcdhAlgorithmId = 0x12;
    internal const int EcdsaAlgorithmId = 0x13;
    internal const int EddsaAlgorithmId = 0x16;

    /// <summary>
    ///     The concrete EC key representation, not a curve OID or operation algorithm identifier.
    /// </summary>
    public KeyType KeyType { get; init; }

    /// <summary>
    ///     The import format for this EC key.
    /// </summary>
    public EcImportFormat ImportFormat { get; init; }

    /// <summary>
    ///     Creates EC attributes for the given key slot and concrete key representation.
    ///     The algorithm ID is automatically determined:
    ///     Ed25519 → EdDSA (0x16), X25519 → ECDH (0x12), DEC slot → ECDH (0x12), others → ECDSA (0x13).
    /// </summary>
    /// <remarks>
    ///     This factory chooses an identifier; the caller checks that the key/slot combination is supported
    ///     by the card. In particular, Ed25519 is a signing/authentication algorithm and X25519 is for agreement.
    /// </remarks>
    /// <param name="keyRef">The target slot, used to select ECDH for ordinary EC decryption keys.</param>
    /// <param name="keyType">A concrete EC key with modeled OpenPGP representation metadata.</param>
    /// <returns>Algorithm attributes using the standard EC import format.</returns>
    /// <exception cref="ArgumentException">The key has no modeled OpenPGP EC representation.</exception>
    public static EcAttributes Create(KeyRef keyRef, KeyType keyType)
    {
        var keyInfo = CryptographicDefinitions.Keys.Get(keyType);
        if (keyInfo.GetOpenPgpInfo()?.CurveOid is null)
        {
            throw new ArgumentException($"Key '{keyType}' has no modeled OpenPGP EC representation.", nameof(keyType));
        }
        return new()
        {
            AlgorithmId = keyInfo.Curve?.Form switch
            {
                CurveForm.Edwards => EddsaAlgorithmId,
                CurveForm.Montgomery => EcdhAlgorithmId,
                CurveForm.ShortWeierstrass => keyRef == KeyRef.Dec ? EcdhAlgorithmId : EcdsaAlgorithmId,
                _ => throw new ArgumentException($"Key '{keyType}' is not an OpenPGP EC construction.", nameof(keyType)),
            },
            KeyType = keyType,
            ImportFormat = EcImportFormat.Standard,
        };
    }

    internal static AlgorithmAttributes ParseData(int algorithmId, ReadOnlySpan<byte> data)
    {
        EcImportFormat importFormat;
        ReadOnlySpan<byte> oidValueBytes;

        if (data.Length > 0 && data[^1] == (byte)EcImportFormat.StandardWithPubkey)
        {
            importFormat = EcImportFormat.StandardWithPubkey;
            oidValueBytes = data[..^1];
        }
        else
        {
            importFormat = EcImportFormat.Standard;
            oidValueBytes = data;
        }

        if (!OpenPgpCurveOids.TryFromOidValueBytes(oidValueBytes, out var keyType))
        {
            ValidateOidValue(oidValueBytes);
            return new UnmodeledAttributes(algorithmId, [(byte)algorithmId, .. data]);
        }

        return new EcAttributes
        {
            AlgorithmId = algorithmId,
            KeyType = keyType,
            ImportFormat = importFormat,
        };
    }

    private static void ValidateOidValue(ReadOnlySpan<byte> value)
    {
        // DER OID subidentifiers use minimal base-128 encoding and end with bit 8 clear.
        if (value.IsEmpty || (value[^1] & 0x80) != 0)
            throw new ArgumentException("Missing or truncated EC curve OID.", nameof(value));

        bool isAtStart = true;
        foreach (byte octet in value)
        {
            if (isAtStart && octet == 0x80)
                throw new ArgumentException("Non-minimal EC curve OID.", nameof(value));

            isAtStart = (octet & 0x80) == 0;
        }
    }

    /// <inheritdoc />
    public override byte[] ToBytes()
    {
        var oidValueBytes = OpenPgpCurveOids.GetOidValueBytes(KeyType);
        var hasImportFormat = ImportFormat == EcImportFormat.StandardWithPubkey;
        var result = new byte[1 + oidValueBytes.Length + (hasImportFormat ? 1 : 0)];
        result[0] = (byte)AlgorithmId;
        oidValueBytes.CopyTo(result.AsSpan(1));
        if (hasImportFormat)
        {
            result[^1] = (byte)ImportFormat;
        }

        return result;
    }
}