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
using System.Diagnostics;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Transports.Hid;
using Yubico.YubiKit.Core.Transports.SmartCard;

namespace Yubico.YubiKit.Core.Devices;

/// <summary>Discovers connected YubiKeys. Implemented by <see cref="FindYubiKeys"/>; fake it to test code that discovers keys.</summary>
public interface IFindYubiKeys
{
    /// <summary>Runs one discovery scan and returns the YubiKeys that expose any of the requested connections.</summary>
    /// <param name="type">
    ///     Filters grouped YubiKeys and preserves all observed connections on each match.
    ///     <see cref="ConnectionType.Hid"/> matches FIDO or OTP and <see cref="ConnectionType.Unknown"/>
    ///     returns nothing. To limit which interfaces the SDK probes, use <see cref="YubiKeyManager.FindAllAsync"/>.
    /// </param>
    /// <param name="cancellationToken">Cancels discovery waits, not already-dispatched native work.</param>
    /// <returns>The matching YubiKeys, in unspecified order, or an empty list.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    Task<IReadOnlyList<IYubiKey>> FindAllAsync(ConnectionType type, CancellationToken cancellationToken = default);
}
/// <summary>
///     Discovers physical YubiKeys. A one-shot scan omits a transport if its enumeration times out.
/// </summary>
/// <remarks>
///     Time limits apply to enumeration and metadata waits, not to the entire scan. Cancellation ends
///     the wait, but native operations can keep a connection busy until they finish.
/// </remarks>
public sealed class FindYubiKeys : IFindYubiKeys, IMonitoredDiscovery
{
    private static readonly ILogger Logger = YubiKitLogging.CreateLogger<FindYubiKeys>();

    private readonly IFindPcscDevices? findPcscService;
    private readonly IFindHidInterfaces? findHidService;
    private readonly Func<IDevice, IYubiKeyConnectionSlot> createSlot;
    private readonly ConnectionType _interfaces;
    private readonly TimeSpan _enumerationBudget;

    private readonly IDeviceTopologyResolver _topologyResolver;

    /// <summary>Creates a finder limited to <paramref name="interfaces"/>.</summary>
    /// <param name="findPcscService">Enumerator required when <paramref name="interfaces"/> includes smart cards.</param>
    /// <param name="findHidService">Enumerator required when <paramref name="interfaces"/> includes HID.</param>
    /// <param name="createSlot">Creates a connection slot for each included interface.</param>
    /// <param name="interfaces">Interfaces to enumerate and probe; <see cref="ConnectionType.Hid"/> expands to FIDO and OTP.</param>
    /// <param name="topologyResolver">Optional platform topology resolver.</param>
    /// <param name="enumerationBudget">Maximum wait per transport; defaults to the discovery enumeration budget.</param>
    /// <exception cref="ArgumentNullException">An enumerator required by <paramref name="interfaces"/> is missing.</exception>
    internal FindYubiKeys(
        IFindPcscDevices? findPcscService,
        IFindHidInterfaces? findHidService,
        Func<IDevice, IYubiKeyConnectionSlot> createSlot,
        ConnectionType interfaces = ConnectionType.All,
        IDeviceTopologyResolver? topologyResolver = null,
        TimeSpan? enumerationBudget = null)
    {
        _interfaces = interfaces.ToConcreteScope();
        _enumerationBudget = enumerationBudget ?? DiscoveryBudgets.Enumeration;
        this.findPcscService = _interfaces.SupportsConnection(ConnectionType.SmartCard)
            ? findPcscService ?? throw new ArgumentNullException(nameof(findPcscService))
            : null;
        this.findHidService = _interfaces.IncludesHidScan()
            ? findHidService ?? throw new ArgumentNullException(nameof(findHidService))
            : null;
        this.createSlot = createSlot;
        _topologyResolver = topologyResolver ?? DeviceTopologyResolver.Create();
    }

    // Serializes discovery so two concurrent scans do not open connections to the same interface at once.
    private readonly SemaphoreSlim _scanLock = new(1, 1);

    // One outstanding native enumeration per transport, guarded by _scanLock. A scan that times out leaves
    // its enumeration here so the next scan waits on the same work instead of dispatching another native
    // call behind a hung one; repeated timeouts must not accumulate blocked workers.
    private readonly OutstandingEnumeration<IPcscDevice> _pcscEnumeration = new();
    private readonly OutstandingEnumeration<IHidInterface> _hidEnumeration = new();

    private sealed class OutstandingEnumeration<T>
    {
        internal Task<IReadOnlyList<T>>? Task;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<IYubiKey>> FindAllAsync(
        ConnectionType type = ConnectionType.All,
        CancellationToken cancellationToken = default) =>
        FindAllCoreAsync(type, null, cancellationToken);

