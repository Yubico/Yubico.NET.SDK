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
using System.Runtime.ExceptionServices;
using Yubico.YubiKit.Core.Transports.Hid;
using Yubico.YubiKit.Core.Transports.SmartCard;

namespace Yubico.YubiKit.Core.Devices;

/// <summary>
/// Tracks connected YubiKeys continuously and streams their changes to any number of subscribers.
/// </summary>
/// <remarks>
/// <para>Create one monitor per application through <see cref="YubiKeyManager.CreateMonitorAsync"/> and share
/// it; every monitor runs its own OS listeners and discovery scans. Creation completes after the first scan
/// has been published, so the first <see cref="WatchAsync"/> replay is never empty because a scan is pending.</para>
/// <para>A monitor has one lifetime: it runs from creation until <see cref="DisposeAsync"/> and cannot be
/// paused or restarted. To resume tracking after disposal, create a new monitor. Disposal does not dispose
/// caller-owned sessions or connections.</para>
/// <para>After initialization, a failed scan, including a transport enumeration timeout, leaves the last
/// published membership in place. The monitor retries on the next listener notification or interval.
/// A listener notification or failed scan can temporarily block new USB connections until the monitor
/// confirms the attachment. A terminal loop failure is reported through watch subscriptions.</para>
/// <para>Concurrent <see cref="WatchAsync"/> enumerations are safe, and <see cref="DisposeAsync"/> may run while
/// enumerations are active: healthy subscriptions end normally after draining. A previously faulted
/// subscription retains its error. Do not call <see cref="DisposeAsync"/> concurrently with
/// itself.</para>
/// </remarks>
public sealed class YubiKeyMonitor : IAsyncDisposable
{
    private static readonly ILogger Logger = YubiKitLogging.CreateLogger<YubiKeyMonitor>();

    /// <summary>Fallback rescan interval when no listener reports a change.</summary>
    internal static readonly TimeSpan DefaultRescanInterval = TimeSpan.FromSeconds(5);

    private readonly DeviceChangeFeed _feed = new();
    private readonly IMonitoredDiscovery _discovery;
    private readonly HotplugSignals _signals;
    private readonly RescanScheduler _scheduler;
    private readonly CancellationTokenSource _lifetime = new();

    // A result rather than a faulted task: creation may have stopped awaiting before the first scan failed.
    private readonly TaskCompletionSource<Exception?> _firstPublication = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private Task? _run;
    private Task? _disposal;

    private YubiKeyMonitor(
        IMonitoredDiscovery discovery,
        IReadOnlyList<ListenerSource> listeners,
        TimeSpan interval,
        TimeProvider timeProvider)
    {
        _discovery = discovery;
        _signals = new HotplugSignals(listeners, Logger, _feed.Invalidate);
        _scheduler = new RescanScheduler(_signals.Signals, interval, timeProvider);
    }

    /// <summary>
    /// Replays the connected devices as <see cref="DeviceAdded"/>, emits <see cref="SnapshotComplete"/>, then
    /// streams every later change in order.
    /// </summary>
    /// <param name="cancellationToken">Ends this enumeration only; the monitor keeps running.</param>
    /// <returns>A lazy stream. Nothing is subscribed until the first <c>MoveNextAsync</c>.</returns>
    /// <remarks>
    /// Snapshot capture and subscription registration share the publication boundary on the first move,
    /// so the replay and its live tail cover the same membership history. Replay occupies no buffer space.
    /// Each enumeration buffers up to 256 later changes. A write to a full buffer faults only that subscriber;
    /// replay and buffered changes may drain before <see cref="InvalidOperationException"/> is observed.
    /// Clear the projection and enumerate this monitor again to recover from overflow. Device records carry
    /// retained references whose metadata can later change, rather than frozen event-time property values.
    /// Disposal of the enumeration unregisters only that subscription. Changes published before monitor
    /// disposal may still drain; an enumeration started after disposal ends immediately. A terminal monitoring
    /// failure faults subscriptions; dispose that monitor and create a new one to resume tracking.
    /// </remarks>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    /// <exception cref="InvalidOperationException">This subscriber overflowed, or monitoring failed terminally.</exception>
    public IAsyncEnumerable<DeviceChange> WatchAsync(CancellationToken cancellationToken = default) =>
        _feed.Subscribe(cancellationToken);

