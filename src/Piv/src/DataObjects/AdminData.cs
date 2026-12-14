// Copyright 2026 Yubico AB
//
// Licensed under the Apache License, Version 2.0 (the "License").
// You may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
//     http://www.apache.org/licenses/LICENSE-2.0
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.

using System.Buffers.Binary;
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Utilities;

namespace Yubico.YubiKit.Piv.DataObjects;

/// <summary>
/// Typed representation of the Yubico ADMIN DATA object (<see cref="DataObject.AdminData"/>).
/// </summary>
/// <remarks>
/// <para>
/// ADMIN DATA records whether the PIV management key is PIN-protected and/or PIN-derived, along
/// with the salt used for PIN-derivation and the date the PIN was last changed. It is used by
/// <see cref="IPivSession.GetPinOnlyModeAsync"/>, <see cref="IPivSession.EnablePinProtectedModeAsync"/>,
/// <see cref="IPivSession.DisablePinOnlyModeAsync"/>,
/// and <see cref="IPivSession.RecoverPinOnlyModeAsync"/>.
/// </para>
/// <para>
/// The salt is not secret; it is only used to derive a management key from a PIN and is safe to
/// read and write like any other PIV data object field.
/// </para>
/// <para>Flags record software state, so inspect credential metadata when actual card state matters.
/// Create borrows salt memory; decoding copies it. For .NET V1 compatibility this SDK writes trimmed
/// little-endian Unix seconds and interprets even four-byte timestamps as little-endian. It does not
/// detect or import Python YubiKey Manager's fixed four-byte big-endian field automatically. Coordinate
/// cross-tool timestamp handling before writing it. This is a Yubico software object rather than a NIST field.</para>
/// </remarks>
public readonly record struct AdminData
{
    private const int SaltLength = 16;
    private const int EncodingTag = 0x80;
    private const int BitFieldTag = 0x81;
    private const int SaltTag = 0x82;
    private const int DateTag = 0x83;
    private const byte PukBlockedBit = 1;
    private const byte PinProtectedBit = 2;

    private readonly bool _hasValue;

    private AdminData(bool isPukBlocked, bool isPinProtected, ReadOnlyMemory<byte>? salt, DateTimeOffset? pinLastUpdated)
    {
        IsPukBlocked = isPukBlocked;
        IsPinProtected = isPinProtected;
        Salt = salt;
        PinLastUpdated = pinLastUpdated;
        _hasValue = true;
    }

    /// <summary>Gets an empty <see cref="AdminData"/>, representing no data stored on the YubiKey.</summary>
    public static AdminData Empty { get; } = default;

    /// <summary>Gets whether this instance represents no data on the YubiKey.</summary>
    public bool IsEmpty => !_hasValue;

    /// <summary>Gets the stored PUK-blocked flag (expected for PIN-only mode); query PUK metadata for current device state.</summary>
    public bool IsPukBlocked { get; }

    /// <summary>Gets whether the management key is PIN-protected (stored in the PRINTED object).</summary>
    public bool IsPinProtected { get; }

    /// <summary>Gets the 16-byte salt used to derive the management key from the PIN, or <see langword="null"/> if not PIN-derived.</summary>
    public ReadOnlyMemory<byte>? Salt { get; }

    /// <summary>Gets the date the PIN was last updated, or <see langword="null"/> if not recorded.</summary>
    public DateTimeOffset? PinLastUpdated { get; }

    /// <summary>
    /// Creates a new <see cref="AdminData"/> with the given field values.
    /// </summary>
    /// <param name="isPukBlocked">Whether the PUK has been blocked.</param>
    /// <param name="isPinProtected">Whether the management key is PIN-protected.</param>
    /// <param name="salt">The 16-byte PIN-derivation salt, or <see langword="null"/>.</param>
    /// <param name="pinLastUpdated">The date the PIN was last updated, or <see langword="null"/>.</param>
    /// <exception cref="ArgumentException"><paramref name="salt"/> is not exactly 16 bytes.</exception>
    public static AdminData Create(
        bool isPukBlocked,
        bool isPinProtected,
        ReadOnlyMemory<byte>? salt = null,
        DateTimeOffset? pinLastUpdated = null)
    {
        if (salt is { Length: not SaltLength })
        {
            throw new ArgumentException($"Salt must be exactly {SaltLength} bytes.", nameof(salt));
        }

        return new AdminData(isPukBlocked, isPinProtected, salt, pinLastUpdated);
    }

    /// <summary>
    /// Encodes this instance as the inner content of the ADMIN DATA object, matching the bytes
    /// returned by <see cref="IPivSession.GetObjectAsync"/> and expected by
    /// <see cref="IPivSession.PutObjectAsync"/> (i.e. without the outer <c>0x53</c> wrapper).
    /// </summary>
    public ReadOnlyMemory<byte> Encode()
    {
        if (IsEmpty)
        {
            return ReadOnlyMemory<byte>.Empty;
        }

        using var writer = new TlvWriter();
        Encode(writer);
        return writer.Encode();
    }

    /// <summary>Writes the inner content of the ADMIN DATA object; writes nothing when this instance is empty.</summary>
    internal void Encode(TlvWriter writer)
    {
        if (IsEmpty)
        {
            return;
        }

        byte bitField = 0;
        if (IsPukBlocked)
        {
            bitField |= PukBlockedBit;
        }
        if (IsPinProtected)
        {
            bitField |= PinProtectedBit;
        }

        using (writer.PushNested(EncodingTag))
        {
            writer.Write(BitFieldTag, [bitField]);
            if (Salt is { } salt)
            {
                writer.Write(SaltTag, salt.Span);
            }
            if (PinLastUpdated is { } updated)
            {
                writer.Write(DateTag, EncodeUnixTimeTrimmed(updated));
            }
        }
    }

    /// <summary>
    /// Attempts to decode the inner content of the ADMIN DATA object (as returned by
    /// <see cref="IPivSession.GetObjectAsync"/>) into a <see cref="AdminData"/>.
    /// </summary>
    /// <param name="encodedData">The object data, without the outer <c>0x53</c> wrapper.</param>
    /// <param name="value">The decoded value on success, or <see cref="Empty"/> on failure.</param>
    /// <returns><see langword="true"/> if decoding succeeded; otherwise <see langword="false"/>.</returns>
    public static bool TryDecode(ReadOnlyMemory<byte> encodedData, out AdminData value)
    {
        try
        {
            value = Decode(encodedData.Span);
            return true;
        }
        catch (BadResponseException)
        {
            value = Empty;
            return false;
        }
    }

    /// <summary>
    /// Decodes the inner content of the ADMIN DATA object. Empty data decodes to <see cref="Empty"/>.
    /// Bytes after the 0x80 element are not read.
    /// </summary>
    /// <exception cref="BadResponseException">
    /// The data does not start with a 0x80 element, or that element holds a field other than the bit field, salt
    /// and date, a field more than once, or a field of the wrong length.
    /// </exception>
    internal static AdminData Decode(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
        {
            return Empty;
        }

        byte bitField = 0;
        ReadOnlyMemory<byte>? salt = null;
        DateTimeOffset? pinLastUpdated = null;
        try
        {
            var fields = new TlvReader(new TlvReader(data).ReadValue(EncodingTag));

            // Reading in order rejects repeated and unrecognized fields.
            int seenFields = 0;
            while (fields.TryRead(out var field))
            {
                int fieldBit = GetFieldBit(field.Tag, field.Value.Length);
                if (fieldBit == 0 || (seenFields & fieldBit) != 0)
                {
                    throw new BadResponseException(
                        $"The ADMIN DATA object has an unrecognized, repeated or wrong-length field with tag 0x{field.Tag:X2}.");
                }

                seenFields |= fieldBit;
                switch (field.Tag)
                {
                    case BitFieldTag:
                        bitField = field.Value[0];
                        break;
                    case SaltTag:
                        salt = field.Value.ToArray();
                        break;
                    default:
                        pinLastUpdated = ReadDate(field.Value);
                        break;
                }
            }
        }
        catch (FormatException ex)
        {
            throw new BadResponseException("The ADMIN DATA object is not valid BER-TLV or lacks its 0x80 wrapper.", ex);
        }

        return new AdminData((bitField & PukBlockedBit) != 0, (bitField & PinProtectedBit) != 0, salt, pinLastUpdated);
    }

    // Returns a distinct bit for each known field of the right length, or 0.
    private static int GetFieldBit(int tag, int length) => tag switch
    {
        BitFieldTag when length == 1 => 1,
        SaltTag when length == SaltLength => 2,
        DateTag when length <= 8 => 4,
        _ => 0
    };

    // Reads the date as trimmed little-endian Unix seconds; an empty value means no date.
    private static DateTimeOffset? ReadDate(ReadOnlySpan<byte> value)
    {
        if (value.IsEmpty)
        {
            return null;
        }

        Span<byte> buffer = stackalloc byte[8];
        buffer.Clear();
        value.CopyTo(buffer);
        long unixSeconds = BinaryPrimitives.ReadInt64LittleEndian(buffer);
        try
        {
            return DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new BadResponseException("The ADMIN DATA object has a date outside the supported range.", ex);
        }
    }

    private static byte[] EncodeUnixTimeTrimmed(DateTimeOffset value)
    {
        long unixSeconds = value.ToUnixTimeSeconds();
        Span<byte> buffer = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(buffer, unchecked((ulong)unixSeconds));

        int lastNonZero = -1;
        for (int i = 0; i < buffer.Length; i++)
        {
            if (buffer[i] != 0)
            {
                lastNonZero = i;
            }
        }

        int length = lastNonZero < 0 ? 1 : lastNonZero + 1;
        return buffer[..length].ToArray();
    }
}