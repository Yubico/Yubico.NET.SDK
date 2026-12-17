// Copyright 2026 Yubico AB
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Logging;
using System.Diagnostics;
using Yubico.YubiKit.Core.Native.Desktop.SCard;

namespace Yubico.YubiKit.Core.Devices;

internal sealed record UsbBinding(ushort? Pid, string? Parent, ushort? Location, int? Serial)
{
    internal bool Refines(UsbBinding previous) =>
        (previous.Pid is null || Pid == previous.Pid) &&
        (previous.Parent is null || Parent == previous.Parent) &&
        (previous.Location is null || Location == previous.Location) &&
        (previous.Serial is null || Serial == previous.Serial);

    // A reader name can be reassigned before even the first verification command.
    internal UsbBinding ForRoute(IYubiKeyConnectionSlot route) =>
        route.ConnectionType != ConnectionType.SmartCard && route is IUsbAttachment { CanValidateParent: true }
            ? this : new(null, null, null, Serial);

    internal bool IsSeparateFrom(UsbBinding other) =>
        Differs(Parent, other.Parent) && !HasLink(other);

    internal bool HasLink(UsbBinding other) =>
        (Parent is not null && Parent == other.Parent) ||
        (Location.HasValue && Location == other.Location) ||
        (Serial.HasValue && Serial == other.Serial);

    internal bool Contradicts(UsbBinding other) => Differs(Pid, other.Pid) || Differs(Parent, other.Parent) ||
        Differs(Location, other.Location) || Differs(Serial, other.Serial);

    private static bool Differs<T>(T left, T right) =>
        left is not null && right is not null && !Equals(left, right);
}

// A candidate inherits only the accepted source answers. It never mutates its predecessor.
internal sealed class SequentialDiscovery
{
    private static readonly ILogger Logger = YubiKitLogging.CreateLogger<SequentialDiscovery>();

    private sealed record Observation(ConnectionType Type, ushort? Pid, string? Parent, ushort? Address, bool IsUsb, string? Instance);
    private sealed record Answer(DeviceInfo Info);
    // Answers belong to one complete observation, including paths we did not need to read.
    private Dictionary<string, (Observation Source, Answer? Answer)>? _snapshot;

    private readonly Func<bool>? _isInvalidated;
    internal HashSet<string> Disputed { get; } = [];
    internal bool RequiresReaderCensus { get; init; }

    internal SequentialDiscovery() { }

    internal SequentialDiscovery(SequentialDiscovery? previous, Func<bool> isInvalidated)
    {
        _isInvalidated = isInvalidated;
        _snapshot = previous?._snapshot;
    }

    private sealed class Path(FindYubiKeys.InterfaceCandidate item)
    {
        internal IYubiKeyConnectionSlot Slot { get; } = item.Device;
        internal string Id => Slot.InterfaceId;
        internal Observation Source { get; } = new(item.Connection, item.Pid, item.TopologyKey,
            (item.Device as IUsbAttachment)?.UsbLocation, item.IsUsb, (item.Device as IUsbAttachment)?.HidInstance);
        internal Answer? Answer { get; set; }
        internal bool AddsIdentityEvidence => Answer?.Info.SerialNumber.HasValue == true;
        internal ReaderState Reader { get; set; } = item is { IsUsb: true, Connection: ConnectionType.SmartCard }
            ? ReaderState.Deferred : ReaderState.Listed;
        internal bool LostReader => Reader is ReaderState.Missing or ReaderState.Unavailable;
        internal bool ChangesMembershipEvidence => AddsIdentityEvidence || (LostReader && Source.Parent is not null);
        internal UsbBinding Binding => new(Source.Pid, LostReader ? null : Source.Parent,
            Source.Address, Answer?.Info.SerialNumber);
    }

