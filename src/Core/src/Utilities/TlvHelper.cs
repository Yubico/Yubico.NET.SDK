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

namespace Yubico.YubiKit.Core.Utilities;

/// <summary>
///     Utility methods to encode and decode BER-TLV data.
/// </summary>
internal static class TlvHelper
{
    /// <summary>
    ///     Decodes a sequence of BER-TLV encoded data into a disposable collection of Tlvs.
    /// </summary>
    /// <param name="tlvData">Sequence of TLV encoded data</param>
    /// <returns>A disposable collection of <see cref="Tlv" /> objects that must be disposed to securely clear sensitive data.</returns>
    /// <remarks>
    ///     The returned collection must be disposed using a <c>using</c> declaration to ensure
    ///     all contained TLV encodings are cleared. The input is borrowed and remains caller-owned.
    /// </remarks>
    public static DisposableTlvList DecodeList(ReadOnlySpan<byte> tlvData)
    {
        var tlvs = new List<Tlv>();
        var buffer = tlvData;
        try
        {
            while (!buffer.IsEmpty)
            {
                // Parse and advance the buffer to avoid infinite loop
                var (tag, _, value) = Tlv.ParseData(ref buffer);
                Tlv? tlv = null;
                try
                {
                    tlv = new Tlv(tag, value);
                    tlvs.Add(tlv);
                    tlv = null;
                }
                finally
                {
                    tlv?.Dispose();
                    CryptographicOperations.ZeroMemory(value);
                }
            }

            return new DisposableTlvList(tlvs);
        }
        catch
        {
            foreach (var tlv in tlvs)
            {
                tlv.Dispose();
            }

            throw;
        }
    }

    public static DisposableTlvList DecodeList(ReadOnlyMemory<byte> tlvData) => DecodeList(tlvData.Span);

    /// <summary>
    ///     Decodes a sequence of BER-TLV encoded data into a mapping of Tag-Value pairs.
    ///     Iteration order is preserved. If the same tag occurs more than once only the latest will be kept.
    /// </summary>
    /// <param name="tlvData">Sequence of TLV encoded data</param>
    /// <returns>Dictionary of tag-value pairs with independent, caller-owned writable values.</returns>
    /// <remarks>
    ///     Clear returned values after use when they contain sensitive data. This method clears discarded
    ///     duplicates and unreturned values on failure, but never clears the borrowed input.
    /// </remarks>
    public static IDictionary<int, Memory<byte>> DecodeDictionary(ReadOnlySpan<byte> tlvData) =>
        DecodeDictionary(tlvData, observeValue: null);

    // The invocation-local observer is for synthetic tests of the actual parsed arrays.
    internal static IDictionary<int, Memory<byte>> DecodeDictionary(
        ReadOnlySpan<byte> tlvData, Action<byte[]>? observeValue)
    {
        var tlvs = new Dictionary<int, Memory<byte>>();
        var buffer = tlvData;
        byte[]? pending = null;
        try
        {
            while (!buffer.IsEmpty)
            {
                var (tag, _, value) = Tlv.ParseData(ref buffer);
                pending = value;
                observeValue?.Invoke(value);
                tlvs.TryGetValue(tag, out var previous);
                tlvs[tag] = value;
                pending = null;
                CryptographicOperations.ZeroMemory(previous.Span);
            }

            return tlvs;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(pending);
            // Enumerate the concrete dictionary to avoid allocating its Values collection in cleanup.
            foreach (var entry in tlvs)
                CryptographicOperations.ZeroMemory(entry.Value.Span);

            throw;
        }
    }

    /// <inheritdoc cref="DecodeDictionary(ReadOnlySpan{byte})"/>
    public static IDictionary<int, Memory<byte>> DecodeDictionary(ReadOnlyMemory<byte> tlvData) =>
        DecodeDictionary(tlvData.Span);

    /// <summary>
    ///     Encodes a list of Tlvs into a sequence of BER-TLV encoded data.
    /// </summary>
    /// <param name="tlvData">List of Tlvs to encode</param>
    /// <returns>
    ///     A caller-owned buffer containing the BER-TLV encoded list, or an empty buffer if
    ///     <paramref name="tlvData" /> contains no elements. The caller must securely clear the returned
    ///     buffer when it contains sensitive data.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="tlvData" /> is <see langword="null" />, or contains a <see langword="null" /> element.
    /// </exception>
    /// <remarks>
    ///     This method does not dispose the input <see cref="Tlv" /> objects. The caller remains responsible
    ///     for disposing them. Source buffers used to construct the TLVs also remain caller-owned and are not
    ///     cleared by this method.
    /// </remarks>
    public static Memory<byte> EncodeList(Tlv[] tlvData)
    {
        ArgumentNullException.ThrowIfNull(tlvData);

        var tlvSpan = tlvData.AsSpan();

        // TotalLength is the exact encoded span length. Direct assembly avoids abandoning a second
        // complete copy of potentially sensitive encoded data on the managed heap.
        var totalLength = 0;
        foreach (var tlv in tlvSpan)
        {
            ArgumentNullException.ThrowIfNull(tlv, nameof(tlvData));
            totalLength += tlv.TotalLength;
        }

        var encoded = new byte[totalLength];
        var position = 0;
        foreach (var tlv in tlvSpan)
        {
            var tlvBytes = tlv.AsSpan();
            tlvBytes.CopyTo(encoded.AsSpan(position));
            position += tlvBytes.Length;
        }

        return encoded;
    }

