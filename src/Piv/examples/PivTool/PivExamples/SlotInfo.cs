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

using Yubico.YubiKit.Piv.Examples.PivTool.PivExamples.Results;

namespace Yubico.YubiKit.Piv.Examples.PivTool.PivExamples;

/// <summary>
/// Demonstrates querying PIV slot information from a YubiKey.
/// </summary>
/// <remarks>
/// <para>
/// This class provides examples for querying the status of PIV slots,
/// including whether keys and certificates are present, and their metadata.
/// </para>
/// </remarks>
public static class SlotInfoQuery
{
    private static readonly (Slot Slot, string Name)[] StandardSlots =
    [
        (Slot.Authentication, "Authentication (9A)"),
        (Slot.Signature, "Digital Signature (9C)"),
        (Slot.KeyManagement, "Key Management (9D)"),
        (Slot.CardAuthentication, "Card Authentication (9E)")
    ];

    /// <summary>
    /// Gets information about all standard PIV slots.
    /// </summary>
    /// <param name="session">A PIV session.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Result containing slot information or error.</returns>
    /// <example>
    /// <code>
    /// await using var session = await device.CreatePivSessionAsync(cancellationToken: ct);
    /// 
    /// var result = await SlotInfoQuery.GetAllSlotsInfoAsync(session, ct);
    /// try
    /// {
    ///     if (result.IsSuccess)
    ///     {
    ///         foreach (var slot in result.Slots)
    ///             Console.WriteLine($"{slot.Name}: Key={slot.HasKey}, Cert={slot.HasCertificate}");
    ///     }
    /// }
    /// finally
    /// {
    ///     foreach (var slot in result.Slots)
    ///         slot.Certificate?.Dispose();
    /// }
    /// </code>
    /// </example>
    public static async Task<SlotInfoResult> GetAllSlotsInfoAsync(
        IPivSession session,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);

        var slots = new List<SlotInfo>(StandardSlots.Length);
        bool wasTransferred = false;
        try
        {

            foreach (var (slot, name) in StandardSlots)
            {
                var slotInfo = await GetSlotInfoAsync(session, slot, name, cancellationToken);
                slots.Add(slotInfo);
            }

            var result = SlotInfoResult.Succeeded(slots);
            wasTransferred = true;
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return SlotInfoResult.Failed($"Failed to get slot info: {ex.Message}");
        }
        finally
        {
            if (!wasTransferred)
            {
                foreach (var slot in slots)
                    slot.Certificate?.Dispose();
            }
        }
    }

    /// <summary>
    /// Gets information about a specific PIV slot.
    /// </summary>
    /// <param name="session">A PIV session.</param>
    /// <param name="slot">The slot to query.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Result containing slot information or error.</returns>
    public static async Task<SlotInfoResult> GetSlotInfoAsync(
        IPivSession session,
        Slot slot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);

        try
        {
            var name = GetSlotName(slot);
            var slotInfo = await GetSlotInfoAsync(session, slot, name, cancellationToken);
            return SlotInfoResult.Succeeded([slotInfo]);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return SlotInfoResult.Failed($"Failed to get slot info: {ex.Message}");
        }
    }

    private static async Task<SlotInfo> GetSlotInfoAsync(
        IPivSession session,
        Slot slot,
        string name,
        CancellationToken cancellationToken)
    {
        SlotMetadata? metadata = null;
        try
        {
            metadata = await session.GetSlotMetadataAsync(slot, cancellationToken);
        }
        catch (NotSupportedException)
        {
            // Metadata not supported on older firmware
        }

        var certificate = await session.GetCertificateAsync(slot, cancellationToken);

        return new SlotInfo
        {
            Slot = slot,
            Name = name,
            Metadata = metadata,
            Certificate = certificate
        };
    }

    private static string GetSlotName(Slot slot)
    {
        return slot switch
        {
            Slot.Authentication => "Authentication (9A)",
            Slot.Signature => "Digital Signature (9C)",
            Slot.KeyManagement => "Key Management (9D)",
            Slot.CardAuthentication => "Card Authentication (9E)",
            Slot.Attestation => "Attestation (F9)",
            _ => $"Slot {slot}"
        };
    }
}
