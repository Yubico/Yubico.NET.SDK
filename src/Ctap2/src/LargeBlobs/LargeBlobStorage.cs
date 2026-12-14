// Copyright 2025 Yubico AB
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

using System.Formats.Cbor;
using System.Security.Cryptography;
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Ctap2.Pin;

namespace Yubico.YubiKit.Ctap2.LargeBlobs;

/// <summary>
/// Provides operations for reading and writing large blobs on FIDO2 authenticators.
/// </summary>
/// <remarks>
/// <para>
/// The authenticatorLargeBlobs command allows storing arbitrary data associated with
/// discoverable credentials. Data is encrypted using the credential's largeBlobKey,
/// returned in the credential response envelope when largeBlobKey is requested. Do not assume the
/// authenticator derives this random storage key from the credential private key. Check both
/// largeBlobKey advertisement and largeBlobs:true; this helper does not perform capability preflight.
/// </para>
/// <para>
/// Large blobs share one serialized array. Reading ciphertext needs no PIN/UV parameter here, but
/// returning a credential's plaintext requires its key. Actual writes always require a supplied
/// protocol/token in this SDK, stricter than CTAP 2.3 §6.10.2's conditional device UV rule.
/// The device checks the opaque token's authorization when configured UV or alwaysUv:true requires it;
/// this helper does not inspect token permissions, validity or expiry.
/// </para>
/// <para>
/// For credentials created with largeBlobKey, use
/// <see cref="GetBlobAsync(ReadOnlyMemory{byte}, CancellationToken)"/> and
/// <see cref="SetBlobAsync(ReadOnlyMemory{byte}, ReadOnlyMemory{byte}, CancellationToken)"/>
/// to read/write blobs for specific credentials.
/// The alternative direct largeBlob extension is not implemented by this helper.
/// </para>
/// <para>
/// Limits are cached per helper from GetInfo: fragment length is maxMsgSize minus 64 (default 960),
/// and the reported maximum serialized array size gates writes. Normally these limits remain cached;
/// a write with no cached maximum array size reloads GetInfo and refreshes the fragment limit too.
/// Reads continue until a short/empty fragment; writes send sequential chunks with total length only
/// on the first chunk and authentication on each. Intermediate success is not a complete-array commit.
/// Coordinate the entire operation with other users of the session/shared array: there is no
/// sequence-wide lock, conflict detection, rollback or resume. After failure/cancellation, re-read
/// state rather than assuming no write occurred or blindly resuming at the failed offset.
/// </para>
/// <para>
/// The session, protocol and token are borrowed, not disposed or cleared by this helper. Keep them
/// usable and token storage unchanged throughout each awaited operation. Returned plaintext arrays
/// are caller-owned; clear them and caller-owned keys/data when finished, including later failures.
/// Internal membership probes, compression and authenticated-request copies are not comprehensively
/// cleared, so this is not an end-to-end sensitive-data cleanup guarantee.
/// </para>
/// </remarks>
public sealed class LargeBlobStorage : ILargeBlobStorage
{
    // CBOR map keys for authenticatorLargeBlobs
    private const int KeyGet = 0x01;
    private const int KeySet = 0x02;
    private const int KeyOffset = 0x03;
    private const int KeyLength = 0x04;
    private const int KeyPinUvAuthParam = 0x05;
    private const int KeyPinUvAuthProtocol = 0x06;

    // Response keys
    private const int KeyConfig = 0x01;

    // Hash size at the end of serialized array
    private const int ArrayHashSize = 16;

    private readonly ICtap2Session _session;
    private readonly IPinUvAuthProtocol? _protocol;
    private readonly ReadOnlyMemory<byte> _pinUvAuthToken;

    private const int DefaultMaxMsgSize = 1024;   // CTAP §6.4: "If this member is absent, a default value of 1024 is assumed"
    private const int FragmentOverhead = 64;       // CTAP §6.10.2: maxFragmentLength = maxMsgSize − 64
    private const int MaxSerializedSize = 16 * 1024 * 1024;
    private const int MaxReadFragments = 32768;