    // One-shot callers prefer a partial answer now over none. A monitor must not publish a partial scan: with a
    // previous snapshot to diff against, a stalled transport would surface as removals of every key on it.
    private async Task<IReadOnlyList<IYubiKey>> FindAllCoreAsync(
        ConnectionType type,
        SequentialDiscovery? scan,
        CancellationToken cancellationToken)
    {
        if (type == ConnectionType.Unknown || _interfaces == ConnectionType.Unknown)
            return [];

        await _scanLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var interfaces = await EnumerateInterfacesAsync(scan is null,
                scan?.RequiresReaderCensus == true, cancellationToken).ConfigureAwait(false);
            var devices = await (scan ?? new SequentialDiscovery())
                .ScanAsync(interfaces, cancellationToken).ConfigureAwait(false);
            // Only a monitor has a previous publication against which to interpret uncertainty.
            return scan is not null ? devices :
                [.. devices.Where(d => d.Reader != ReaderState.Unavailable && type.Matches(d.AvailableConnections))];
        }
        finally
        {
            _scanLock.Release();
        }
    }

    private async Task<List<InterfaceCandidate>> EnumerateInterfacesAsync(
        bool tolerateTimeout,
        bool requireReaderCensus,
        CancellationToken cancellationToken)
    {
        // The immutable interface set bounds enumeration and evidence. The requested result filter still
        // applies after grouping.
        // Both waits start together so the enumeration stage consumes at most one budget, not two.
        var pcscTask = findPcscService is { } pcsc
            ? EnumerateBoundedAsync(_pcscEnumeration, pcsc is FindPcscDevices native && requireReaderCensus
                ? ct => native.FindAllAsync(ct, requireCensus: true) : pcsc.FindAllAsync, "PC/SC", tolerateTimeout, cancellationToken)
            : Task.FromResult<IReadOnlyList<IPcscDevice>>([]);
        var hidTask = findHidService is { } hid
            ? EnumerateBoundedAsync(_hidEnumeration, hid.FindAllAsync, "HID", tolerateTimeout, cancellationToken)
            : Task.FromResult<IReadOnlyList<IHidInterface>>([]);
        await Task.WhenAll(pcscTask, hidTask).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return BuildInterfaces(await pcscTask.ConfigureAwait(false), await hidTask.ConfigureAwait(false));
    }

