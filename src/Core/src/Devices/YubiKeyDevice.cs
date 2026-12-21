// Copyright 2026 Yubico AB
//
// Licensed under the Apache License, Version 2.0 (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
//     http://www.apache.org/licenses/LICENSE-2.0
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.

using System.Diagnostics.CodeAnalysis;
using System.Text;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices.Naming;
using Yubico.YubiKit.Core.Protocols.Fido.Hid;
using Yubico.YubiKit.Core.Transports.Hid;
using Yubico.YubiKit.Core.Transports.SmartCard;

namespace Yubico.YubiKit.Core.Devices;

/// <summary>
///     The single production device shape published by discovery, with at most one slot for each concrete
///     connection type.
/// </summary>
internal sealed class YubiKeyDevice : IYubiKey
{
    private readonly IYubiKeyConnectionSlot? _smartCard;
    private readonly IYubiKeyConnectionSlot? _hidFido;
    private readonly IYubiKeyConnectionSlot? _hidOtp;
    private DeviceInfoSnapshot? _deviceInfo;

    internal YubiKeyDevice(
        string deviceId,
        IYubiKeyConnectionSlot? smartCard,
        IYubiKeyConnectionSlot? hidFido,
        IYubiKeyConnectionSlot? hidOtp,
        DeviceInfo? deviceInfo)
    {
        ArgumentException.ThrowIfNullOrEmpty(deviceId);
        if (smartCard is null && hidFido is null && hidOtp is null)
            throw new ArgumentException("A published device requires at least one connection slot.");

        ValidateSlot(smartCard, ConnectionType.SmartCard, nameof(smartCard));
        ValidateSlot(hidFido, ConnectionType.HidFido, nameof(hidFido));
        ValidateSlot(hidOtp, ConnectionType.HidOtp, nameof(hidOtp));

        DeviceId = deviceId;
        _smartCard = smartCard;
        _hidFido = hidFido;
        _hidOtp = hidOtp;
        DeviceInfo = deviceInfo;
        InterfaceIds = [.. Slots()
            .Select(slot => slot.InterfaceId)
            .OrderBy(id => id, StringComparer.Ordinal)];
        PhysicalIdentityKey = EncodeInterfaceIds(InterfaceIds);

        var connections = ConnectionType.Unknown;
        if (smartCard is not null)
            connections |= ConnectionType.SmartCard;
        if (hidFido is not null)
            connections |= ConnectionType.HidFido;
        if (hidOtp is not null)
            connections |= ConnectionType.HidOtp;
        AvailableConnections = connections;
    }
    public string DeviceId { get; }

    /// <inheritdoc />
    public ConnectionType AvailableConnections { get; }

    internal IReadOnlyList<string> InterfaceIds { get; }
    private volatile UsbBinding? _usbBinding;
    internal UsbBinding? UsbBinding { get => _usbBinding; init => _usbBinding = value; }

    // Called by the single monitor producer only after membership and compatibility checks.
    // A stronger observation can constrain a later open; never combine fields from different scans.
    internal void RefineBinding(UsbBinding current)
    {
        if (_usbBinding is { } previous && current.Refines(previous))
            _usbBinding = current;
    }
    private volatile bool _isRetired;
    internal ReaderState Reader { get; init; }
    // A linked HID answer confirms the attachment even when the reader is busy.
    internal bool IsUnconfirmedReader => Reader == ReaderState.Unavailable ||
        (Reader == ReaderState.Deferred && DeviceInfo is null);
    private int _eligibility;
    internal bool IsAwaitingConfirmation
    {
        get => (Volatile.Read(ref _eligibility) & 1) != 0;
        set
        {
            // A complete revoke/reconfirm cycle during open must invalidate that attempt too.
            if (value != IsAwaitingConfirmation)
                Interlocked.Increment(ref _eligibility);
        }
    }

    internal bool HasConflictingAttachmentEvidence(YubiKeyDevice other) =>
        InstanceChanged(_hidFido, other._hidFido) || InstanceChanged(_hidOtp, other._hidOtp) ||
        (UsbBinding is { } previous && other.UsbBinding is { } current && previous.Contradicts(current));

