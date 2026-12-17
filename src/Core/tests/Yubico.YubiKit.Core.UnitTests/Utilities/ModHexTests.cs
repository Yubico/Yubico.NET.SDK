// Copyright 2026 Yubico AB
// Licensed under the Apache License, Version 2.0.

using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Utilities;

namespace Yubico.YubiKit.Core.UnitTests.Utilities;

public sealed class ModHexTests
{
    [Theory]
    [InlineData("", "")]
    [InlineData("01", "cb")]
    [InlineData("10", "bc")]
    [InlineData("FF", "vv")]
    [InlineData("0123456789ABCDEF", "cbdefghijklnrtuv")]
    public void Encode_KnownVectors_WritesLowercaseHighNibbleFirst(string hex, string expected)
    {
        byte[] data = Convert.FromHexString(hex);

        Assert.Equal(expected, ModHex.Encode(data));

        char[] destination = new char[expected.Length + 2];
        Array.Fill(destination, '#');
        int written = ModHex.Encode(data, destination);
        Assert.Equal(expected.Length, written);
        Assert.Equal(expected, new string(destination, 0, written));
        Assert.Equal("##", new string(destination, written, 2));
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("cb", "01")]
    [InlineData("bc", "10")]
    [InlineData("vv", "FF")]
    [InlineData("cbdefghijklnrtuv", "0123456789ABCDEF")]
    [InlineData("CBDEFGHIJKLNRTUV", "0123456789ABCDEF")]
    [InlineData("cBdEfGhIjKlNrTuV", "0123456789ABCDEF")]
    public void Decode_KnownVectors_IsCaseInsensitiveAndLeavesUnusedDestinationAlone(string encoded, string hex)
    {
        byte[] expected = Convert.FromHexString(hex);
        byte[] decoded = ModHex.Decode(encoded);
        byte[] destination = new byte[expected.Length + 2];
        Array.Fill(destination, (byte)0xA5);
        try
        {
            Assert.Equal(expected, decoded);
            int written = ModHex.Decode(encoded, destination);
            Assert.Equal(expected.Length, written);
            Assert.Equal(expected, destination.AsSpan(0, written).ToArray());
            Assert.True(destination.AsSpan(written).IndexOfAnyExcept((byte)0xA5) < 0);
            Array.Fill(destination, (byte)0xA5);
            Assert.True(ModHex.TryDecode(encoded, destination, out int count));
            Assert.Equal(written, count);
            Assert.True(CryptographicOperations.FixedTimeEquals(expected, destination.AsSpan(0, count)));
            Assert.True(destination.AsSpan(count).IndexOfAnyExcept((byte)0xA5) < 0);
        }
        finally { CryptographicOperations.ZeroMemory(destination); CryptographicOperations.ZeroMemory(decoded); }
    }

    [Theory]
    [InlineData("c")]
    [InlineData("cbd")]
    [InlineData("ca")]
    [InlineData("cb d")]
    [InlineData("cb e")]
    [InlineData("0123")]
    [InlineData("cb\tc")]
    [InlineData("cbcé")]
    [InlineData("cbKc")]
    [InlineData("cbdefghijklnrtuw")]
    public void Decode_MalformedText_ThrowsFormatExceptionWithoutEchoAndClearsDestination(string encoded)
    {
        byte[] destination = new byte[16];
        Array.Fill(destination, (byte)0xA5);

        var exception = Assert.Throws<FormatException>(() => ModHex.Decode(encoded, destination));

        Assert.True(destination.AsSpan().IndexOfAnyExcept((byte)0) < 0);
        Assert.DoesNotContain(encoded, exception.Message);
        Assert.Throws<FormatException>(() => ModHex.Decode(encoded));
        Array.Fill(destination, (byte)0xA5);
        Assert.False(ModHex.TryDecode(encoded, destination, out int count));
        Assert.Equal(0, count);
        Assert.Equal(new byte[16], destination);
    }

    [Fact]
    public void Decode_InvalidPairOrOddLength_ExplainsTheRequiredFormatWithoutEchoingInput()
    {
        var odd = Assert.Throws<FormatException>(() => ModHex.Decode("cbv"));
        Assert.Contains("even", odd.Message);
        Assert.DoesNotContain("cbv", odd.Message);
        var invalid = Assert.Throws<FormatException>(() => ModHex.Decode("cbv!"));
        Assert.Contains("cbdefghijklnrtuv", invalid.Message);
        Assert.DoesNotContain("!", invalid.Message);
    }