    private sealed class Group(Path first)
    {
        internal List<Path> Members { get; } = [first];
        internal bool IsUsb => first.Source.IsUsb;
        // Cached HID metadata cannot confirm that a previously unavailable reader has returned.
        internal bool NeedsRead(Path path) => !IsInvalid &&
            (path.Source.Type == ConnectionType.SmartCard ? path.Answer is null : Info is null);
        internal bool IsInvalid
        {
            get
            {
                for (var i = 0; i < Members.Count; i++)
                    for (var j = 0; j < i; j++)
                        if (Members[i].Source.Type == Members[j].Source.Type || Members[i].Binding.Contradicts(Members[j].Binding))
                            return true;
                return false;
            }
        }
        internal DeviceInfo? Info =>
            (Members.Find(p => p.AddsIdentityEvidence) ?? Members.Find(p => p.Answer is not null))?.Answer?.Info;
        internal UsbBinding? Binding => IsUsb ? new(
            Members.Find(p => p.Source.Pid.HasValue)?.Source.Pid,
            Members.Find(p => p.Binding.Parent is not null)?.Binding.Parent,
            Members.Find(p => p.Source.Address.HasValue)?.Source.Address, Info?.SerialNumber) : null;

        internal YubiKeyDevice Publish()
        {
            IYubiKeyConnectionSlot? Slot(ConnectionType type) =>
                Members.FirstOrDefault(p => p.Source.Type == type)?.Slot;
            var info = Info;
            var binding = Binding;
            var id = Members.Count == 1 ? first.Id : info?.SerialNumber is { } serial
                ? $"ykphysical:{serial}" : $"ykphysical:topology:{binding?.Parent ?? first.Id}";
            return new YubiKeyDevice(id, Slot(ConnectionType.SmartCard), Slot(ConnectionType.HidFido),
                Slot(ConnectionType.HidOtp), info)
            { UsbBinding = binding, Reader = Members.Find(p => p.Source.Type == ConnectionType.SmartCard)?.Reader ?? ReaderState.Listed };
        }
    }

    private static List<Group> Resolve(List<Path> paths)
    {
        var groups = new List<Group>();
        foreach (var path in paths)
        {
            var joined = new Group(path);
            if (path.Source.IsUsb)
            {
                for (var i = groups.Count - 1; i >= 0; i--)
                {
                    var group = groups[i];
                    if (!group.IsUsb || !group.Members.Any(p => p.Binding.HasLink(path.Binding)))
                        continue;
                    joined.Members.AddRange(group.Members);
                    groups.RemoveAt(i);
                }
            }
            groups.Add(joined);
        }
        return groups;
    }

    private List<Path> Observe(IEnumerable<FindYubiKeys.InterfaceCandidate> descriptors)
    {
        var paths = descriptors.Select(d => new Path(d)).OrderBy(p => p.Source.Type switch
        {
            ConnectionType.SmartCard => 0,
            ConnectionType.HidFido => 1,
            _ => 2
        }).ToList();
        if (paths.Select(p => p.Id).Distinct(StringComparer.Ordinal).Count() != paths.Count)
            throw new IOException("Discovery returned duplicate interface identifiers.");
        // Reuse evidence only if the entire observation agrees. Never bridge a new path to an old address.
        if (_snapshot is { } previous && paths.Count == previous.Count && paths.All(p =>
            previous.TryGetValue(p.Id, out var old) && old.Source == p.Source))
        {
            foreach (var path in paths)
                path.Answer = previous[path.Id].Answer;
        }

        return paths;
    }

    internal async Task<List<YubiKeyDevice>> ScanAsync(IEnumerable<FindYubiKeys.InterfaceCandidate> descriptors,
        CancellationToken token)
    {
        var start = Stopwatch.GetTimestamp();
        var paths = Observe(descriptors);
        var groups = Resolve(paths);
        foreach (var path in paths)
        {
            token.ThrowIfCancellationRequested();
            if (_isInvalidated?.Invoke() == true)
                break;
            var group = groups.Single(g => g.Members.Contains(path));
            if (!group.NeedsRead(path))
                continue;
            var remaining = DiscoveryBudgets.Enrichment - Stopwatch.GetElapsedTime(start);
            if (remaining <= TimeSpan.Zero)
                break;
            await ProbeAsync(path, group.Binding, remaining, token).ConfigureAwait(false);
            // A failed reader lookup invalidates its container link, not its HID siblings.
            if (path.ChangesMembershipEvidence)
                groups = Resolve(paths);
        }
        token.ThrowIfCancellationRequested();
        return Publish(groups, paths);
    }