    private static bool InstanceChanged(IYubiKeyConnectionSlot? previous, IYubiKeyConnectionSlot? current) =>
        previous is not null && previous.InterfaceId == current?.InterfaceId &&
        (previous as IUsbAttachment)?.HidInstance != (current as IUsbAttachment)?.HidInstance;

    internal void RetireAttachment() => _isRetired = true;

    private void CheckAttachment(IYubiKeyConnectionSlot slot)
    {
        if (_isRetired)
            throw new IOException("The selected device was removed. Rediscover the YubiKey.");
        if (IsAwaitingConfirmation)
            throw new ConnectionInUseException("Discovery cannot yet confirm this attachment. Try again after refresh.");
        if (UsbBinding is not null && slot is HidConnectionSlot hid)
            hid.CheckAttachment();
    }

    internal string PhysicalIdentityKey { get; }

    /// <summary>The most recent device metadata read successfully for this stable interface set.</summary>
    /// <remarks>
    ///     Null updates are ignored deliberately: a transient read failure must not erase the last successful
    ///     metadata snapshot while the published device retains the same interface identity.
    /// </remarks>
    public DeviceInfo? DeviceInfo
    {
        get => Volatile.Read(ref _deviceInfo)?.Value;
        internal set
        {
            if (value is { } metadata)
            {
                // The monitor is the sole writer after construction. Preserve a known serial even
                // when the new metadata omits it, and publish both in one reference write.
                Volatile.Write(ref _deviceInfo, new DeviceInfoSnapshot(metadata, metadata.SerialNumber ?? SerialNumber));
            }
        }
    }

    /// <inheritdoc />
    public DeviceInfo? CachedDeviceInfo => DeviceInfo;

    /// <inheritdoc />
    public string? Name => DeviceInfo is { } info ? DeviceNameFormatter.Format(info) : null;

    /// <summary>
    ///     The latched hardware serial number per the <see cref="IYubiKey.SerialNumber" /> contract:
    ///     null until a metadata read delivering a serial succeeds, monotonically non-null afterward.
    /// </summary>
    public int? SerialNumber => Volatile.Read(ref _deviceInfo)?.SerialNumber;

    /// <summary>
    ///     Returns the internal interface-set identity for production devices and a one-DeviceId encoding
    ///     for transparent third-party or test implementations.
    /// </summary>
    /// <remarks>
    ///     <see cref="DeviceId" /> names the evidence tier used by discovery, so it can change while the
    ///     physical key remains unchanged. The interface set does not change merely because merge evidence
    ///     changes; broader identity-policy comparisons belong in the architecture documentation.
    /// </remarks>
    internal static string PhysicalIdentityKeyFor(IYubiKey device) =>
        device is YubiKeyDevice published
            ? published.PhysicalIdentityKey
            : EncodeInterfaceIds([device.DeviceId]);

    public async Task<TConnection> ConnectAsync<TConnection>(CancellationToken cancellationToken = default)
        where TConnection : class, IConnection
    {
        var requested = RequestedConnectionType<TConnection>();
        if (requested == ConnectionType.Unknown)
        {
            throw new NotSupportedException(
                $"Connection type {typeof(TConnection).Name} is not supported by this YubiKey device.");
        }

        var (connection, _) = await OpenVerifiedAsync(requested, cancellationToken).ConfigureAwait(false);
        return (TConnection)(object)connection;
    }

