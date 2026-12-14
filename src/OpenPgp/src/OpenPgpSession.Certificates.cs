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

using Microsoft.Extensions.Logging;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Utilities;

namespace Yubico.YubiKit.OpenPgp;

public sealed partial class OpenPgpSession
{
    /// <inheritdoc />
    public async Task<X509Certificate2?> GetCertificateAsync(
        KeyRef keyRef,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        _logger.LogDebug("Getting certificate for {Slot}", keyRef);

        if (keyRef == KeyRef.Att)
        {
            EnsureSupports(Features.Attestation);

            // Attestation certificate uses its own DO (0xFC)
            var attData = await GetDataCoreAsync(DataObject.AttCertificate, cancellationToken)
                .ConfigureAwait(false);
            return LoadStoredCertificate(attData);
        }

        EnsureSupports(Features.Certificates);

        // SELECT DATA to choose the certificate slot
        await SelectCertificateSlotAsync(keyRef, cancellationToken).ConfigureAwait(false);

        // Read certificate via DO 0x7F21
        try
        {
            var certData = await GetDataCoreAsync(DataObject.CardholderCertificate, cancellationToken)
                .ConfigureAwait(false);
            return LoadStoredCertificate(certData);
        }
        catch (ApduException ex) when (ex.StatusWord is SWConstants.DataNotFound)
        {
            // OpenPGP card v3.4.1 section 7.9: referenced data or DO not found (0x6A88).
            return null;
        }
    }

    /// <inheritdoc />
    public async Task PutCertificateAsync(
        KeyRef keyRef,
        X509Certificate2 certificate,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(certificate);

        _logger.LogInformation("Storing certificate for {Slot}", keyRef);

        if (keyRef == KeyRef.Att)
        {
            EnsureSupports(Features.Attestation);

            await PutDataAsync(DataObject.AttCertificate, certificate.RawData, cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        EnsureSupports(Features.Certificates);

        await SelectCertificateSlotAsync(keyRef, cancellationToken).ConfigureAwait(false);

        await PutDataAsync(DataObject.CardholderCertificate, certificate.RawData, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task DeleteCertificateAsync(
        KeyRef keyRef,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        _logger.LogInformation("Deleting certificate for {Slot}", keyRef);

        if (keyRef == KeyRef.Att)
        {
            EnsureSupports(Features.Attestation);

            await PutDataAsync(DataObject.AttCertificate, ReadOnlyMemory<byte>.Empty, cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        EnsureSupports(Features.Certificates);

        await SelectCertificateSlotAsync(keyRef, cancellationToken).ConfigureAwait(false);

        await PutDataAsync(DataObject.CardholderCertificate, ReadOnlyMemory<byte>.Empty, cancellationToken)
            .ConfigureAwait(false);
    }

    // ── Private Helpers ───────────────────────────────────────────────

    private static X509Certificate2? LoadStoredCertificate(ReadOnlyMemory<byte> data)
    {
        if (data.IsEmpty)
            return null;

        try
        {
            return X509CertificateLoader.LoadCertificate(data.Span);
        }
        catch (CryptographicException ex)
        {
            throw new BadResponseException("The certificate stored on the OpenPGP card is not a valid X.509 certificate.", ex);
        }
    }

    private async Task SelectCertificateSlotAsync(
        KeyRef keyRef,
        CancellationToken cancellationToken)
    {
        if (keyRef is not (KeyRef.Sig or KeyRef.Dec or KeyRef.Aut))
        {
            throw new ArgumentOutOfRangeException(nameof(keyRef),
                "Only Sig, Dec, and Aut slots support per-slot certificates.");
        }

        // Index = 3 - keyRef (ykman canonical: SIG=2, DEC=1, AUT=0)
        var index = (byte)(3 - (byte)keyRef);

        // Build SELECT_DATA payload: TLV(0x60, TLV(0x5C, [0x7F, 0x21]))
        byte[] tlvBytes;
        using (var writer = new TlvWriter())
        {
            using (writer.PushNested(0x60))
            {
                writer.Write(0x5C, [0x7F, 0x21]);
            }

            tlvBytes = writer.Encode();
        }

        // Firmware 5.2.0–5.4.3: prepend non-standard length byte before TLV
        byte[] selectDataPayload = IsSupported(FeatureSelectDataFix)
            ? tlvBytes
            : [(byte)tlvBytes.Length, .. tlvBytes];

        var command = new ApduCommand(
            0x00,
            (int)Ins.SelectData,
            index,
            0x04,
            selectDataPayload);

        await TransmitAsync(command, cancellationToken).ConfigureAwait(false);
    }
}