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
///     Represents an Elliptic Curve (EC) public key.
/// </summary>
/// <remarks>
///     This class stores parameters for modeled short-Weierstrass curves. Every factory checks coordinate
///     widths, uncompressed-point framing and that the point is on the key's curve, using the published curve
///     parameters rather than the runtime provider. The SubjectPublicKeyInfo factory imports through the
///     runtime provider and checks full input consumption. Provider acceptance and applet/profile requirements are separate from catalog membership.
/// </remarks>
public sealed class ECPublicKey : AsymmetricPublicKey
{
    private readonly byte[] _publicPointBytes;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ECPublicKey" /> class.
    ///     It is a wrapper for the <see cref="ECParameters" /> class.
    /// </summary>
    /// <remarks>
    ///     This constructor is used to create an instance from a <see cref="ECParameters" /> object.
    ///     It will deep copy the parameters from the <see cref="ECParameters" /> object.
    /// </remarks>
    /// <param name="parameters">The EC parameters containing the public key data.</param>
    /// <exception cref="ArgumentException">Thrown when the parameters contain private key data (D value).</exception>
    /// <exception cref="CryptographicException">The point is not on the curve.</exception>
    private ECPublicKey(ECParameters parameters)
    {
        if (parameters.D is not null)
            throw new ArgumentException(
                "Parameters must not contain private key data (D value)", nameof(parameters));

        if (parameters.Q.X is null || parameters.Q.Y is null)
            throw new ArgumentException(
                "Parameters must contain public key data (Q.X and Q.Y values)", nameof(parameters));

        var curveInfo = CryptographicDefinitions.Curves.GetByOid(parameters.Curve.Oid?.Value ?? string.Empty);
        KeyInfo = CryptographicDefinitions.Keys.GetNamedEcByCurve(curveInfo);
        var curveOid = curveInfo.NamedCurveOid ?? throw new NotSupportedException("An ordinary EC key requires a named-curve OID.");
        _publicPointBytes = AsnUtilities.BuildUncompressedEcPoint(parameters.Q.X, parameters.Q.Y, curveOid, nameof(parameters));
        EcCurvePoint.ThrowIfNotOnCurve(curveOid, parameters.Q.X, parameters.Q.Y);
        Parameters = parameters.DeepCopy();
    }

    /// <summary>
    ///     Gets the Elliptic Curve parameters associated with this instance.
    /// </summary>
    /// <value>
    ///     An <see cref="ECParameters" /> structure containing the curve parameters, key, and other
    ///     cryptographic elements needed for EC operations.
    /// </value>
    /// <remarks>
    ///     The coordinate arrays are key-owned mutable aliases. Leave them unchanged: the cached
    ///     <see cref="PublicPoint"/> is a separate copy and would no longer agree after mutation.
    /// </remarks>
    public ECParameters Parameters { get; }

    /// <summary>
    ///     Gets the metadata associated with this EC public key.
    /// </summary>
    /// <value>
    ///     A <see cref="KeyInfo" /> object that describes the key's representation.
    /// </value>
    public override KeyInfo KeyInfo { get; }

    /// <summary>
    ///     Gets the bytes representing the public key coordinates.
    /// </summary>
    /// <returns>A <see cref="ReadOnlyMemory{T}" /> containing the public key bytes with the format 0x04 || X || Y.</returns>
    public ReadOnlyMemory<byte> PublicPoint => _publicPointBytes;

    /// <inheritdoc />
    public override KeyType KeyType => KeyInfo.KeyType;

    /// <inheritdoc />
    public override byte[] ExportSubjectPublicKeyInfo() => AsnPublicKeyEncoder.EncodeToSubjectPublicKeyInfo(Parameters);

    /// <summary>
    ///     Creates an instance of <see cref="ECPublicKey" /> from the given <paramref name="parameters" />.
    /// </summary>
    /// <param name="parameters">The parameters to create the key from.</param>
    /// <returns>An instance of <see cref="ECPublicKey" />.</returns>
    /// <exception cref="CryptographicException">The point is not on the curve.</exception>
    public static ECPublicKey CreateFromParameters(ECParameters parameters) => new(parameters);

    /// <summary>
    ///     Creates an instance of <see cref="ECPublicKey" /> from an <see cref="ECDiffieHellman" /> instance.
    /// </summary>
    /// <param name="ecdh">The ECDiffieHellman instance containing the public key.</param>
    /// <returns>An instance of <see cref="ECPublicKey" />.</returns>
    /// <remarks>
    ///     This method extracts the public key from the <see cref="ECDiffieHellman" /> instance
    ///     and creates a new <see cref="ECPublicKey" /> wrapper. This is useful when working with ephemeral
    ///     keys generated via <see cref="ECDiffieHellman.Create(ECCurve)" /> for protocols like SCP11.
    /// </remarks>
    /// <exception cref="ArgumentNullException">Thrown if <paramref name="ecdh" /> is null.</exception>
    public static ECPublicKey CreateFromECDiffieHellman(ECDiffieHellman ecdh)
    {
        ArgumentNullException.ThrowIfNull(ecdh);
        return CreateFromParameters(ecdh.PublicKey.ExportParameters());
    }

