// Copyright 2026 Yubico AB
// Licensed under the Apache License, Version 2.0.

using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Yubico.YubiKit.Core.Utilities;

/// <summary>Encodes and decodes Yubico ModHex text, the keyboard-layout-independent hexadecimal used by Yubico OTP.</summary>
/// <remarks>
///     The string and array overloads allocate only their result; the span overloads write to caller-owned
///     storage and allocate nothing. ModHex replaces the hexadecimal digits 0-F with <c>cbdefghijklnrtuv</c> and writes each byte's high
///     nibble first. Encoding writes lowercase text. Decoding accepts ASCII upper and lower case; it rejects
///     an odd character count and every other character, including spaces. Empty text is valid.
/// </remarks>
public static class ModHex
{
    private const string Alphabet = "cbdefghijklnrtuv";

    /// <summary>Encodes bytes as lowercase ModHex text.</summary>
    /// <param name="data">The borrowed bytes to encode.</param>
    /// <returns>The encoded text, two characters per byte.</returns>
    /// <remarks>The borrowed bytes are never modified, and no intermediate copy of the text is created.</remarks>
    /// <exception cref="OverflowException">The encoded length exceeds <see cref="int.MaxValue" />.</exception>
    public static string Encode(ReadOnlySpan<byte> data)
    {
        int length = checked(data.Length * 2);
        if (length == 0) { return string.Empty; }

        return string.Create(length, data, static (text, bytes) => EncodeCore(bytes, text));
    }

    /// <summary>Encodes bytes as lowercase ModHex text into caller-owned storage.</summary>
    /// <param name="data">The borrowed bytes to encode.</param>
    /// <param name="destination">The output buffer, which must not overlap <paramref name="data" />; unused characters are unchanged on success.</param>
    /// <returns>The number of characters written, two per byte.</returns>
    /// <remarks>
    ///     Admission rejects overlapping storage and a destination whose byte length exceeds
    ///     <see cref="int.MaxValue" /> before encoding, leaving both spans unchanged. A destination that is too
    ///     small is cleared before the exception is thrown. The borrowed bytes are never modified.
    /// </remarks>
    /// <exception cref="ArgumentException">The spans overlap, or the destination is too small.</exception>
    /// <exception cref="OverflowException">The destination's length in bytes exceeds <see cref="int.MaxValue" />.</exception>
    public static int Encode(ReadOnlySpan<byte> data, Span<char> destination)
    {
        if (data.Overlaps(MemoryMarshal.AsBytes(destination)))
        {
            throw new ArgumentException("ModHex destination must not overlap the data.", nameof(destination));
        }

        if ((long)data.Length * 2 > destination.Length)
        {
            destination.Clear();
            throw new ArgumentException("ModHex destination is too small.", nameof(destination));
        }

        return EncodeCore(data, destination);
    }

    /// <summary>Decodes ModHex text into independently owned storage.</summary>
    /// <param name="encoded">The borrowed encoded text.</param>
    /// <returns>The decoded bytes. The caller must clear them when they contain secret material.</returns>
    /// <exception cref="FormatException">The text has an invalid character or an odd length.</exception>
    /// <exception cref="OverflowException">The encoded text's byte length exceeds <see cref="int.MaxValue" />.</exception>
    public static byte[] Decode(ReadOnlySpan<char> encoded)
    {
        byte[] result = new byte[encoded.Length / 2];
        Decode(encoded, result); // The span overload clears result on decoding failure.
        return result;
    }

    /// <summary>Decodes ModHex text into caller-owned storage and returns the number of bytes written.</summary>
    /// <param name="encoded">The borrowed encoded text.</param>
    /// <param name="destination">The output buffer, which must not overlap the encoded text's bytes; unused bytes are unchanged on success.</param>
    /// <returns>The number of decoded bytes written.</returns>
    /// <remarks>
    ///     Admission rejects overlapping storage or an encoded byte length exceeding <see cref="int.MaxValue" />
    ///     before decoding, leaving both spans unchanged. Once admitted,
    ///     any decoding failure clears the entire destination, including any partially decoded prefix and unused
    ///     tail. The borrowed text is never modified. On success, the caller owns the output and must clear
    ///     secret material after use.
    /// </remarks>
    /// <exception cref="ArgumentException">The spans overlap, or the destination is too small.</exception>
    /// <exception cref="FormatException">The text has an invalid character or an odd length.</exception>
    /// <exception cref="OverflowException">The encoded text's byte length exceeds <see cref="int.MaxValue" />.</exception>
    public static int Decode(ReadOnlySpan<char> encoded, Span<byte> destination)
    {
        // Keep admission outside cleanup: clearing an overlapping destination would modify borrowed text.
        if (MemoryMarshal.AsBytes(encoded).Overlaps(destination))
        {
            throw new ArgumentException("ModHex destination must not overlap encoded text.", nameof(destination));
        }

        try { return DecodeCore(encoded, destination); }
        catch
        {
            CryptographicOperations.ZeroMemory(destination);
            throw;
        }
    }

    private static int EncodeCore(ReadOnlySpan<byte> data, Span<char> destination)
    {
        int written = 0;
        foreach (byte value in data)
        {
            destination[written++] = Alphabet[value >> 4];
            destination[written++] = Alphabet[value & 0x0F];
        }

        return written;
    }

    private static int DecodeCore(ReadOnlySpan<char> encoded, Span<byte> destination)
    {
        if (encoded.Length % 2 != 0)
        {
            throw new FormatException("Invalid ModHex length.");
        }

        int length = encoded.Length / 2;
        for (int i = 0; i < length; i++)
        {
            int high = DecodeSymbol(encoded[2 * i]);
            int low = DecodeSymbol(encoded[(2 * i) + 1]);
            if (high < 0 || low < 0)
            {
                throw new FormatException("Invalid ModHex character.");
            }

            if (i == destination.Length)
            {
                throw new ArgumentException("ModHex destination is too small.", nameof(destination));
            }

            destination[i] = (byte)((high << 4) | low);
        }

        return length;
    }

    private static int DecodeSymbol(char value)
    {
        char lower = value is >= 'A' and <= 'Z' ? (char)(value | 0x20) : value;
        return lower > 0x7F ? -1 : Alphabet.IndexOf(lower);
    }
}