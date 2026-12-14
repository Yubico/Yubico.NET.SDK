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
    [InlineData("cb\t")]
    [InlineData("cbé")]
    [InlineData("cbdefghijklnrtuw")]
    public void Decode_MalformedText_ThrowsFormatExceptionWithoutEchoAndClearsDestination(string encoded)
    {
        byte[] destination = new byte[16];
        Array.Fill(destination, (byte)0xA5);

        var exception = Assert.Throws<FormatException>(() => ModHex.Decode(encoded, destination));

        Assert.True(destination.AsSpan().IndexOfAnyExcept((byte)0) < 0);
        Assert.DoesNotContain(encoded, exception.Message);
        Assert.Throws<FormatException>(() => ModHex.Decode(encoded));
    }

    [Fact]
    public void Decode_DestinationTooSmall_ThrowsArgumentExceptionAndClearsDestination()
    {
        byte[] destination = [0xA5];

        var exception = Assert.Throws<ArgumentException>(() => ModHex.Decode("cbcb", destination));

        Assert.Equal("destination", exception.ParamName);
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
        Assert.Equal(original, MemoryMarshal.AsBytes(text.AsSpan()).ToArray());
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
