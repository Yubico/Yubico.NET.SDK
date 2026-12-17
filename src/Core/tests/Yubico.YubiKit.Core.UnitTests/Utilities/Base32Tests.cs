// Copyright 2026 Yubico AB
// Licensed under the Apache License, Version 2.0.

using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Yubico.YubiKit.Core.Utilities;

namespace Yubico.YubiKit.Core.UnitTests.Utilities;

public sealed class Base32Tests
{
    [Theory]
    [InlineData("", "")]
    [InlineData("MY======", "f")]
    [InlineData("MZXQ====", "fo")]
    [InlineData("MZXW6===", "foo")]
    [InlineData("MZXW6YQ=", "foob")]
    [InlineData("MZXW6YTB", "fooba")]
    [InlineData("MZXW6YTBOI======", "foobar")]
    [InlineData("MZ", "f")]
    [InlineData("m z x w 6 y t b o i", "foobar")]
    public void Decode_RfcVectors_WriteExactBytesAndLeaveUnusedDestinationAlone(string encoded, string expected)
    {
        foreach (string input in new[] { encoded, encoded.TrimEnd('=') })
        {
            byte[] destination = new byte[32];
            Array.Fill(destination, (byte)0xA5);
            byte[] decoded = Base32.Decode(input.AsSpan());
            try
            {
                int written = Base32.Decode(input.AsSpan(), destination);
                Assert.Equal(expected.Length, written);
                Assert.True(CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), destination.AsSpan(0, written)));
                Assert.True(CryptographicOperations.FixedTimeEquals(decoded, destination.AsSpan(0, written)));
                Assert.True(destination.AsSpan(written).IndexOfAnyExcept((byte)0xA5) < 0);
                Array.Fill(destination, (byte)0xA5);
                Assert.True(Base32.TryDecode(input, destination, out int count));
                Assert.Equal(written, count);
                Assert.True(CryptographicOperations.FixedTimeEquals(decoded, destination.AsSpan(0, count)));
                Assert.True(destination.AsSpan(count).IndexOfAnyExcept((byte)0xA5) < 0);
            }
            finally { CryptographicOperations.ZeroMemory(destination); CryptographicOperations.ZeroMemory(decoded); }
        }
    }

    [Theory]
    [InlineData("A")]
    [InlineData("AAA")]
    [InlineData("AAAAAA")]
    [InlineData("AAAAAAAAA")]
    [InlineData("MZXW6YTB!")]
    [InlineData("MZXW6YTBé")]
    [InlineData("MZXW6YTB\t")]
    [InlineData("MZXW6YTB\n")]
    [InlineData("MZXW6YTBOI=====")]
    [InlineData("MZXW6YTBOI=======")]
    [InlineData("MZXW6YTB=OI=====")]
    [InlineData("========")]
    [InlineData("MZXW6YTB========")]
    public void Decode_MalformedText_ThrowsFormatExceptionAndClearsEntireCallerVisibleDestination(string encoded)
    {
        byte[] destination = new byte[32];
        Array.Fill(destination, (byte)0xA5);
        var exception = Assert.Throws<FormatException>(() => Base32.Decode(encoded.AsSpan(), destination));
        Assert.True(destination.AsSpan().IndexOfAnyExcept((byte)0) < 0);
        Assert.DoesNotContain(encoded, exception.Message);
        Assert.Throws<FormatException>(() => Base32.Decode(encoded.AsSpan()));
        Array.Fill(destination, (byte)0xA5);
        Assert.False(Base32.TryDecode(encoded, destination, out int count));
        Assert.Equal(0, count);
        Assert.Equal(new byte[32], destination);
    }

    [Fact]
    public void Decode_InvalidSymbolOrPadding_ExplainsTheRequiredFormatWithoutEchoingInput()
    {
        var invalid = Assert.Throws<FormatException>(() => Base32.Decode("M!"));
        Assert.Contains("2-7", invalid.Message);
        Assert.DoesNotContain("!", invalid.Message);
        var padding = Assert.Throws<FormatException>(() => Base32.Decode("MY="));
        Assert.Contains("padding", padding.Message);
        Assert.DoesNotContain("MY=", padding.Message);
    }

    [Fact]
    public void Decode_DestinationTooSmall_ThrowsArgumentExceptionAndClearsPartialOutput()
    {
        byte[] destination = [0xA5, 0xA5];
        var exception = Assert.Throws<ArgumentException>(() => Base32.Decode("MZXW6YTB".AsSpan(), destination));
        Assert.Equal("destination", exception.ParamName);
        Assert.True(destination.AsSpan().IndexOfAnyExcept((byte)0) < 0);
        Array.Fill(destination, (byte)0xA5);
        Assert.False(Base32.TryDecode("MZXW6YTB", destination, out int count));
        Assert.Equal(0, count);
        Assert.Equal(new byte[2], destination);
    }

    [Theory]
    [InlineData("MZXW6YTB", 8)] // Forward writes would corrupt unread characters.
    [InlineData("MZXW6YTB", 0)]
    [InlineData("MZXW6YTB", 1)] // Byte overlap need not align with a character.
    [InlineData("MZXW6YTB!", 8)]
    public void Decode_OverlappingStorage_RejectsWithoutChangingSourceOrDestination(string encoded, int byteOffset)
    {
        char[] text = encoded.ToCharArray();
        byte[] originalDestination = MemoryMarshal.AsBytes(text.AsSpan()).Slice(byteOffset, 5).ToArray();
        try
        {
            var exception = Record.Exception(() =>
                Base32.Decode(text.AsSpan(), MemoryMarshal.AsBytes(text.AsSpan()).Slice(byteOffset, 5)));

            Assert.Throws<ArgumentException>("destination", () =>
                Base32.TryDecode(text, MemoryMarshal.AsBytes(text.AsSpan()).Slice(byteOffset, 5), out _));
            Assert.Equal(encoded.ToCharArray(), text);
            Assert.True(CryptographicOperations.FixedTimeEquals(
                originalDestination, MemoryMarshal.AsBytes(text.AsSpan()).Slice(byteOffset, 5)));
            Assert.Equal("destination", Assert.IsType<ArgumentException>(exception).ParamName);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(text.AsSpan()));
            CryptographicOperations.ZeroMemory(originalDestination);
        }
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("f", "MY======")]
    [InlineData("fo", "MZXQ====")]
    [InlineData("foo", "MZXW6===")]
    [InlineData("foob", "MZXW6YQ=")]
    [InlineData("fooba", "MZXW6YTB")]
    [InlineData("foobar", "MZXW6YTBOI======")]
    public void Encode_RfcVectors_WritesPaddedAndUnpaddedTextWithinReturnedLength(string text, string expected)
    {
        byte[] data = Encoding.ASCII.GetBytes(text);
        foreach (bool includePadding in new[] { true, false })
        {
            string expectedText = includePadding ? expected : expected.TrimEnd('=');

            Assert.Equal(expectedText, Base32.Encode(data, includePadding));
            Assert.Equal(expectedText.Length, Base32.GetEncodedLength(data.Length, includePadding));

            char[] destination = new char[expectedText.Length + 3];
            Array.Fill(destination, '#');
            int written = Base32.Encode(data, destination, includePadding);
            Assert.Equal(expectedText, new string(destination, 0, written));
            Assert.Equal("###", new string(destination, written, 3));
        }

        Assert.Equal(expected, Base32.Encode(data));
    }

    [Fact]
    public void Encode_UnusedLowBits_AreZeroSoDecodeRoundTrips()
    {
        byte[] data = [0xFF];

        string encoded = Base32.Encode(data);

        Assert.Equal("74======", encoded);
        Assert.Equal(data, Base32.Decode(encoded));
    }

    [Fact]
    public void Encode_DestinationTooSmall_ThrowsArgumentExceptionAndClearsDestination()
    {
        char[] destination = ['#', '#', '#', '#', '#', '#', '#'];

        var exception = Assert.Throws<ArgumentException>(() => Base32.Encode("f"u8, destination));

        Assert.Equal("destination", exception.ParamName);
        Assert.Equal(new char[7], destination);
    }

    [Fact]
    public void Encode_UnpaddedDestinationOfExactLength_Succeeds()
    {
        char[] destination = new char[2];

        Assert.Equal(2, Base32.Encode("f"u8, destination, includePadding: false));
        Assert.Equal("MY", new string(destination));
    }

    [Fact]
    public void Encode_OverlappingStorage_RejectsWithoutChangingSourceOrDestination()
    {
        byte[] buffer = new byte[32];
        buffer[0] = 0x66;
        byte[] original = buffer.ToArray();

        var exception = Record.Exception(() =>
            Base32.Encode(buffer.AsSpan(0, 1), MemoryMarshal.Cast<byte, char>(buffer.AsSpan())));

        Assert.Equal("destination", Assert.IsType<ArgumentException>(exception).ParamName);
        Assert.Equal(original, buffer);
    }

    [Theory]
    [InlineData(0, true, 0)]
    [InlineData(1, true, 8)]
    [InlineData(5, true, 8)]
    [InlineData(6, true, 16)]
    [InlineData(1, false, 2)]
    [InlineData(2, false, 4)]
    [InlineData(3, false, 5)]
    [InlineData(4, false, 7)]
    [InlineData(5, false, 8)]
    public void GetEncodedLength_ReturnsRfcLength(int byteCount, bool includePadding, int expected) =>
        Assert.Equal(expected, Base32.GetEncodedLength(byteCount, includePadding));

    [Theory]
    [InlineData(true, 1_342_177_275, 2_147_483_640)]
    [InlineData(false, 1_342_177_279, 2_147_483_647)]
    public void GetEncodedLength_OverflowsOnlyBeyondLargestInput(bool includePadding, int largest, int expected)
    {
        Assert.Equal(expected, Base32.GetEncodedLength(largest, includePadding));
        Assert.Throws<OverflowException>(() => Base32.GetEncodedLength(largest + 1, includePadding));
    }

    [Fact]
    public void GetMaxDecodedLength_CountsWholeBytesBeforeRemovingSpacesOrPadding()
    {
        Assert.Equal(0, Base32.GetMaxDecodedLength(1));
        Assert.Equal(5, Base32.GetMaxDecodedLength(8));
        Assert.Equal(1_342_177_279, Base32.GetMaxDecodedLength(int.MaxValue));
        Assert.Throws<ArgumentOutOfRangeException>("charCount", () => Base32.GetMaxDecodedLength(-1));
        Span<byte> destination = stackalloc byte[1];
        Assert.True(Base32.TryDecode(" M Y = =====", destination, out int written));
        Assert.Equal(1, written);
        Assert.Equal((byte)'f', destination[0]);
    }

    [Fact]
    public void SpanOperations_AfterWarmup_AllocateNothing()
    {
        int checksum = RoundTrip();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            checksum += RoundTrip();
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
        Assert.Equal(12 * 1001, checksum);

        static int RoundTrip()
        {
            Span<char> text = stackalloc char[8];
            Span<byte> bytes = stackalloc byte[2];
            int length = Base32.Encode("fo"u8, text);
            int decoded = Base32.Decode(text, bytes);
            bool succeeded = Base32.TryDecode(text, bytes, out int written);
            bool acceptedInvalid = Base32.TryDecode("MZX!", bytes, out _);
            bool acceptedShort = Base32.TryDecode(text, bytes[..1], out _);
            return succeeded && !acceptedInvalid && !acceptedShort ? length + decoded + written : 0;
        }
    }
}