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

using System.Formats.Cbor;
using CoseEcCurve = Yubico.YubiKit.Core.Cryptography.Cose.CoseEcCurve;
using CoseKeyType = Yubico.YubiKit.Core.Cryptography.Cose.CoseKeyType;

namespace Yubico.YubiKit.Ctap2.Cose;

/// <summary>
/// COSE_Key base type representing cryptographic public keys.
/// </summary>
/// <remarks>
/// See <see href="https://datatracker.ietf.org/doc/html/rfc8152#section-7">
/// COSE Key Objects</see>.
/// <para>
/// These are public-key data carriers, not mathematical validators or trusted-algorithm selectors.
/// Direct construction retains supplied byte memory. Decode materializes modeled byte strings and
/// copies CoseOtherKey raw input; modeled encoders write new arrays and omit unmodeled parameters.
/// Unknown identifiers remain representable without implying protocol or cryptographic validity.
/// PIN/UV key agreement has its own required EC2/P-256/alg=-25 structure; these generic carriers are
/// not a substitute for that security-critical validation.
/// </para>
/// </remarks>
public abstract record CoseKey
{
    /// <summary>
    /// Gets the COSE key type (kty parameter, label 1).
    /// </summary>
    /// <remarks>
    /// A decoded key type that <see cref="CoseKeyType"/> does not name keeps its wire value, for example
    /// <c>(CoseKeyType)99</c>. <see cref="CoseKeyType.Unknown"/> matches only wire value 0; to detect a value
    /// the enumeration does not name, use <see cref="Enum.IsDefined{TEnum}(TEnum)"/>. To check whether the SDK
    /// models a decoded key type, test whether <see cref="Decode"/> returned a <see cref="CoseOtherKey"/>: a named
    /// value such as <see cref="CoseKeyType.Symmetric"/> also decodes as <see cref="CoseOtherKey"/>.
    /// </remarks>
    public abstract CoseKeyType KeyType { get; }

    /// <summary>
    /// Gets the COSE algorithm identifier (alg parameter, label 3).
    /// </summary>
    public abstract CoseAlgorithm Algorithm { get; }

    /// <summary>
    /// Decodes a COSE_Key from CBOR-encoded bytes.
    /// </summary>
    /// <param name="coseEncoded">CBOR-encoded COSE_Key.</param>
    /// <returns>A modeled key, an algorithm-selected experimental ARKG seed, or an opaque other-key carrier.</returns>
    /// <remarks>
    /// Requires int32 kty/alg and the modeled parameter types for EC2, OKP and RSA. Unknown labels are
    /// skipped for modeled keys; Other preserves a copy of the complete supplied bytes. Canonical CBOR
    /// checks do not establish curve/algorithm compatibility, coordinate/point validity or complete
    /// envelope consumption; there is no remaining-byte check after the map.
    /// </remarks>
    /// <exception cref="CborContentException">The reader rejects malformed or noncanonical CBOR.</exception>
    /// <exception cref="InvalidOperationException">A required modeled parameter is missing or has an unsupported representation.</exception>
    public static CoseKey Decode(ReadOnlyMemory<byte> coseEncoded)
    {
        Dictionary<int, object?> parameters = ReadParameters(coseEncoded);
        var keyType = (CoseKeyType)ReadRequiredInt32(parameters, 1, "Missing required kty parameter");
        var algorithm = new CoseAlgorithm(
            ReadRequiredInt32(parameters, 3, "Missing required alg parameter"));

        return CreateKey(keyType, algorithm, parameters, coseEncoded);
    }

    private static Dictionary<int, object?> ReadParameters(ReadOnlyMemory<byte> coseEncoded)
    {
        var reader = new CborReader(coseEncoded, CborConformanceMode.Ctap2Canonical);
        reader.ReadStartMap();
        var parameters = new Dictionary<int, object?>();

        while (reader.PeekState() != CborReaderState.EndMap)
        {
            int? label = ReadKnownLabel(reader);
            if (label is null)
            {
                reader.SkipValue();
                continue;
            }

            ReadParameter(reader, label.Value, parameters);
        }

        reader.ReadEndMap();
        return parameters;
    }