    private async Task<IReadOnlyList<T>> EnumerateBoundedAsync<T>(
        OutstandingEnumeration<T> outstanding,
        Func<CancellationToken, Task<IReadOnlyList<T>>> enumerate,
        string transport,
        bool tolerateTimeout,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var started = Stopwatch.GetTimestamp();
        Task<IReadOnlyList<T>>? enumeration = null;
        try
        {
            var budget = _enumerationBudget;
            if (outstanding.Task is { IsCompleted: false } previous)
            {
                // Wait for the resource, never use an abandoned scan as current evidence.
                await ((Task)previous).WaitAsync(budget, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                cancellationToken.ThrowIfCancellationRequested();
                budget -= Stopwatch.GetElapsedTime(started);
                if (budget <= TimeSpan.Zero || !previous.IsCompleted)
                    throw new TimeoutException();
            }
            enumeration = enumerate(cancellationToken);
            outstanding.Task = enumeration;
            var result = await enumeration.WaitAsync(budget, cancellationToken).ConfigureAwait(false);
            outstanding.Task = null;
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (enumeration is not null)
                _ = ObserveAbandonedEnumerationAsync(enumeration, transport);
            throw;
        }
        catch (TimeoutException)
        {
            if (enumeration is not null)
                _ = ObserveAbandonedEnumerationAsync(enumeration, transport);
            cancellationToken.ThrowIfCancellationRequested();
            if (!tolerateTimeout)
            {
                throw new TimeoutException(
                    $"{transport} interface enumeration exceeded its {_enumerationBudget} budget; the scan was not published.");
            }

            Logger.LogWarning(
                "{Transport} interface enumeration exceeded its {Budget} budget; continuing without its interfaces this scan.",
                transport, _enumerationBudget);
            return [];
        }
    }

    private static async Task ObserveAbandonedEnumerationAsync(Task enumeration, string transport)
    {
        try
        {
            await enumeration.ConfigureAwait(false);
            Logger.LogDebug("Abandoned {Transport} interface enumeration completed.", transport);
        }
        catch (Exception exception)
        {
            Logger.LogDebug(exception, "Abandoned {Transport} interface enumeration failed.", transport);
        }
    }

    private List<InterfaceCandidate> BuildInterfaces(
        IReadOnlyList<IPcscDevice> pcscDevices,
        IReadOnlyList<IHidInterface> hidInterfaces)
    {
        var interfaces = new List<InterfaceCandidate>(pcscDevices.Count + hidInterfaces.Count);

        foreach (var pcscDevice in pcscDevices)
        {
            var device = createSlot(pcscDevice);
            var isUsb = pcscDevice.Kind == PscsConnectionKind.Usb;
            // NFC and other non-USB readers never share a USB container; do not even probe topology.
            var topologyKey = isUsb ? ResolveTopologyKey(pcscDevice, ConnectionType.SmartCard) : null;
            interfaces.Add(new InterfaceCandidate(device, ConnectionType.SmartCard, isUsb, null, topologyKey));
        }

        foreach (var hidInterface in hidInterfaces)
        {
            var connection = ConnectionTypeMapper.ToConnectionType(hidInterface.InterfaceType)
                .SingleConcreteConnectionOrUnknown();
            if (connection == ConnectionType.Unknown)
            {
                Logger.LogDebug(
                    "Skipping unsupported HID interface {ReaderName} classified as {HidInterfaceType}.",
                    hidInterface.ReaderName,
                    hidInterface.InterfaceType);
                continue;
            }

            // OTP and FIDO share descriptor enumeration. Excluded interfaces never become slots, resolve
            // topology, contribute grouping evidence, or open a connection for identity/metadata reads.
            if (!_interfaces.SupportsConnection(connection))
                continue;

            var device = createSlot(hidInterface);
            // A product mismatch contradicts a link even when neither PID is in a known product range.
            var rawPid = unchecked((ushort)hidInterface.DescriptorInfo.ProductId);
            ushort? pid = rawPid == 0 ? null : rawPid;
            var topologyKey = HidParent(device, hidInterface, connection);
            interfaces.Add(new InterfaceCandidate(device, connection, IsUsb: true, pid, topologyKey));
        }

        return interfaces;
    }

    private string? HidParent(IYubiKeyConnectionSlot slot, IHidInterface hid, ConnectionType connection) =>
        (slot as IUsbAttachment)?.UsbParent ?? ResolveTopologyKey(hid, connection);

    /// <summary>
    ///     Best-effort tier-1 topology read. Resolver failures are logged and return a null key, leaving
    ///     serial evidence to group the interface. Windows resolution is synchronous and has no SDK
    ///     wait budget; fallback on error supplies no completion-time guarantee.
    /// </summary>
    private string? ResolveTopologyKey(IDevice device, ConnectionType connection)
    {
        try
        {
            return _topologyResolver.TryGetTopologyKey(device, connection, out var topologyKey)
                ? topologyKey
                : null;
        }
        catch (Exception e)
        {
            Logger.LogDebug(
                e,
                "Topology resolution threw for an interface over {Connection}; continuing without topology evidence.",
                connection);
            return null;
        }
    }

    Task<IReadOnlyList<IYubiKey>> IMonitoredDiscovery.ScanAsync(SequentialDiscovery scan, CancellationToken cancellationToken) =>
        ScanAsync(scan, cancellationToken);

    internal Task<IReadOnlyList<IYubiKey>> ScanAsync(SequentialDiscovery scan, CancellationToken cancellationToken) =>
        FindAllCoreAsync(ConnectionType.All, scan, cancellationToken);

    /// <summary>
    ///     Creates a finder over every interface (smart card, FIDO HID, OTP HID) using this platform's PC/SC and
    ///     HID backends. Prefer <see cref="YubiKeyManager.FindAllAsync"/> unless code needs an injectable
    ///     <see cref="IFindYubiKeys"/>.
    /// </summary>
    public static FindYubiKeys Create() => CreateForInterfaces(ConnectionType.All);

    /// <summary>Creates a finder that never constructs the backend of an excluded transport.</summary>
    internal static FindYubiKeys CreateForInterfaces(ConnectionType interfaces)
    {
        interfaces = interfaces.ToConcreteScope();
        // Do not even construct excluded transport backends. In particular a HID-only scan must not bind
        // the PC/SC native API or snapshot its connection policy.
        var smartCardConnectionFactory = interfaces.SupportsConnection(ConnectionType.SmartCard)
            ? SmartCardConnectionFactory.CreateDefault()
            : null;
        return new(
            interfaces.SupportsConnection(ConnectionType.SmartCard) ? FindPcscDevices.Create() : null,
            interfaces.IncludesHidScan() ? FindHidInterfaces.Create() : null,
            device => device switch
            {
                IPcscDevice pcscDevice when smartCardConnectionFactory is not null =>
                    new PcscConnectionSlot(pcscDevice, smartCardConnectionFactory),
                IHidInterface hidInterface => new HidConnectionSlot(hidInterface),
                _ => throw new NotSupportedException(
                    $"Device type {device.GetType().Name} is not supported as a connection slot.")
            },
            interfaces);
    }

    internal readonly record struct InterfaceCandidate(
        IYubiKeyConnectionSlot Device,
        ConnectionType Connection,
        bool IsUsb,
        ushort? Pid,
        string? TopologyKey = null);
}