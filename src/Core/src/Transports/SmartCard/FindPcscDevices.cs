using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.Runtime.InteropServices;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Native.Desktop.SCard;

namespace Yubico.YubiKit.Core.Transports.SmartCard;

/// <summary>Finds PC/SC interfaces recognized as YubiKeys in one enumeration.</summary>
public interface IFindPcscDevices
{
    /// <summary>Returns a snapshot of recognized reader interfaces.</summary>
    /// <remarks>
    ///     Cancellation is checked before worker admission. Once admitted, the returned task awaits the actual
    ///     enumeration; canceling a separate wait does not stop that worker. Integrated USB readers are
    ///     recognized by name; generic/NFC readers require card-status and ATR probing.
    /// </remarks>
    Task<IReadOnlyList<IPcscDevice>> FindAllAsync(CancellationToken cancellationToken = default);
}

/// <summary>Enumerates recognized USB and card-present generic/NFC PC/SC interfaces.</summary>
public class FindPcscDevices : IFindPcscDevices
{
    /// <summary>
    ///     Message of the <see cref="InvalidOperationException" /> thrown when no discovery worker slot is free.
    /// </summary>
    internal const string WorkerSaturationMessage =
        "PC/SC device enumeration could not start because discovery worker capacity is saturated; retry the scan.";

    private readonly ILogger<FindPcscDevices> _logger;
    private readonly ISCardApi _sCardApi;
    private readonly Func<string, IntPtr> _allocateReaderName;
    private readonly Action<IntPtr> _freeReaderName;

    public FindPcscDevices(ILogger<FindPcscDevices> logger)
        : this(logger, NativeSCardApi.Instance)
    {
    }

    internal FindPcscDevices(
        ILogger<FindPcscDevices> logger,
        ISCardApi sCardApi,
        Func<string, IntPtr>? allocateReaderName = null,
        Action<IntPtr>? freeReaderName = null)
    {
        // Per-instance native allocation observation/failure seam; release must match allocation and not throw.
        _logger = logger;
        _sCardApi = sCardApi;
        _allocateReaderName = allocateReaderName ?? Marshal.StringToHGlobalAnsi;
        _freeReaderName = freeReaderName ?? Marshal.FreeHGlobal;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<IPcscDevice>> FindAllAsync(CancellationToken cancellationToken = default) =>
        FindAllAsync(cancellationToken, requireCensus: false);

    internal async Task<IReadOnlyList<IPcscDevice>> FindAllAsync(CancellationToken cancellationToken, bool requireCensus)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!DiscoveryWorkerAdmission.TryAcquire(out var admission))
            throw new InvalidOperationException(WorkerSaturationMessage);

        Task<IReadOnlyList<IPcscDevice>> worker;
        try
        {
            worker = Task.Factory.StartNew(
                () =>
                {
                    using (admission)
                    {
                        return FindAll(requireCensus);
                    }
                },
                CancellationToken.None,
                TaskCreationOptions.DenyChildAttach | TaskCreationOptions.LongRunning,
                TaskScheduler.Default);
        }
        catch
        {
            admission.Dispose();
            throw;
        }

        return await worker.ConfigureAwait(false);
    }


    private IReadOnlyList<IPcscDevice> FindAll(bool requireCensus)
    {
        _logger.LogDebug("Getting list of PC/SC devices");

        uint establishResult;
        SCardContext context;
        try
        {
            establishResult = _sCardApi.SCardEstablishContext(SCARD_SCOPE.USER, out context);
        }
        catch (DllNotFoundException ex) when (!requireCensus)
        {
            _logger.LogWarning("PC/SC native library not available, returning no devices: {Message}", ex.Message);
            return [];
        }

        if (establishResult != ErrorCode.SCARD_S_SUCCESS)
        {
            if (requireCensus)
                throw new SCardException("PC/SC context unavailable", establishResult);
            _logger.LogWarning("PC/SC service not available (0x{Code:X8}), returning no devices", establishResult);
            return [];
        }

        using var ownedContext = context;
        var result = _sCardApi.SCardListReaders(context, null, out var listedNames);
        if (result == ErrorCode.SCARD_E_NO_READERS_AVAILABLE)
            return [];
        if (result != ErrorCode.SCARD_S_SUCCESS)
            throw new SCardException("PC/SC reader enumeration unavailable", result);
        return listedNames.Length == 0 ? [] : IdentifyReaders(context, listedNames);
    }

    private IReadOnlyList<IPcscDevice> IdentifyReaders(SCardContext context, string[] listedNames)
    {
        // Reader names are unique by construction (the resource manager appends a slot index), so a repeat
        // is a resource-manager fault, not a second reader. The composite merger cannot attribute two CCID
        // interfaces to one key and would publish every interface standalone. Collapse the repeat here and
        // leave a trace; added while investigating an unreproduced Linux duplicate-key observation after a
        // long-lived pcscd restart, which this guard does not claim to explain.
        var readerNames = listedNames.Distinct(StringComparer.Ordinal).ToArray();
        if (readerNames.Length != listedNames.Length)
        {
            _logger.LogWarning(
                "PC/SC listed {Duplicates} duplicate reader name(s) in one enumeration; keeping one entry per name.",
                listedNames.Length - readerNames.Length);
        }

        SCARD_READER_STATE[] readerStates = [];
        try
        {
            // Recognize integrated readers without inferring a product ID or physical membership.
            // Avoid querying their card status: macOS PC/SC can block this zero-timeout call
            // behind an in-flight transaction. Generic/NFC readers still require ATR-based status probing.
            var devices = readerNames
                .Where(IsIntegratedSmartCardYubiKeyReader)
                .Select(readerName => (IPcscDevice)new PcscDevice
                {
                    ReaderName = readerName,
                    Atr = null,
                    Kind = PscsConnectionKind.Usb
                })
                .ToList();
            var readersRequiringStatus = readerNames
                .Where(readerName => !IsIntegratedSmartCardYubiKeyReader(readerName))
                .ToArray();

            if (readersRequiringStatus.Length == 0)
                return devices;

            readerStates = SCARD_READER_STATE.CreateMany(readersRequiringStatus, _allocateReaderName, _freeReaderName);
            var result = _sCardApi.SCardGetStatusChange(
                context,
                0,
                readerStates,
                readerStates.Length);

            if (result != ErrorCode.SCARD_S_SUCCESS)
                throw new PlatformInteropException($"PC/SC device enumeration failed: SCardGetStatusChange returned error 0x{(uint)result:X8}");

            devices.AddRange(
                from reader in readerStates
                where (reader.GetEventState() & SCARD_STATE.PRESENT) != 0
                let atr = reader.GetAtr()
                where ProductAtrs.AllYubiKeys.Contains(atr)
                select (IPcscDevice)new PcscDevice
                {
                    ReaderName = reader.GetReaderName(),
                    Atr = atr,
                    Kind = PcscConnectionKindDetector.Detect(atr)
                });
            return devices;
        }
        finally
        {
            SCARD_READER_STATE.FreeReaderNames(readerStates, _freeReaderName);
        }
    }

    private static bool IsIntegratedSmartCardYubiKeyReader(string readerName) =>
        readerName.Contains("Yubico YubiKey", StringComparison.OrdinalIgnoreCase) &&
        readerName.Contains("CCID", StringComparison.OrdinalIgnoreCase);

    /// <summary>Creates a one-shot PC/SC finder with the supplied logger or a no-op logger.</summary>
    public static FindPcscDevices Create(ILogger<FindPcscDevices>? logger = null) =>
        new(logger ?? NullLogger<FindPcscDevices>.Instance);
}