    private static void ReadParameter(
        CborReader reader,
        int label,
        Dictionary<int, object?> parameters)
    {
        // ReadKnownLabel limits negative labels to the modeled key parameters -1, -2, and -3.
        if (label < 0)
        {
            parameters[label] = ReadModeledParameterValue(reader);
            return;
        }

        int? value = ReadInt32IfRepresentable(reader);
        if (value is not null)
        {
            parameters[label] = value;
        }
    }

    private static int ReadRequiredInt32(
        IReadOnlyDictionary<int, object?> parameters,
        int label,
        string message) =>
        parameters.TryGetValue(label, out object? value) && value is int intValue
            ? intValue
            : throw new InvalidOperationException(message);

    private static CoseKey CreateKey(
        CoseKeyType keyType,
        CoseAlgorithm algorithm,
        Dictionary<int, object?> parameters,
        ReadOnlyMemory<byte> coseEncoded)
    {
        // ARKG uses an EC2-shaped experimental key selected by its algorithm identifier.
#pragma warning disable YKEXP001 // Recognize the wire marker without marking ordinary COSE decoding experimental.
        if (algorithm == CoseAlgorithm.ArkgP256SeedKey)
        {
            return CoseArkgP256SeedKey.Decode(parameters, algorithm);
        }
#pragma warning restore YKEXP001

        return keyType switch
        {
            CoseKeyType.Ec2 => DecodeEc2(parameters, algorithm),
            CoseKeyType.Okp => DecodeOkp(parameters, algorithm),
            CoseKeyType.Rsa => DecodeRsa(parameters, algorithm),
            _ => new CoseOtherKey(keyType, algorithm, coseEncoded.ToArray())
        };
    }

    private static int? ReadKnownLabel(CborReader reader) => reader.PeekState() switch
    {
        CborReaderState.UnsignedInteger => ReadKnownUnsignedLabel(reader),
        CborReaderState.NegativeInteger => ReadKnownNegativeLabel(reader),
        _ => SkipLabel(reader)
    };

    private static int? ReadKnownUnsignedLabel(CborReader reader)
    {
        ulong label = reader.ReadUInt64();
        return label is 1 or 3 ? (int)label : null;
    }

    private static int? ReadKnownNegativeLabel(CborReader reader)
    {
        ulong representation = reader.ReadCborNegativeIntegerRepresentation();
        return representation <= 2 ? -1 - (int)representation : null;
    }

    private static int? SkipLabel(CborReader reader)
    {
        reader.SkipValue();
        return null;
    }

    private static int? ReadInt32IfRepresentable(CborReader reader) => reader.PeekState() switch
    {
        CborReaderState.UnsignedInteger => ReadUnsignedInt32IfRepresentable(reader),
        CborReaderState.NegativeInteger => ReadNegativeInt32IfRepresentable(reader),
        _ => SkipInt32Value(reader)
    };

    private static int? ReadUnsignedInt32IfRepresentable(CborReader reader)
    {
        ulong value = reader.ReadUInt64();
        return value <= int.MaxValue ? (int)value : null;
    }

    private static int? ReadNegativeInt32IfRepresentable(CborReader reader)
    {
        ulong representation = reader.ReadCborNegativeIntegerRepresentation();
        return representation <= int.MaxValue ? -1 - (int)representation : null;
    }

    private static int? SkipInt32Value(CborReader reader)
    {
        reader.SkipValue();
        return null;
    }

    private static object? ReadModeledParameterValue(CborReader reader) => reader.PeekState() switch
    {
        CborReaderState.ByteString => reader.ReadByteString(),
        CborReaderState.UnsignedInteger or CborReaderState.NegativeInteger => ReadInt32IfRepresentable(reader),
        CborReaderState.StartMap => reader.ReadEncodedValue().ToArray(),
        _ => SkipParameterValue(reader)
    };