    /// <summary>
    ///     Creates an instance of <see cref="ECPublicKey" /> from an <see cref="ECDiffieHellmanPublicKey" /> instance.
    /// </summary>
    /// <param name="publicKey">The ECDiffieHellmanPublicKey instance.</param>
    /// <returns>An instance of <see cref="ECPublicKey" />.</returns>
    /// <remarks>
    ///     This method exports the public key parameters from the <see cref="ECDiffieHellmanPublicKey" /> instance
    ///     and creates a new <see cref="ECPublicKey" /> wrapper. This is useful when receiving public keys
    ///     from key agreement operations or certificate imports.
    /// </remarks>
    /// <exception cref="ArgumentNullException">Thrown if <paramref name="publicKey" /> is null.</exception>
    public static ECPublicKey CreateFromECDiffieHellman(ECDiffieHellmanPublicKey publicKey)
    {
        ArgumentNullException.ThrowIfNull(publicKey);
        return CreateFromParameters(publicKey.ExportParameters());
    }

    /// <summary>
    ///     Creates an instance of <see cref="ECPublicKey" /> from the given
    ///     <paramref name="publicPoint" /> and <paramref name="keyType" />.
    /// </summary>
    /// <param name="publicPoint">The raw public key data, formatted as an uncompressed point (0x04 || X || Y).</param>
    /// <param name="keyType">The type of key this is.</param>
    /// <returns>An instance of <see cref="ECPublicKey" />.</returns>
    /// <exception cref="ArgumentException">
    ///     Thrown if the key type is not a valid EC key.
    /// </exception>
    /// <exception cref="CryptographicException">The point is not on the curve.</exception>
    public static ECPublicKey CreateFromValue(ReadOnlyMemory<byte> publicPoint, KeyType keyType)
    {
        var keyInfo = keyType.GetKeyInfo();
        if (!keyInfo.IsShortWeierstrass || keyInfo.Asn1?.NamedCurveOid is not { } curveOid)
            throw new ArgumentException("An ordinary EC key requires a modeled short-Weierstrass curve.", nameof(keyType));

        AsnUtilities.ValidateEcPointArgument(publicPoint.Span, curveOid, nameof(publicPoint));
        var coordinateLengthBytes = keyInfo.KeySizeBytes;
        var curve = ECCurve.CreateFromValue(curveOid);
        var ecParameters = new ECParameters
        {
            Curve = curve,
            Q = new ECPoint
            {
                X = publicPoint.Slice(1, coordinateLengthBytes).ToArray(),
                Y = publicPoint.Slice(coordinateLengthBytes + 1, coordinateLengthBytes).ToArray()
            }
        };

        return CreateFromParameters(ecParameters);
    }

    /// <summary>
    ///     Creates an instance of <see cref="ECPublicKey" /> from a DER-encoded SubjectPublicKeyInfo.
    /// </summary>
    /// <param name="subjectPublicKeyInfo">The DER-encoded SubjectPublicKeyInfo.</param>
    /// <returns>An instance of <see cref="ECPublicKey" />.</returns>
    /// <exception cref="CryptographicException">
    ///     The SubjectPublicKeyInfo is invalid or holds a key of another algorithm, or the point is not on the curve.
    /// </exception>
    public static new ECPublicKey CreateFromSubjectPublicKeyInfo(ReadOnlyMemory<byte> subjectPublicKeyInfo)
    {
        using var ecdh = ECDiffieHellman.Create();
        ecdh.ImportSubjectPublicKeyInfo(subjectPublicKeyInfo.Span, out var bytesRead);
        if (bytesRead != subjectPublicKeyInfo.Length)
            throw new CryptographicException("Invalid SubjectPublicKeyInfo data.");
        return CreateFromParameters(ecdh.ExportParameters(false));
    }

    /// <summary>
    ///     Converts this EC public key to an <see cref="ECDiffieHellmanPublicKey" /> for use in key agreement operations.
    /// </summary>
    /// <returns>
    ///     A new <see cref="ECDiffieHellmanPublicKey" /> that can be used with <see cref="ECDiffieHellman" />.
    ///     The caller owns it and disposes it.
    /// </returns>
    /// <remarks>
    ///     This method creates a new <see cref="ECDiffieHellman" /> instance from the stored EC parameters
    ///     and returns its public key. This is useful for ECDH key agreement operations such as those
    ///     used in SCP11 (Secure Channel Protocol 11).
    /// </remarks>
    public ECDiffieHellmanPublicKey ToECDiffieHellmanPublicKey()
    {
        using var ecdh = ECDiffieHellman.Create(Parameters);
        return ecdh.PublicKey;
    }

    /// <summary>
    ///     Creates an <see cref="ECDsa" /> object that holds this public key, for verifying ECDSA signatures on the host.
    /// </summary>
    /// <returns>
    ///     A new <see cref="ECDsa" /> object containing only the public key. The caller owns it and disposes it.
    /// </returns>
    /// <remarks>
    ///     Each call creates a separate object; this key does not track or dispose it. The host cryptography
    ///     provider must support the key's curve.
    /// </remarks>
    /// <exception cref="CryptographicException">The host provider does not support the key's curve.</exception>
    /// <exception cref="PlatformNotSupportedException">The platform has no ECDSA provider for the key's curve.</exception>
    public ECDsa ToECDsa() => ECDsa.Create(Parameters);
}