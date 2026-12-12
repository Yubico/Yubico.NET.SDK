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

using Yubico.YubiKit.Core.Utilities;

namespace Yubico.YubiKit.OpenPgp;

/// <summary>
///     Borrows key-component memory for private key import (PUT DATA ODD, INS 0xDB).
///     Keep source buffers valid through serialization; the import owner clears its copied components.
/// </summary>
/// <remarks>
///     Wire format:
///     <code>
///     TLV(0x4D,
///         CRT of the slot
///         + TLV(0x7F48, concatenated tag+length headers for each component)
///         + TLV(0x5F48, concatenated raw values for each component)
///     )
///     </code>
/// </remarks>
internal abstract class PrivateKeyTemplate
{
    private const int TagExtendedHeaderList = 0x4D;
    private const int TagPrivateKeyTemplate = 0x7F48;
    private const int TagConcatenatedKeyData = 0x5F48;

    /// <summary>
    ///     Gets the components that make up the key data, in wire order: the tag identifying each component and
    ///     its borrowed key bytes.
    /// </summary>
    protected abstract (int Tag, ReadOnlyMemory<byte> Value)[] GetComponents();

    /// <summary>
    ///     Writes the private key template for PUT DATA ODD, addressed to <paramref name="keyRef" />, into
    ///     <paramref name="writer" />.
    /// </summary>
    /// <remarks>
    ///     The writer holds a copy of the private key material; dispose it after the command is sent, including
    ///     on failure. Source key memory remains with its original owner.
    /// </remarks>
    public void Encode(TlvWriter writer, KeyRef keyRef)
    {
        var components = GetComponents();
        using (writer.PushNested(TagExtendedHeaderList))
        {
            writer.WriteRaw(keyRef.GetCrt().Span);

            using (writer.PushNested(TagPrivateKeyTemplate))
            {
                foreach (var (tag, value) in components)
                {
                    writer.WriteHeader(tag, value.Length);
                }
            }

            using (writer.PushNested(TagConcatenatedKeyData))
            {
                foreach (var (_, value) in components)
                {
                    writer.WriteRaw(value.Span);
                }
            }
        }
    }
}

/// <summary>
///     RSA private key template in standard format (e, p, q).
/// </summary>
internal class RsaKeyTemplate : PrivateKeyTemplate
{
    /// <summary>
    ///     The public exponent (e).
    /// </summary>
    public ReadOnlyMemory<byte> E { get; }

    /// <summary>
    ///     The first prime factor (p).
    /// </summary>
    public ReadOnlyMemory<byte> P { get; }

    /// <summary>
    ///     The second prime factor (q).
    /// </summary>
    public ReadOnlyMemory<byte> Q { get; }

    public RsaKeyTemplate(ReadOnlyMemory<byte> e, ReadOnlyMemory<byte> p, ReadOnlyMemory<byte> q)
    {
        E = e;
        P = p;
        Q = q;
    }

    /// <inheritdoc />
    protected override (int Tag, ReadOnlyMemory<byte> Value)[] GetComponents() =>
    [
        (0x91, E),
        (0x92, P),
        (0x93, Q),
    ];
}

/// <summary>
///     RSA private key template in CRT (Chinese Remainder Theorem) format
///     (e, p, q, iqmp, dmp1, dmq1, n).
/// </summary>
internal sealed class RsaCrtKeyTemplate : RsaKeyTemplate
{
    /// <summary>
    ///     The CRT coefficient (q^-1 mod p).
    /// </summary>
    public ReadOnlyMemory<byte> Iqmp { get; }

    /// <summary>
    ///     The first CRT exponent (d mod (p-1)).
    /// </summary>
    public ReadOnlyMemory<byte> Dmp1 { get; }

    /// <summary>
    ///     The second CRT exponent (d mod (q-1)).
    /// </summary>
    public ReadOnlyMemory<byte> Dmq1 { get; }

    /// <summary>
    ///     The modulus (n = p * q).
    /// </summary>
    public ReadOnlyMemory<byte> N { get; }

    public RsaCrtKeyTemplate(
        ReadOnlyMemory<byte> e,
        ReadOnlyMemory<byte> p,
        ReadOnlyMemory<byte> q,
        ReadOnlyMemory<byte> iqmp,
        ReadOnlyMemory<byte> dmp1,
        ReadOnlyMemory<byte> dmq1,
        ReadOnlyMemory<byte> n)
        : base(e, p, q)
    {
        Iqmp = iqmp;
        Dmp1 = dmp1;
        Dmq1 = dmq1;
        N = n;
    }

    /// <inheritdoc />
    protected override (int Tag, ReadOnlyMemory<byte> Value)[] GetComponents() =>
    [
        .. base.GetComponents(),
        (0x94, Iqmp),
        (0x95, Dmp1),
        (0x96, Dmq1),
        (0x97, N),
    ];
}

/// <summary>
///     EC private key template containing the private scalar and optional public key.
/// </summary>
internal sealed class EcKeyTemplate : PrivateKeyTemplate
{
    /// <summary>
    ///     Borrowed EC private material: a scalar for conventional EC or a seed for Ed25519 import.
    /// </summary>
    public ReadOnlyMemory<byte> PrivateKey { get; }

    /// <summary>
    ///     The EC public key point (uncompressed). Null if not included.
    /// </summary>
    public ReadOnlyMemory<byte>? PublicKey { get; }

    public EcKeyTemplate(ReadOnlyMemory<byte> privateKey, ReadOnlyMemory<byte>? publicKey = null)
    {
        PrivateKey = privateKey;
        PublicKey = publicKey;
    }

    /// <inheritdoc />
    protected override (int Tag, ReadOnlyMemory<byte> Value)[] GetComponents()
    {
        if (PublicKey is { } pubKey)
        {
            return
            [
                (0x92, PrivateKey),
                (0x99, pubKey),
            ];
        }

        return [(0x92, PrivateKey)];
    }
}