    [Fact]
    public void Decode_DestinationTooSmall_ThrowsArgumentExceptionAndClearsDestination()
    {
        byte[] destination = [0xA5];

        var exception = Assert.Throws<ArgumentException>(() => ModHex.Decode("cbcb", destination));

        Assert.Equal("destination", exception.ParamName);
        Assert.Equal(0, destination[0]);
        destination[0] = 0xA5;
        Assert.False(ModHex.TryDecode("cbcb", destination, out int count));
        Assert.Equal(0, count);
        Assert.Equal(0, destination[0]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(4)]
    public void Decode_OverlappingStorage_RejectsWithoutChangingSourceOrDestination(int byteOffset)
    {
        char[] text = "cbdefghi".ToCharArray();
        byte[] original = MemoryMarshal.AsBytes(text.AsSpan()).ToArray();

        var exception = Record.Exception(() =>
            ModHex.Decode(text, MemoryMarshal.AsBytes(text.AsSpan()).Slice(byteOffset, 4)));

        Assert.Equal("destination", Assert.IsType<ArgumentException>(exception).ParamName);
        Assert.Throws<ArgumentException>("destination", () =>
            ModHex.TryDecode(text, MemoryMarshal.AsBytes(text.AsSpan()).Slice(byteOffset, 4), out _));
        Assert.Equal(original, MemoryMarshal.AsBytes(text.AsSpan()).ToArray());
    }

    [Fact]
    public void Lengths_CountWholePairsAndCheckForOverflow()
    {
        Assert.Equal(0, ModHex.GetMaxDecodedLength(1));
        Assert.Equal(1_073_741_823, ModHex.GetMaxDecodedLength(int.MaxValue));
        Assert.Equal(int.MaxValue - 1, ModHex.GetEncodedLength(1_073_741_823));
        Assert.Throws<OverflowException>(() => ModHex.GetEncodedLength(1_073_741_824));
        Assert.Throws<ArgumentOutOfRangeException>("charCount", () => ModHex.GetMaxDecodedLength(-1));
        Assert.Throws<ArgumentOutOfRangeException>("byteCount", () => ModHex.GetEncodedLength(-1));
    }

    [Fact]
    public void Encode_OverflowPreservesDestinationButRepresentableShortfallClearsIt()
    {
        char[] destination = ['#', '#'];
        Assert.Throws<OverflowException>(() => ModHex.EnsureEncodingCapacity((int.MaxValue / 2) + 1, destination));
        Assert.Equal(['#', '#'], destination);
        Assert.Throws<ArgumentException>("destination", () => ModHex.EnsureEncodingCapacity(int.MaxValue / 2, destination));
        Assert.Equal(new char[2], destination);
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
        Assert.Equal(8 * 1001, checksum);

        static int RoundTrip()
        {
            Span<char> text = stackalloc char[4];
            Span<byte> bytes = stackalloc byte[2];
            int length = ModHex.Encode("fo"u8, text);
            int decoded = ModHex.Decode(text, bytes);
            bool succeeded = ModHex.TryDecode(text, bytes, out int written);
            bool acceptedInvalid = ModHex.TryDecode("cbv!", bytes, out _);
            bool acceptedShort = ModHex.TryDecode(text, bytes[..1], out _);
            return succeeded && !acceptedInvalid && !acceptedShort ? length + decoded + written : 0;
        }
    }

    [Fact]
    public void Encode_DestinationTooSmall_ThrowsArgumentExceptionAndClearsDestination()
    {
        char[] destination = ['#', '#', '#'];

        var exception = Assert.Throws<ArgumentException>(() => ModHex.Encode([0x01, 0x02], destination));

        Assert.Equal("destination", exception.ParamName);
        Assert.Equal(new char[3], destination);
    }

    [Fact]
    public void Encode_OverlappingStorage_RejectsWithoutChangingSourceOrDestination()
    {
        byte[] buffer = [0x01, 0x23, 0x45, 0x67, 0x89, 0xAB, 0xCD, 0xEF];
        byte[] original = buffer.ToArray();

        var exception = Record.Exception(() =>
            ModHex.Encode(buffer.AsSpan(0, 2), MemoryMarshal.Cast<byte, char>(buffer.AsSpan())));

        Assert.Equal("destination", Assert.IsType<ArgumentException>(exception).ParamName);
        Assert.Equal(original, buffer);
    }
}