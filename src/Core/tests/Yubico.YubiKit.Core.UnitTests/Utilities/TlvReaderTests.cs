// Copyright 2026 Yubico AB
// Licensed under the Apache License, Version 2.0.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Yubico.YubiKit.Core.Utilities;

namespace Yubico.YubiKit.Core.UnitTests.Utilities;

public sealed class TlvReaderTests
{
    // A value pattern that must never appear in an exception message.
    private static readonly byte[] SecretValue = [0xDE, 0xAD, 0xBE, 0xEF, 0xCA, 0xFE];

    private static readonly TlvReaderOptions AllowDuplicates = new() { AllowDuplicateTags = true };

    [Fact]
    public void TryRead_ConsecutiveElements_ReturnsEachInOrderThenFalse()
    {
        byte[] data = [0x5A, 0x01, 0xAA, 0x9F, 0x33, 0x02, 0xBB, 0xCC, 0x7F, 0x49, 0x00];
        var reader = new TlvReader(data);

        Assert.True(reader.TryRead(out TlvElement first));
        Assert.Equal(0x5A, first.Tag);
        Assert.Equal([0xAA], first.Value.ToArray());

        Assert.True(reader.TryRead(out TlvElement second));
        Assert.Equal(0x9F33, second.Tag);
        Assert.Equal([0xBB, 0xCC], second.Value.ToArray());

        Assert.True(reader.TryRead(out TlvElement third));
        Assert.Equal(0x7F49, third.Tag);
        Assert.True(third.Value.IsEmpty);

        Assert.False(reader.TryRead(out _));
        reader.ThrowIfNotEmpty();
    }

    [Fact]
    public void TryRead_EmptyInput_ReturnsFalse()
    {
        var reader = new TlvReader([]);

        Assert.False(reader.TryRead(out _));
        reader.ThrowIfNotEmpty();
    }

    [Fact]
    public void TryRead_RepeatedTags_ReturnsEveryOccurrence()
    {
        byte[] data = [0x71, 0x01, 0x01, 0x71, 0x01, 0x02, 0x71, 0x01, 0x03];
        var reader = new TlvReader(data);
        var values = new List<byte>();

        while (reader.TryRead(out TlvElement element))
        {
            Assert.Equal(0x71, element.Tag);
            values.Add(element.Value[0]);
        }

        Assert.Equal([0x01, 0x02, 0x03], values);
    }

    [Fact]
    public void TryRead_Element_ValueAndEncodedValueAreSlicesOfInput()
    {
        byte[] data = [0x01, 0x00, 0x5F, 0x48, 0x81, 0x02, 0xAA, 0xBB, 0x02, 0x00];
        var reader = new TlvReader(data);
        Assert.True(reader.TryRead(out _));

        Assert.True(reader.TryRead(out TlvElement element));

        Assert.Equal([0x5F, 0x48, 0x81, 0x02, 0xAA, 0xBB], element.EncodedValue.ToArray());
        Assert.True(Unsafe.AreSame(
            ref MemoryMarshal.GetReference(element.EncodedValue), ref data[2]));
        Assert.True(Unsafe.AreSame(
            ref MemoryMarshal.GetReference(element.Value), ref data[6]));
        Assert.Equal(2, element.Value.Length);
    }

    [Fact]
    public void ReadValue_MatchingTags_ReturnsValuesInOrder()
    {
        byte[] data = [0x01, 0x01, 0x11, 0x02, 0x02, 0x22, 0x23];
        var reader = new TlvReader(data);

        Assert.Equal([0x11], reader.ReadValue(0x01).ToArray());
        Assert.Equal([0x22, 0x23], reader.ReadValue(0x02).ToArray());
        reader.ThrowIfNotEmpty();
    }

