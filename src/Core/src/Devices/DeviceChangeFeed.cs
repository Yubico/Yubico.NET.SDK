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

using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Yubico.YubiKit.Core.Abstractions;

namespace Yubico.YubiKit.Core.Devices;

/// <summary>
/// Holds the current physical-device snapshot, its revision, and independent bounded subscriptions.
/// Subscribers receive initial membership, a completion marker, and subsequent ordered changes.
/// Only one caller may apply scans, sequentially; applying after completion or failure throws.
/// Call Complete only after the producer has stopped, or Fault to terminate monitoring unexpectedly.
/// </summary>
internal sealed class DeviceChangeFeed
{
    private readonly Lock _gate = new();
    private readonly List<Subscription> _subscribers = [];
    private Exception? _fault;
    private bool _isCompleted;
    private Dictionary<string, IYubiKey> _snapshot = [];
    private long _revision;
    private long _generation;
    private SequentialDiscovery? _accepted;

    internal (long Generation, SequentialDiscovery Scan) BeginScan()
    {
        lock (_gate)
        {
            var generation = _generation;
            return (generation, new SequentialDiscovery(_accepted, () => Volatile.Read(ref _generation) != generation)
            {
                RequiresReaderCensus = _snapshot.Values.Any(d => d.SupportsConnection(ConnectionType.SmartCard))
            });
        }
    }

    internal void Invalidate()
    {
        lock (_gate)
        {
            Interlocked.Increment(ref _generation);
            _accepted = null;
            foreach (var device in _snapshot.Values)
                if (device is YubiKeyDevice { UsbBinding: not null } key)
                    key.IsAwaitingConfirmation = true;
        }
    }

    // A hint may arrive after the last read but before publication. The built-in
    // diff touches retained device state, so validate under the same gate before diffing.
    internal bool TryPublish(long generation, SequentialDiscovery scan, IReadOnlyList<IYubiKey> observed,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfFaulted();
            if (_isCompleted)
                throw new InvalidOperationException("Device monitoring has completed.");
            if (generation != _generation)
                return false;
            var revision = _revision + 1;
            var (next, changes) = SnapshotDiff.Apply(_snapshot, observed, revision, scan.Disputed);
            _snapshot = next;
            _revision = revision;
            _accepted = scan;
            foreach (var change in changes)
            {
                if (change is DeviceRemoved { Device: YubiKeyDevice retired })
                    retired.RetireAttachment();
                foreach (var subscriber in _subscribers)
                    subscriber.Deliver(change);
            }
            return true;
        }
    }

    /// <summary>Replays membership then streams changes; cancellation, overflow, or failure ends this subscription.</summary>
    internal async IAsyncEnumerable<DeviceChange> Subscribe(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        Dictionary<string, IYubiKey> snapshot;
        long revision;
        Subscription subscription;
        lock (_gate)
        {
            if (_isCompleted)
                yield break;
            ThrowIfFaulted();
            cancellationToken.ThrowIfCancellationRequested();
            snapshot = _snapshot;
            revision = _revision;
            subscription = new Subscription(this);
            _subscribers.Add(subscription);
        }

        using (subscription)
        {
            foreach (var device in snapshot.Values)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return new DeviceAdded(revision, device);
            }
            cancellationToken.ThrowIfCancellationRequested();
            yield return new SnapshotComplete(revision);
            await foreach (var change in subscription.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
                yield return change;
        }
    }

    /// <summary>Records the first terminal failure and faults subscriptions with its wrapped error.</summary>
    internal void Fault(Exception error)
    {
        lock (_gate)
        {
            if (_isCompleted || _fault is not null)
                return;
            _fault = error;
            EndSubscriptions(new InvalidOperationException("Device monitoring terminated unexpectedly.", error));
        }
    }

    /// <summary>
    /// Requests normal completion for remaining healthy subscriptions; later subscriptions end empty.
    /// </summary>
    /// <remarks>
    /// Call after the producer has stopped. Existing subscription faults, including overflow, retain
    /// their errors. Captured replay and buffered changes may still drain before the stream ends.
    /// </remarks>
    internal void Complete()
    {
        lock (_gate)
        {
            if (_isCompleted)
                return;
            _isCompleted = true;
            EndSubscriptions(null);
        }
    }

    private void EndSubscriptions(Exception? failure)
    {
        // Captured replays own their original dictionary. Drop the producer's references only.
        _accepted = null;
        _snapshot = [];
        foreach (var subscriber in _subscribers)
            subscriber.Complete(failure);
        _subscribers.Clear();
    }

    private void ThrowIfFaulted()
    {
        if (_fault is { } error)
            throw new InvalidOperationException("Device monitoring terminated unexpectedly.", error);
    }

    private void Unsubscribe(Subscription subscription)
    {
        lock (_gate)
            _subscribers.Remove(subscription);
    }

    private sealed class Subscription(DeviceChangeFeed owner) : IDisposable
    {
        private const int BufferCapacity = 256;
        private readonly Channel<DeviceChange> _channel = Channel.CreateBounded<DeviceChange>(
            new BoundedChannelOptions(BufferCapacity)
            {
                SingleReader = true,
                AllowSynchronousContinuations = false,
                FullMode = BoundedChannelFullMode.Wait
            });
        private bool _isTerminated;

        internal ChannelReader<DeviceChange> Reader => _channel.Reader;

        internal void Deliver(DeviceChange change)
        {
            if (_isTerminated || _channel.Writer.TryWrite(change))
                return;
            Complete(new InvalidOperationException(
                $"The WatchAsync subscriber's {BufferCapacity}-change buffer was full and the " +
                "sequence was terminated to avoid silently dropping changes. " +
                "Clear the consumer's device projection and re-enumerate WatchAsync on the same monitor."));
        }

        internal void Complete(Exception? error = null)
        {
            _isTerminated = true;
            _ = _channel.Writer.TryComplete(error);
        }

        public void Dispose() => owner.Unsubscribe(this);
    }
}