// Copyright 2026 Yubico AB
// Licensed under the Apache License, Version 2.0.

using Yubico.YubiKit.Core.Utilities;

namespace Yubico.YubiKit.Core.UnitTests.Utilities;

public sealed class TlvWriterTests
{
    [Fact]
    public void Write_ShortValue_WritesTagLengthAndValue()
    {
        using var writer = new TlvWriter();

        writer.Write(0x5A, [0xAA, 0xBB]);
        writer.Write(0x01, []);

        Assert.Equal(Convert.FromHexString("5A02AABB0100"), writer.Encode());
    }

    [Theory]
    [InlineData(0x00, "00")]
    [InlineData(0x05, "05")]
    [InlineData(0x1F33, "1F33")]
    [InlineData(0x5F48, "5F48")]
    [InlineData(0x7F49, "7F49")]
    [InlineData(0xBF21, "BF21")]
    [InlineData(0x5FC105, "5FC105")]
    [InlineData(0x7F818203, "7F818203")]
    [InlineData(unchecked((int)0xDF818101), "DF818101")]
    public void Write_WellFormedTag_WritesItsRawBytes(int tag, string expectedTagHex)
    {
        using var writer = new TlvWriter();

        writer.Write(tag, [0x42]);

        Assert.Equal(Convert.FromHexString(expectedTagHex + "0142"), writer.Encode());
    }

    [Theory]
    [InlineData(0x1F)]
    [InlineData(0x3F)]
    [InlineData(0x1234)]
    [InlineData(0x5F85)]
    [InlineData(0x7F0102)]
    [InlineData(0x7F8181)]
    [InlineData(0x7F818181)]
    [InlineData(0x5F010203)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void Write_MalformedTag_ThrowsArgumentExceptionAndWritesNothing(int tag)
    {
        using var writer = new TlvWriter();

        var exception = Assert.Throws<ArgumentException>(() => writer.Write(tag, [0x42]));
        _ = Assert.Throws<ArgumentException>(() => writer.WriteHeader(tag, 1));
        _ = Assert.Throws<ArgumentException>(() => writer.PushNested(tag));

        Assert.Equal("tag", exception.ParamName);
        Assert.Empty(writer.Encode());
    }

    [Theory]
    [InlineData(0, "00")]
    [InlineData(1, "01")]
    [InlineData(127, "7F")]
    [InlineData(128, "8180")]
    [InlineData(255, "81FF")]
    [InlineData(256, "820100")]
    [InlineData(65535, "82FFFF")]
    [InlineData(65536, "83010000")]
    public void Write_ValueLength_UsesMinimalLengthEncoding(int length, string expectedLengthHex)
    {
        byte[] value = new byte[length];
        Array.Fill(value, (byte)0x33);
        using var writer = new TlvWriter();

        writer.Write(0x53, value);

        byte[] expected = [0x53, .. Convert.FromHexString(expectedLengthHex), .. value];
        Assert.Equal(expected, writer.Encode());
    }

    [Theory]
    [InlineData(0, "7F4900")]
    [InlineData(127, "7F497F")]
    [InlineData(128, "7F498180")]
    [InlineData(70000, "7F4983011170")]
    public void WriteHeader_WritesTagAndLengthWithoutValue(int length, string expectedHex)
    {
        using var writer = new TlvWriter();

        writer.WriteHeader(0x7F49, length);

        Assert.Equal(Convert.FromHexString(expectedHex), writer.Encode());
    }

    [Fact]
    public void WriteHeader_NegativeLength_ThrowsArgumentOutOfRangeException()
    {
        using var writer = new TlvWriter();

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => writer.WriteHeader(0x7F49, -1));

        Assert.Equal("length", exception.ParamName);
        Assert.Empty(writer.Encode());
    }

    [Fact]
    public void WriteRaw_AppendsBytesUnchanged()
    {
        using var writer = new TlvWriter();

        writer.Write(0x01, [0x11]);
        writer.WriteRaw([0xFF, 0x80, 0x00]);

        Assert.Equal(Convert.FromHexString("010111FF8000"), writer.Encode());
    }

    [Fact]
    public void WriteRaw_OwnWrittenSpanThatForcesGrowth_CopiesTheContent()
    {
        byte[] value = new byte[100];
        Array.Fill(value, (byte)0x77);
        using var writer = new TlvWriter();
        writer.Write(0x04, value);
        byte[] first = writer.Encode();

        writer.WriteRaw(writer.WrittenSpan);
        writer.WriteRaw(writer.WrittenSpan);

        Assert.Equal([.. first, .. first, .. first, .. first], writer.Encode());
    }

    [Fact]
    public void PushNested_WritesConstructedElementAroundContent()
    {
        using var writer = new TlvWriter();

        using (writer.PushNested(0x7C))
        {
            writer.Write(0x80, [0x01]);
            writer.Write(0x81, []);
        }

        writer.Write(0x02, [0x22]);

        Assert.Equal(Convert.FromHexString("7C058001018100020122"), writer.Encode());
    }

