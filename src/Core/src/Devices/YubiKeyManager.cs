using System.Runtime.CompilerServices;
using Yubico.YubiKit.Core.Abstractions;

namespace Yubico.YubiKit.Core.Devices;

/// <summary>
/// Discovers YubiKeys on demand, streams changes, and creates shared monitors for continuous tracking.
/// </summary>
/// <remarks>
/// Find operations perform independent one-shot discovery. Dispose watch enumerations when finished;
/// dispose shared monitors with <c>await using</c>. Manager watch creates a producer; monitor watch
/// subscribes to an existing one. One-shot discovery omits transports whose enumeration times out.
/// Watch enumerations throw on subscriber overflow or terminal monitoring failure.
/// </remarks>
/// <example>
/// <code>
/// using System;
/// using System.Threading;
/// using System.Threading.Tasks;
/// using Yubico.YubiKit.Core.Devices;
///
/// static async Task TrackAsync(CancellationToken cancellationToken)
/// {
///     await using var monitor = await YubiKeyManager.CreateMonitorAsync(cancellationToken);
///     await foreach (var change in monitor.WatchAsync(cancellationToken))
///     {
///         Console.WriteLine(change switch
///         {
///             DeviceAdded added => $"Added: {added.Device.DeviceId}",
///             DeviceRemoved removed => $"Removed: {removed.Device.DeviceId}",
///             DeviceUpdated updated => $"Updated: {updated.Device.DeviceId}",
///             SnapshotComplete complete => $"Snapshot complete at revision {complete.Revision}",
///             _ => throw new InvalidOperationException("Unknown device change.")
///         });
///     }
/// }
/// </code>
/// </example>
public static class YubiKeyManager
{
    private static readonly YubiKeyDiscovery Discovery = new(FindYubiKeys.CreateForInterfaces);

    /// <summary>
    /// Performs fresh one-shot discovery using only the requested interfaces.
    /// </summary>
    /// <param name="interfaces">
    /// Interfaces to probe and include in results. FIDO and OTP share HID descriptor enumeration.
    /// A result can expose any subset of the selected interfaces. <see cref="ConnectionType.Hid"/>
    /// includes FIDO and OTP; <see cref="ConnectionType.Unknown"/> scans nothing. Undefined bits are ignored.
    /// </param>
    /// <param name="cancellationToken">Cancels discovery waits, not already-dispatched native work.</param>
    /// <returns>
    /// The YubiKeys found, each a device view exposing only its observed in-scope interfaces, or an empty list.
    /// </returns>
    /// <exception cref="OperationCanceledException">The cancellation token is canceled.</exception>
    /// <exception cref="PlatformInteropException">A requested platform API fails.</exception>
    /// <remarks>
    /// Each call uses fresh identity and metadata evidence without changing running monitors. Ordering is
    /// unspecified. Grouping is conservative: ambiguous evidence can split one physical key into several
    /// results. Product IDs and interface counts alone cannot establish membership. Metadata
    /// is best-effort last-known data. For full composite keys, discover All and filter
    /// locally with <see cref="IYubiKey.SupportsConnection"/>. A managed USB connection can exclude
    /// other USB views even when their observed interfaces do not overlap. Cancellation
    /// bounds waits, not dispatched native work; returned YubiKeys remain usable after discovery ends.
    /// Each transport enumeration has a five-second wait budget. A timeout logs a warning and omits that
    /// transport for this call; repeat discovery after the service recovers if the result is incomplete.
    /// </remarks>
    public static Task<IReadOnlyList<IYubiKey>> FindAllAsync(
        ConnectionType interfaces = ConnectionType.All,
        CancellationToken cancellationToken = default) =>
        Discovery.FindAllAsync(interfaces, cancellationToken);

    /// <summary>Discovers now and selects the first YubiKey satisfying an optional predicate.</summary>
    /// <param name="predicate">Optional device selection predicate, evaluated after discovery.</param>
    /// <param name="interfaces">Interfaces to probe and include, as for <see cref="FindAllAsync(ConnectionType, CancellationToken)"/>.</param>
    /// <param name="cancellationToken">Requests discovery cancellation.</param>
    /// <returns>The first matching device.</returns>
    /// <exception cref="InvalidOperationException">No matching YubiKey was found.</exception>
    /// <exception cref="OperationCanceledException">The cancellation token is canceled.</exception>
    /// <exception cref="PlatformInteropException">A requested platform API fails.</exception>
    /// <remarks>
    /// Performs one independent discovery operation; does not wait for insertion. Ordering is unspecified.
    /// Discovery and predicate exceptions propagate unchanged. No monitor or shared cache is initialized.
    /// </remarks>
    public static Task<IYubiKey> FindFirstAsync(
        Func<IYubiKey, bool>? predicate = null,
        ConnectionType interfaces = ConnectionType.All,
        CancellationToken cancellationToken = default) =>
        Discovery.FindFirstAsync(predicate, interfaces, cancellationToken);

