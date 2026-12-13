// Copyright 2026 Yubico AB
// SPDX-License-Identifier: Apache-2.0

using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Utilities;
using Yubico.YubiKit.Piv.Backends;
using Yubico.YubiKit.Piv.DataObjects;

namespace Yubico.YubiKit.Piv.Authentication;

// PIN-only reads and edits share one field scan. Preserve opaque child encodings for edits;
// recovery borrows the key and salt directly from the owned response.
internal sealed class PinOnlyMetadata : IDisposable
{
    private const byte AdminTag = 0x80;
    private const byte PrintedTag = 0x88;
    private const byte FlagsTag = 0x81;
    private const byte SaltTag = 0x82;
    private const byte TimestampTag = 0x83;
    private const byte ManagementKeyTag = 0x89;
    internal const byte PukBlocked = 0x01;
    internal const byte KeyStored = 0x02;

    private readonly ApduResponse _response;
    private readonly byte _wrapper;
    private readonly List<Field> _fields = [];

    private PinOnlyMetadata(ApduResponse response, byte wrapper, ReadOnlyMemory<byte> data)
    {
        _response = response;
        _wrapper = wrapper;

        // Keep each field's original encoding, including longer-than-needed lengths, for edits.
        var reader = new TlvReader(data.Span);
        int offset = 0;
        while (TryReadField(ref reader, out int tag, out int encodedLength, out int valueLength))
        {
            var original = data.Slice(offset, encodedLength);
            var value = original[(encodedLength - valueLength)..];
            if (IsModeled(wrapper, tag) && (!IsValidLength(tag, value.Length) || Find(tag) >= 0))
                throw new BadResponseException("Invalid or duplicated PIN-only metadata field.");
            _fields.Add(new Field(tag, value, original));
            offset += encodedLength;
        }
    }

    internal bool IsEmpty => _fields.Count == 0;
    internal byte Flags => Get(FlagsTag).Span is [byte flags] ? flags : (byte)0;
    internal ReadOnlyMemory<byte> Salt => Get(SaltTag);
    internal ReadOnlyMemory<byte> StoredKey => Get(ManagementKeyTag);

    internal static async Task<PinOnlyMetadata> ReadAsync(IBackend backend, int objectId, CancellationToken cancellationToken) =>
        await ReadCoreAsync(backend, objectId, ignoreMalformed: false, cancellationToken).ConfigureAwait(false)
        ?? throw new InvalidOperationException("PIN-only metadata could not be decoded.");

    // Recovery can skip an unsupported or malformed object, but not a failed GET DATA.
    internal static Task<PinOnlyMetadata?> ReadForRecoveryAsync(IBackend backend, int objectId, CancellationToken cancellationToken) =>
        ReadCoreAsync(backend, objectId, ignoreMalformed: true, cancellationToken);

    private static async Task<PinOnlyMetadata?> ReadCoreAsync(
        IBackend backend, int objectId, bool ignoreMalformed, CancellationToken cancellationToken)
    {
        var response = await DataObjectProtocol.GetObjectResponseAsync(backend, objectId, cancellationToken).ConfigureAwait(false);
        try
        {
            byte wrapper = objectId == DataObject.AdminData ? AdminTag : PrintedTag;
            var data = response.Data;
            if (response.SW == SWConstants.FileOrApplicationNotFound && data.IsEmpty)
                return new PinOnlyMetadata(response, wrapper, data);
            if (!response.IsOK())
                throw ApduException.FromStatusWord(response.SW, "Could not read PIN-only metadata.");

            // GET DATA framing is independent of PIN-only content. Never fall back to another
            // recovery candidate (and potentially verify a PIN) after a malformed envelope.
            data = UnwrapGetData(data);
            try
            {
                return new PinOnlyMetadata(response, wrapper, data.IsEmpty ? data : Unwrap(data, wrapper));
            }
            catch (BadResponseException) when (ignoreMalformed)
            {
                response.Clear();
                return null;
            }
        }
        catch
        {
            response.Clear();
            throw;
        }
    }