    private int? _maxFragmentLength;
    private int? _maxSerializedLargeBlobArray;
    private readonly bool _hasInfoSnapshot;

    /// <summary>Creates read-only storage. Fragment sizes come from the authenticator's GetInfo.</summary>
    /// <param name="session">A borrowed initialized session; keep it open through each operation.</param>
    public LargeBlobStorage(ICtap2Session session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
    }

    /// <summary>Creates read/write storage; writes need a PIN/UV token with the LargeBlobWrite permission.</summary>
    /// <param name="session">A borrowed initialized session.</param>
    /// <param name="protocol">A borrowed usable protocol matching the token; this helper does not dispose it.</param>
    /// <param name="pinUvAuthToken">Borrowed token with LargeBlobWrite authorization; keep storage stable until operations finish, then clear it when no longer needed.</param>
    public LargeBlobStorage(
        ICtap2Session session,
        IPinUvAuthProtocol protocol,
        ReadOnlyMemory<byte> pinUvAuthToken)
        : this(session)
    {
        ArgumentNullException.ThrowIfNull(protocol);
        _protocol = protocol;
        _pinUvAuthToken = pinUvAuthToken;
    }

    /// <summary>
    /// Creates storage whose limits come from a GetInfo snapshot the caller already holds, so the
    /// storage never queries GetInfo itself. Without a protocol the storage is read-only.
    /// </summary>
    /// <param name="session">A borrowed initialized session.</param>
    /// <param name="info">The caller's GetInfo snapshot.</param>
    /// <param name="protocol">A borrowed protocol matching the token, or null for read-only storage.</param>
    /// <param name="pinUvAuthToken">Borrowed token with LargeBlobWrite authorization; ignored without a protocol.</param>
    internal LargeBlobStorage(
        ICtap2Session session,
        AuthenticatorInfo info,
        IPinUvAuthProtocol? protocol,
        ReadOnlyMemory<byte> pinUvAuthToken)
        : this(session)
    {
        ArgumentNullException.ThrowIfNull(info);
        _protocol = protocol;
        _pinUvAuthToken = protocol is null ? default : pinUvAuthToken;
        _maxFragmentLength = (info.MaxMsgSize ?? DefaultMaxMsgSize) - FragmentOverhead;
        _maxSerializedLargeBlobArray = info.MaxSerializedLargeBlobArray;
        _hasInfoSnapshot = true;
    }

    /// <summary>
    /// CTAP §6.10.2: "maxFragmentLength = maxMsgSize − 64" with GetInfo's maxMsgSize (default 1024, §6.4).
    /// Cached per instance; LoadLimitsAsync can refresh it when a write has no reported maximum array size.
    /// </summary>
    private async ValueTask<int> GetMaxFragmentLengthAsync(CancellationToken cancellationToken)
    {
        if (_maxFragmentLength is null)
        {
            await LoadLimitsAsync(cancellationToken).ConfigureAwait(false);
        }

        return _maxFragmentLength!.Value;
    }

    private async Task LoadLimitsAsync(CancellationToken cancellationToken)
    {
        var info = await _session.GetInfoAsync(cancellationToken).ConfigureAwait(false);
        _maxFragmentLength = (info?.MaxMsgSize ?? DefaultMaxMsgSize) - FragmentOverhead;
        _maxSerializedLargeBlobArray = info?.MaxSerializedLargeBlobArray;
    }

