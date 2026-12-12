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
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Core.Cryptography.Cose;

namespace Yubico.YubiKit.Ctap2.Cose;

/// <summary>
/// ARKG-P256 seed-key COSE_Key variant (alg -65700).
/// </summary>
/// <remarks>
/// <para>
/// <b>WARNING -- EXPERIMENTAL --</b> ARKG previewSign seed-key support is not ready for production use and
/// must not be treated as production cryptographic guidance.
/// </para>
/// <para>
/// The experimental SDK profile carries blinding and KEM public keys for offline key derivation.
/// Unlike ordinary EC2 curve/coordinate parameters, -1 and -2 contain byte strings whose contents
/// are encoded COSE EC2 maps. The decoder also accepts direct nested maps through CoseKey.Decode.
/// </para>
/// <para>
/// SDK-emitted wire profile (not a claim of draft or vendor conformance):
/// - kty (1) = 2 (EC2 family)
/// - alg (3) = -65700 (ARKG-P256 seed-key marker)
/// - -1 = pkBl as a byte string containing an EC2/P-256 COSE map
/// - -2 = pkKem as a byte string containing an EC2/P-256 COSE map
/// - -3 = derived-key algorithm (e.g., -9 for Esp256)
/// </para>
/// <para>
/// draft-bradleylundberg-cfrg-arkg-10 §5.1 agrees on BL=-1/KEM=-2 and illustrates derived ESP256=-9;
/// §§5.1/5.2/8.3 explicitly specify the ARKG-P256 seed algorithm placeholder -65700. The SDK's outer
/// kty=2 and byte-string wrappers differ from the draft's kty placeholder -65537 and direct maps.
/// The SDK also requires an integer derived algorithm; the draft's dkalg is optional and permits
/// int/tstr. These agreements do not establish full-profile interoperability. The Internet-Draft is
/// work in progress, with stated expiry 31 August 2026, not production cryptographic authority.
/// </para>
/// <para>
/// Decode dispatches on alg=-65700 before outer kty, then requires nested EC2 carriers on curve 1 with two
/// 32-byte coordinates that form a valid P-256 point, and stores each as 04 || X || Y. A valid point is not
/// provenance. Direct construction borrows both points and does not enforce the algorithm marker or point
/// shape; keep supplied storage unchanged during use.
/// </para>
/// </remarks>
/// <param name="Algorithm">Seed marker for this profile (ArkgP256SeedKey=-65700); construction does not enforce it.</param>
/// <param name="DerivedKeyAlgorithm">Algorithm for the derived signing key (e.g., Esp256 = -9).</param>
/// <param name="KemPublicKey">KEM public key as 65-byte SEC1 uncompressed point.</param>
/// <param name="BlPublicKey">Blinding public key as 65-byte SEC1 uncompressed point.</param>
[System.Diagnostics.CodeAnalysis.Experimental("YKEXP001")]
public sealed record CoseArkgP256SeedKey(
    CoseAlgorithm Algorithm,
    CoseAlgorithm DerivedKeyAlgorithm,
    ReadOnlyMemory<byte> KemPublicKey,
    ReadOnlyMemory<byte> BlPublicKey) : CoseKey
{
    /// <summary>
    /// Gets the COSE key type, which is always <see cref="CoseKeyType.Ec2"/>.
    /// </summary>
    /// <remarks>
    /// <see cref="CoseKey.Decode"/> selects this type by the -65700 algorithm marker and reports
    /// <see cref="CoseKeyType.Ec2"/> whatever key type the encoded key carried. <see cref="Encode"/> writes kty 2.
    /// </remarks>
    public override CoseKeyType KeyType => CoseKeyType.Ec2;

    /// <summary>
    /// Gets the supplied seed-key algorithm identifier; this profile uses -65700.
    /// </summary>
    public override CoseAlgorithm Algorithm { get; } = Algorithm;

    /// <summary>
    /// Decodes an ARKG-P256 seed-key from CBOR parameters.
    /// </summary>
    /// <param name="parameters">Decoded COSE_Key map parameters.</param>
    /// <param name="seedKeyAlgorithm">Seed-key COSE algorithm (must be -65700).</param>
    /// <returns>A <see cref="CoseArkgP256SeedKey"/> instance.</returns>
    /// <exception cref="InvalidOperationException">
    /// A required parameter is missing or a nested key is not a valid P-256 point.
    /// </exception>
    internal static CoseArkgP256SeedKey Decode(Dictionary<int, object?> parameters, CoseAlgorithm seedKeyAlgorithm)
    {
        // Preserve the distinct derivation roles: -1 = BL, -2 = KEM (ARKG-10 §5.1 label mapping).
        byte[] blKeyCbor = parameters.TryGetValue(-1, out var v1) && v1 is byte[] b1
            ? b1
            : throw new InvalidOperationException("ARKG seed key missing -1 (BL public key COSE map)");

        byte[] kemKeyCbor = parameters.TryGetValue(-2, out var v2) && v2 is byte[] b2
            ? b2
            : throw new InvalidOperationException("ARKG seed key missing -2 (KEM public key COSE map)");

        // -3 is the derived-key alg (e.g. -9 = Esp256)
        int derivedAlgInt = parameters.TryGetValue(-3, out var v3) && v3 is int a
            ? a
            : throw new InvalidOperationException("ARKG seed key missing -3 (derived key algorithm)");

        // Generic COSE decoding intentionally does not validate mathematical points.
        var kemKey = CoseKey.Decode(kemKeyCbor) as CoseEc2Key
            ?? throw new InvalidOperationException("ARKG KEM public key is not CoseEc2Key");

        var blKey = CoseKey.Decode(blKeyCbor) as CoseEc2Key
            ?? throw new InvalidOperationException("ARKG BL public key is not CoseEc2Key");

        // Reconstruct SEC1 uncompressed (0x04 || x || y) — 65 bytes for P-256
        byte[] kemSec1 = ReconstructSec1Uncompressed(kemKey, "KEM");
        byte[] blSec1 = ReconstructSec1Uncompressed(blKey, "BL");

        return new CoseArkgP256SeedKey(
            seedKeyAlgorithm,                          // -65700
            new CoseAlgorithm(derivedAlgInt),          // -9 (Esp256) or other
            kemSec1,                                   // 65-byte SEC1
            blSec1);                                   // 65-byte SEC1
    }

    /// <summary>
    /// Reconstructs a 65-byte SEC1 uncompressed point from a CoseEc2Key.
    /// </summary>
    /// <param name="ec2">The EC2 key containing x and y coordinates.</param>
    /// <param name="keyName">Key name for error messages (e.g., "KEM", "BL").</param>
    /// <returns>65-byte array: 0x04 || x (32 bytes) || y (32 bytes).</returns>
    private static byte[] ReconstructSec1Uncompressed(CoseEc2Key ec2, string keyName)
    {
        if (ec2.Curve != CoseEcCurve.P256 || ec2.X.Length != 32 || ec2.Y.Length != 32)
        {
            throw new InvalidOperationException($"ARKG {keyName} key requires P-256 and two 32-byte coordinates.");
        }

        byte[] point = [0x04, .. ec2.X.Span, .. ec2.Y.Span];
        try
        {
            using var ecdsa = ECDsa.Create(ECPublicKey.CreateFromValue(point, Core.Cryptography.KeyType.P256).Parameters);
        }
        catch (CryptographicException ex)
        {
            throw new InvalidOperationException($"ARKG {keyName} key is not a valid P-256 point.", ex);
        }

        return point;
    }

    /// <summary>
    /// Encodes this ARKG-P256 seed-key to CBOR bytes.
    /// </summary>
    /// <returns>A new byte array containing the encoded COSE map with byte-string-wrapped EC2 key maps.</returns>
    /// <remarks>
    /// Emits kty=2, the supplied alg, -1=bstr(encoded BL map), -2=bstr(encoded KEM map), and
    /// -3=derivedAlg. Nested maps use EC2/P-256/ES256 labels; the outer profile expects alg=-65700.
    /// SEC1 length/prefix are checked during encoding, but mathematical point validity is not.
    /// </remarks>
    public override byte[] Encode()
    {
        // Convert SEC1 points back to nested CoseEc2Key maps
        var kemKey = Sec1ToCoseEc2(KemPublicKey.Span, CoseAlgorithm.Es256); // P-256 default
        var blKey = Sec1ToCoseEc2(BlPublicKey.Span, CoseAlgorithm.Es256);

        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(5);

        // Numeric insertion order is not canonical encoded order; the writer sorts to 1, 3, -1, -2, -3.
        writer.WriteInt32(-3);
        writer.WriteInt32(DerivedKeyAlgorithm.Value);

        writer.WriteInt32(-2);
        writer.WriteByteString(kemKey.Encode());

        writer.WriteInt32(-1);
        writer.WriteByteString(blKey.Encode());

        writer.WriteInt32(1);
        writer.WriteInt32((int)KeyType);

        writer.WriteInt32(3);
        writer.WriteInt32(Algorithm.Value);

        writer.WriteEndMap();
        return writer.Encode();
    }

    /// <summary>
    /// Converts a 65-byte SEC1 uncompressed point to a CoseEc2Key.
    /// </summary>
    private static CoseEc2Key Sec1ToCoseEc2(ReadOnlySpan<byte> sec1, CoseAlgorithm alg)
    {
        if (sec1.Length != 65 || sec1[0] != 0x04)
        {
            throw new InvalidOperationException("Invalid SEC1 uncompressed point");
        }

        // Extract x (bytes 1..33) and y (bytes 33..65)
        byte[] x = sec1.Slice(1, 32).ToArray();
        byte[] y = sec1.Slice(33, 32).ToArray();

        return new CoseEc2Key(alg, CoseEcCurve.P256, x, y);
    }
}