    /// <summary>Discovers now and selects the first matching YubiKey, or returns null.</summary>
    /// <param name="predicate">Optional device selection predicate, evaluated after discovery.</param>
    /// <param name="interfaces">Interfaces to probe and include, as for <see cref="FindAllAsync(ConnectionType, CancellationToken)"/>.</param>
    /// <param name="cancellationToken">Requests discovery cancellation.</param>
    /// <returns>The first matching device, or null when none matches.</returns>
    /// <exception cref="OperationCanceledException">The cancellation token is canceled.</exception>
    /// <exception cref="PlatformInteropException">A requested platform API fails.</exception>
    /// <remarks>
    /// Performs one independent discovery operation; does not wait for insertion. Ordering is unspecified.
    /// Discovery and predicate exceptions propagate unchanged. No monitor or shared cache is initialized.
    /// </remarks>
    public static Task<IYubiKey?> FindFirstOrDefaultAsync(
        Func<IYubiKey, bool>? predicate = null,
        ConnectionType interfaces = ConnectionType.All,
        CancellationToken cancellationToken = default) =>
        Discovery.FindFirstOrDefaultAsync(predicate, interfaces, cancellationToken);

    /// <summary>
    /// Creates a private monitor for the lifetime of this enumeration; replay as <see cref="DeviceAdded"/>,
    /// then <see cref="SnapshotComplete"/>, then live changes.
    /// </summary>
    /// <param name="cancellationToken">Cancels initialization or ends this enumeration and its private monitor.</param>
    /// <returns>A lazy stream that creates a monitor on the first <c>MoveNextAsync</c>.</returns>
    /// <remarks>
    /// Each enumeration runs its own listeners and scans; to share one monitor across several consumers,
    /// use <see cref="CreateMonitorAsync"/>. All interfaces are scanned; filter changes locally.
    /// Dispose the enumeration when finished, for example with <c>await foreach</c>; its monitor is disposed
    /// on completion, cancellation, an exception, or a consumer break. The first <c>MoveNextAsync</c>
    /// reports initialization failures as described by <see cref="CreateMonitorAsync"/>.
    /// </remarks>
    /// <exception cref="OperationCanceledException">The cancellation token is canceled.</exception>
    /// <exception cref="TimeoutException">A transport enumeration timed out during initialization.</exception>
    /// <exception cref="InvalidOperationException">The subscriber overflowed, or monitoring failed terminally.</exception>
    /// <exception cref="PlatformInteropException">A requested platform API fails during the first scan.</exception>
    public static IAsyncEnumerable<DeviceChange> WatchAsync(CancellationToken cancellationToken = default) =>
        WatchAsync(YubiKeyMonitor.CreateAsync, cancellationToken);

    // Factory injection preserves per-enumeration ownership without mutable global configuration.
    internal static async IAsyncEnumerable<DeviceChange> WatchAsync(
        Func<CancellationToken, Task<YubiKeyMonitor>> createMonitor,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var monitor = await createMonitor(cancellationToken).ConfigureAwait(false);
        await foreach (var change in monitor.WatchAsync(cancellationToken).ConfigureAwait(false))
            yield return change;
    }

    /// <summary>Creates an independent, active monitor with its initial membership already published.</summary>
    /// <param name="cancellationToken">Cancels initialization only; after return the caller owns the monitor lifetime.</param>
    /// <returns>An initialized monitor, including when its first successful snapshot is empty.</returns>
    /// <remarks>
    /// Dispose the returned monitor with <c>await using</c> and share it across consumers to use one set of
    /// listeners and scans. It scans all interfaces even without watchers. If the first scan fails or
    /// you cancel the wait for publication, the SDK awaits disposal before rethrowing. If disposal fails,
    /// you receive the disposal error. A successful scan can still miss interfaces or metadata.
    /// </remarks>
    /// <exception cref="OperationCanceledException">Initialization was canceled.</exception>
    /// <exception cref="TimeoutException">A transport enumeration timed out during initialization.</exception>
    /// <exception cref="PlatformInteropException">A requested platform API fails during the first scan.</exception>
    public static Task<YubiKeyMonitor> CreateMonitorAsync(CancellationToken cancellationToken = default) =>
        YubiKeyMonitor.CreateAsync(cancellationToken);
}