    /// <summary>
    /// Reads the entire large blob array from the authenticator.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The large blob array.</returns>
    /// <remarks>
    /// Short/hash-corrupt data becomes the initial empty array. Malformed fragments and malformed
    /// CBOR behind a valid hash throw. Reads are bounded by the advertised size (when present),
    /// an SDK ceiling of 16 MiB and at most 32768 fragments, including the final short or empty fragment.
    /// </remarks>
    /// <exception cref="CtapException">Thrown when the operation fails.</exception>
    /// <exception cref="BadResponseException">
    /// A fragment response is malformed or exceeds the requested or array limit, the GetInfo limits are
    /// unusable, or the array behind a valid hash is malformed.
    /// </exception>
    public async Task<LargeBlobArray> ReadLargeBlobArrayAsync(CancellationToken cancellationToken = default)
    {
        var data = await ReadRawBlobAsync(cancellationToken).ConfigureAwait(false);

        // CTAP §6.10.2: if the stored bytes are shorter than 17 or the trailing hash does not match,
        // "the platform MUST treat the large-blob array as the initial large-blob array", i.e. empty.
        // Malformed CBOR behind a valid hash is still an error.
        if (!LargeBlobArray.HasValidHash(data))
        {
            return LargeBlobArray.CreateEmpty();
        }

        try
        {
            return LargeBlobArray.Deserialize(data);
        }
        catch (Exception ex) when (IsMalformedResponse(ex))
        {
            throw new BadResponseException("The authenticator returned a malformed large-blob array.", ex);
        }
    }

    private static bool IsMalformedResponse(Exception ex) =>
        ex is CborContentException or OverflowException or InvalidOperationException and not ObjectDisposedException;