    internal async Task<(IConnection Connection, DeviceInfo? VerifiedInfo)> OpenVerifiedAsync(
        ConnectionType requested, CancellationToken cancellationToken)
    {
        if (!TryResolveSlot(requested, out var slot))
        {
            throw new NotSupportedException(
                $"Connection type {requested} is not available on this physical " +
                $"YubiKey (available connections: {AvailableConnections}).");
        }

        var selection = CaptureSelection();
        CheckAttachment(slot);
        var ownership = await DeviceConnectionRegistry
            .AcquireConnectionAsync(InterfaceIds, cancellationToken, selection.Binding?.ForRoute(slot))
            .ConfigureAwait(false);
        var wasOwnershipTransferred = false;
        try
        {
            // A path-only request can wait behind discovery while the monitor retires the card.
            if (selection.Binding is null)
                CheckAttachment(slot);
            wasOwnershipTransferred = TransfersOwnership(requested, slot);
            var raw = await OpenSlotAsync(slot, requested, ownership, wasOwnershipTransferred, cancellationToken)
                .ConfigureAwait(false);
            try
            {
                var verified = await VerifyOpenAsync(raw, slot, selection, cancellationToken).ConfigureAwait(false);
                var registered = RegisterRawConnection(raw, slot, requested, ownership, wasOwnershipTransferred);
                return (registered, verified);
            }
            catch (Exception failure)
            {
                await DisposeUnexpectedConnectionAsync(raw, ownership, failure).ConfigureAwait(false);
                throw;
            }
        }
        catch (Exception ex)
        {
            if (!wasOwnershipTransferred)
                ReleaseFailedOwnership(ownership, ex);
            throw;
        }
    }

    private readonly record struct Selection(UsbBinding? Binding, int? Serial, int Eligibility);

    private Selection CaptureSelection() => new(UsbBinding, SerialNumber, Volatile.Read(ref _eligibility));

    private bool IsSelectionInvalidated(Selection selection) => _isRetired || selection != CaptureSelection();

    private async Task<DeviceInfo?> VerifyOpenAsync(IConnection raw, IYubiKeyConnectionSlot slot, Selection selection, CancellationToken token)
    {
        CheckAttachment(slot);
        DeviceInfo? verified = null;
        if (selection.Serial is { } serial)
        {
            // This read still belongs to identification, before the caller or applet sees the handle.
            var actual = await ReadVerificationAsync(raw, selection, token).ConfigureAwait(false);
            if (actual.SerialNumber != serial)
                throw new IOException("The opened device did not confirm the selected serial. Rediscover the YubiKey.");
            verified = actual;
        }
        token.ThrowIfCancellationRequested();
        if (IsSelectionInvalidated(selection))
            throw new IOException("The selected attachment changed during open. Rediscover the YubiKey.");
        return verified;
    }

