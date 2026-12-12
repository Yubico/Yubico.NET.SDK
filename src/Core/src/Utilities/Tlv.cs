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

using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;

namespace Yubico.YubiKit.Core.Utilities;

/// <summary>
///     Owns a copied tag-length-value encoding for definite-length smart-card data.
/// </summary>
/// <remarks>
///     Parsing recognizes one tag octet, or two when the first octet's low five bits are 1F.
///     Use tags supported by the consuming protocol; this bounded helper does not follow arbitrary
///     BER tag continuations or validate every constructor tag for BER round-trip compatibility.
///     Dispose the object to clear its encoding; caller-owned source buffers require separate cleanup.
/// </remarks>
internal sealed class Tlv : IDisposable
{
    private byte[]? _bytes;
    private bool _isDisposed;
    private int _offset;

    /// <summary>
    ///     Creates a new TLV (Tag-Length-Value) object with the specified tag and value.
    /// </summary>
    /// <param name="tag">The tag value, must be between 0x00 and 0xFFFF.</param>
    /// <param name="value">The value data as a read-only span of bytes.</param>
    /// <remarks>
    ///     This constructor creates a BER-TLV encoded structure where:
    ///     - The tag is encoded in the minimum number of bytes needed
    ///     - The length is encoded according to BER-TLV rules
    ///     - The value is copied into the owned encoding
    /// </remarks>
    public Tlv(int tag, ReadOnlySpan<byte> value)
    {
        if (tag is < 0 or > 0xFFFF)
            throw new ArgumentOutOfRangeException(nameof(tag), "Tag must be between 0 and 0xFFFF.");

        Tag = tag;
        Length = value.Length;
        Encode(value);
    }

    public Tlv(int tag, Memory<byte> value) : this(tag, value.Span) { }

    public Tlv(int tag, ReadOnlyMemory<byte> value) : this(tag, value.Span) { }
    // public Tlv(int tag, byte[] value) : this(tag, value.AsSpan()) { }

    /// <summary>
    ///     Returns the tag.
    /// </summary>
    public int Tag { get; private set; }

    /// <summary>
    ///     Returns a read-only view of the owned value bytes.
    /// </summary>
    /// <remarks>Previously obtained views observe clearing when this object is disposed.</remarks>
    public ReadOnlyMemory<byte> Value => _bytes.AsMemory(_offset, Length);

    /// <summary>
    ///     Returns the length of the value.
    /// </summary>
    public int Length { get; private set; }

    /// <summary>
    ///     Returns the total length of the TLV object.
    /// </summary>
    public int TotalLength => _bytes.AsMemory().Length;


    /// <summary>
    ///     Clears the owned encoding and resets the tag and value length.
    /// </summary>
    public void Dispose()
    {
        if (_isDisposed) return;

        CryptographicOperations.ZeroMemory(_bytes);
        Length = 0;
        Tag = 0;
        _isDisposed = true;
    }


    private void Encode(ReadOnlySpan<byte> value)
    {
        var tagByteCount = GetMinimalByteCount((uint)Tag);
        int lengthFieldByteCount;
        var bytesForLengthValue = 0;

        var isShortFormLength = Length < 0x80;
        if (isShortFormLength)
        {
            lengthFieldByteCount = 1;
        }
        else
        {
            bytesForLengthValue = GetMinimalByteCount((uint)Length);
            lengthFieldByteCount = 1 + bytesForLengthValue;
        }

        var totalTlvSize = tagByteCount + lengthFieldByteCount + Length;
        _bytes = new byte[totalTlvSize];
        var buffer = _bytes.AsSpan();

        // Write the Tag value
        var writePosition = 0;
        WriteMinimalBigEndianBytes(buffer.Slice(writePosition, tagByteCount), (uint)Tag);
        writePosition += tagByteCount;

        // Write the Length field
        if (isShortFormLength)
        {
            buffer[writePosition] = (byte)Length;
            writePosition++;
        }
        else
        {
            buffer[writePosition] = (byte)(0x80 | bytesForLengthValue);
            writePosition++;
            WriteMinimalBigEndianBytes(buffer.Slice(writePosition, bytesForLengthValue), (uint)Length);
            writePosition += bytesForLengthValue;
        }

        // Write the Value
        _offset = writePosition;
        value.CopyTo(buffer[writePosition..]);
    }

    private static int GetMinimalByteCount(uint value)
    {
        if (value == 0) return 1;
        return (32 - BitOperations.LeadingZeroCount(value) + 7) / 8;
    }