    /// <summary>
    /// Writes the entire large blob array to the authenticator.
    /// </summary>
    /// <param name="array">The array to write.</param>
    /// <remarks>
    /// Replaces the complete shared array, not only one credential's entry. Keep entry/list storage
    /// unchanged until completion and preserve other clients' entries where possible. A failed call
    /// can leave changed/torn state; there is no transactional rollback or conflict detection.
    /// The serialized array must fit the same byte and fragment limits as a subsequent read.
    /// </remarks>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="InvalidOperationException">Thrown when PIN/UV auth is not configured, or the serialized
    /// array exceeds the effective read/write limit.</exception>
    /// <exception cref="CtapException">Thrown when the operation fails.</exception>
    /// <exception cref="BadResponseException">The GetInfo limits leave no usable fragment or array size.</exception>
    public async Task WriteLargeBlobArrayAsync(
        LargeBlobArray array,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(array);

        if (_protocol is null)
        {
            throw new InvalidOperationException(
                "PIN/UV authentication is required for writing large blobs. " +
                "Use the constructor that accepts a protocol and token.");
        }

        // CTAP §6.10.2: "Platforms MUST NOT attempt to write a serialized large-blob array that exceeds the
        // maxSerializedLargeBlobArray reported by the authenticator in the authenticatorGetInfo response."
        if (_maxSerializedLargeBlobArray is null && !_hasInfoSnapshot)
        {
            await LoadLimitsAsync(cancellationToken).ConfigureAwait(false);
        }

        int maxFragmentLength = await GetMaxFragmentLengthAsync(cancellationToken).ConfigureAwait(false);
        int max = GetEffectiveArrayCapacity(maxFragmentLength);
        var serialized = array.Serialize();
        if (serialized.Length > max)
        {
            throw new InvalidOperationException(
                $"Serialized large-blob array is {serialized.Length} bytes; the effective read/write limit is {max} bytes.");
        }

        await WriteRawBlobAsync(serialized, maxFragmentLength, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Gets the blob data for a specific credential.
    /// </summary>
    /// <param name="largeBlobKey">The credential's largeBlobKey (32 bytes).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Caller-owned plaintext to clear after use, or null if no entry decrypts within the SDK's 1 MiB read cap.</returns>
    /// <exception cref="ArgumentException">Thrown when largeBlobKey is not 32 bytes.</exception>
    /// <exception cref="CtapException">Thrown when reading fails.</exception>
    /// <exception cref="BadResponseException">The stored array cannot be read; see <see cref="ReadLargeBlobArrayAsync"/>.</exception>
    /// <exception cref="InvalidDataException">A decrypted entry cannot inflate to its declared original size.</exception>
    public async Task<byte[]?> GetBlobAsync(
        ReadOnlyMemory<byte> largeBlobKey,
        CancellationToken cancellationToken = default)
    {
        if (largeBlobKey.Length != 32)
        {
            throw new ArgumentException("Large blob key must be 32 bytes.", nameof(largeBlobKey));
        }

        var array = await ReadLargeBlobArrayAsync(cancellationToken).ConfigureAwait(false);
        return array.FindAndDecrypt(largeBlobKey.Span);
    }

    /// <summary>
    /// Sets the blob data for a specific credential.
    /// </summary>
    /// <param name="largeBlobKey">The credential's largeBlobKey (32 bytes).</param>
    /// <param name="data">The data to store.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <remarks>
    /// <para>
    /// This operation replaces entries that decrypt with this key within the SDK read cap.
    /// It reads the current array, removes those matching entries,
    /// adds the new encrypted entry, and writes the array back.
    /// This is a full-array read-modify-write, not an atomic per-credential update. Foreign entries are
    /// preserved only within LargeBlobArray's modeled scope. The SDK limits plaintext to 1 MiB on
    /// both read and write, independently of the serialized array limit. Inputs are borrowed through
    /// the completed await.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentException">Thrown when largeBlobKey is not 32 bytes.</exception>
    /// <exception cref="InvalidOperationException">Thrown when PIN/UV auth is not configured.</exception>
    /// <exception cref="CtapException">Thrown when the operation fails.</exception>
    /// <exception cref="BadResponseException">The stored array cannot be read, or the GetInfo limits are unusable.</exception>
    public async Task SetBlobAsync(
        ReadOnlyMemory<byte> largeBlobKey,
        ReadOnlyMemory<byte> data,
        CancellationToken cancellationToken = default)
    {
        if (largeBlobKey.Length != 32)
        {
            throw new ArgumentException("Large blob key must be 32 bytes.", nameof(largeBlobKey));
        }

        ArgumentOutOfRangeException.ThrowIfGreaterThan((ulong)data.Length, LargeBlobEntry.MaxOriginalSize, nameof(data));

        // Read current array
        var array = await ReadLargeBlobArrayAsync(cancellationToken).ConfigureAwait(false);

        // Remove existing entry for this key (if any)
        var newEntries = new List<LargeBlobEntry>();
        foreach (var entry in array.Entries)
        {
            if (!BelongsToCredential(entry, largeBlobKey.Span))
            {
                // Keep entries that don't decrypt with this key
                newEntries.Add(entry);
            }
        }

        // Add new encrypted entry
        var newEntry = LargeBlobEntry.Encrypt(largeBlobKey.Span, data.Span);
        newEntries.Add(newEntry);

        // Write back
        var newArray = new LargeBlobArray { Entries = newEntries };
        await WriteLargeBlobArrayAsync(newArray, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Deletes the blob data for a specific credential.
    /// </summary>
    /// <param name="largeBlobKey">The credential's largeBlobKey (32 bytes).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>True after rewriting the array without matching decryptable entries; false when none matched, including entries above the read cap.</returns>
    /// <remarks>
    /// Reads and rewrites the full shared array without a transaction or conflict lock. A read-only
    /// helper can return false without writing; a matching entry requires configured write authentication.
    /// Successful membership probes currently leave discarded plaintext copies. Failure/cancellation
    /// does not establish rollback; re-read storage before deciding how to recover.
    /// </remarks>
    /// <exception cref="ArgumentException">Thrown when largeBlobKey is not 32 bytes.</exception>
    /// <exception cref="InvalidOperationException">Thrown when PIN/UV auth is not configured.</exception>
    /// <exception cref="CtapException">Thrown when the operation fails.</exception>
    /// <exception cref="BadResponseException">The stored array cannot be read, or the GetInfo limits are unusable.</exception>
    public async Task<bool> DeleteBlobAsync(
        ReadOnlyMemory<byte> largeBlobKey,
        CancellationToken cancellationToken = default)
    {
        if (largeBlobKey.Length != 32)
        {
            throw new ArgumentException("Large blob key must be 32 bytes.", nameof(largeBlobKey));
        }

        // Read current array
        var array = await ReadLargeBlobArrayAsync(cancellationToken).ConfigureAwait(false);

        // Find and remove entry for this key
        var newEntries = new List<LargeBlobEntry>();
        var wasFound = false;

        foreach (var entry in array.Entries)
        {
            if (BelongsToCredential(entry, largeBlobKey.Span))
            {
                wasFound = true;
                // Skip this entry (delete it)
            }
            else
            {
                newEntries.Add(entry);
            }
        }

        if (!wasFound)
        {
            return false;
        }

        // Write back
        var newArray = new LargeBlobArray { Entries = newEntries };
        await WriteLargeBlobArrayAsync(newArray, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Reads raw blob data from the authenticator (for advanced use).
    /// </summary>
    private static bool BelongsToCredential(LargeBlobEntry entry, ReadOnlySpan<byte> key)
    {
        byte[]? plaintext = entry.TryDecrypt(key);
        CryptographicOperations.ZeroMemory(plaintext);
        return plaintext is not null;
    }

    private async Task<byte[]> ReadRawBlobAsync(CancellationToken cancellationToken)
    {
        int maxFragmentLength = await GetMaxFragmentLengthAsync(cancellationToken).ConfigureAwait(false);
        int maximum = GetEffectiveArrayCapacity(maxFragmentLength);
        using var result = new MemoryStream();
        int offset = 0;
        int maxReads = maximum / maxFragmentLength + 1;

        for (int i = 0; i < maxReads; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var fragment = await ReadFragmentAsync(offset, maxFragmentLength, cancellationToken)
                .ConfigureAwait(false);

            if (fragment.Length > maxFragmentLength || fragment.Length > maximum - offset)
            {
                throw new BadResponseException("Large-blob fragment exceeds the request or array limit.");
            }

            result.Write(fragment.Span);
            offset += fragment.Length;

            // If we got less than requested, we're done
            if (fragment.Length < maxFragmentLength)
            {
                return result.ToArray();
            }
        }

        throw new BadResponseException("Large-blob read exceeded the fragment limit.");
    }

    private int GetEffectiveArrayCapacity(int maxFragmentLength)
    {
        if (maxFragmentLength <= 0 || _maxSerializedLargeBlobArray is < 0)
            throw new BadResponseException("Invalid large-blob limits in GetInfo.");

        // A read ends only on a short fragment (empty when the length is an exact multiple).
        long fragmentCapacity = (long)maxFragmentLength * MaxReadFragments - 1;
        int byteCapacity = Math.Min(_maxSerializedLargeBlobArray ?? MaxSerializedSize, MaxSerializedSize);
        return (int)Math.Min(byteCapacity, fragmentCapacity);
    }

    /// <summary>
    /// Reads a single fragment from the blob.
    /// </summary>
    private async Task<ReadOnlyMemory<byte>> ReadFragmentAsync(
        int offset,
        int length,
        CancellationToken cancellationToken)
    {
        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(2);

        // 0x01: get (number of bytes to read)
        writer.WriteInt32(KeyGet);
        writer.WriteInt32(length);

        // 0x03: offset
        writer.WriteInt32(KeyOffset);
        writer.WriteInt32(offset);

        writer.WriteEndMap();

        // Build full request: command byte + CBOR payload
        var payload = writer.Encode();
        var request = new byte[1 + payload.Length];
        request[0] = CtapCommand.LargeBlobs;
        payload.CopyTo(request.AsMemory(1));

        var response = await _session.SendCborRequestAsync(
            request,
            cancellationToken).ConfigureAwait(false);

        // Parse response - should have config (0x01) with the data
        try
        {
            return ParseReadResponse(response);
        }
        catch (Exception ex) when (IsMalformedResponse(ex))
        {
            throw new BadResponseException("The authenticator returned a malformed large-blob fragment.", ex);
        }
    }

    /// <summary>
    /// Writes raw blob data to the authenticator (for advanced use).
    /// </summary>
    private async Task WriteRawBlobAsync(
        ReadOnlyMemory<byte> data,
        int maxFragmentLength,
        CancellationToken cancellationToken)
    {
        var totalLength = data.Length;
        var offset = 0;

        while (offset < totalLength)
        {
            var remaining = totalLength - offset;
            var fragmentLength = Math.Min(remaining, maxFragmentLength);
            var fragment = data.Slice(offset, fragmentLength);

            await WriteFragmentAsync(fragment, offset, totalLength, cancellationToken)
                .ConfigureAwait(false);

            offset += fragmentLength;
        }
    }

    /// <summary>
    /// Writes a single fragment to the blob.
    /// </summary>
    private async Task WriteFragmentAsync(
        ReadOnlyMemory<byte> fragment,
        int offset,
        int totalLength,
        CancellationToken cancellationToken)
    {
        // Authenticate a 70-byte message: 32*0xff || 0x0c00 || LE32(offset) || SHA-256(fragment).
        // First, compute SHA-256 of the fragment
        Span<byte> fragmentHash = stackalloc byte[32];
        SHA256.HashData(fragment.Span, fragmentHash);

        // Build auth message per CTAP 2.1-2.3 §6.10.2:
        // authenticate(pinUvAuthToken, 32*0xff || 0x0C || 0x00 || uint32LittleEndian(offset) || SHA-256(contents of set byte string))
        var authMessage = new byte[32 + 2 + 4 + 32];
        authMessage.AsSpan(0, 32).Fill(0xff);
        authMessage[32] = CtapCommand.LargeBlobs; // 0x0C
        authMessage[33] = 0x00;
        BitConverter.TryWriteBytes(authMessage.AsSpan(34, 4), offset);
        if (!BitConverter.IsLittleEndian)
        {
            authMessage.AsSpan(34, 4).Reverse();
        }
        fragmentHash.CopyTo(authMessage.AsSpan(38));

        var pinUvAuthParam = _protocol!.Authenticate(_pinUvAuthToken.Span, authMessage);

        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);

        var mapCount = offset == 0 ? 5 : 4; // length only sent with first fragment
        writer.WriteStartMap(mapCount);

        // 0x02: set (data to write)
        writer.WriteInt32(KeySet);
        writer.WriteByteString(fragment.Span);

        // 0x03: offset
        writer.WriteInt32(KeyOffset);
        writer.WriteInt32(offset);

        // 0x04: length (only for first fragment)
        if (offset == 0)
        {
            writer.WriteInt32(KeyLength);
            writer.WriteInt32(totalLength);
        }

        // 0x05: pinUvAuthParam
        writer.WriteInt32(KeyPinUvAuthParam);
        writer.WriteByteString(pinUvAuthParam);

        // 0x06: pinUvAuthProtocol
        writer.WriteInt32(KeyPinUvAuthProtocol);
        writer.WriteInt32(_protocol.Version);

        writer.WriteEndMap();

        // Build full request: command byte + CBOR payload
        var payload = writer.Encode();
        var request = new byte[1 + payload.Length];
        request[0] = CtapCommand.LargeBlobs;
        payload.CopyTo(request.AsMemory(1));

        await _session.SendCborRequestAsync(
            request,
            cancellationToken).ConfigureAwait(false);
    }

    private static ReadOnlyMemory<byte> ParseReadResponse(ReadOnlyMemory<byte> response)
    {
        var reader = new CborReader(response, CborConformanceMode.Ctap2Canonical);
        reader.ReadStartMap();
        ReadOnlyMemory<byte>? config = null;

        while (reader.PeekState() is not CborReaderState.EndMap)
        {
            var key = reader.ReadInt32();

            if (key == KeyConfig)
            {
                if (reader.PeekState() is not CborReaderState.ByteString)
                {
                    throw new CborContentException("Large-blob fragment must be a byte string.");
                }
                config = reader.ReadDefiniteLengthByteString();
            }
            else
            {
                reader.SkipValue();
            }
        }

        reader.ReadEndMap();
        if (reader.BytesRemaining != 0)
        {
            throw new CborContentException("Unexpected bytes after the large-blob response map.");
        }
        return config ?? throw new CborContentException("Large-blob response is missing its fragment.");
    }
}