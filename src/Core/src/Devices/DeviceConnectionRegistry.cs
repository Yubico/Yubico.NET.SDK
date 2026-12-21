// Copyright 2026 Yubico AB
// SPDX-License-Identifier: Apache-2.0

namespace Yubico.YubiKit.Core.Devices;

/// <summary>
/// One in-process claim per open or read, transferred intact to the native owner. Known paths and
/// potential USB siblings are checked together. No path history, callbacks or I/O under the gate.
/// </summary>
internal static class DeviceConnectionRegistry
{
    private static readonly Lock Gate = new();
    private static readonly HashSet<Claim> Active = [];
    // Only legacy path-only connections wait for a discovery lease. Do not let a subsequent
    // discovery overtake such a waiter, even when one of its other members is idle.
    private static readonly HashSet<HashSet<string>> Waiting = [];

    public static bool IsInUse(string deviceId)
    {
        lock (Gate)
            return Active.Any(c => !c.IsDiscovery && c.Members.Contains(deviceId));
    }

    public static async ValueTask<IDisposable> AcquireConnectionAsync(
        IReadOnlyCollection<string> interfaceIds, CancellationToken cancellationToken = default,
        UsbBinding? binding = null)
    {
        ArgumentNullException.ThrowIfNull(interfaceIds);
        if (interfaceIds.Count == 0)
            throw new ArgumentException("At least one interface id is required.", nameof(interfaceIds));

        var request = new Claim(new HashSet<string>(interfaceIds, StringComparer.Ordinal), binding, false);
        try
        {
            while (true)
            {
                Task<Exception?> wait;
                lock (Gate)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var owner = FindConflict(request);
                    if (owner is null)
                    {
                        Active.Add(request);
                        return request;
                    }
                    if (binding is not null || !owner.IsDiscovery)
                        throw new ConnectionInUseException(
                            $"A connection or discovery read may own this YubiKey (held interface: '{owner.Members.First()}'). " +
                            "A physical YubiKey supports one live connection at a time across all interfaces.");
                    Waiting.Add(request.Members);
                    wait = owner.WaitForRelease();
                }
                if (await wait.WaitAsync(cancellationToken).ConfigureAwait(false) is { } failure)
                    throw Unrecovered(failure);
            }
        }
        finally
        {
            if (binding is null)
                lock (Gate)
                    Waiting.Remove(request.Members);
        }
    }

    public static IDisposable? TryAcquireDiscovery(string deviceId, UsbBinding? binding = null)
    {
        var request = new Claim([deviceId], binding, true);
        lock (Gate)
        {
            if (FindConflict(request) is not null || Waiting.Any(w => w.Contains(deviceId)))
                return null;
            Active.Add(request);
            return request;
        }
    }

    // Always called under Gate. A failed release takes precedence over ordinary contention.
    private static Claim? FindConflict(Claim request)
    {
        Claim? conflict = null;
        foreach (var owner in Active)
        {
            if (!request.ConflictsWith(owner))
                continue;
            if (owner.Failure is { } failure)
                throw Unrecovered(failure);
            if (conflict is null || !owner.IsDiscovery)
                conflict = owner;
        }
        return conflict;
    }

    private static UnrecoveredConnectionException Unrecovered(Exception failure) =>
        new("A previous operation on this device has not proven native release.", failure);

    internal static Task WaitForRecoveryForTest(string deviceId)
    {
        lock (Gate)
            return Active.FirstOrDefault(c => c.Members.Contains(deviceId) && c.Failure is not null)
                ?.WaitForRecovery() ?? Task.CompletedTask;
    }

    private sealed class Claim(HashSet<string> members, UsbBinding? binding, bool isDiscovery) : IDisposable
    {
        internal HashSet<string> Members { get; } = members;
        internal bool IsDiscovery { get; } = isDiscovery;
        private UsbBinding? Binding { get; } = binding;
        internal Exception? Failure { get; private set; }
        private TaskCompletionSource<Exception?>? _release;
        private TaskCompletionSource? _recovery;

        internal bool ConflictsWith(Claim other) => Members.Overlaps(other.Members) ||
            (Binding is not null && other.Binding is not null && !Binding.IsSeparateFrom(other.Binding));

        internal Task<Exception?> WaitForRelease() =>
            (_release ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;

        internal Task WaitForRecovery() =>
            (_recovery ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;

        internal bool MarkUnrecovered(Exception failure, bool provisional = false)
        {
            lock (Gate)
            {
                if (!Active.Contains(this))
                    return false;
                // A late discovery close can explain an abandoned wait, never the reverse.
                if (Failure is null || (IsDiscovery && !provisional))
                    Failure = failure;
                _release?.TrySetResult(Failure);
                return true;
            }
        }

        public void Dispose()
        {
            lock (Gate)
            {
                if (!Active.Remove(this))
                    return;
                _release?.TrySetResult(null);
                _recovery?.TrySetResult();
            }
        }
    }

    internal static bool MarkUnrecovered(IDisposable registration, Exception failure, bool provisional = false) =>
        ((Claim)registration).MarkUnrecovered(failure, provisional);

    internal static void TryMarkUnrecovered(IDisposable registration, Exception failure)
    {
        if (registration is Claim claim)
            claim.MarkUnrecovered(failure);
    }
}