    /// <summary>
    ///     Encodes a collection of TLV objects into a single byte sequence, then disposes each TLV.
    ///     Use this when the TLV objects are created inline and not needed after encoding.
    /// </summary>
    /// <param name="tlvData">TLVs to encode and dispose. Each TLV is disposed even if encoding fails.</param>
    /// <returns>
    ///     A caller-owned buffer containing the BER-TLV encoded list, or an empty buffer if
    ///     <paramref name="tlvData" /> contains no elements. The caller must securely clear the returned
    ///     buffer when it contains sensitive data.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="tlvData" /> is <see langword="null" />, or contains a <see langword="null" /> element.
    /// </exception>
    /// <remarks>
    ///     Source buffers used to construct the TLVs remain caller-owned and are not cleared by this method.
    ///     Disposing the input TLVs does not clear the returned buffer.
    /// </remarks>
    public static Memory<byte> EncodeAndDisposeList(params Tlv[] tlvData)
    {
        ArgumentNullException.ThrowIfNull(tlvData);

        try
        {
            return EncodeList(tlvData);
        }
        finally
        {
            foreach (var tlv in tlvData)
            {
                tlv?.Dispose();
            }
        }
    }

    /// <summary>
    ///     Decode a single TLV encoded object, returning only the value.
    /// </summary>
    /// <param name="expectedTag">The expected tag value of the given TLV data</param>
    /// <param name="tlvData">The TLV data</param>
    /// <returns>
    ///     A caller-owned buffer containing the TLV value. The caller must securely clear the returned
    ///     buffer when it contains sensitive data.
    /// </returns>
    /// <exception cref="InvalidOperationException">If the TLV tag differs from expectedTag</exception>
    /// <remarks>
    ///     The returned buffer is a copy and remains valid after the internal <see cref="Tlv" /> is disposed.
    /// </remarks>
    public static Memory<byte> GetValue(int expectedTag, ReadOnlySpan<byte> tlvData)
    {
        using var tlv = Tlv.Create(tlvData);
        if (tlv.Tag != expectedTag)
            throw new InvalidOperationException($"Expected tag: {expectedTag:X2}, got {tlv.Tag:X2}");
        return tlv.Value.ToArray();
    }

    /// <summary>
    ///     Searches a sequence of TLV encoded data for a specific tag and returns its value.
    /// </summary>
    /// <param name="tag">The tag to search for</param>
    /// <param name="tlvData">Sequence of TLV encoded data</param>
    /// <param name="value">The value of the first TLV with the matching tag, or default if not found</param>
    /// <returns>True if the tag was found, false otherwise</returns>
    /// <remarks>
    ///     When this method returns <see langword="true" />, <paramref name="value" /> is a caller-owned buffer.
    ///     The caller must securely clear it when it contains sensitive data.
    ///     The search clears skipped value copies and never clears the borrowed input. It stops at the
    ///     first match without validating any trailing bytes.
    /// </remarks>
    public static bool TryFindValue(int tag, ReadOnlySpan<byte> tlvData, out Memory<byte> value) =>
        TryFindValue(tag, tlvData, out value, observeValue: null);

    internal static bool TryFindValue(
        int tag, ReadOnlySpan<byte> tlvData, out Memory<byte> value, Action<byte[]>? observeValue)
    {
        var buffer = tlvData;
        while (!buffer.IsEmpty)
        {
            var (currentTag, _, currentValue) = Tlv.ParseData(ref buffer);
            var wasTransferred = false;
            try
            {
                observeValue?.Invoke(currentValue);
                if (currentTag == tag)
                {
                    value = currentValue;
                    wasTransferred = true;
                    return true;
                }
            }
            finally
            {
                if (!wasTransferred)
                    CryptographicOperations.ZeroMemory(currentValue);
            }
        }

        value = default;
        return false;
    }

    /// <summary>
    ///     Encodes a mapping of tag-value pairs into BER-TLV data ordered by ascending tag.
    /// </summary>
    /// <param name="tlvData">Dictionary of TLV tag-value pairs.</param>
    /// <returns>
    ///     A caller-owned buffer containing the BER-TLV encoded dictionary, or an empty buffer if
    ///     <paramref name="tlvData" /> contains no elements. The caller must securely clear the returned
    ///     buffer when it contains sensitive data.
    /// </returns>
    /// <remarks>
    ///     Source buffers used as dictionary values remain caller-owned and are not cleared by this method.
    /// </remarks>
    public static Memory<byte> EncodeDictionary(IReadOnlyDictionary<int, byte[]?> tlvData)
    {
        if (tlvData.Count == 0) return Memory<byte>.Empty;

        // Build first and size exactly from TotalLength, as EncodeList does: tags may be two bytes and
        // lengths above 127 take extra octets, so a per-entry estimate cannot be right.
        var tlvs = new Tlv[tlvData.Count];
        try
        {
            var index = 0;
            var totalLength = 0;
            foreach (var (tag, value) in tlvData.OrderBy(kvp => kvp.Key))
            {
                var tlv = new Tlv(tag, value ?? []);
                tlvs[index++] = tlv;
                totalLength += tlv.TotalLength;
            }

            var encoded = new byte[totalLength];
            var position = 0;
            foreach (var tlv in tlvs)
            {
                var tlvBytes = tlv.AsSpan();
                tlvBytes.CopyTo(encoded.AsSpan(position));
                position += tlvBytes.Length;
            }

            return encoded;
        }
        finally
        {
            foreach (var tlv in tlvs)
                tlv?.Dispose();
        }
    }
}
