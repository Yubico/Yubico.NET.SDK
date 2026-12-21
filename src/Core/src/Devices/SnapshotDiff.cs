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

using Yubico.YubiKit.Core.Abstractions;

namespace Yubico.YubiKit.Core.Devices;

/// <summary>Computes physical membership changes and refreshes retained devices' last-known metadata.</summary>
internal static class SnapshotDiff
{
    internal static (Dictionary<string, IYubiKey> Next, List<DeviceChange> Changes) Apply(
        Dictionary<string, IYubiKey> current, IEnumerable<IYubiKey> observed, long revision,
        HashSet<string>? disputed = null)
    {
        var observedByKey = new Dictionary<string, IYubiKey>();
        foreach (var device in observed)
            observedByKey[YubiKeyDevice.PhysicalIdentityKeyFor(device)] = device;

        PreserveUnconfirmedViews(current, observedByKey);
        if (disputed is { Count: > 0 })
            SuspendDisputed(current, observedByKey, disputed);

        var next = new Dictionary<string, IYubiKey>(observedByKey.Count);
        var removals = new List<DeviceChange>();
        var additions = new List<DeviceChange>();
        var updates = new List<DeviceChange>();
        foreach (var (key, existing) in current)
        {
            if (!observedByKey.ContainsKey(key))
                removals.Add(new DeviceRemoved(revision, existing));
        }

        // DeviceId describes the discovery evidence tier, not physical identity. Retain the published
        // object across tier changes so later removal still correlates with the original arrival.
        foreach (var (key, updated) in observedByKey)
        {
            if (!current.TryGetValue(key, out var existing))
            {
                next[key] = updated;
                additions.Add(new DeviceAdded(revision, updated));
                continue;
            }

            if (RequiresReplacement(existing, updated))
            {
                next[key] = updated;
                removals.Add(new DeviceRemoved(revision, existing));
                additions.Add(new DeviceAdded(revision, updated));
                continue;
            }

            next[key] = existing;
            if (RefreshRetained(existing, updated))
                updates.Add(new DeviceUpdated(revision, existing));
        }

        return (next, [.. removals, .. additions, .. updates]);
    }

    private static void SuspendDisputed(Dictionary<string, IYubiKey> current,
        Dictionary<string, IYubiKey> observed, HashSet<string> disputed)
    {
        foreach (var old in current.Values.OfType<YubiKeyDevice>().Where(d => disputed.Overlaps(d.InterfaceIds)))
        {
            if (observed.Values.OfType<YubiKeyDevice>().Any(d => d.InterfaceIds.Any(old.InterfaceIds.Contains)))
                continue;
            old.IsAwaitingConfirmation = true;
            observed[old.PhysicalIdentityKey] = old;
        }
    }

    // A skipped read is neither a new attachment nor evidence that an old one vanished.
    // Keep the display only when every previous path is still present, with no new member
    // or contradictory evidence. Never route through the previous grouping while uncertain.
    private static void PreserveUnconfirmedViews(Dictionary<string, IYubiKey> current,
        Dictionary<string, IYubiKey> observed)
    {
        var views = observed.Values.OfType<YubiKeyDevice>().ToList();
        if (!views.Any(v => v.IsUnconfirmedReader || (v.UsbBinding is not null && v.DeviceInfo is null)))
            return;
        foreach (var unavailable in views.Where(v => v.IsUnconfirmedReader))
            observed.Remove(unavailable.PhysicalIdentityKey);
        foreach (var old in current.Values.OfType<YubiKeyDevice>())
        {
            var parts = views.Where(v => v.InterfaceIds.Any(old.InterfaceIds.Contains)).ToList();
            if (!CanRetainUnconfirmedView(old, parts))
                continue;
            foreach (var part in parts)
                observed.Remove(part.PhysicalIdentityKey);
            old.IsAwaitingConfirmation = true;
            observed[old.PhysicalIdentityKey] = old;
        }
    }

    private static bool CanRetainUnconfirmedView(YubiKeyDevice previous, List<YubiKeyDevice> parts) =>
        previous.UsbBinding is not null &&
        HasIncompleteEvidence(parts) &&
        parts.All(part => part.UsbBinding is not null && !previous.HasConflictingAttachmentEvidence(part)) &&
        CoversSameInterfaces(previous, parts);

    private static bool HasIncompleteEvidence(List<YubiKeyDevice> parts) =>
        parts.Any(part => part.IsUnconfirmedReader) ||
        (parts.Count > 1 && parts.Any(part => part.DeviceInfo is null));

    private static bool CoversSameInterfaces(YubiKeyDevice previous, List<YubiKeyDevice> parts) =>
        new HashSet<string>(previous.InterfaceIds).SetEquals(parts.SelectMany(part => part.InterfaceIds));

    private static bool RequiresReplacement(IYubiKey existing, IYubiKey updated) =>
        (existing is YubiKeyDevice old && updated is YubiKeyDevice next && old.HasConflictingAttachmentEvidence(next)) ||
        existing.AvailableConnections != updated.AvailableConnections ||
        (existing.SerialNumber is { } oldSerial && updated.SerialNumber is { } newSerial && oldSerial != newSerial);

    private static bool RefreshRetained(IYubiKey existing, IYubiKey updated)
    {
        if (ReferenceEquals(existing, updated) || existing is not YubiKeyDevice retained || updated is not YubiKeyDevice latest)
            return false;
        var info = latest.DeviceInfo;
        var changed = info is not null && retained.DeviceInfo != info;
        if (changed)
            retained.DeviceInfo = info;
        if (latest.UsbBinding is { } binding)
        {
            retained.RefineBinding(binding);
            // Re-enable opens only after publishing the serial they must confirm.
            retained.IsAwaitingConfirmation = false;
        }
        return changed;
    }
}