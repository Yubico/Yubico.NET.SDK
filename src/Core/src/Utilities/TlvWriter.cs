// Copyright 2026 Yubico AB
// Licensed under the Apache License, Version 2.0.

using System.Security.Cryptography;

namespace Yubico.YubiKit.Core.Utilities;

/// <summary>Writes ISO 7816-4 BER-TLV data objects into a buffer that it owns and clears.</summary>
/// <remarks>
///     <para>
///         Tags are passed as their raw big-endian bytes, 1 to 4 of them, for example 0x7C, 0x5F48 or 0x5FC105.
///         Lengths are always written in the shortest definite form.
///     </para>
///     <para>
///         The writer copies everything written into one array that it owns. When the array must grow, the writer
///         copies its content into a larger one and clears the old one; <see cref="Dispose"/> clears the current one.
///         Views from <see cref="WrittenSpan"/> and <see cref="WrittenMemory"/> therefore read zeros after the next
///         write that grows the buffer, and after <see cref="Dispose"/>. Use <see cref="Encode"/> for a copy that
///         you own. Buffers passed to the write methods stay owned by the caller and are not cleared.
///     </para>
///     <para>This type is not thread safe.</para>
/// </remarks>
public sealed class TlvWriter : IDisposable
{
    private const int InitialCapacity = 128;

    private byte[] _buffer;
    private int _length;
    private OpenScope[] _scopes = [];
    private int _scopeCount;
    private int _nextScopeId;
    private bool _isDisposed;

    /// <summary>Creates an empty writer.</summary>
    public TlvWriter() => _buffer = new byte[InitialCapacity];

    /// <summary>Creates a writer that holds one element.</summary>
    /// <param name="tag">The tag, as raw big-endian bytes.</param>
    /// <param name="value">The value. The writer copies it; the caller keeps ownership.</param>
    /// <remarks>If writing the element fails, the writer's buffer is cleared before the exception is thrown.</remarks>
    /// <exception cref="ArgumentException"><paramref name="tag"/> is not a well-formed tag.</exception>
    public TlvWriter(int tag, ReadOnlySpan<byte> value)
    {
        int size = TlvEncoding.GetTagSize(tag) + TlvEncoding.GetLengthSize(value.Length) + value.Length;
        _buffer = new byte[size];
        try
        {
            Write(tag, value);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Gets a view of the bytes written so far.</summary>
    /// <value>
    ///     A view of the writer's buffer, valid until the next write or <see cref="Dispose"/>; after either it can
    ///     read zeros.
    /// </value>
    /// <exception cref="InvalidOperationException">A scope from <see cref="PushNested"/> is still open.</exception>
    /// <exception cref="ObjectDisposedException">The writer has been disposed.</exception>
    public ReadOnlySpan<byte> WrittenSpan => WrittenMemory.Span;

    /// <summary>Gets a view of the bytes written so far.</summary>
    /// <value>
    ///     A view of the writer's buffer, valid until the next write or <see cref="Dispose"/>; after either it can
    ///     read zeros. Copy the bytes, or use <see cref="Encode"/>, to keep them longer.
    /// </value>
    /// <exception cref="InvalidOperationException">A scope from <see cref="PushNested"/> is still open.</exception>
    /// <exception cref="ObjectDisposedException">The writer has been disposed.</exception>
    public ReadOnlyMemory<byte> WrittenMemory
    {
        get
        {
            ThrowIfNotComplete();
            return new ReadOnlyMemory<byte>(_buffer, 0, _length);
        }
    }

    /// <summary>Writes one element: its tag, the length of <paramref name="value"/>, and the value.</summary>
    /// <param name="tag">The tag, as raw big-endian bytes.</param>
    /// <param name="value">The value. The writer copies it; the caller keeps ownership.</param>
    /// <exception cref="ArgumentException"><paramref name="tag"/> is not a well-formed tag.</exception>
    /// <exception cref="ObjectDisposedException">The writer has been disposed.</exception>
    public void Write(int tag, ReadOnlySpan<byte> value)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        int tagSize = TlvEncoding.GetTagSize(tag);
        int lengthSize = TlvEncoding.GetLengthSize(value.Length);
        int headerSize = tagSize + lengthSize;

        Span<byte> destination = Reserve(headerSize + value.Length, out byte[]? retired);
        TlvEncoding.WriteHeader(destination, tag, tagSize, value.Length, lengthSize);
        value.CopyTo(destination[headerSize..]);
        Clear(retired);
    }

    /// <summary>Writes a tag and a length, without a value.</summary>
    /// <param name="tag">The tag, as raw big-endian bytes.</param>
    /// <param name="length">The length to write. Must not be negative.</param>
    /// <remarks>
    ///     Use this for lists of tags and lengths, such as an OpenPGP 0x7F48 template, or write the value
    ///     afterward with <see cref="WriteRaw"/>. The writer does not check that a value of that length follows.
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="tag"/> is not a well-formed tag.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="length"/> is negative.</exception>
    /// <exception cref="ObjectDisposedException">The writer has been disposed.</exception>
    public void WriteHeader(int tag, int length)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        int tagSize = TlvEncoding.GetTagSize(tag);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        int lengthSize = TlvEncoding.GetLengthSize(length);

        Span<byte> destination = Reserve(tagSize + lengthSize, out byte[]? retired);
        TlvEncoding.WriteHeader(destination, tag, tagSize, length, lengthSize);
        Clear(retired);
    }

