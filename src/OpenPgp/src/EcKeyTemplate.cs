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