    [Fact]
    public void PushNested_EmptyContent_WritesZeroLength()
    {
        using var writer = new TlvWriter();

        using (writer.PushNested(0x7F49))
        {
        }

        Assert.Equal(Convert.FromHexString("7F4900"), writer.Encode());
    }

    [Theory]
    [InlineData(125, "7F")]
    [InlineData(126, "8180")]
    [InlineData(252, "81FF")]
    [InlineData(253, "820100")]
    [InlineData(70000, "83011175")]
    public void PushNested_ContentLength_UsesMinimalLengthEncoding(int innerValueLength, string expectedLengthHex)
    {
        byte[] value = new byte[innerValueLength];
        Array.Fill(value, (byte)0x5C);
        using var inner = new TlvWriter(0x86, value);
        byte[] innerEncoding = inner.Encode();
        using var writer = new TlvWriter();

        using (writer.PushNested(0x7C))
        {
            writer.Write(0x86, value);
        }

        writer.Write(0x01, [0x11]);

        byte[] expected = [0x7C, .. Convert.FromHexString(expectedLengthHex), .. innerEncoding, 0x01, 0x01, 0x11];
        Assert.Equal(expected, writer.Encode());
    }

    [Fact]
    public void PushNested_SeveralLevels_EncodesEachLevel()
    {
        byte[] key = new byte[200];
        Array.Fill(key, (byte)0x99);
        using var writer = new TlvWriter();

        using (writer.PushNested(0x7C))
        {
            using (writer.PushNested(0x7F49))
            {
                writer.Write(0x86, key);
                using (writer.PushNested(0xA0))
                {
                    writer.Write(0x01, [0x11]);
                }
            }

            writer.Write(0x82, []);
        }

        // 86 81 C8 <200> = 203 bytes; A0 03 01 01 11 = 5 bytes; 7F49 81 D0 <208> = 212 bytes; 82 00 = 2 bytes.
        byte[] expected =
        [
            0x7C, 0x81, 0xD6,
            0x7F, 0x49, 0x81, 0xD0,
            0x86, 0x81, 0xC8, .. key,
            0xA0, 0x03, 0x01, 0x01, 0x11,
            0x82, 0x00
        ];
        Assert.Equal(expected, writer.Encode());
    }

    [Fact]
    public void ScopeDispose_OuterBeforeInner_ThrowsInvalidOperationException()
    {
        using var writer = new TlvWriter();
        TlvWriter.Scope outer = writer.PushNested(0x7C);
        TlvWriter.Scope inner = writer.PushNested(0x7D);
        writer.Write(0x01, [0x11]);

        _ = Assert.Throws<InvalidOperationException>(() => outer.Dispose());

        inner.Dispose();
        outer.Dispose();
        Assert.Equal(Convert.FromHexString("7C057D03010111"), writer.Encode());
    }

    [Fact]
    public void ScopeDispose_Twice_DoesNotCloseAnotherScope()
    {
        using var writer = new TlvWriter();
        TlvWriter.Scope first = writer.PushNested(0x7C);
        first.Dispose();
        TlvWriter.Scope second = writer.PushNested(0x7D);
        writer.Write(0x01, [0x11]);

        first.Dispose();
        writer.Write(0x02, [0x22]);
        second.Dispose();

        Assert.Equal(Convert.FromHexString("7C007D06010111020122"), writer.Encode());
    }

    [Fact]
    public void OutputMembers_WithOpenScope_ThrowInvalidOperationException()
    {
        using var writer = new TlvWriter();
        writer.Write(0x01, [0x11]);
        TlvWriter.Scope scope = writer.PushNested(0x7C);

        _ = Assert.Throws<InvalidOperationException>(() => writer.Encode());
        _ = Assert.Throws<InvalidOperationException>(() => writer.WrittenMemory);
        _ = Assert.Throws<InvalidOperationException>(() => writer.WrittenSpan.Length);

        scope.Dispose();
        Assert.Equal(Convert.FromHexString("0101117C00"), writer.WrittenMemory.ToArray());
    }

    [Fact]
    public void Constructor_WithElement_WritesThatElement()
    {
        using var writer = new TlvWriter(0x5F48, [0x01, 0x02]);

        writer.Write(0x01, []);

        Assert.Equal(Convert.FromHexString("5F480201020100"), writer.Encode());
    }

    [Fact]
    public void Constructor_WithMalformedTag_ThrowsArgumentException()
    {
        var exception = Assert.Throws<ArgumentException>(() => new TlvWriter(0x1F, [0x01]));

        Assert.Equal("tag", exception.ParamName);
    }

    [Fact]
    public void Encode_ReturnsIndependentCopy()
    {
        var writer = new TlvWriter(0x01, [0x11]);

        byte[] encoded = writer.Encode();
        encoded[2] = 0xEE;
        writer.Dispose();

        Assert.Equal(Convert.FromHexString("0101EE"), encoded);
    }

