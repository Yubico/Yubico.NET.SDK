// Copyright 2026 Yubico AB
// Licensed under the Apache License, Version 2.0.

using System.Globalization;

namespace Yubico.YubiKit.Core.Utilities;

/// <summary>Reads ISO 7816-4 BER-TLV data objects from borrowed bytes without copying or allocating.</summary>
/// <remarks>
///     <para>
///         Use the <c>Read</c> methods to walk the elements in order, and the <c>Get</c> methods to look up one
///         element by tag. Lookups search the whole input, including elements already read, and do not move the
///         position. Neither kind of method looks inside constructed values; create a new reader over
///         <see cref="TlvElement.Value"/> to read nested elements.
///     </para>
///     <para>
///         Tags are 1 to 4 bytes. Lengths are definite: one byte from 0x00 to 0x7F, or 0x81 to 0x84 followed by
///         1 to 4 big-endian length bytes. Longer-than-needed long-form lengths, such as 0x81 0x05, are accepted.
///         Indefinite lengths (0x80), length bytes 0x85 to 0xFF, lengths over <see cref="int.MaxValue"/>, and
///         truncated tags, lengths or values throw <see cref="BadResponseException"/>. Exception messages name the
///         tag and byte offset, never value bytes.
///     </para>
///     <para>
///         The reader borrows its input and never copies, allocates or clears it. Every returned value is a slice of
///         that input. The caller owns the input and clears it after use when it holds sensitive data.
///     </para>
///     <para>
///         This is a <see langword="ref"/> struct: it cannot be stored in a field of a class or captured across an
///         <see langword="await"/>. Finish reading, and copy out what you need, before the next
///         <see langword="await"/>.
///     </para>
/// </remarks>
public ref struct TlvReader
{
    private readonly ReadOnlySpan<byte> _data;
    private readonly bool _allowDuplicateTags;
    private int _position;

    /// <summary>Creates a reader positioned at the first element of <paramref name="data"/>.</summary>
    /// <param name="data">The encoded elements. The reader borrows these bytes; the caller keeps ownership.</param>
    /// <param name="options">Options that control lookups by tag.</param>
    public TlvReader(ReadOnlySpan<byte> data, TlvReaderOptions options = default)
    {
        _data = data;
        _allowDuplicateTags = options.AllowDuplicateTags;
        _position = 0;
    }

    /// <summary>Reads the element at the current position and moves past it.</summary>
    /// <param name="element">The element read, or <see langword="default"/> when no data remains.</param>
    /// <returns><see langword="true"/> if an element was read; <see langword="false"/> at the end of the data.</returns>
    /// <remarks>Repeated tags are returned as they occur. The position does not move when this method throws.</remarks>
    /// <exception cref="BadResponseException">The element at the current position is malformed.</exception>
    public bool TryRead(out TlvElement element)
    {
        if (_position == _data.Length)
        {
            element = default;
            return false;
        }

        element = ReadAt(_data, _position, out int end);
        _position = end;
        return true;
    }

    /// <summary>Reads the element at the current position, which must have the expected tag, and moves past it.</summary>
    /// <param name="expectedTag">The tag the element must have, as raw big-endian bytes.</param>
    /// <returns>The element's value, a slice of the input.</returns>
    /// <remarks>The position does not move when this method throws.</remarks>
    /// <exception cref="BadResponseException">
    ///     No data remains, the element has a different tag, or the element is malformed.
    /// </exception>
    public ReadOnlySpan<byte> ReadValue(int expectedTag)
    {
        if (_position == _data.Length)
        {
            throw new BadResponseException(string.Create(
                CultureInfo.InvariantCulture,
                $"The TLV data ended at offset {_position}, before the expected tag {TlvEncoding.FormatTag(expectedTag)}."));
        }

        TlvElement element = ReadAt(_data, _position, out int end);
        if (element.Tag != expectedTag)
        {
            throw new BadResponseException(string.Create(
                CultureInfo.InvariantCulture,
                $"The TLV data has tag {TlvEncoding.FormatTag(element.Tag)} at offset {_position} where tag {TlvEncoding.FormatTag(expectedTag)} was expected."));
        }

        _position = end;
        return element.Value;
    }

    /// <summary>Checks that every byte of the input has been read.</summary>
    /// <exception cref="BadResponseException">Bytes remain after the current position.</exception>
    public readonly void ThrowIfNotEmpty()
    {
        if (_position != _data.Length)
        {
            throw new BadResponseException(string.Create(
                CultureInfo.InvariantCulture,
                $"The TLV data has {_data.Length - _position} unexpected bytes at offset {_position}."));
        }
    }

    /// <summary>Looks up the element with the given tag anywhere in the input.</summary>
    /// <param name="tag">The tag to look up, as raw big-endian bytes.</param>
    /// <param name="value">The element's value, a slice of the input; empty when the tag is absent.</param>
    /// <returns>
    ///     <see langword="true"/> if the tag occurs, even with an empty value; <see langword="false"/> if it does not.
    /// </returns>
    /// <remarks>
    ///     The whole input is checked, so malformed data anywhere throws even when the tag occurs before it. When the
    ///     tag occurs more than once, this method throws unless <see cref="TlvReaderOptions.AllowDuplicateTags"/> is
    ///     set, in which case the last occurrence is returned. Repeats of other tags are not checked. The position does
    ///     not move.
    /// </remarks>
    /// <exception cref="BadResponseException">
    ///     The input is malformed, or the tag occurs more than once and duplicates are not allowed.
    /// </exception>
    public readonly bool TryGetValue(int tag, out ReadOnlySpan<byte> value)
    {
        value = default;
        bool isFound = false;
        int offset = 0;
        while (offset < _data.Length)
        {
            int end = TlvEncoding.ReadElement(_data, offset, out int elementTag, out int valueOffset);
            if (elementTag == tag)
            {
                if (isFound && !_allowDuplicateTags)
                {
                    throw new BadResponseException(string.Create(
                        CultureInfo.InvariantCulture,
                        $"The TLV data has tag {TlvEncoding.FormatTag(tag)} more than once; it occurs again at offset {offset}."));
                }

                value = _data[valueOffset..end];
                isFound = true;
            }

            offset = end;
        }

        return isFound;
    }

    /// <summary>Looks up the element with the given tag anywhere in the input; the tag must occur.</summary>
    /// <param name="tag">The tag to look up, as raw big-endian bytes.</param>
    /// <returns>The element's value, a slice of the input.</returns>
    /// <remarks>
    ///     The rules of <see cref="TryGetValue(int, out ReadOnlySpan{byte})"/> apply. The position does not move.
    /// </remarks>
    /// <exception cref="BadResponseException">
    ///     The tag does not occur, the input is malformed, or the tag occurs more than once and duplicates are not
    ///     allowed.
    /// </exception>
    public readonly ReadOnlySpan<byte> GetValue(int tag) =>
        TryGetValue(tag, out ReadOnlySpan<byte> value)
            ? value
            : throw new BadResponseException(
                $"The TLV data does not have the required tag {TlvEncoding.FormatTag(tag)}.");

    private static TlvElement ReadAt(ReadOnlySpan<byte> data, int offset, out int end)
    {
        end = TlvEncoding.ReadElement(data, offset, out int tag, out int valueOffset);
        return new TlvElement(tag, data[offset..end], valueOffset - offset);
    }
}