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

using System.Security.Cryptography;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Credentials;
using Yubico.YubiKit.Core.Protocols.Fido.Hid;
using Yubico.YubiKit.Core.Protocols.Otp.Hid;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Utilities;

namespace Yubico.YubiKit.Core.Devices;

/// <summary>
///     Reads read-only <see cref="DeviceInfo" /> from a YubiKey over any supported transport.
/// </summary>
/// <remarks>
///     This is Core-owned read-only discovery logic. It is used by composite-device discovery and is
///     shared with the Management module, which delegates its device-info read to this reader.
///     Mutating Management operations (configuration writes, set mode, reset) are owned by Management.
/// </remarks>
internal static class DeviceInfoReader
{
    private const int TagMoreDeviceInfo = 0x10;

    // SmartCard: Management GetDeviceInfo APDU instruction byte.
    private const byte InsGetDeviceInfo = 0x1D;

    // FIDO HID: Management read-config CTAP vendor command byte.
    private const byte CtapReadConfig = 0xC2;

    /// <summary>
    ///     Reads the full multi-page device info from the device over the supplied protocol.
    /// </summary>
    /// <param name="protocol">
    ///     A Core protocol over SmartCard, FIDO HID, or OTP HID. The reader does not own or dispose it.
    /// </param>
    /// <param name="defaultVersion">
    ///     Optional firmware version used in preference to the reported firmware tag. When null, that tag
    ///     supplies the version. A non-final qualifier can replace either with its own effective version.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="attempt">SDK identification deadline, checked before each new page or recovery.</param>
    /// <returns>The parsed <see cref="DeviceInfo" />.</returns>
    public static async Task<DeviceInfo> ReadAsync(
        IProtocol protocol,
        FirmwareVersion? defaultVersion,
        CancellationToken cancellationToken,
        DiscoveryAttempt? attempt = null)
    {
        ArgumentNullException.ThrowIfNull(protocol);

        byte page = 0;
        using var fields = new TlvWriter();

        var remainingPages = 1;
        while (remainingPages > 0)
        {
            --remainingPages;
            cancellationToken.ThrowIfCancellationRequested();
            attempt?.CheckDeadline();
            var pageData = page == 0 && attempt is not null && protocol is OtpHidProtocol otp
                ? await ReadInitialCapabilitiesAsync(otp, cancellationToken, attempt).ConfigureAwait(false)
                : await ReadPageAsync(protocol, page, cancellationToken).ConfigureAwait(false);
            try
            {
                remainingPages = AppendPageFields(pageData.AsSpan(1), page, fields) ?? remainingPages;
            }
            catch (FormatException ex)
            {
                throw new BadResponseException($"Device info page {page} is malformed. {ex.Message}", ex);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(pageData);
            }

            // The page index travels in the single P1 byte, so 256 pages is the protocol maximum.
            if (remainingPages > 0 && page == byte.MaxValue)
                throw new BadResponseException("Device info announces more than 256 pages.");

            ++page;
        }

        return DeviceInfo.Decode(fields.WrittenSpan, defaultVersion);
    }

    // Copies every element of the page except the more-data tag into fields. Returns the number of pages
    // still to read when the page has a nonempty more-data tag, otherwise null.
    private static int? AppendPageFields(ReadOnlySpan<byte> pageFields, byte page, TlvWriter fields)
    {
        var reader = new TlvReader(pageFields);
        int? remainingPages = null;
        var hasMoreData = false;
        while (reader.TryRead(out var element))
        {
            if (element.Tag != TagMoreDeviceInfo)
            {
                fields.WriteRaw(element.EncodedValue);
                continue;
            }

            if (hasMoreData)
                throw new BadResponseException($"Duplicate more-data tags in device info page {page}.");

            hasMoreData = true;
            if (!element.Value.IsEmpty)
                remainingPages = element.Value[^1];
        }

        return remainingPages;
    }

