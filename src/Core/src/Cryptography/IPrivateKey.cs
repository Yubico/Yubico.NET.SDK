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

namespace Yubico.YubiKit.Core.Cryptography;

/// <summary>
/// Defines the contract for cryptographic private keys.
/// </summary>
/// <remarks>
/// This interface extends <see cref="IKeyBase"/> to include private key-specific operations
/// for PKCS#8 export and secure memory cleanup.
/// Known implementations include <see cref="ECPrivateKey"/>, <see cref="RSAPrivateKey"/> and <see cref="Curve25519PrivateKey"/>.
/// <para>
/// A private key owns copies of its private material. Dispose it, for example with a <c>using</c>
/// statement, to clear that material. SDK methods that import a private key borrow it: keep it alive
/// until the method's task completes, then dispose it yourself. The exception is
/// <see cref="Protocols.SmartCard.Scp.Scp11KeyParameters"/>, which takes ownership of its off-card entity
/// private key and disposes it with the parameters.
/// </para>
/// </remarks>
public interface IPrivateKey : IKeyBase, IDisposable
{
    /// <summary>
    /// Exports the current key in the PKCS#8 PrivateKeyInfo format.
    /// </summary>
    /// <returns>
    /// A new caller-owned byte array containing the PKCS#8 PrivateKeyInfo representation of this
    /// key. The caller must clear the array when it is no longer needed.
    /// </returns>
    public byte[] ExportPkcs8PrivateKey();

    /// <summary>
    /// Clears the buffers containing private key data.
    /// </summary>
    /// <remarks>Callers should not use the key after clearing it.</remarks>
    public void Clear();
}