    private static object? SkipParameterValue(CborReader reader)
    {
        reader.SkipValue();
        return null;
    }

    private static CoseEc2Key DecodeEc2(Dictionary<int, object?> parameters, CoseAlgorithm algorithm)
    {
        var crv = parameters.TryGetValue(-1, out var crvValue) && crvValue is int c ? (CoseEcCurve)c :
            throw new InvalidOperationException("Missing curve parameter for EC2 key");
        byte[] x = parameters.TryGetValue(-2, out var xValue) && xValue is byte[] xBytes ? xBytes :
            throw new InvalidOperationException("Missing x coordinate for EC2 key");
        byte[] y = parameters.TryGetValue(-3, out var yValue) && yValue is byte[] yBytes ? yBytes :
            throw new InvalidOperationException("Missing y coordinate for EC2 key");

        return new CoseEc2Key(algorithm, crv, x, y);
    }

    private static CoseOkpKey DecodeOkp(Dictionary<int, object?> parameters, CoseAlgorithm algorithm)
    {
        var crv = parameters.TryGetValue(-1, out var crvValue) && crvValue is int c ? (CoseEcCurve)c :
            throw new InvalidOperationException("Missing curve parameter for OKP key");
        byte[] x = parameters.TryGetValue(-2, out var xValue) && xValue is byte[] xBytes ? xBytes :
            throw new InvalidOperationException("Missing x coordinate for OKP key");

        return new CoseOkpKey(algorithm, crv, x);
    }

    private static CoseRsaKey DecodeRsa(Dictionary<int, object?> parameters, CoseAlgorithm algorithm)
    {
        byte[] n = parameters.TryGetValue(-1, out var nValue) && nValue is byte[] nBytes ? nBytes :
            throw new InvalidOperationException("Missing modulus for RSA key");
        byte[] e = parameters.TryGetValue(-2, out var eValue) && eValue is byte[] eBytes ? eBytes :
            throw new InvalidOperationException("Missing exponent for RSA key");

        return new CoseRsaKey(algorithm, n, e);
    }

    /// <summary>
    /// Encodes this COSE_Key to CBOR bytes.
    /// </summary>
    /// <returns>CBOR-encoded bytes.</returns>
    public abstract byte[] Encode();
}

/// <summary>
/// EC2 (Elliptic Curve) COSE key.
/// </summary>
/// <param name="Algorithm">COSE algorithm identifier.</param>
/// <param name="Curve">
/// Curve identifier (crv, label -1). A decoded curve that <see cref="CoseEcCurve"/> does not name keeps its wire
/// value. <see cref="CoseEcCurve.Unknown"/> matches only wire value 0; to detect a value the enumeration does not
/// name, use <see cref="Enum.IsDefined{TEnum}(TEnum)"/>.
/// </param>
/// <param name="X">Borrowed X-coordinate bytes (label -2); construction does not validate points.</param>
/// <param name="Y">Borrowed Y-coordinate bytes (label -3).</param>
public sealed record CoseEc2Key(
    CoseAlgorithm Algorithm,
    CoseEcCurve Curve,
    ReadOnlyMemory<byte> X,
    ReadOnlyMemory<byte> Y) : CoseKey
{
    public override CoseKeyType KeyType => CoseKeyType.Ec2;
    public override CoseAlgorithm Algorithm { get; } = Algorithm;

    public override byte[] Encode()
    {
        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(5);

        // Numeric insertion order is not canonical encoded order; the writer sorts to 1, 3, -1, -2, -3.
        writer.WriteInt32(-3);
        writer.WriteByteString(Y.Span);

        writer.WriteInt32(-2);
        writer.WriteByteString(X.Span);

        writer.WriteInt32(-1);
        writer.WriteInt32((int)Curve);

        writer.WriteInt32(1);
        writer.WriteInt32((int)KeyType);

        writer.WriteInt32(3);
        writer.WriteInt32(Algorithm.Value);

        writer.WriteEndMap();
        return writer.Encode();
    }
}

