// Copyright 2026 Yubico AB
// Licensed under the Apache License, Version 2.0.

using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Yubico.YubiKit.Core.Utilities;

/// <summary>Encodes and decodes RFC 4648 Base32 text.</summary>
/// <remarks>
///     After initialization, successful string and array calls allocate only their result. The destination overloads
///     allocate nothing on success, and <see cref="TryDecode" /> also allocates nothing when it returns
///     <see langword="false" />. Use a destination buffer to clear sensitive output after use.
///     Encoding writes uppercase letters with zero unused bits and, by default, '=' padding.
///     Decoding accepts ASCII upper/lower case, ignores literal ASCII spaces, and accepts either complete padding
///     or no padding. Unused bits in the last symbol are ignored, not required to be zero. Empty text is valid.
///     Other whitespace, impossible terminal symbol counts, and incomplete or embedded padding are rejected.
/// </remarks>
public static class Base32
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
    private const string InvalidPaddingMessage =
        "End Base32 text with 2, 4, 5, 7 or 8 symbols in the final group. Omit padding or complete the group with '='.";

    private enum DecodeError { None, InvalidSymbol, InvalidPadding, DestinationTooSmall }

    /// <summary>Gets the number of Base32 characters that encode a given number of bytes.</summary>
    /// <param name="byteCount">The number of bytes to encode.</param>
    /// <param name="includePadding"><see langword="true" /> to count '=' padding to a multiple of 8 characters.</param>
    /// <returns>The encoded length in characters.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="byteCount" /> is negative.</exception>
    /// <exception cref="OverflowException">The encoded length exceeds <see cref="int.MaxValue" />.</exception>
    public static int GetEncodedLength(int byteCount, bool includePadding = true)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(byteCount);
        long length = includePadding ? ((byteCount + 4L) / 5) * 8 : ((byteCount * 8L) + 4) / 5;
        return checked((int)length);
    }

    /// <summary>Gets an upper bound on the number of bytes decoded from Base32 text.</summary>
    /// <param name="charCount">The number of characters, including spaces and padding.</param>
    /// <returns>Five times the character count divided by eight, rounded down. Spaces and padding can reduce the actual count.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="charCount" /> is negative.</exception>
    public static int GetMaxDecodedLength(int charCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(charCount);
        return (int)(charCount * 5L / 8);
    }

    /// <summary>Encodes bytes as Base32 text.</summary>
    /// <param name="data">The borrowed bytes to encode.</param>
    /// <param name="includePadding"><see langword="true" /> to pad the text with '=' to a multiple of 8 characters.</param>
    /// <returns>The encoded text.</returns>
    /// <remarks>Use the destination overload for secrets. The returned string cannot be cleared.</remarks>
    /// <exception cref="OverflowException">The encoded length exceeds <see cref="int.MaxValue" />.</exception>
#pragma warning disable RS0026 // Both overloads default to padded output. Encode(data, default) is ambiguous; name includePadding or destination.
    public static string Encode(ReadOnlySpan<byte> data, bool includePadding = true)
#pragma warning restore RS0026
    {
        int length = GetEncodedLength(data.Length, includePadding);
        if (length == 0) { return string.Empty; }

        return string.Create(length, data, static (text, bytes) => EncodeCore(bytes, text));
    }

    /// <summary>Encodes bytes as Base32 text into caller-owned storage.</summary>
    /// <param name="data">The borrowed bytes to encode.</param>
    /// <param name="destination">The output buffer, which must not overlap <paramref name="data" />; characters after the returned length are unchanged on success.</param>
    /// <param name="includePadding"><see langword="true" /> to pad the text with '=' to a multiple of 8 characters.</param>
    /// <returns>The number of characters written; see <see cref="GetEncodedLength" />.</returns>
    /// <remarks>
    ///     Overlap or overflow leaves both spans unchanged. A short destination is cleared in full.
    ///     Clear sensitive output after use.
    /// </remarks>
    /// <exception cref="ArgumentException">The spans overlap, or the destination is too small.</exception>
    /// <exception cref="OverflowException">
    ///     The encoded length, or the destination's length in bytes, exceeds <see cref="int.MaxValue" />.
    /// </exception>
#pragma warning disable RS0026 // See the allocating overload.
    public static int Encode(ReadOnlySpan<byte> data, Span<char> destination, bool includePadding = true)
