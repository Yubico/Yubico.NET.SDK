// Copyright 2026 Yubico AB
// Licensed under the Apache License, Version 2.0.

using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Yubico.YubiKit.Core.Utilities;

/// <summary>Encodes and decodes RFC 4648 Base32 text.</summary>
/// <remarks>
///     The string and array overloads allocate only their result; the span overloads write to caller-owned
///     storage and allocate nothing. Encoding writes the uppercase alphabet with zero unused bits and, by
///     default, '=' padding.
///     Decoding accepts ASCII upper/lower case, ignores literal ASCII spaces, and accepts either complete padding
///     or no padding. Unused bits in the last symbol are ignored, not required to be zero. Empty text is valid.
///     Other whitespace, impossible terminal symbol counts, and incomplete or embedded padding are rejected.
/// </remarks>
public static class Base32
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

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

    /// <summary>Encodes bytes as Base32 text.</summary>
    /// <param name="data">The borrowed bytes to encode.</param>
    /// <param name="includePadding"><see langword="true" /> to pad the text with '=' to a multiple of 8 characters.</param>
    /// <returns>The encoded text.</returns>
    /// <remarks>The borrowed bytes are never modified, and no intermediate copy of the text is created.</remarks>
    /// <exception cref="OverflowException">The encoded length exceeds <see cref="int.MaxValue" />.</exception>
#pragma warning disable RS0026 // The allocating and destination-writing overloads differ by the required destination, so the shared optional flag cannot make a call ambiguous.
    public static string Encode(ReadOnlySpan<byte> data, bool includePadding = true)
#pragma warning restore RS0026
    {
        int length = GetEncodedLength(data.Length, includePadding);
        if (length == 0) { return string.Empty; }

        // The length already includes any padding, so filling the remainder with '=' pads exactly.
        return string.Create(length, data, static (text, bytes) =>
        {
            int written = EncodeCore(bytes, text, includePadding: false);
            text[written..].Fill('=');
        });
    }

    /// <summary>Encodes bytes as Base32 text into caller-owned storage.</summary>
    /// <param name="data">The borrowed bytes to encode.</param>
    /// <param name="destination">The output buffer, which must not overlap <paramref name="data" />; characters after the returned length are unchanged on success.</param>
    /// <param name="includePadding"><see langword="true" /> to pad the text with '=' to a multiple of 8 characters.</param>
    /// <returns>The number of characters written; see <see cref="GetEncodedLength" />.</returns>
    /// <remarks>
    ///     Admission rejects overlapping storage, a destination whose byte length exceeds
    ///     <see cref="int.MaxValue" />, and an encoded length exceeding <see cref="int.MaxValue" /> before
    ///     encoding, leaving both spans unchanged. A destination that is too small is cleared before the
    ///     exception is thrown. The borrowed bytes are never modified.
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

        return EncodeCore(data, destination, includePadding);
    }

    private static int EncodeCore(ReadOnlySpan<byte> data, Span<char> destination, bool includePadding)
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

        if (includePadding)
        {
            while (written % 8 != 0) { destination[written++] = '='; }
        }

        return written;
    }

    /// <summary>Decodes Base32 text into independently owned storage.</summary>
    /// <param name="encoded">The borrowed encoded text.</param>
    /// <returns>The decoded bytes. The caller must clear them when they contain secret material.</returns>
    /// <exception cref="FormatException">The text has invalid characters, length, or padding.</exception>
    /// <exception cref="OverflowException">The encoded text's byte length exceeds <see cref="int.MaxValue" />.</exception>
    public static byte[] Decode(ReadOnlySpan<char> encoded)
    {
        int symbols = 0;
        foreach (char c in encoded)
        {
            if (c is not (' ' or '=')) { symbols++; }
        }

        byte[] result = new byte[(int)((long)symbols * 5 / 8)];
        Decode(encoded, result); // The span overload clears result on decoding failure.
        return result;
    }

    /// <summary>Decodes Base32 text into caller-owned storage and returns the number of bytes written.</summary>
    /// <param name="encoded">The borrowed encoded text.</param>
    /// <param name="destination">The output buffer, which must not overlap the encoded text's bytes; unused bytes are unchanged on success.</param>
    /// <returns>The number of decoded bytes written.</returns>
    /// <remarks>
    ///     Admission rejects overlapping storage or an encoded byte length exceeding <see cref="int.MaxValue" />
    ///     before decoding, leaving both spans unchanged. Once admitted, any decoding failure clears the entire
    ///     destination, including any partially decoded prefix and unused tail. The borrowed text is never modified.
    ///     On success, the caller owns the output and must clear secret material after use.
    /// </remarks>
    /// <exception cref="ArgumentException">The spans overlap, or the destination is too small.</exception>
    /// <exception cref="FormatException">The text has invalid characters, length, or padding.</exception>
    /// <exception cref="OverflowException">The encoded text's byte length exceeds <see cref="int.MaxValue" />.</exception>
    public static int Decode(ReadOnlySpan<char> encoded, Span<byte> destination)
    {
        // Keep admission outside cleanup: clearing an overlapping destination would modify borrowed text.
        if (MemoryMarshal.AsBytes(encoded).Overlaps(destination))
        {
            throw new ArgumentException("Base32 destination must not overlap encoded text.", nameof(destination));
        }

        try { return DecodeCore(encoded, destination); }
        catch
        {
            CryptographicOperations.ZeroMemory(destination);
            throw;
        }
    }

    private static int DecodeCore(ReadOnlySpan<char> encoded, Span<byte> destination)
    {
        int symbols = 0, padding = 0, buffer = 0, bits = 0, written = 0;
        foreach (char c in encoded)
        {
            if (c == ' ') { continue; }
            if (c == '=') { padding++; continue; }
            int value = DecodeSymbol(c);
            if (padding != 0 || value < 0)
            {
                throw new FormatException("Invalid Base32 character or padding.");
            }

            symbols++;
            buffer = (buffer << 5) | value;
            bits += 5;
            if (bits >= 8)
            {
                if (written == destination.Length)
                {
                    throw new ArgumentException("Base32 destination is too small.", nameof(destination));
                }

                bits -= 8;
                destination[written++] = (byte)(buffer >> bits);
                buffer &= (1 << bits) - 1;
            }
        }

        ValidateTerminalLength(symbols, padding);
        return written;
    }

    private static void ValidateTerminalLength(int symbols, int padding)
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
        if (requiredPadding < 0 || (padding != 0 && padding != requiredPadding))
        {
            throw new FormatException("Invalid Base32 terminal length or padding.");
        }
    }

    private static int DecodeSymbol(char value) => value switch
    {
        >= 'A' and <= 'Z' => value - 'A',
        >= 'a' and <= 'z' => value - 'a',
        >= '2' and <= '7' => value - '2' + 26,
        _ => -1
    };
}