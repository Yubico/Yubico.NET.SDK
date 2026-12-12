// Copyright 2026 Yubico AB
// Licensed under the Apache License, Version 2.0.

namespace Yubico.YubiKit.Core.Utilities;

/// <summary>One BER-TLV data object returned by <see cref="TlvReader.TryRead(out TlvElement)"/>.</summary>
/// <remarks>
///     The element borrows the reader's input: <see cref="Value"/> and <see cref="EncodedValue"/> are slices of it,
///     not copies, and are valid only while that input is unchanged. Clearing the input clears them.
/// </remarks>
public readonly ref struct TlvElement
{
    private readonly ReadOnlySpan<byte> _encoded;
    private readonly int _valueOffset;

    internal TlvElement(int tag, ReadOnlySpan<byte> encoded, int valueOffset)
    {
        Tag = tag;
        _encoded = encoded;
        _valueOffset = valueOffset;
    }

    /// <summary>Gets the tag as its raw big-endian bytes, for example 0x7C, 0x5F48 or 0x5FC105.</summary>
    /// <value>
    ///     The 1 to 4 tag bytes. A 4-byte tag whose first byte is 0x80 or greater is a negative number.
    /// </value>
    public int Tag { get; }

    /// <summary>Gets the value bytes, without the tag and length.</summary>
    /// <value>A slice of the reader's input. Empty when the length is zero.</value>
    public ReadOnlySpan<byte> Value => _encoded[_valueOffset..];

    /// <summary>Gets the complete encoded element: its tag, length and value bytes.</summary>
    /// <value>A slice of the reader's input, with the length encoded exactly as it was in the input.</value>
    public ReadOnlySpan<byte> EncodedValue => _encoded;
}