#pragma warning restore RS0026
    {
        if (data.Overlaps(MemoryMarshal.AsBytes(destination)))
        {
            throw new ArgumentException("Base32 destination must not overlap the data.", nameof(destination));
        }

        int length = GetEncodedLength(data.Length, includePadding);
        if (length > destination.Length)
        {
            destination.Clear();
            throw new ArgumentException("Base32 destination is too small.", nameof(destination));
        }

        EncodeCore(data, destination[..length]);
        return length;
    }

    private static void EncodeCore(ReadOnlySpan<byte> data, Span<char> destination)
    {
        int buffer = 0, bits = 0, written = 0;
        foreach (byte value in data)
        {
            buffer = (buffer << 8) | value;
            bits += 8;
            while (bits >= 5)
            {
                bits -= 5;
                destination[written++] = Alphabet[(buffer >> bits) & 0x1F];
            }

            buffer &= (1 << bits) - 1;
        }

        if (bits > 0)
        {
            destination[written++] = Alphabet[(buffer << (5 - bits)) & 0x1F];
        }

        // Both callers pass the exact output length, including any requested padding.
        destination[written..].Fill('=');
    }

    /// <summary>Decodes Base32 text into independently owned storage.</summary>
    /// <param name="encoded">The borrowed encoded text.</param>
    /// <returns>The decoded bytes. The caller must clear them when they contain secret material.</returns>
    /// <exception cref="FormatException">The text has invalid characters, length, or padding.</exception>
    /// <exception cref="OverflowException">The encoded text's byte length exceeds <see cref="int.MaxValue" />.</exception>
    public static byte[] Decode(ReadOnlySpan<char> encoded)
    {
        _ = MemoryMarshal.AsBytes(encoded); // Check the byte length before scanning or allocating.
        int symbols = 0, padding = 0;
        foreach (char c in encoded)
        {
            if (c == ' ') { continue; }
            if (c == '=') { padding++; continue; }
            if (padding != 0) { throw new FormatException(InvalidPaddingMessage); }
            symbols++;
        }

        if (!HasValidLength(symbols, padding)) { throw new FormatException(InvalidPaddingMessage); }

        byte[] result = new byte[GetMaxDecodedLength(symbols)];
        Decode(encoded, result);
        return result;
    }

    /// <summary>Decodes Base32 text into caller-owned storage and returns the number of bytes written.</summary>
    /// <param name="encoded">The borrowed encoded text.</param>
    /// <param name="destination">The output buffer, which must not overlap the encoded text's bytes; unused bytes are unchanged on success.</param>
    /// <returns>The number of decoded bytes written.</returns>
    /// <remarks>
    ///     Overlap or overflow leaves both spans unchanged. Invalid text or a short destination clears the
    ///     entire destination. Clear sensitive output after use.
    /// </remarks>
    /// <exception cref="ArgumentException">The spans overlap, or the destination is too small.</exception>
    /// <exception cref="FormatException">The text has invalid characters, length, or padding.</exception>
    /// <exception cref="OverflowException">The encoded text's byte length exceeds <see cref="int.MaxValue" />.</exception>
    public static int Decode(ReadOnlySpan<char> encoded, Span<byte> destination)
    {
        DecodeError error = DecodeCore(encoded, destination, out int written);
        return error switch
        {
            DecodeError.None => written,
            DecodeError.DestinationTooSmall => throw new ArgumentException("Base32 destination is too small.", nameof(destination)),
            DecodeError.InvalidPadding => throw new FormatException(InvalidPaddingMessage),
            _ => throw new FormatException("Use Base32 letters A-Z or a-z, digits 2-7, spaces and optional trailing '=' padding.")
        };
    }

    /// <summary>Attempts to decode Base32 text into caller-owned storage.</summary>
    /// <param name="encoded">The borrowed text. Empty text is valid.</param>
    /// <param name="destination">A separate output buffer. Use <see cref="GetMaxDecodedLength" /> to size it.</param>
    /// <param name="bytesWritten">The number of bytes written on success, or zero on failure.</param>
    /// <returns><see langword="false" /> for invalid text or insufficient space; otherwise <see langword="true" />.</returns>
    /// <remarks>
    ///     Success preserves unused bytes. Clear sensitive output after use. A <see langword="false" /> result
    ///     clears the entire destination. Overlap or overflow leaves both spans unchanged.
    /// </remarks>
    /// <exception cref="ArgumentException">The spans overlap.</exception>
    /// <exception cref="OverflowException">The encoded text's byte length exceeds <see cref="int.MaxValue" />.</exception>
    public static bool TryDecode(ReadOnlySpan<char> encoded, Span<byte> destination, out int bytesWritten) =>
        DecodeCore(encoded, destination, out bytesWritten) == DecodeError.None;

    private static DecodeError DecodeCore(ReadOnlySpan<char> encoded, Span<byte> destination, out int bytesWritten)
    {
        if (MemoryMarshal.AsBytes(encoded).Overlaps(destination))
        {
            throw new ArgumentException("Base32 destination must not overlap encoded text.", nameof(destination));
        }

        DecodeError error = DecodeSymbols(encoded, destination, out bytesWritten);
        if (error != DecodeError.None)
        {
            CryptographicOperations.ZeroMemory(destination);
        }

        return error;
    }

    private static DecodeError DecodeSymbols(ReadOnlySpan<char> encoded, Span<byte> destination, out int bytesWritten)
    {
        bytesWritten = 0;
        int symbols = 0, padding = 0, buffer = 0, bits = 0, written = 0;
        foreach (char c in encoded)
        {
            if (c == ' ') { continue; }
            if (c == '=') { padding++; continue; }
            int value = DecodeSymbol(c);
            if (padding != 0) { return DecodeError.InvalidPadding; }
            if (value < 0) { return DecodeError.InvalidSymbol; }

            symbols++;
            buffer = (buffer << 5) | value;
            bits += 5;
            if (bits >= 8)
            {
                if (written == destination.Length)
                {
                    return DecodeError.DestinationTooSmall;
                }

                bits -= 8;
                destination[written++] = (byte)(buffer >> bits);
                buffer &= (1 << bits) - 1;
            }
        }

        if (!HasValidLength(symbols, padding)) { return DecodeError.InvalidPadding; }
        bytesWritten = written;
        return DecodeError.None;
    }

    private static bool HasValidLength(int symbols, int padding)
    {
        int requiredPadding = (symbols % 8) switch
        {
            0 => 0,
            2 => 6,
            4 => 4,
            5 => 3,
            7 => 1,
            _ => -1
        };
        return requiredPadding >= 0 && (padding == 0 || padding == requiredPadding);
    }

    private static int DecodeSymbol(char value) => value switch
    {
        >= 'A' and <= 'Z' => value - 'A',
        >= 'a' and <= 'z' => value - 'a',
        >= '2' and <= '7' => value - '2' + 26,
        _ => -1
    };
}