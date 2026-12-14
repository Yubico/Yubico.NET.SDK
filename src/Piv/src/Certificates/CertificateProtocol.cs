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

using Microsoft.Extensions.Logging;
using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Utilities;
using Yubico.YubiKit.Piv.Backends;
using Yubico.YubiKit.Piv.DataObjects;

namespace Yubico.YubiKit.Piv.Certificates;

#pragma warning disable CS1573 // Public XML docs live on PivSession/IPivSession; these are internal protocol helpers.

internal static class CertificateProtocol
{
    private const byte TagCertificate = 0x70;
    private const byte TagCertificateInfo = 0x71;
    private const byte TagLrc = 0xFE;
    private const byte CompressedCertificate = 0x01;
    private const byte UncompressedCertificate = 0x00;
    private const int AutomaticCompressionThreshold = 1856;
    private const int DecompressedCertificateLimit = 64 * 1024;

    private static ILogger Logger => YubiKitLogging.LoggerFactory.CreateLogger(typeof(CertificateProtocol));

    /// <summary>
    /// Gets the certificate stored in the specified slot.
    /// </summary>
    /// <param name="slot">The slot to read from.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <returns>The certificate, or null if the slot is empty.</returns>
    internal static async Task<X509Certificate2?> GetCertificateAsync(
        IBackend backend,
        Slot slot,
        CancellationToken cancellationToken = default)
    {
        Logger.LogDebug("PIV: Getting certificate from slot 0x{Slot:X2}", (byte)slot);

        // Get the object ID for this slot
        int objectId = GetCertificateObjectId(slot);

        // Read the data object
        var certData = await DataObjectProtocol.GetObjectAsync(backend, objectId, cancellationToken).ConfigureAwait(false);

        if (certData.Length == 0)
        {
            return null;
        }

        // Parse TLV: TAG 0x70 (cert) + TAG 0x71 (info) + TAG 0xFE (LRC)
        // Note: GetObjectAsync already unwraps the outer 0x53 tag
        var (certBytes, mode) = ParseCertificateObject(certData);
        if (mode is not (CompressedCertificate or UncompressedCertificate))
            throw new NotSupportedException($"Unsupported PIV certificate compression mode 0x{mode:X2}. Inspect the raw certificate object instead.");

        if (certBytes is null || certBytes.Length == 0)
        {
            return null;
        }

        // Decompress if needed
        if (mode == CompressedCertificate)
            certBytes = DecompressCertificate(certBytes, cancellationToken);

        try
        {
#pragma warning disable SYSLIB0057 // X509Certificate2(byte[]) is obsolete
            return new X509Certificate2(certBytes);
#pragma warning restore SYSLIB0057
        }
        catch (CryptographicException ex)
        {
            throw new BadResponseException($"The certificate stored for slot 0x{(byte)slot:X2} is not a valid X.509 certificate.", ex);
        }
    }

    /// <summary>
    /// Reads the certificate bytes and the compression mode from a certificate object.
    /// A repeated tag's last value wins; a missing or empty TAG 0x71 means uncompressed.
    /// </summary>
    /// <exception cref="BadResponseException">The object is not valid BER-TLV.</exception>
    private static (byte[]? Certificate, byte Mode) ParseCertificateObject(ReadOnlySpan<byte> certificateObject)
    {
        try
        {
            var reader = new TlvReader(certificateObject, new TlvReaderOptions { AllowDuplicateTags = true });
            byte[]? certificate = reader.TryGetValue(TagCertificate, out var value) ? value.ToArray() : null;
            byte mode = reader.TryGetValue(TagCertificateInfo, out var info) && !info.IsEmpty
                ? info[0]
                : UncompressedCertificate;
            return (certificate, mode);
        }
        catch (FormatException ex)
        {
            throw new BadResponseException("The certificate object is not valid BER-TLV.", ex);
        }
    }

