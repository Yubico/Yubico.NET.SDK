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

namespace Yubico.YubiKit.OpenPgp;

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
