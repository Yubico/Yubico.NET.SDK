// Copyright 2026 Yubico AB
// Licensed under the Apache License, Version 2.0.

using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Yubico.YubiKit.Core.Utilities;

/// <summary>Encodes and decodes ModHex, the hexadecimal alphabet used by Yubico OTP.</summary>
/// <remarks>
///     After initialization, successful string and array calls allocate only their result. The destination overloads
///     allocate nothing on success, and <see cref="TryDecode" /> also allocates nothing when it returns
///     <see langword="false" />. Use a destination buffer to clear sensitive output after use.
///     ModHex replaces the hexadecimal digits 0-F with <c>cbdefghijklnrtuv</c> and writes each byte's high
///     nibble first. Encoding writes lowercase text. Decoding accepts ASCII upper and lower case; it rejects
///     an odd character count and every other character, including spaces. Empty text is valid.
/// </remarks>
public static class ModHex
{
    private const string Alphabet = "cbdefghijklnrtuv";
    private const string InvalidLengthMessage = "ModHex length must be even.";

    private enum DecodeError { None, InvalidSymbol, InvalidLength, DestinationTooSmall }

    /// <summary>Gets the number of ModHex characters needed to encode the given byte count.</summary>
    /// <param name="byteCount">The number of bytes to encode.</param>
    /// <returns>Twice the byte count.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="byteCount" /> is negative.</exception>
    /// <exception cref="OverflowException">The encoded length exceeds <see cref="int.MaxValue" />.</exception>
    public static int GetEncodedLength(int byteCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(byteCount);
        return checked(byteCount * 2);
    }

    /// <summary>Gets an upper bound on the number of bytes decoded from ModHex text.</summary>
    /// <param name="charCount">The number of characters.</param>
    /// <returns>Half the character count, rounded down. Decoding requires an even count.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="charCount" /> is negative.</exception>
    public static int GetMaxDecodedLength(int charCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(charCount);
        return charCount / 2;
    }

    /// <summary>Encodes bytes as lowercase ModHex text.</summary>
    /// <param name="data">The borrowed bytes to encode.</param>
    /// <returns>The encoded text, two characters per byte.</returns>
    /// <remarks>Use the destination overload for secrets. The returned string cannot be cleared.</remarks>
    /// <exception cref="OverflowException">The encoded length exceeds <see cref="int.MaxValue" />.</exception>
    public static string Encode(ReadOnlySpan<byte> data)
    {
        int length = GetEncodedLength(data.Length);
        if (length == 0) { return string.Empty; }

        return string.Create(length, data, static (text, bytes) => EncodeCore(bytes, text));
    }

    /// <summary>Encodes bytes as lowercase ModHex text into caller-owned storage.</summary>
    /// <param name="data">The borrowed bytes to encode.</param>
    /// <param name="destination">The output buffer, which must not overlap <paramref name="data" />; unused characters are unchanged on success.</param>
    /// <returns>The number of characters written, two per byte.</returns>
    /// <remarks>
    ///     Overlap or overflow leaves both spans unchanged. A short destination is cleared in full.
    ///     Clear sensitive output after use.
    /// </remarks>
    /// <exception cref="ArgumentException">The spans overlap, or the destination is too small.</exception>
    /// <exception cref="OverflowException">
    ///     The encoded character count or the destination's length in bytes exceeds <see cref="int.MaxValue" />.
    /// </exception>
    public static int Encode(ReadOnlySpan<byte> data, Span<char> destination)
    {
        if (data.Overlaps(MemoryMarshal.AsBytes(destination)))
        {
            throw new ArgumentException("ModHex destination must not overlap the data.", nameof(destination));
        }

        EnsureEncodingCapacity(data.Length, destination);
        return EncodeCore(data, destination);
    }

    internal static void EnsureEncodingCapacity(int byteCount, Span<char> destination)
    {
        if (GetEncodedLength(byteCount) > destination.Length)
        {
            destination.Clear();
            throw new ArgumentException("ModHex destination is too small.", nameof(destination));
        }
    }

    /// <summary>Decodes ModHex text into independently owned storage.</summary>
    /// <param name="encoded">The borrowed encoded text.</param>
    /// <returns>The decoded bytes. The caller must clear them when they contain secret material.</returns>
    /// <exception cref="FormatException">The text has an invalid character or an odd length.</exception>
    /// <exception cref="OverflowException">The encoded text's byte length exceeds <see cref="int.MaxValue" />.</exception>
    public static byte[] Decode(ReadOnlySpan<char> encoded)
    {
        _ = MemoryMarshal.AsBytes(encoded); // Check the byte length before allocating.
        if (encoded.Length % 2 != 0) { throw new FormatException(InvalidLengthMessage); }

        byte[] result = new byte[GetMaxDecodedLength(encoded.Length)];
        Decode(encoded, result);
        return result;
    }

    /// <summary>Decodes ModHex text into caller-owned storage and returns the number of bytes written.</summary>
    /// <param name="encoded">The borrowed encoded text.</param>
    /// <param name="destination">The output buffer, which must not overlap the encoded text's bytes; unused bytes are unchanged on success.</param>
    /// <returns>The number of decoded bytes written.</returns>
    /// <remarks>
    ///     Overlap or overflow leaves both spans unchanged. Invalid text or a short destination clears the
    ///     entire destination. Clear sensitive output after use.
    /// </remarks>
    /// <exception cref="ArgumentException">The spans overlap, or the destination is too small.</exception>
    /// <exception cref="FormatException">The text has an invalid character or an odd length.</exception>
    /// <exception cref="OverflowException">The encoded text's byte length exceeds <see cref="int.MaxValue" />.</exception>
    public static int Decode(ReadOnlySpan<char> encoded, Span<byte> destination)
    {
        DecodeError error = DecodeCore(encoded, destination, out int written);
        return error switch
        {
            DecodeError.None => written,
            DecodeError.DestinationTooSmall => throw new ArgumentException("ModHex destination is too small.", nameof(destination)),
            DecodeError.InvalidLength => throw new FormatException(InvalidLengthMessage),
            _ => throw new FormatException($"Use only letters from the ModHex alphabet ({Alphabet}).")
        };
    }

    /// <summary>Attempts to decode ModHex text into caller-owned storage.</summary>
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
            throw new ArgumentException("ModHex destination must not overlap encoded text.", nameof(destination));
        }

        DecodeError error = DecodePairs(encoded, destination, out bytesWritten);
        if (error != DecodeError.None)
        {
            CryptographicOperations.ZeroMemory(destination);
        }

        return error;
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

    private static DecodeError DecodePairs(ReadOnlySpan<char> encoded, Span<byte> destination, out int bytesWritten)
    {
        bytesWritten = 0;
        if (encoded.Length % 2 != 0)
        {
            return DecodeError.InvalidLength;
        }

        int length = encoded.Length / 2;
        for (int i = 0; i < length; i++)
        {
            int high = DecodeSymbol(encoded[2 * i]);
            int low = DecodeSymbol(encoded[(2 * i) + 1]);
            if (high < 0 || low < 0)
            {
                return DecodeError.InvalidSymbol;
            }

            if (i == destination.Length)
            {
                return DecodeError.DestinationTooSmall;
            }

            destination[i] = (byte)((high << 4) | low);
        }

        bytesWritten = length;
        return DecodeError.None;
    }

    private static int DecodeSymbol(char value)
    {
        char lower = value is >= 'A' and <= 'Z' ? (char)(value | 0x20) : value;
        return lower > 0x7F ? -1 : Alphabet.IndexOf(lower);
    }
}