    // The compressed certificate is already in memory, so decompression reads synchronously.
    private static byte[] DecompressCertificate(byte[] encoded, CancellationToken cancellationToken)
    {
        bool isNetId = encoded.AsSpan().StartsWith((ReadOnlySpan<byte>)[0x01, 0x00]);
        if (isNetId && encoded.Length < 4)
            throw new BadResponseException("The Net iD certificate compression header is truncated.");

        int offset = isNetId ? 4 : 0;
        using var input = new MemoryStream(encoded, offset, encoded.Length - offset, writable: false);
        using Stream decoder = isNetId
            ? new ZLibStream(input, CompressionMode.Decompress)
            : new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        byte[] chunk = ArrayPool<byte>.Shared.Rent(4096);
        try
        {
            int read;
            do
            {
                cancellationToken.ThrowIfCancellationRequested();
                read = decoder.Read(chunk, 0, 4096);
                if (read > DecompressedCertificateLimit - output.Length)
                    throw new BadResponseException("The decompressed certificate exceeds the SDK's 64 KiB safety limit.");
                output.Write(chunk, 0, read);
            }
            while (read != 0);
        }
        catch (InvalidDataException ex)
        {
            throw new BadResponseException("The compressed certificate data is corrupt.", ex);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
        }

        if (isNetId && output.Length != BinaryPrimitives.ReadUInt16LittleEndian(encoded.AsSpan(2, 2)))
            throw new BadResponseException("The decompressed certificate does not match the Net iD header length.");

        return output.ToArray();
    }

    /// <summary>
    /// Stores a certificate in the specified slot.
    /// </summary>
    /// <param name="slot">The slot to write to.</param>
    /// <param name="certificate">The certificate to store.</param>
    /// <param name="compression">Whether to never compress, always compress, or compress certificates over 1856 bytes.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    internal static async Task StoreCertificateAsync(
        IBackend backend,
        Slot slot,
        X509Certificate2 certificate,
        CertificateCompression compression = CertificateCompression.Never,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(compression))
            throw new ArgumentOutOfRangeException(nameof(compression), "Unknown certificate compression policy.");

        Logger.LogDebug("PIV: Storing certificate in slot 0x{Slot:X2}", (byte)slot);

        var certBytes = certificate.RawData;
        bool shouldCompress = compression switch
        {
            CertificateCompression.Always => true,
            CertificateCompression.Automatic => certBytes.Length > AutomaticCompressionThreshold,
            _ => false
        };

        if (shouldCompress)
        {
            using var output = new MemoryStream();
            using (var gzip = new GZipStream(output, CompressionLevel.Optimal))
            {
                await gzip.WriteAsync(certBytes, cancellationToken).ConfigureAwait(false);
            }
            certBytes = output.ToArray();
        }

        // Build TLV: TAG 0x70 (cert) + TAG 0x71 (info) + TAG 0xFE (LRC)
        // Note: PutObjectAsync adds the outer 0x53 wrapper
        using var writer = new TlvWriter();
        writer.Write(TagCertificate, certBytes);
        writer.Write(TagCertificateInfo, [shouldCompress ? CompressedCertificate : UncompressedCertificate]);
        writer.Write(TagLrc, []);

        // Write to object
        int objectId = GetCertificateObjectId(slot);
        await DataObjectProtocol.PutObjectAsync(backend, objectId, writer.WrittenMemory, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Deletes the certificate from the specified slot.
    /// </summary>
    internal static async Task DeleteCertificateAsync(
        IBackend backend,
        Slot slot,
        CancellationToken cancellationToken = default)
    {
        Logger.LogDebug("PIV: Deleting certificate from slot 0x{Slot:X2}", (byte)slot);

        int objectId = GetCertificateObjectId(slot);
        await DataObjectProtocol.PutObjectAsync(backend, objectId, null, cancellationToken).ConfigureAwait(false);
    }

    internal static int GetCertificateObjectId(Slot slot)
    {
        // Retired key references and certificate object identifiers are parallel contiguous ranges.
        if (slot is >= Slot.Retired1 and <= Slot.Retired20)
            return DataObject.Retired1 + ((byte)slot - (byte)Slot.Retired1);
        return slot switch
        {
            Slot.Authentication => DataObject.Authentication,
            Slot.Signature => DataObject.Signature,
            Slot.KeyManagement => DataObject.KeyManagement,
            Slot.CardAuthentication => DataObject.CardAuthentication,
            Slot.Attestation => DataObject.Attestation,
            _ => throw new ArgumentException($"Slot 0x{(byte)slot:X2} does not support certificates", nameof(slot))
        };
    }
}