    private static async Task<byte[]> ReadInitialCapabilitiesAsync(OtpHidProtocol protocol, CancellationToken token,
        DiscoveryAttempt attempt)
    {
        try
        {
            return await ReadPageAsync(protocol, 0, token).ConfigureAwait(false);
        }
        catch (TimeoutException failure) when (!token.IsCancellationRequested &&
            protocol.IsLegacyIdentification && protocol.RecoveredFromResponseTimeout(failure))
        {
            token.ThrowIfCancellationRequested();
            attempt.CheckDeadline();
            return await ReadPageAsync(protocol, 0, token).ConfigureAwait(false);
        }
    }

    private static async Task<byte[]> ReadPageAsync(
        IProtocol protocol,
        byte page,
        CancellationToken cancellationToken)
    {
        var encodedResult = await ReadRawPageAsync(protocol, page, cancellationToken).ConfigureAwait(false);

        if (encodedResult.Length < 1)
            throw new BadResponseException($"Empty response for page {page}");

        var declaredLength = encodedResult[0];
        var actualLength = encodedResult.Length - 1;
        if (actualLength != declaredLength)
        {
            throw new BadResponseException(
                $"Invalid device info length for page {page}: declared {declaredLength}, actual {actualLength}.");
        }

        return encodedResult;
    }

    private static Task<byte[]> ReadRawPageAsync(IProtocol protocol, byte page, CancellationToken cancellationToken) =>
        protocol switch
        {
            ISmartCardProtocol sc => ReadSmartCardPageAsync(sc, page, cancellationToken),
            IFidoHidProtocol fido => ReadFidoPageAsync(fido, page, cancellationToken),
            IOtpHidProtocol otp => ReadOtpPageAsync(otp, page, cancellationToken),
            _ => throw new NotSupportedException(
                $"The protocol type {protocol.GetType().Name} is not supported for reading device info. " +
                "Supported types: ISmartCardProtocol, IFidoHidProtocol, IOtpHidProtocol.")
        };

    private static async Task<byte[]> ReadSmartCardPageAsync(
        ISmartCardProtocol protocol,
        byte page,
        CancellationToken cancellationToken)
    {
        var apdu = new ApduCommand
        {
            Cla = 0,
            Ins = InsGetDeviceInfo,
            P1 = page,
            P2 = 0
        };

        var response = await protocol.TransmitAndReceiveAsync(apdu, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return response.Data.ToArray();
    }

    private static async Task<byte[]> ReadFidoPageAsync(
        IFidoHidProtocol protocol,
        byte page,
        CancellationToken cancellationToken)
    {
        var pagePayload = new byte[] { page };
        var response = await protocol.SendCommandAsync(
                CtapReadConfig,
                pagePayload,
                UserPresenceNotification.None,
                cancellationToken)
            .ConfigureAwait(false);
        return response.ToArray();
    }

    private static async Task<byte[]> ReadOtpPageAsync(
        IOtpHidProtocol protocol,
        byte page,
        CancellationToken cancellationToken)
    {
        // CMD_YK4_CAPABILITIES with page payload. Page 0 sends an empty payload (Java sends null
        // which becomes a zero-filled frame); page > 0 sends a single page byte.
        var pagePayload = page == 0 ? ReadOnlyMemory<byte>.Empty : new byte[] { page };
        var response = await protocol.SendAndReceiveAsync(OtpConstants.CmdYk4Capabilities, pagePayload, cancellationToken)
            .ConfigureAwait(false);

        // Response format: [length][TLV data...][CRC16]. Validate CRC over length + data + CRC.
        if (response.IsEmpty)
            throw new BadResponseException("The OTP device information response is empty.");

        var totalLength = response.Span[0] + 1 + 2;
        if (totalLength > response.Length)
        {
            throw new BadResponseException(
                $"OTP response length field ({response.Span[0]}) exceeds buffer size ({response.Length}).");
        }

        if (!ChecksumUtils.CheckCrc(response.Span, totalLength))
            throw new BadResponseException("Invalid CRC in OTP response");

        // Return data without CRC: [length][TLV data...].
        return response[..(response.Span[0] + 1)].ToArray();
    }
}