    [Fact]
    public void Dispose_ClearsPreviouslyObtainedWrittenMemory()
    {
        var writer = new TlvWriter();
        writer.Write(0x01, [0xDE, 0xAD, 0xBE, 0xEF]);
        ReadOnlyMemory<byte> view = writer.WrittenMemory;
        Assert.Equal(6, view.Length);

        writer.Dispose();

        Assert.True(view.Span.IndexOfAnyExcept((byte)0) < 0);
    }

    [Fact]
    public void Write_ForcingGrowth_ClearsThePreviousBuffer()
    {
        using var writer = new TlvWriter();
        writer.Write(0x01, [0xDE, 0xAD, 0xBE, 0xEF]);
        ReadOnlyMemory<byte> oldView = writer.WrittenMemory;

        writer.Write(0x02, new byte[4096]);

        Assert.True(oldView.Span.IndexOfAnyExcept((byte)0) < 0);
        Assert.Equal(Convert.FromHexString("0104DEADBEEF"), writer.WrittenSpan[..6].ToArray());
        Assert.Equal(6 + 4 + 4096, writer.WrittenSpan.Length);
    }

    [Fact]
    public void PushNested_LongerLengthWhenBufferIsFull_ShiftsContent()
    {
        byte[] content = new byte[254];
        for (int i = 0; i < content.Length; i++)
        {
            content[i] = (byte)i;
        }

        using var writer = new TlvWriter();

        using (writer.PushNested(0x7C))
        {
            writer.WriteRaw(content);
        }

        Assert.Equal([0x7C, 0x81, 0xFE, .. content], writer.Encode());
    }

    [Fact]
    public void UseAfterDispose_ThrowsObjectDisposedException()
    {
        var writer = new TlvWriter();
        TlvWriter.Scope scope = writer.PushNested(0x7C);
        writer.Dispose();
        writer.Dispose();

        _ = Assert.Throws<ObjectDisposedException>(() => writer.Write(0x01, [0x11]));
        _ = Assert.Throws<ObjectDisposedException>(() => writer.WriteHeader(0x01, 1));
        _ = Assert.Throws<ObjectDisposedException>(() => writer.WriteRaw([0x11]));
        _ = Assert.Throws<ObjectDisposedException>(() => writer.PushNested(0x7C));
        _ = Assert.Throws<ObjectDisposedException>(() => writer.WrittenSpan.Length);
        _ = Assert.Throws<ObjectDisposedException>(() => writer.WrittenMemory);
        _ = Assert.Throws<ObjectDisposedException>(() => writer.Encode());
        scope.Dispose();
    }

    [Fact]
    public void RoundTrip_WrittenElements_ReadBackUnchanged()
    {
        byte[] large = new byte[300];
        for (int i = 0; i < large.Length; i++)
        {
            large[i] = (byte)i;
        }

        using var writer = new TlvWriter();
        writer.Write(0x5FC105, large);
        using (writer.PushNested(0x7C))
        {
            writer.Write(0x80, [0x01, 0x02]);
            writer.Write(0x80, []);
        }

        var reader = new TlvReader(writer.WrittenSpan);
        Assert.Equal(large, reader.ReadValue(0x5FC105).ToArray());
        var nested = new TlvReader(reader.ReadValue(0x7C));
        reader.ThrowIfNotEmpty();
        Assert.Equal([0x01, 0x02], nested.ReadValue(0x80).ToArray());
        Assert.True(nested.ReadValue(0x80).IsEmpty);
        nested.ThrowIfNotEmpty();
    }

    public static TheoryData<byte[]> MinimalEncodings() => new(
        Convert.FromHexString("5A02AABB"),
        Convert.FromHexString("7C0A800101A1058101FF8200"),
        [0x7F, 0x49, 0x81, 0xD0, 0x86, 0x81, 0xCD, .. Filled(205)],
        [0x5F, 0xC1, 0x05, 0x82, 0x01, 0x00, .. Filled(256)],
        Convert.FromHexString("BF2103010100"));

    [Theory]
    [MemberData(nameof(MinimalEncodings))]
    public void RoundTrip_MinimalInput_IsRewrittenIdentically(byte[] input)
    {
        using var writer = new TlvWriter();

        Rewrite(input, writer);

        Assert.Equal(input, writer.Encode());
    }

    // Recreates each element through the writer: constructed elements (bit 6 of the first tag byte set)
    // through PushNested, primitive elements through Write.
    private static void Rewrite(ReadOnlySpan<byte> data, TlvWriter writer)
    {
        var reader = new TlvReader(data);
        while (reader.TryRead(out TlvElement element))
        {
            if ((element.EncodedValue[0] & 0x20) != 0)
            {
                using (writer.PushNested(element.Tag))
                {
                    Rewrite(element.Value, writer);
                }
            }
            else
            {
                writer.Write(element.Tag, element.Value);
            }
        }
    }

    private static byte[] Filled(int length)
    {
        byte[] value = new byte[length];
        for (int i = 0; i < length; i++)
        {
            value[i] = (byte)(i * 7);
        }

        return value;
    }
}