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
