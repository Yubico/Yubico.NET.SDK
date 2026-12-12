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
using Yubico.YubiKit.Core;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Utilities;
using Yubico.YubiKit.Piv.Backends;

namespace Yubico.YubiKit.Piv.DataObjects;

#pragma warning disable CS1573 // Public XML docs live on PivSession/IPivSession; these are internal protocol helpers.

/// <summary>
/// Reads and writes typed PIV data objects (CHUID, CCC, ADMIN DATA, Key History) on top of the
/// raw <see cref="DataObjectProtocol"/> GET/PUT DATA helpers.
/// </summary>
internal static class TypedDataObjectProtocol
{
    private static ILogger Logger => YubiKitLogging.CreateLogger(nameof(TypedDataObjectProtocol));

    internal static async Task<CardholderUniqueId> GetCardholderUniqueIdAsync(
        IBackend backend,
        CancellationToken cancellationToken = default)
    {
        Logger.LogDebug("PIV: Getting CHUID");
        var raw = await DataObjectProtocol.GetObjectAsync(backend, DataObject.Chuid, cancellationToken).ConfigureAwait(false);

        try
        {
            return CardholderUniqueId.Decode(raw);
        }
        catch (BadResponseException ex)
        {
            throw new ApduException("CHUID object is not encoded as expected.", ex);
        }
    }

    internal static async Task SetCardholderUniqueIdAsync(
        IBackend backend,
        CardholderUniqueId cardholderUniqueId,
        CancellationToken cancellationToken = default)
    {
        Logger.LogDebug("PIV: Setting CHUID");
        using var writer = new TlvWriter();
        cardholderUniqueId.Encode(writer);
        await DataObjectProtocol.PutObjectAsync(
                backend, DataObject.Chuid, writer.WrittenSpan.IsEmpty ? null : writer.WrittenMemory, cancellationToken)
            .ConfigureAwait(false);
    }

    internal static async Task<CardCapabilityContainer> GetCardCapabilityContainerAsync(
        IBackend backend,
        CancellationToken cancellationToken = default)
    {
        Logger.LogDebug("PIV: Getting CCC");
        var raw = await DataObjectProtocol.GetObjectAsync(backend, DataObject.Capability, cancellationToken).ConfigureAwait(false);

        try
        {
            return CardCapabilityContainer.Decode(raw);
        }
        catch (BadResponseException ex)
        {
            throw new ApduException("CCC object is not encoded as expected.", ex);
        }
    }

    internal static async Task SetCardCapabilityContainerAsync(
        IBackend backend,
        CardCapabilityContainer cardCapabilityContainer,
        CancellationToken cancellationToken = default)
    {
        Logger.LogDebug("PIV: Setting CCC");
        using var writer = new TlvWriter();
        cardCapabilityContainer.Encode(writer);
        await DataObjectProtocol.PutObjectAsync(
                backend, DataObject.Capability, writer.WrittenSpan.IsEmpty ? null : writer.WrittenMemory, cancellationToken)
            .ConfigureAwait(false);
    }

    internal static async Task<AdminData> GetAdminDataAsync(
        IBackend backend,
        CancellationToken cancellationToken = default)
    {
        Logger.LogDebug("PIV: Getting ADMIN DATA");
        var raw = await DataObjectProtocol.GetObjectAsync(backend, DataObject.AdminData, cancellationToken).ConfigureAwait(false);

        try
        {
            return AdminData.Decode(raw);
        }
        catch (BadResponseException ex)
        {
            throw new ApduException("ADMIN DATA object is not encoded as expected.", ex);
        }
    }

    internal static async Task SetAdminDataAsync(
        IBackend backend,
        AdminData adminData,
        CancellationToken cancellationToken = default)
    {
        Logger.LogDebug("PIV: Setting ADMIN DATA");
        using var writer = new TlvWriter();
        adminData.Encode(writer);
        await DataObjectProtocol.PutObjectAsync(
                backend, DataObject.AdminData, writer.WrittenSpan.IsEmpty ? null : writer.WrittenMemory, cancellationToken)
            .ConfigureAwait(false);
    }

    internal static async Task<KeyHistory> GetKeyHistoryAsync(
        IBackend backend,
        CancellationToken cancellationToken = default)
    {
        Logger.LogDebug("PIV: Getting Key History");
        var raw = await DataObjectProtocol.GetObjectAsync(backend, DataObject.KeyHistory, cancellationToken).ConfigureAwait(false);

        try
        {
            return KeyHistory.Decode(raw);
        }
        catch (BadResponseException ex)
        {
            throw new ApduException("Key History object is not encoded as expected.", ex);
        }
    }

    internal static async Task SetKeyHistoryAsync(
        IBackend backend,
        KeyHistory keyHistory,
        CancellationToken cancellationToken = default)
    {
        Logger.LogDebug("PIV: Setting Key History");
        using var writer = new TlvWriter();
        keyHistory.Encode(writer);
        await DataObjectProtocol.PutObjectAsync(
                backend, DataObject.KeyHistory, writer.WrittenSpan.IsEmpty ? null : writer.WrittenMemory, cancellationToken)
            .ConfigureAwait(false);
    }
}