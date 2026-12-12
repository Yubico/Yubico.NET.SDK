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