    [Fact]
    public void ReadValue_DifferentTag_ThrowsBadResponseExceptionNamingBothTags()
    {
        byte[] data = [0x01, 0x01, 0x11, 0x02, 0x01, 0x22];

        var exception = Assert.Throws<BadResponseException>(() =>
        {
            var reader = new TlvReader(data);
            _ = reader.ReadValue(0x01);
            _ = reader.ReadValue(0x7F49);
        });

        Assert.Contains("0x7F49", exception.Message, StringComparison.Ordinal);
        Assert.Contains("0x02", exception.Message, StringComparison.Ordinal);
        Assert.Contains("offset 3", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadValue_DifferentTag_LeavesPositionAtTheElement()
    {
        byte[] data = [0x02, 0x01, 0x22];
        var reader = new TlvReader(data);

        try
        {
            _ = reader.ReadValue(0x01);
            Assert.Fail("ReadValue accepted a different tag.");
        }
        catch (BadResponseException)
        {
        }

        Assert.Equal([0x22], reader.ReadValue(0x02).ToArray());
    }

    [Fact]
    public void ReadValue_AtEndOfData_ThrowsBadResponseExceptionNamingTag()
    {
        byte[] data = [0x01, 0x01, 0x11];

        var exception = Assert.Throws<BadResponseException>(() =>
        {
            var reader = new TlvReader(data);
            _ = reader.ReadValue(0x01);
            _ = reader.ReadValue(0x5F48);
        });

        Assert.Contains("0x5F48", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ThrowIfNotEmpty_WithUnreadElement_ThrowsBadResponseExceptionNamingOffset()
    {
        byte[] data = [0x01, 0x01, 0x11, 0x02, 0x01, 0x22];

        var exception = Assert.Throws<BadResponseException>(() =>
        {
            var reader = new TlvReader(data);
            _ = reader.ReadValue(0x01);
            reader.ThrowIfNotEmpty();
        });

        Assert.Contains("offset 3", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void GetValue_TagAlreadyRead_IsFoundInWholeInput()
    {
        byte[] data = [0x01, 0x01, 0x11, 0x02, 0x01, 0x22];
        var reader = new TlvReader(data);
        while (reader.TryRead(out _))
        {
        }

        Assert.Equal([0x11], reader.GetValue(0x01).ToArray());
        Assert.Equal([0x22], reader.GetValue(0x02).ToArray());
    }

    [Fact]
    public void GetValue_DoesNotMovePosition()
    {
        byte[] data = [0x01, 0x01, 0x11, 0x02, 0x01, 0x22];
        var reader = new TlvReader(data);

        Assert.Equal([0x22], reader.GetValue(0x02).ToArray());
        Assert.True(reader.TryGetValue(0x01, out _));

        Assert.True(reader.TryRead(out TlvElement element));
        Assert.Equal(0x01, element.Tag);
    }

    [Fact]
    public void TryGetValue_MissingTag_ReturnsFalse()
    {
        byte[] data = [0x01, 0x01, 0x11];
        var reader = new TlvReader(data);

        Assert.False(reader.TryGetValue(0x02, out ReadOnlySpan<byte> value));
        Assert.True(value.IsEmpty);
    }

    [Fact]
    public void GetValue_MissingTag_ThrowsBadResponseExceptionNamingTag()
    {
        byte[] data = [0x01, 0x01, 0x11];

        var exception = Assert.Throws<BadResponseException>(() =>
        {
            var reader = new TlvReader(data);
            _ = reader.GetValue(0x5FC105);
        });

        Assert.Contains("0x5FC105", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TryGetValue_PresentEmptyValue_ReturnsTrueWithEmptyValue()
    {
        byte[] data = [0x01, 0x00, 0x02, 0x01, 0x22];
        var reader = new TlvReader(data);

        Assert.True(reader.TryGetValue(0x01, out ReadOnlySpan<byte> value));
        Assert.True(value.IsEmpty);
        Assert.True(reader.GetValue(0x01).IsEmpty);
        Assert.False(reader.TryGetValue(0x03, out _));
    }

    [Fact]
    public void GetValue_DuplicateRequestedTag_ThrowsBadResponseExceptionByDefault()
    {
        byte[] data = [0x01, 0x01, 0x11, 0x02, 0x00, 0x01, 0x01, 0x12];

        var exception = Assert.Throws<BadResponseException>(() =>
        {
            var reader = new TlvReader(data);
            _ = reader.GetValue(0x01);
        });

        Assert.Contains("0x01", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TryGetValue_DuplicateRequestedTag_ThrowsBadResponseExceptionByDefault()
    {
        byte[] data = [0x01, 0x01, 0x11, 0x01, 0x01, 0x12];

        _ = Assert.Throws<BadResponseException>(() =>
        {
            var reader = new TlvReader(data);
            _ = reader.TryGetValue(0x01, out _);
        });
    }

    [Fact]
    public void GetValue_DuplicateRequestedTagWithAllowDuplicateTags_ReturnsLastOccurrence()
    {
        byte[] data = [0x01, 0x01, 0x11, 0x02, 0x00, 0x01, 0x01, 0x12];
        var reader = new TlvReader(data, AllowDuplicates);

        Assert.Equal([0x12], reader.GetValue(0x01).ToArray());
        Assert.True(reader.TryGetValue(0x01, out ReadOnlySpan<byte> value));
        Assert.Equal([0x12], value.ToArray());
    }

    [Fact]
    public void GetValue_OtherTagDuplicated_ReturnsValue()
    {
        byte[] data = [0x71, 0x01, 0x01, 0x02, 0x01, 0x22, 0x71, 0x01, 0x02];
        var reader = new TlvReader(data);

        Assert.Equal([0x22], reader.GetValue(0x02).ToArray());
    }

    [Fact]
    public void GetValue_MalformedDataAfterRequestedTag_ThrowsBadResponseException()
    {
        // The requested tag is first; the second element claims 5 value bytes but has 1.
        byte[] data = [0x01, 0x01, 0x11, 0x02, 0x05, 0x22];

        _ = Assert.Throws<BadResponseException>(() =>
        {
            var reader = new TlvReader(data);
            _ = reader.GetValue(0x01);
        });
        _ = Assert.Throws<BadResponseException>(() =>
        {
            var reader = new TlvReader(data);
            _ = reader.TryGetValue(0x01, out _);
        });
    }

    [Theory]
    [InlineData(new byte[] { 0x05 }, 0x05)]
    [InlineData(new byte[] { 0x00 }, 0x00)]
    [InlineData(new byte[] { 0x1F, 0x33 }, 0x1F33)]
    [InlineData(new byte[] { 0x5F, 0x48 }, 0x5F48)]
    [InlineData(new byte[] { 0x7F, 0x49 }, 0x7F49)]
    [InlineData(new byte[] { 0x9F, 0x33 }, 0x9F33)]
    [InlineData(new byte[] { 0xBF, 0x21 }, 0xBF21)]
    [InlineData(new byte[] { 0x5F, 0xC1, 0x05 }, 0x5FC105)]
    [InlineData(new byte[] { 0x7F, 0x81, 0x82, 0x03 }, 0x7F818203)]
    [InlineData(new byte[] { 0xDF, 0x81, 0x81, 0x01 }, unchecked((int)0xDF818101))]
    public void TryRead_TagOfOneToFourBytes_ReturnsRawTagBytes(byte[] tagBytes, int expectedTag)
    {
        byte[] data = [.. tagBytes, 0x01, 0x42];
        var reader = new TlvReader(data);

        Assert.True(reader.TryRead(out TlvElement element));

        Assert.Equal(expectedTag, element.Tag);
        Assert.Equal([0x42], element.Value.ToArray());
        Assert.Equal([0x42], reader.GetValue(expectedTag).ToArray());
    }

    [Theory]
    [InlineData(new byte[] { 0x7F, 0x81, 0x81, 0x81, 0x01, 0x00 })]
    [InlineData(new byte[] { 0x1F, 0x81, 0x81, 0x81, 0x81 })]
    public void TryRead_TagLongerThanFourBytes_ThrowsBadResponseException(byte[] data) =>
        AssertReadThrows(data, "offset 0");

    [Theory]
    [InlineData(new byte[] { 0x5F })]
    [InlineData(new byte[] { 0x7F, 0x81 })]
    [InlineData(new byte[] { 0x7F, 0x81, 0x82 })]
    public void TryRead_TruncatedTag_ThrowsBadResponseException(byte[] data) =>
        AssertReadThrows(data, "offset 0");

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(127)]
    [InlineData(128)]
    [InlineData(255)]
    [InlineData(256)]
    [InlineData(65535)]
    [InlineData(65536)]
    public void TryRead_MinimalLength_ReturnsValueOfThatLength(int length)
    {
        byte[] lengthBytes = length switch
        {
            < 0x80 => [(byte)length],
            <= 0xFF => [0x81, (byte)length],
            <= 0xFFFF => [0x82, (byte)(length >> 8), (byte)length],
            _ => [0x83, (byte)(length >> 16), (byte)(length >> 8), (byte)length]
        };
        byte[] data = [0x53, .. lengthBytes, .. new byte[length], 0x01, 0x00];
        var reader = new TlvReader(data);

        Assert.True(reader.TryRead(out TlvElement element));
        Assert.Equal(length, element.Value.Length);
        Assert.Equal(1 + lengthBytes.Length + length, element.EncodedValue.Length);
        Assert.True(reader.ReadValue(0x01).IsEmpty);
        reader.ThrowIfNotEmpty();
    }

    [Theory]
    [InlineData(new byte[] { 0x81, 0x02 })]
    [InlineData(new byte[] { 0x82, 0x00, 0x02 })]
    [InlineData(new byte[] { 0x83, 0x00, 0x00, 0x02 })]
    [InlineData(new byte[] { 0x84, 0x00, 0x00, 0x00, 0x02 })]
    public void TryRead_NonMinimalLongFormLength_IsAccepted(byte[] lengthBytes)
    {
        byte[] data = [0x53, .. lengthBytes, 0xAA, 0xBB];
        var reader = new TlvReader(data);

        Assert.True(reader.TryRead(out TlvElement element));

        Assert.Equal([0xAA, 0xBB], element.Value.ToArray());
        reader.ThrowIfNotEmpty();
    }

    [Theory]
    [InlineData(new byte[] { 0x53 })]
    [InlineData(new byte[] { 0x53, 0x80, 0x00, 0x00 })]
    [InlineData(new byte[] { 0x53, 0xFF, 0x01, 0x00 })]
    [InlineData(new byte[] { 0x53, 0x85, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00 })]
    [InlineData(new byte[] { 0x53, 0xFE, 0x00 })]
    [InlineData(new byte[] { 0x53, 0x81 })]
    [InlineData(new byte[] { 0x53, 0x82, 0x01 })]
    [InlineData(new byte[] { 0x53, 0x82, 0x01, 0x00, 0x00 })]
    [InlineData(new byte[] { 0x53, 0x84, 0x00, 0x00, 0x01 })]
    [InlineData(new byte[] { 0x53, 0x84, 0x80, 0x00, 0x00, 0x00 })]
    [InlineData(new byte[] { 0x53, 0x84, 0xFF, 0xFF, 0xFF, 0xFF })]
    [InlineData(new byte[] { 0x53, 0x03, 0x01, 0x02 })]
    [InlineData(new byte[] { 0x53, 0x81, 0x80, 0x01 })]
    public void TryRead_UnsupportedOrTruncatedLength_ThrowsBadResponseExceptionNamingTag(byte[] data) =>
        AssertReadThrows(data, "0x53");

    [Fact]
    public void TryRead_MalformedSecondElement_ReportsItsOffset()
    {
        byte[] data = [0x01, 0x01, 0x11, 0x02, 0x80];

        AssertReadThrows(data, "offset 3");
    }

    [Fact]
    public void ExceptionMessages_DoNotContainValueBytes()
    {
        byte[] element = [0x5A, (byte)SecretValue.Length, .. SecretValue];
        var messages = new List<string>
        {
            // Truncated value: the declared length exceeds the remaining bytes.
            CatchMessage(() => ReadAll([0x5A, 0x10, .. SecretValue])),
            // Unexpected tag on an element with a value.
            CatchMessage(() =>
            {
                var reader = new TlvReader(element);
                _ = reader.ReadValue(0x01);
            }),
            // Duplicate requested tag.
            CatchMessage(() =>
            {
                var reader = new TlvReader([.. element, .. element]);
                _ = reader.GetValue(0x5A);
            }),
            // Unread data left over.
            CatchMessage(() =>
            {
                var reader = new TlvReader(element);
                reader.ThrowIfNotEmpty();
            }),
            // Malformed data after a valued element.
            CatchMessage(() => ReadAll([.. element, 0x5A, 0x80]))
        };

        string hex = Convert.ToHexString(SecretValue);
        foreach (string message in messages)
        {
            Assert.DoesNotContain(hex, message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(BitConverter.ToString(SecretValue), message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("DE AD BE EF", message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(Convert.ToBase64String(SecretValue), message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TryReadAndGetValue_OverPrebuiltBuffer_DoNotAllocate()
    {
        byte[] data =
        [
            0x5A, 0x02, 0x01, 0x02,
            0x5F, 0x48, 0x81, 0x80, .. new byte[0x80],
            0x7F, 0x49, 0x03, 0x01, 0x01, 0x00,
            0x71, 0x00,
            0x71, 0x00
        ];
        int checksum = ReadEverything(data);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            checksum += ReadEverything(data);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);
        Assert.NotEqual(0, checksum);
    }

    private static int ReadEverything(byte[] data)
    {
        var reader = new TlvReader(data);
        int sum = 0;
        while (reader.TryRead(out TlvElement element))
        {
            sum += element.Tag + element.Value.Length + element.EncodedValue.Length;
        }

        reader.ThrowIfNotEmpty();
        sum += reader.GetValue(0x5F48).Length;
        sum += reader.TryGetValue(0x7F49, out ReadOnlySpan<byte> value) ? value.Length : 0;
        sum += reader.TryGetValue(0x01, out _) ? 1 : 0;

        var nested = new TlvReader(value);
        sum += nested.ReadValue(0x01).Length;
        return sum;
    }

    private static void ReadAll(byte[] data)
    {
        var reader = new TlvReader(data);
        while (reader.TryRead(out _))
        {
        }
    }

    private static void AssertReadThrows(byte[] data, string expectedInMessage)
    {
        var exception = Assert.Throws<BadResponseException>(() => ReadAll(data));
        Assert.Contains(expectedInMessage, exception.Message, StringComparison.Ordinal);

        // A lookup scans the whole input, so it reports the same malformed data.
        _ = Assert.Throws<BadResponseException>(() =>
        {
            var reader = new TlvReader(data);
            _ = reader.TryGetValue(0x01, out _);
        });
    }

    private static string CatchMessage(Action action) =>
        Assert.Throws<BadResponseException>(action).Message;
}