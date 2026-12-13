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

using System.Formats.Cbor;
using Yubico.YubiKit.Ctap2.Cose;

namespace Yubico.YubiKit.Ctap2.Extensions;

/// <summary>
/// Experimental <c>COSE_Sign_Args</c> helper for ARKG-P256-ESP256 (alg = <c>-65539</c>). Wire shape:
/// <c>{3: -65539, -1: kh, -2: ctx}</c>.
/// </summary>
/// <remarks>
/// <para>
/// <c>KeyHandle</c> is the 81-byte ARKG ciphertext (16-byte HMAC tag concatenated with a 65-byte
/// SEC1 uncompressed-form ephemeral public key, leading <c>0x04</c>) returned by ARKG public-key
/// derivation. <c>Context</c> is the HKDF context (≤64 bytes) bound to the derivation.
/// </para>
/// <para>
/// <b>Memory ownership:</b> Both <see cref="KeyHandle"/> and <see cref="Context"/> are
/// <see cref="ReadOnlyMemory{T}"/> passthroughs — the encoder reads them at CBOR-write time
/// without cloning the input into this record. Encoding nevertheless creates independent CBOR
/// copies. Keep caller storage stable through encoding and awaited transmission, then clear it
/// if application-sensitive. Neither this record nor its encoded copies have a disposal owner.
/// </para>
/// <para>
/// <b>Algorithm identifier:</b> <see cref="CoseAlgorithm.ArkgP256"/> (<c>-65539</c>) — this is
/// the wire signing-op alg, not the seed-key COSE-key alg (<c>-65700</c>). See
/// <see cref="CoseAlgorithm.ArkgP256"/> XML doc for the full disambiguation.
/// These are experimental profile identifiers, not production or full Internet-Draft conformance.
/// </para>
/// </remarks>
[System.Diagnostics.CodeAnalysis.Experimental("YKEXP001")]
public sealed record class ArkgP256SignArgs : CoseSignArgs
{
    /// <summary>
    /// The 16-byte HMAC tag length within an ARKG-P256 key handle.
    /// </summary>
    private const int ArkgTagLength = 16;

    /// <summary>
    /// The 65-byte SEC1 uncompressed P-256 point length (1-byte 0x04 prefix + 32-byte X + 32-byte Y).
    /// </summary>
    private const int Sec1UncompressedP256Length = 65;

    /// <summary>
    /// Total ARKG-P256 key handle length: <see cref="ArkgTagLength"/> + <see cref="Sec1UncompressedP256Length"/> = 81.
    /// </summary>
    private const int ArkgP256KeyHandleLength = ArkgTagLength + Sec1UncompressedP256Length;

    /// <summary>
    /// Maximum ARKG context length from draft-bradleylundberg-cfrg-arkg-10 §2.3's explicit algorithm bound,
    /// not the representable capacity of its one-byte length prefix.
    /// </summary>
    private const int MaxContextLength = 64;

    /// <summary>
    /// Algorithm identifier on the wire — fixed at <c>-65539</c>
    /// (<see cref="CoseAlgorithm.ArkgP256"/>).
    /// </summary>
    public override CoseAlgorithm Algorithm => CoseAlgorithm.ArkgP256;

    /// <summary>
    /// The 81-byte ARKG-P256 key handle: 16-byte HMAC tag concatenated with 65-byte SEC1
    /// uncompressed ephemeral public key.
    /// </summary>
    public ReadOnlyMemory<byte> KeyHandle { get; }

    /// <summary>The ARKG context (≤64 bytes) bound to the derivation.</summary>
    public ReadOnlyMemory<byte> Context { get; }

    /// <summary>
    /// Initializes a new <see cref="ArkgP256SignArgs"/> with the supplied key handle and context.
    /// </summary>
    /// <param name="keyHandle">The 81-byte ARKG-P256 key handle.</param>
    /// <param name="context">The ARKG HKDF context (0–64 bytes).</param>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="keyHandle"/> is not exactly 81 bytes, or
    /// <paramref name="context"/> exceeds 64 bytes.
    /// </exception>
    public ArkgP256SignArgs(ReadOnlyMemory<byte> keyHandle, ReadOnlyMemory<byte> context)
    {
        // 81-byte fixed shape: 16-byte HMAC tag || 65-byte SEC1 uncompressed P-256 point.
        // Validate lengths locally; this does not validate the SEC1 prefix/point or predict a device error.
        if (keyHandle.Length != ArkgP256KeyHandleLength)
        {
            throw new ArgumentException(
                $"ARKG-P256 key handle must be exactly {ArkgP256KeyHandleLength} bytes "
                + $"({ArkgTagLength}-byte HMAC tag || {Sec1UncompressedP256Length}-byte SEC1 pubkey); "
                + $"got {keyHandle.Length}.",
                nameof(keyHandle));
        }

        if (context.Length > MaxContextLength)
        {
            throw new ArgumentException(
                $"ARKG context must be ≤{MaxContextLength} bytes per HKDF length-byte prefix encoding; "
                + $"got {context.Length}.",
                nameof(context));
        }

        KeyHandle = keyHandle;
        Context = context;
    }

    internal override void EncodeMap(CborWriter writer)
    {
        const int algorithmKey = 3;
        const int arkgKeyHandleKey = -1;
        const int contextKey = -2;

        writer.WriteStartMap(3);
        writer.WriteInt32(algorithmKey);
        writer.WriteInt32(Algorithm.Value);
        writer.WriteInt32(arkgKeyHandleKey);
        writer.WriteByteString(KeyHandle.Span);
        writer.WriteInt32(contextKey);
        writer.WriteByteString(Context.Span);
        writer.WriteEndMap();
    }
}