    private static ReadOnlyMemory<byte> UnwrapGetData(ReadOnlyMemory<byte> data) =>
        !data.IsEmpty && data.Span[0] == 0x53 ? Unwrap(data, 0x53) : data;

    internal void SetFlags(byte flags) => Set(FlagsTag, new byte[] { flags });
    internal void SetSalt(ReadOnlyMemory<byte> salt) => Set(SaltTag, salt);
    internal void SetStoredKey(ReadOnlyMemory<byte> key) => Set(ManagementKeyTag, key);

    // The returned encoding is owned by the caller and can contain a management key.
    internal byte[] Encode()
    {
        if (IsEmpty)
            return [];

        using var writer = new TlvWriter();
        using (writer.PushNested(_wrapper))
        {
            foreach (var field in _fields)
            {
                if (field.Original.IsEmpty)
                    writer.Write(field.Tag, field.Value.Span);
                else
                    writer.WriteRaw(field.Original.Span);
            }
        }

        // PUT DATA wraps the object in TAG 0x53; keep the whole object within a two-byte length.
        if (writer.WrittenSpan.Length > ushort.MaxValue)
            throw new InvalidOperationException("The PIN-only metadata object is too large to write.");
        return writer.Encode();
    }

    private static ReadOnlyMemory<byte> Unwrap(ReadOnlyMemory<byte> data, byte tag)
    {
        if (data.Span[0] != tag)
            throw new BadResponseException("The PIN-only metadata object does not start with the expected wrapper tag.");
        var reader = new TlvReader(data.Span);
        if (!TryReadField(ref reader, out _, out int encodedLength, out int valueLength) || encodedLength != data.Length)
            throw new BadResponseException("Unexpected bytes after PIN-only metadata wrapper.");
        return data[(encodedLength - valueLength)..];
    }

    // Reads the next field's tag, encoded length and value length. Child payloads are opaque.
    private static bool TryReadField(ref TlvReader reader, out int tag, out int encodedLength, out int valueLength)
    {
        TlvElement element;
        try
        {
            if (!reader.TryRead(out element))
            {
                (tag, encodedLength, valueLength) = (0, 0, 0);
                return false;
            }
        }
        catch (BadResponseException ex)
        {
            throw new BadResponseException("Malformed PIN-only metadata TLV.", ex);
        }

        if (element.Tag == 0)
            throw new BadResponseException("Malformed PIN-only metadata TLV.");
        (tag, encodedLength, valueLength) = (element.Tag, element.EncodedValue.Length, element.Value.Length);
        return true;
    }

    private static bool IsModeled(byte wrapper, int tag) => wrapper == AdminTag
        ? tag is FlagsTag or SaltTag or TimestampTag
        : tag == ManagementKeyTag;

    private static bool IsValidLength(int tag, int length) => tag switch
    {
        FlagsTag => length == 1,
        SaltTag => length == 16,
        TimestampTag => length <= 8, // .NET V1 (trimmed LE) and Python (four-byte BE); do not interpret.
        ManagementKeyTag => length is 16 or 24 or 32,
        _ => false,
    };

    private int Find(int tag) => _fields.FindIndex(field => field.Tag == tag);

    private ReadOnlyMemory<byte> Get(byte tag)
    {
        int index = Find(tag);
        return index >= 0 ? _fields[index].Value : default;
    }

    private void Set(byte tag, ReadOnlyMemory<byte> value)
    {
        int index = Find(tag);
        if (value.IsEmpty)
        {
            if (index >= 0)
                _fields.RemoveAt(index);
        }
        else if (index >= 0)
            _fields[index] = new Field(tag, value, default);
        else
            _fields.Add(new Field(tag, value, default));
    }

    public void Dispose() => _response.Clear();

    private readonly record struct Field(int Tag, ReadOnlyMemory<byte> Value, ReadOnlyMemory<byte> Original);
}