    private async Task<DeviceInfo> ReadVerificationAsync(IConnection raw, Selection selection, CancellationToken token)
    {
        if (raw is not IFidoHidConnection)
        {
            var attempt = raw is IOtpHidConnection ? new DiscoveryAttempt(
                DiscoveryBudgets.Enrichment, () => IsSelectionInvalidated(selection)) : null;
            return await ProtocolDeviceInfo.ReadAsync(raw, token, attempt).ConfigureAwait(false);
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(DiscoveryBudgets.Enrichment);
        try
        {
            return await ProtocolDeviceInfo.ReadAsync(raw, deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException e) when (deadline.IsCancellationRequested)
        {
            token.ThrowIfCancellationRequested();
            throw new TimeoutException("FIDO serial verification timed out.", e);
        }
    }

    /// <summary>
    ///     Built-in PC/SC and HID connections take the registry claim before native open and release it
    ///     themselves after proven teardown; every other slot is wrapped in a registered connection.
    /// </summary>
    internal static bool TransfersOwnership(ConnectionType requested, IYubiKeyConnectionSlot slot) =>
        (requested == ConnectionType.SmartCard && slot is PcscConnectionSlot) ||
        (requested == slot.ConnectionType && slot is HidConnectionSlot { OwnsNativeLifetime: true });

    internal static async Task<IConnection> OpenSlotAsync(
        IYubiKeyConnectionSlot slot,
        ConnectionType requested,
        IDisposable ownership,
        bool wasOwnershipTransferred,
        CancellationToken cancellationToken) =>
        slot switch
        {
            PcscConnectionSlot pcsc when wasOwnershipTransferred =>
                await pcsc.OpenRegisteredConnectionAsync(ownership, cancellationToken).ConfigureAwait(false),
            HidConnectionSlot hid when wasOwnershipTransferred =>
                await hid.OpenRegisteredConnectionAsync(ownership, cancellationToken).ConfigureAwait(false),
            _ => await slot.OpenRawConnectionAsync(requested, cancellationToken).ConfigureAwait(false)
        };

    private static IConnection RegisterRawConnection(
        IConnection raw,
        IYubiKeyConnectionSlot slot,
        ConnectionType requested,
        IDisposable ownership,
        bool wasOwnershipTransferred) =>
        (requested, raw) switch
        {
            (ConnectionType.SmartCard, ISmartCardConnection smartCard) =>
                wasOwnershipTransferred ? smartCard : new RegisteredSmartCardConnection(smartCard, ownership),
            (ConnectionType.HidFido, IFidoHidConnection fido) =>
                wasOwnershipTransferred ? fido : new RegisteredFidoHidConnection(fido, ownership),
            (ConnectionType.HidOtp, IOtpHidConnection otp) =>
                wasOwnershipTransferred ? otp : new RegisteredOtpHidConnection(otp, ownership),
            _ => throw new InvalidOperationException(
                $"The {slot.GetType().Name} slot returned an unexpected connection for {requested}.")
        };

    private static async Task DisposeUnexpectedConnectionAsync(IConnection raw, IDisposable ownership, Exception failure)
    {
        try
        {
            await raw.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception cleanupFailure)
        {
            // A native owner can prove release and still report a close diagnostic.
            if (DeviceConnectionRegistry.MarkUnrecovered(ownership, cleanupFailure))
                throw new UnrecoveredConnectionException("Connection release was not proven after open failed.",
                    new AggregateException(failure, cleanupFailure));
        }
    }

    private static void ReleaseFailedOwnership(IDisposable ownership, Exception failure)
    {
        if (failure is UnrecoveredConnectionException)
            DeviceConnectionRegistry.MarkUnrecovered(ownership, failure);
        else
            ownership.Dispose();
    }

    internal bool TryResolveSlot(
        ConnectionType connection,
        [NotNullWhen(true)] out IYubiKeyConnectionSlot? slot)
    {
        slot = connection switch
        {
            ConnectionType.SmartCard => _smartCard,
            ConnectionType.HidFido => _hidFido,
            ConnectionType.HidOtp => _hidOtp,
            ConnectionType.Hid => _hidFido ?? _hidOtp,
            _ => null
        };
        return slot is not null;
    }

    private IEnumerable<IYubiKeyConnectionSlot> Slots()
    {
        if (_smartCard is not null)
            yield return _smartCard;
        if (_hidFido is not null)
            yield return _hidFido;
        if (_hidOtp is not null)
            yield return _hidOtp;
    }

    private static void ValidateSlot(
        IYubiKeyConnectionSlot? slot,
        ConnectionType expected,
        string parameterName)
    {
        if (slot is not null && slot.ConnectionType != expected)
        {
            throw new ArgumentException(
                $"The {expected} slot must expose exactly that connection.",
                parameterName);
        }
    }

    private static string EncodeInterfaceIds(IReadOnlyList<string> sortedInterfaceIds)
    {
        var builder = new StringBuilder();
        foreach (var id in sortedInterfaceIds)
            _ = builder.Append(id.Length).Append(':').Append(id);
        return builder.ToString();
    }

    private static ConnectionType RequestedConnectionType<TConnection>()
        where TConnection : class, IConnection =>
        typeof(TConnection) == typeof(ISmartCardConnection)
            ? ConnectionType.SmartCard
            : typeof(TConnection) == typeof(IFidoHidConnection)
                ? ConnectionType.HidFido
                : typeof(TConnection) == typeof(IOtpHidConnection)
                     ? ConnectionType.HidOtp
                     : ConnectionType.Unknown;

    private sealed class DeviceInfoSnapshot(DeviceInfo value, int? serialNumber)
    {
        public DeviceInfo Value { get; } = value;
        public int? SerialNumber { get; } = serialNumber;
    }
}