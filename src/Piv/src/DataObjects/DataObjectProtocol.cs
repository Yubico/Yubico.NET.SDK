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

using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Utilities;
using Yubico.YubiKit.Piv.Backends;

namespace Yubico.YubiKit.Piv.DataObjects;

#pragma warning disable CS1573 // Public XML docs live on PivSession/IPivSession; these are internal protocol helpers.

internal static class DataObjectProtocol
{
    private const byte Cla = 0x00;
    private const byte InsGetData = 0xCB;
    private const byte InsPutData = 0xDB;
    private const byte ObjectDataP1 = 0x3F;
    private const byte ObjectDataP2 = 0xFF;
    private const byte TagData = 0x53;
    private const byte TagObjectId = 0x5C;

    /// <summary>
    /// Reads a PIV data object.
    /// </summary>
    /// <param name="objectId">The object ID (e.g., from <see cref="DataObject"/>).</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <returns>The object data, or empty if the object doesn't exist.</returns>
    internal static async Task<byte[]> GetObjectAsync(
        IBackend backend,
        int objectId,
        CancellationToken cancellationToken = default)
    {
        var response = await GetObjectResponseAsync(backend, objectId, cancellationToken).ConfigureAwait(false);

        try
        {
            if (response.SW == SWConstants.FileOrApplicationNotFound)
                return [];
            if (!response.IsOK())
                throw ApduException.FromStatusWord(response.SW, $"Failed to read data object 0x{objectId:X6}");
            return UnwrapDataObjectResponse(response.Data.Span);
        }
        finally
        {
            response.Clear();
        }
    }

    internal static async Task<ApduResponse> GetObjectResponseAsync(IBackend backend, int objectId, CancellationToken cancellationToken)
    {
        using var writer = new TlvWriter();
        WriteObjectId(writer, objectId);
        var command = new ApduCommand(Cla, InsGetData, ObjectDataP1, ObjectDataP2, writer.WrittenMemory);
        return await backend.SendAsync(command, throwOnError: false, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Unwraps a GET DATA response that is wrapped in TAG 0x53. Bytes after the 0x53 element are ignored.
    /// </summary>
    /// <exception cref="BadResponseException">The 0x53 element is malformed.</exception>
    private static byte[] UnwrapDataObjectResponse(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
            return [];
        if (data[0] != TagData)
            return data.ToArray();
        try
        {
            return new TlvReader(data).ReadValue(TagData).ToArray();
        }
        catch (FormatException ex)
        {
            throw new BadResponseException("The GET DATA response has a malformed data object (0x53).", ex);
        }
    }

    /// <summary>
    /// Writes a PIV data object.
    /// </summary>
    /// <param name="objectId">The object ID.</param>
    /// <param name="data">The data to write, or null to delete the object.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    internal static async Task PutObjectAsync(
        IBackend backend,
        int objectId,
        ReadOnlyMemory<byte>? data,
        CancellationToken cancellationToken = default)
    {
        // TAG 0x5C [ object ID ] + TAG 0x53 [ data ]; the data can hold a management key, which the writer clears.
        using var writer = new TlvWriter();
        WriteObjectId(writer, objectId);
        writer.Write(TagData, data is { } value ? value.Span : []);
        var command = new ApduCommand(Cla, InsPutData, ObjectDataP1, ObjectDataP2, writer.WrittenMemory);
        var response = await backend.SendAsync(command, throwOnError: false, cancellationToken).ConfigureAwait(false);

        if (!response.IsOK())
        {
            throw ApduException.FromStatusWord(response.SW,
                $"Failed to write data object 0x{objectId:X6}");
        }
    }

    /// <summary>
    /// Writes an object ID as TAG 0x5C with its 1 to 3 big-endian bytes, without leading zero bytes.
    /// </summary>
    private static void WriteObjectId(TlvWriter writer, int objectId)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(objectId);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(objectId, 0xFFFFFF);

        ReadOnlySpan<byte> id = [(byte)(objectId >> 16), (byte)(objectId >> 8), (byte)objectId];
        int length = objectId switch
        {
            <= byte.MaxValue => 1,
            <= ushort.MaxValue => 2,
            _ => 3
        };
        writer.Write(TagObjectId, id[^length..]);
    }
}