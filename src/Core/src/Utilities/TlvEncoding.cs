// Copyright 2026 Yubico AB
// Licensed under the Apache License, Version 2.0.

using System.Globalization;

namespace Yubico.YubiKit.Core.Utilities;

/// <summary>Tag and length encoding shared by <see cref="TlvReader"/> and <see cref="TlvWriter"/>.</summary>
internal static class TlvEncoding
{
    private const int MaxTagSize = 4;
    private const int MaxLengthBytes = 4;

    /// <summary>Formats a tag for exception messages, for example <c>0x5F48</c>.</summary>
    internal static string FormatTag(int tag) => "0x" + tag.ToString("X2", CultureInfo.InvariantCulture);

    /// <summary>Decodes the element at <paramref name="offset"/> and returns the offset just past it.</summary>
    /// <exception cref="BadResponseException">The element is malformed or truncated.</exception>
    internal static int ReadElement(ReadOnlySpan<byte> data, int offset, out int tag, out int valueOffset)
    {
        int position = ReadTag(data, offset, out tag);
        position = ReadLength(data, position, offset, tag, out int length);
        if (length > data.Length - position)
        {
            throw Malformed(string.Create(
                CultureInfo.InvariantCulture,
                $"the value of tag {FormatTag(tag)} at offset {offset} has {length} bytes but only {data.Length - position} remain."));
        }

        valueOffset = position;
        return position + length;
    }

    private static int ReadTag(ReadOnlySpan<byte> data, int offset, out int tag)
    {
        byte first = data[offset];
        tag = first;
        int position = offset + 1;
        if ((first & 0x1F) != 0x1F)
        {
            return position;
        }

        for (int size = 2; size <= MaxTagSize; size++)
        {
            if (position == data.Length)
            {
                throw Malformed(string.Create(CultureInfo.InvariantCulture, $"the tag at offset {offset} is truncated."));
            }

            byte next = data[position++];
            tag = unchecked((tag << 8) | next);
            if ((next & 0x80) == 0)
            {
                return position;
            }
        }

        throw Malformed(string.Create(
            CultureInfo.InvariantCulture, $"the tag at offset {offset} is longer than {MaxTagSize} bytes."));
    }

    private static int ReadLength(ReadOnlySpan<byte> data, int position, int offset, int tag, out int length)
    {
        if (position == data.Length)
        {
            throw Malformed(string.Create(
                CultureInfo.InvariantCulture, $"tag {FormatTag(tag)} at offset {offset} has no length."));
        }

        byte first = data[position++];
        if (first < 0x80)
        {
            length = first;
            return position;
        }

        int count = first - 0x80;
        if (count is 0 or > MaxLengthBytes)
        {
            throw Malformed(string.Create(
                CultureInfo.InvariantCulture,
                $"tag {FormatTag(tag)} at offset {offset} has unsupported length byte 0x{first:X2}; only definite lengths of up to {MaxLengthBytes} length bytes are supported."));
        }

        if (count > data.Length - position)
        {
            throw Malformed(string.Create(
                CultureInfo.InvariantCulture, $"the length of tag {FormatTag(tag)} at offset {offset} is truncated."));
        }

        uint value = 0;
        foreach (byte b in data.Slice(position, count))
        {
            value = (value << 8) | b;
        }

        if (value > int.MaxValue)
        {
            throw Malformed(string.Create(
                CultureInfo.InvariantCulture,
                $"the length of tag {FormatTag(tag)} at offset {offset} is larger than {int.MaxValue} bytes."));
        }

        length = (int)value;
        return position + count;
    }

    /// <summary>Returns the number of bytes in <paramref name="tag"/>, checking that it is a well-formed tag.</summary>
    /// <exception cref="ArgumentException">The tag is malformed.</exception>
    internal static int GetTagSize(int tag)
    {
        uint value = unchecked((uint)tag);
        int size = value switch
        {
            <= 0xFF => 1,
            <= 0xFFFF => 2,
            <= 0xFF_FFFF => 3,
            _ => 4
        };

        if (!IsWellFormedTag(value, size))
        {
            throw new ArgumentException(
                $"Tag {FormatTag(tag)} is not a well-formed BER-TLV tag. A 1-byte tag must not have low 5 bits 0x1F; a longer tag starts with low 5 bits 0x1F, sets bit 8 in each middle byte and clears it in the last byte.",
                nameof(tag));
        }

        return size;
    }

    /// <summary>Returns the number of bytes in the shortest definite encoding of <paramref name="length"/>.</summary>
    internal static int GetLengthSize(int length) => length switch
    {
        < 0x80 => 1,
        <= 0xFF => 2,
        <= 0xFFFF => 3,
        <= 0xFF_FFFF => 4,
        _ => 5
    };

    /// <summary>Writes a tag of <paramref name="tagSize"/> bytes followed by a length of <paramref name="lengthSize"/> bytes.</summary>
    internal static void WriteHeader(Span<byte> destination, int tag, int tagSize, int length, int lengthSize)
    {
        for (int i = 0; i < tagSize; i++)
        {
            destination[i] = (byte)(tag >> ((tagSize - 1 - i) * 8));
        }

        WriteLength(destination[tagSize..], length, lengthSize);
    }

    /// <summary>Writes <paramref name="length"/> in exactly <paramref name="lengthSize"/> bytes.</summary>
    internal static void WriteLength(Span<byte> destination, int length, int lengthSize)
    {
        if (lengthSize == 1)
        {
            destination[0] = (byte)length;
            return;
        }

        destination[0] = (byte)(0x80 | (lengthSize - 1));
        for (int i = 1; i < lengthSize; i++)
        {
            destination[i] = (byte)(length >> ((lengthSize - 1 - i) * 8));
        }
    }

    private static bool IsWellFormedTag(uint tag, int size)
    {
        bool isMultiByteStart = ((tag >> ((size - 1) * 8)) & 0x1F) == 0x1F;
        if (size == 1)
        {
            return !isMultiByteStart;
        }

        if (!isMultiByteStart || (tag & 0x80) != 0)
        {
            return false;
        }

        for (int i = 1; i < size - 1; i++)
        {
            if (((tag >> (i * 8)) & 0x80) == 0)
            {
                return false;
            }
        }

        return true;
    }

    private static BadResponseException Malformed(string detail) => new("The TLV data is malformed: " + detail);
}