    internal static Task<YubiKeyMonitor> CreateAsync(CancellationToken cancellationToken) =>
        CreateAsync(
            FindYubiKeys.Create(),
            [new(ConnectionType.Hid, HidDeviceListener.Create), new(ConnectionType.SmartCard, DesktopSmartCardDeviceListener.Create)],
            DefaultRescanInterval,
            TimeProvider.System,
            cancellationToken);

    /// <summary>Starts listeners and the scan loop, then awaits the first published scan.</summary>
    /// <remarks>
    /// <paramref name="cancellationToken"/> cancels the wait for publication. Failure or cancellation
    /// during that wait starts disposal, which can itself fail.
    /// </remarks>
    internal static async Task<YubiKeyMonitor> CreateAsync(
        IMonitoredDiscovery discovery,
        IReadOnlyList<ListenerSource> listeners,
        TimeSpan interval,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(discovery);
        ArgumentNullException.ThrowIfNull(listeners);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(interval, TimeSpan.Zero, nameof(interval));
        cancellationToken.ThrowIfCancellationRequested();

        var monitor = new YubiKeyMonitor(discovery, listeners, interval, timeProvider);
        try
        {
            monitor._run = Task.Run(() => monitor.RunAsync(monitor._lifetime.Token), CancellationToken.None);
            Logger.LogInformation("Device monitoring started with interval {Interval}", interval);

            var failure = await monitor._firstPublication.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            if (failure is not null)
                ExceptionDispatchInfo.Throw(failure);
            return monitor;
        }
        catch
        {
            await monitor.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var trigger in _scheduler.RunAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!_firstPublication.Task.IsCompleted)
                {
                    // The first scan must succeed for creation to return. Later scan failures are handled
                    // below; scheduler failure still terminates the loop.
                    if (await ScanAndPublishAsync(cancellationToken).ConfigureAwait(false))
                        _ = _firstPublication.TrySetResult(null);
                    continue;
                }

                await RefreshAsync(trigger, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _ = _firstPublication.TrySetCanceled(cancellationToken);
        }
        catch (Exception ex)
        {
            _ = _firstPublication.TrySetResult(ex);
            _feed.Fault(ex);
            try
            {
                Logger.LogError(ex, "Device monitoring terminated unexpectedly");
            }
            catch (Exception)
            {
                // Logging is best-effort; the failure is already observable through WatchAsync.
            }
        }
    }

    private async Task RefreshAsync(RescanReason reason, CancellationToken cancellationToken)
    {
        try
        {
            await ScanAndPublishAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _feed.Invalidate();
            Logger.LogWarning(ex, "Device scan after {Reason} failed; retrying on the next trigger", reason);
        }
    }

    private async Task<bool> ScanAndPublishAsync(CancellationToken cancellationToken)
    {
        Logger.LogDebug("Scanning devices");
        var (generation, scan) = _feed.BeginScan();
        var observed = await _discovery.ScanAsync(scan, cancellationToken).ConfigureAwait(false);
        if (_feed.TryPublish(generation, scan, observed, cancellationToken))
            return true;
        Logger.LogDebug("Discarded a discovery scan after a device change");
        return false;
    }

    /// <summary>
    /// Stops tracking and completes healthy <see cref="WatchAsync"/> subscriptions normally. Idempotent.
    /// </summary>
    /// <remarks>
    /// Stops listeners, requests cancellation, and awaits the scan loop before
    /// completing the feed. There is no separate drain timeout or scan-wide completion bound. Discovery
    /// budgets bound individual waits, while already-dispatched native work can retain ownership afterward.
    /// Healthy subscriptions may drain already-published changes; existing subscription errors remain observable.
    /// Caller-owned connections and sessions retain their own lifetimes. Not safe to call concurrently with itself.
    /// </remarks>
    public ValueTask DisposeAsync() => new(_disposal ??= DisposeCoreAsync());

    private async Task DisposeCoreAsync()
    {
        // Stop hints first and join the only publisher before completing the feed.
        _signals.Dispose();
        _lifetime.Cancel();
        if (_run is { } run)
            await run.ConfigureAwait(false);
        _lifetime.Dispose();
        _feed.Complete();
        Logger.LogDebug("Device monitoring stopped");
    }
}