    private List<YubiKeyDevice> Publish(List<Group> groups, List<Path> paths)
    {
        foreach (var group in groups.Where(g => g.IsInvalid))
            Disputed.UnionWith(group.Members.Select(p => p.Id));
        if (Disputed.Count > 0)
            Logger.LogDebug("Conflicting discovery evidence excluded {InterfaceCount} interfaces", Disputed.Count);
        foreach (var path in paths.Where(p => p.Answer is not null))
            path.Reader = ReaderState.Listed;
        var valid = groups.Where(g => !g.IsInvalid && !g.Members.Any(p => p.Reader == ReaderState.Missing)).ToList();
        // Only monitor candidates have a publication generation and can pass answers to another scan.
        _snapshot = _isInvalidated is not null && valid.Count == groups.Count ? Capture(paths) : null;
        return [.. valid.Select(g => g.Publish())];
    }

    private static Dictionary<string, (Observation, Answer?)> Capture(List<Path> paths)
    {
        // While a reader is unavailable, reuse only answers that cannot link it to another path.
        var unavailable = paths.Any(p => p.Reader == ReaderState.Unavailable);
        return paths.ToDictionary(p => p.Id, p => (p.Source, unavailable && p.AddsIdentityEvidence ? null : p.Answer));
    }

    // The OTP protocol itself waits three seconds. Allow recovery within the same scan deadline.
    private static TimeSpan ReadBudget(ConnectionType type, TimeSpan remaining) =>
        type == ConnectionType.HidOtp || remaining < DiscoveryBudgets.MetadataRead
            ? remaining : DiscoveryBudgets.MetadataRead;

    private async Task ProbeAsync(Path path, UsbBinding? binding,
        TimeSpan remaining, CancellationToken token)
    {
        var budget = ReadBudget(path.Source.Type, remaining);
        var attempt = new DiscoveryAttempt(budget, _isInvalidated);
        try
        {
            var result = await DiscoveryDeviceInfoReader.ReadAsync(path.Slot, binding?.ForRoute(path.Slot),
                attempt, token).ConfigureAwait(false);
            if (result is { } info && !attempt.Expired)
                path.Answer = new Answer(info);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            if (path.Source.Type == ConnectionType.SmartCard)
                path.Reader = ClassifyReaderFailure(e, attempt.Opened);
            Logger.LogDebug(e, "Device information unavailable on {Connection}.", path.Source.Type);
        }
    }

    private static ReaderState ClassifyReaderFailure(Exception failure, bool opened) => failure switch
    {
        SCardException e when unchecked((uint)e.HResult) == ErrorCode.SCARD_E_UNKNOWN_READER => ReaderState.Missing,
        SCardException e when unchecked((uint)e.HResult) == ErrorCode.SCARD_E_READER_UNAVAILABLE => ReaderState.Unavailable,
        _ => opened ? ReaderState.Listed : ReaderState.Deferred
    };
}

internal enum ReaderState { Listed, Deferred, Unavailable, Missing }

internal sealed class DiscoveryAttempt(TimeSpan budget, Func<bool>? invalidated)
{
    private readonly long _started = Stopwatch.GetTimestamp();
    internal TimeSpan Remaining => budget - Stopwatch.GetElapsedTime(_started);
    internal bool Expired => Remaining <= TimeSpan.Zero || invalidated?.Invoke() == true;
    internal volatile bool Opened;

    internal void CheckDeadline()
    {
        if (Expired)
            throw new TimeoutException("The discovery attempt expired before dispatch.");
    }
}