    /// <summary>Writes bytes unchanged, such as elements that are already encoded.</summary>
    /// <param name="bytes">The bytes to append. They are not checked. The writer copies them; the caller keeps ownership.</param>
    /// <exception cref="ObjectDisposedException">The writer has been disposed.</exception>
    public void WriteRaw(ReadOnlySpan<byte> bytes)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);

        // The old buffer is cleared only after the copy, because bytes can be a view of it.
        Span<byte> destination = Reserve(bytes.Length, out byte[]? retired);
        bytes.CopyTo(destination);
        Clear(retired);
    }

    /// <summary>Starts a constructed element whose value is everything written until the returned scope is disposed.</summary>
    /// <param name="tag">The tag, as raw big-endian bytes.</param>
    /// <returns>A scope that writes the element's length when disposed.</returns>
    /// <remarks>
    ///     <para>
    ///         Dispose the scope with a <see langword="using"/> statement. Scopes can be nested and must be closed in
    ///         reverse order. Disposing a scope that is already closed, or whose writer has been disposed, does
    ///         nothing.
    ///     </para>
    ///     <code>
    ///     using (writer.PushNested(0x7C))
    ///     {
    ///         writer.Write(0x82, challenge);
    ///     }
    ///     </code>
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="tag"/> is not a well-formed tag.</exception>
    /// <exception cref="ObjectDisposedException">The writer has been disposed.</exception>
    public Scope PushNested(int tag)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        int tagSize = TlvEncoding.GetTagSize(tag);

        // Reserve a one-byte length; Close widens it if the content needs a longer one.
        Span<byte> destination = Reserve(tagSize + 1, out byte[]? retired);
        TlvEncoding.WriteHeader(destination, tag, tagSize, 0, 1);
        Clear(retired);

        if (_scopeCount == _scopes.Length)
        {
            Array.Resize(ref _scopes, Math.Max(4, _scopes.Length * 2));
        }

        int id = ++_nextScopeId;
        _scopes[_scopeCount++] = new OpenScope(_length, id);
        return new Scope(this, _scopeCount, id);
    }

    /// <summary>Returns a copy of the bytes written so far.</summary>
    /// <returns>A new array that the caller owns. Clear it after use when it holds sensitive data.</returns>
    /// <exception cref="InvalidOperationException">A scope from <see cref="PushNested"/> is still open.</exception>
    /// <exception cref="ObjectDisposedException">The writer has been disposed.</exception>
    public byte[] Encode() => WrittenSpan.ToArray();

    /// <summary>Clears the writer's buffer and releases it.</summary>
    /// <remarks>
    ///     Views from <see cref="WrittenSpan"/> and <see cref="WrittenMemory"/> read zeros afterward. Arrays returned by
    ///     <see cref="Encode"/> are not affected. Calling this method more than once does nothing.
    /// </remarks>
    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        CryptographicOperations.ZeroMemory(_buffer);
        _buffer = [];
        _length = 0;
        _scopeCount = 0;
        _isDisposed = true;
    }

    private void Close(int depth, int id)
    {
        bool isOpen = !_isDisposed && depth <= _scopeCount && _scopes[depth - 1].Id == id;
        if (!isOpen)
        {
            return;
        }

        if (depth != _scopeCount)
        {
            throw new InvalidOperationException(
                "A TLV scope was closed while a scope started after it is still open. Close scopes from PushNested in reverse order.");
        }

        int contentStart = _scopes[--_scopeCount].ContentStart;
        int contentLength = _length - contentStart;
        int lengthSize = TlvEncoding.GetLengthSize(contentLength);
        if (lengthSize > 1)
        {
            // Shift the content right to make room for the longer length.
            _ = Reserve(lengthSize - 1, out byte[]? retired);
            Clear(retired);
            _buffer.AsSpan(contentStart, contentLength).CopyTo(_buffer.AsSpan(contentStart + lengthSize - 1));
        }

        TlvEncoding.WriteLength(_buffer.AsSpan(contentStart - 1), contentLength, lengthSize);
    }

    private void ThrowIfNotComplete()
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        if (_scopeCount != 0)
        {
            throw new InvalidOperationException(
                "The TLV data is incomplete because a scope from PushNested is still open. Dispose the scope first.");
        }
    }

    // Appends count bytes and returns them. When the buffer grows, the old one is returned in retired so the
    // caller can clear it after copying any input that is a view of it.
    private Span<byte> Reserve(int count, out byte[]? retired)
    {
        retired = null;
        if (count > Array.MaxLength - _length)
        {
            throw new InvalidOperationException("The TLV data would be larger than the largest supported array.");
        }

        int required = _length + count;
        if (required > _buffer.Length)
        {
            int capacity = (int)Math.Min(Array.MaxLength, Math.Max(2L * _buffer.Length, required));
            byte[] grown = new byte[capacity];
            _buffer.AsSpan(0, _length).CopyTo(grown);
            retired = _buffer;
            _buffer = grown;
        }

        Span<byte> destination = _buffer.AsSpan(_length, count);
        _length = required;
        return destination;
    }

    private static void Clear(byte[]? retired)
    {
        if (retired is not null)
        {
            CryptographicOperations.ZeroMemory(retired);
        }
    }

    private readonly record struct OpenScope(int ContentStart, int Id);

    /// <summary>An open constructed element started by <see cref="PushNested"/>.</summary>
    /// <remarks>Disposing the scope writes the element's length.</remarks>
    public readonly struct Scope : IDisposable
    {
        private readonly TlvWriter? _writer;
        private readonly int _depth;
        private readonly int _id;

        internal Scope(TlvWriter writer, int depth, int id)
        {
            _writer = writer;
            _depth = depth;
            _id = id;
        }

        /// <summary>Closes the constructed element by writing its length.</summary>
        /// <remarks>
        ///     Does nothing if the scope is already closed, was not returned by <see cref="PushNested"/>, or its writer
        ///     has been disposed.
        /// </remarks>
        /// <exception cref="InvalidOperationException">A scope started after this one is still open.</exception>
        public void Dispose() => _writer?.Close(_depth, _id);
    }
}