/// <summary>
/// OKP (Octet Key Pair) COSE key (e.g., Ed25519).
/// </summary>
/// <param name="Algorithm">COSE algorithm identifier.</param>
/// <param name="Curve">
/// Curve identifier (crv, label -1). A decoded curve that <see cref="CoseEcCurve"/> does not name keeps its wire
/// value. <see cref="CoseEcCurve.Unknown"/> matches only wire value 0; to detect a value the enumeration does not
/// name, use <see cref="Enum.IsDefined{TEnum}(TEnum)"/>.
/// </param>
/// <param name="X">Borrowed public-key bytes (label -2); construction does not validate the key.</param>
public sealed record CoseOkpKey(
    CoseAlgorithm Algorithm,
    CoseEcCurve Curve,
    ReadOnlyMemory<byte> X) : CoseKey
{
    public override CoseKeyType KeyType => CoseKeyType.Okp;
    public override CoseAlgorithm Algorithm { get; } = Algorithm;

    public override byte[] Encode()
    {
        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(4);

        // The canonical writer sorts this numeric insertion order to 1, 3, -1, -2.
        writer.WriteInt32(-2);
        writer.WriteByteString(X.Span);

        writer.WriteInt32(-1);
        writer.WriteInt32((int)Curve);

        writer.WriteInt32(1);
        writer.WriteInt32((int)KeyType);

        writer.WriteInt32(3);
        writer.WriteInt32(Algorithm.Value);

        writer.WriteEndMap();
        return writer.Encode();
    }
}

/// <summary>
/// RSA COSE key.
/// </summary>
/// <param name="Algorithm">COSE algorithm identifier.</param>
/// <param name="Modulus">Borrowed RSA modulus bytes (n, label -1).</param>
/// <param name="Exponent">Borrowed RSA public-exponent bytes (e, label -2); construction does not validate RSA parameters.</param>
public sealed record CoseRsaKey(
    CoseAlgorithm Algorithm,
    ReadOnlyMemory<byte> Modulus,
    ReadOnlyMemory<byte> Exponent) : CoseKey
{
    public override CoseKeyType KeyType => CoseKeyType.Rsa;
    public override CoseAlgorithm Algorithm { get; } = Algorithm;

    public override byte[] Encode()
    {
        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(4);

        // The canonical writer sorts this numeric insertion order to 1, 3, -1, -2.
        writer.WriteInt32(-2);
        writer.WriteByteString(Exponent.Span);

        writer.WriteInt32(-1);
        writer.WriteByteString(Modulus.Span);

        writer.WriteInt32(1);
        writer.WriteInt32((int)KeyType);

        writer.WriteInt32(3);
        writer.WriteInt32(Algorithm.Value);

        writer.WriteEndMap();
        return writer.Encode();
    }
}

/// <summary>
/// Opaque COSE key carrier for an unmodeled key type not selected by the ARKG seed algorithm.
/// </summary>
/// <param name="KeyType">The COSE key type value (kty, label 1), which can be a value <see cref="CoseKeyType"/> does not name.</param>
/// <param name="Algorithm">COSE algorithm identifier.</param>
/// <param name="RawCbor">Encoded input bytes; direct construction borrows them, while Decode supplies a copy.</param>
public sealed record CoseOtherKey(
    CoseKeyType KeyType,
    CoseAlgorithm Algorithm,
    ReadOnlyMemory<byte> RawCbor) : CoseKey
{
    public override CoseKeyType KeyType { get; } = KeyType;
    public override CoseAlgorithm Algorithm { get; } = Algorithm;

    public override byte[] Encode() => RawCbor.ToArray();
}