    private static void WriteMinimalBigEndianBytes(Span<byte> destination, uint value)
    {
        Span<byte> tempBuffer = stackalloc byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32BigEndian(tempBuffer, value);

        var leadingZeroBytes = value == 0 ? 3 : BitOperations.LeadingZeroCount(value) / 8;
        var valueBytes = tempBuffer[leadingZeroBytes..];
        valueBytes.CopyTo(destination);
    }

    /// <summary>
    ///     Returns a read-only view of the complete owned encoding.
    /// </summary>
    /// <returns>
    ///     A <see cref="ReadOnlyMemory{T}"/> view containing the tag, length, and value.
    /// </returns>
    /// <remarks>
    ///     No copy is made. Disposal clears this storage, including previously obtained views.
    ///     This method remains callable after disposal and exposes the cleared encoding.
    /// </remarks>
    public ReadOnlyMemory<byte> AsMemory() => _bytes.AsMemory();

    /// <summary>
    ///     Returns a read-only span representing the internal byte array of the TLV object.
    /// </summary>
    /// <returns>
    ///     A <see cref="System.ReadOnlySpan{T}" /> containing the full encoded TLV data, including the tag,
    ///     length, and value.
    /// </returns>
    /// <remarks>
    ///     The returned span includes all components of the TLV structure, and its size equals the total
    ///     length of the encoded TLV.
    /// </remarks>
    public ReadOnlySpan<byte> AsSpan() => _bytes.AsSpan();

    /// <summary>
    ///     Parse a Tlv from a BER-TLV encoded byte array.
    /// </summary>
    /// <param name="data">Input beginning with a supported definite-length TLV. Trailing bytes are not checked.</param>
    /// <returns>The parsed Tlv</returns>
    public static Tlv Create(ReadOnlySpan<byte> data)
    {
        var buffer = data;
        var (tag, _, value) = ParseData(ref buffer);
        try
        {
            return new Tlv(tag, value);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(value);
        }
    }

    internal static (int Tag, int Length, byte[] Value) ParseData(ref ReadOnlySpan<byte> buffer)
    {
        if (buffer.Length == 0) throw new ArgumentException("Insufficient data for tag");

        // The first byte of the TLV is the tag.
        int tag = buffer[0];

        // Determine if the tag is in long form.
        // A low-five-bit value of 1F selects this helper's two-octet tag path.
        if ((buffer[0] & 0x1F) == 0x1F)
        {
            // Ensure there is enough data for a long form tag.
            if (buffer.Length < 2) throw new ArgumentException("Insufficient data for long form tag");

            // Combine the first two bytes to form the tag.
            tag = (buffer[0] << 8) | buffer[1];
            buffer = buffer[2..]; // Skip the tag bytes
        }
        else
        {
            buffer = buffer[1..]; // Skip the tag byte
        }

        if (buffer.Length < 1) throw new ArgumentException("Insufficient data for length");

        // Read the length of the TLV value.
        int length = buffer[0];
        buffer = buffer[1..];

        // BER-TLV: 0x80 = indefinite length (not supported in determinate-length encoding)
        if (length == 0x80)
        {
            throw new ArgumentException("Indefinite length encoding (0x80) is not supported");
        }

        // Long form (X.690 §8.1.3.5): bits 7..1 give the number of subsequent length octets, which
        // encode an unsigned big-endian length. 0xFF is reserved. Redundant leading zero octets are
        // permitted (Note 2), so the octet count itself is not limited, only the value.
        if (length > 0x80)
        {
            if (length == 0xFF) throw new ArgumentException("Reserved length octet 0xFF");

            var lengthOctets = length - 0x80;
            if (buffer.Length < lengthOctets) throw new ArgumentException("Insufficient data for length");

            long declaredLength = 0;
            foreach (var octet in buffer[..lengthOctets])
            {
                declaredLength = (declaredLength << 8) | octet;
                if (declaredLength > int.MaxValue) throw new ArgumentException("Length exceeds supported range");
            }

            length = (int)declaredLength;
            buffer = buffer[lengthOctets..];
        }

        if (buffer.Length < length) throw new ArgumentException("Insufficient data for value");

        var value = buffer[..length];
        buffer = buffer[length..]; // Advance the buffer to the end of the value

        return (tag, length, value.ToArray());
    }

    /// <summary>
    ///     Returns a string that represents the current object.
    /// </summary>
    /// <returns>A string that represents the current object.</returns>
    /// <remarks>
    ///     The string is of the form <c>Tlv(0xTAG, LENGTH, VALUE)</c>.
    ///     <para>
    ///         The tag is written out in hexadecimal, prefixed by 0x.
    ///         The length is written out in decimal.
    ///         The value is written out in hexadecimal.
    ///     </para>
    /// </remarks>
    public override string ToString() =>
        $"Tlv(0x{Tag:X}, {Length}, {Convert.ToHexString(Value.Span)})";
}