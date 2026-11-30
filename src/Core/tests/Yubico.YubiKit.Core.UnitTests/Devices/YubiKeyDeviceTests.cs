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

using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Protocols.Fido.Hid;
using Yubico.YubiKit.Core.Transports.Hid;
using Yubico.YubiKit.Core.Transports.SmartCard;

namespace Yubico.YubiKit.Core.UnitTests.Devices;

public class YubiKeyDeviceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void DeviceName_DefaultInterfaceMember_IsNullEvenWhenCustomMetadataChanges()
    {
        var custom = new MetadataOnlyYubiKey { CachedDeviceInfo = DeviceNameTests.Create("5.7.0") };
        IYubiKey device = custom;

        Assert.Null(device.DeviceName);
        custom.CachedDeviceInfo = Assert.IsType<DeviceInfo>(custom.CachedDeviceInfo) with { ReportedName = "Custom" };
        Assert.Null(device.DeviceName);
        Assert.Equal(0, custom.ConnectCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeviceName_ReadingSnapshot_PerformsNoIo(bool metadataAvailable)
    {
        var info = DeviceNameTests.Create("5.7.0") with { ReportedName = "First Name" };
        IYubiKey device = FullKey(out var smartCard, out var fido, out var otp, metadataAvailable ? info : null);

        Assert.Equal(metadataAvailable ? "First Name" : null, device.DeviceName);
        Assert.Equal(metadataAvailable ? "First Name" : null, device.DeviceName);
        Assert.Equal(0, smartCard.ConnectCalls + fido.ConnectCalls + otp.ConnectCalls);
    }

    [Fact]
    public void DeviceName_FirstSuccessfulAssignment_IsCarriedThroughEveryMetadataReplacement()
    {
        var local = FullKey(out _, out _, out _);
        IYubiKey device = local;
        Assert.Null(device.DeviceName);
        local.DeviceInfo = null;
        Assert.Null(device.DeviceName);

        var first = DeviceNameTests.Create("5.7.0") with { ReportedName = "First Name", SerialNumber = 111 };
        local.DeviceInfo = first;
        var retainedInfo = device.CachedDeviceInfo;
        var name = device.DeviceName;
        Assert.Equal("First Name", name);

        var later = first with { ReportedName = "Different Name", SerialNumber = null, IsLocked = true };
        local.DeviceInfo = later;
        Assert.Equal(later, device.CachedDeviceInfo);
        Assert.Equal("Different Name", device.CachedDeviceInfo?.DeviceName);
        Assert.Same(name, device.DeviceName);
        local.DeviceInfo = null;
        Assert.Same(name, device.DeviceName);
        local.DeviceInfo = later with { ReportedName = null, FirmwareVersion = new FirmwareVersion(4, 4, 5) };
        Assert.Same(name, device.DeviceName);
        Assert.Equal(111, device.SerialNumber);
        Assert.Equal(first, retainedInfo);
    }

    [Fact]
    public void DeviceName_SerialLatch_DoesNotPatchAnObservationOrEstablishedName()
    {
        var info = DeviceNameTests.Create("5.7.0") with { IsSky = true, SerialNumber = 111 };
        var device = FullKey(out _, out _, out _, info);
        Assert.Equal("Security Key A - Enterprise Edition", device.DeviceName);

        var serialless = info with { SerialNumber = null };
        device.DeviceInfo = serialless;
        Assert.Equal("Security Key A", device.CachedDeviceInfo?.DeviceName);
        Assert.Equal("Security Key A - Enterprise Edition", device.DeviceName);
        Assert.Equal(111, device.SerialNumber);
    }

    [Fact]
    public async Task DeviceName_ConcurrentFirstAssignments_HaveOneImmutablePublicationWinner()
    {
        var device = FullKey(out _, out _, out _);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ready = new[] { new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
            new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        var names = new[] { "First candidate", "Second candidate" };
        var writers = names.Select((name, i) => Task.Run(async () =>
        {
            ready[i].SetResult();
            await start.Task.WaitAsync(Ct);
            device.DeviceInfo = DeviceNameTests.Create("5.7.0") with { SerialNumber = 111, ReportedName = name };
        }, Ct)).ToArray();
        try
        {
            await Task.WhenAll(ready.Select(signal => signal.Task)).WaitAsync(TimeSpan.FromSeconds(5), Ct);
            start.SetResult();
            await Task.WhenAll(writers).WaitAsync(TimeSpan.FromSeconds(5), Ct);
            var winner = device.DeviceName;
            Assert.Contains(winner, names);

            device.DeviceInfo = DeviceNameTests.Create("5.7.0") with { SerialNumber = 111, ReportedName = "Later refresh" };
            Assert.Same(winner, device.DeviceName);
            Assert.Equal("Later refresh", device.CachedDeviceInfo?.ReportedName);
        }
        finally
        {
            start.TrySetResult();
            // Join both fake writers before leaving, even if the runner has canceled.
            _ = await Record.ExceptionAsync(() => Task.WhenAll(writers).WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None));
        }
    }

    private sealed class MetadataOnlyYubiKey : IYubiKey
    {
        public string DeviceId => "custom-metadata-only";
        public ConnectionType AvailableConnections => ConnectionType.SmartCard;
        public DeviceInfo? CachedDeviceInfo { get; set; }
        public int ConnectCalls { get; private set; }
        public Task<TConnection> ConnectAsync<TConnection>(CancellationToken cancellationToken = default) where TConnection : class, IConnection
        {
            ConnectCalls++;
            throw new NotSupportedException();
        }
    }

    [Fact]
    public async Task DeviceName_FirstPublicationWins_NotFirstInvocation_AndFormattingDoesNotHoldWriterLock()
    {
        var device = FullKey(out _, out _, out _);
        using var releaseFormatting = new ManualResetEventSlim();
        var formattingEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firmware = new GatedNamingFirmware(formattingEntered, releaseFormatting, Ct);
        var slowInfo = DeviceNameTests.Create("0.0.1") with { FirmwareVersion = firmware, SerialNumber = 111 };
        var slow = Task.Factory.StartNew(() => device.DeviceInfo = slowInfo, Ct,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);
        Task? fast = null;
        try
        {
            await formattingEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);
            fast = Task.Run(() => device.DeviceInfo = DeviceNameTests.Create("5.7.0") with
            { SerialNumber = 111, ReportedName = "First publication" }, Ct);
            await fast.WaitAsync(TimeSpan.FromSeconds(5), Ct);
            Assert.False(slow.IsCompleted);
            Assert.Equal("First publication", device.DeviceName);

            releaseFormatting.Set();
            await slow.WaitAsync(TimeSpan.FromSeconds(5), Ct);
            Assert.Equal("First publication", device.DeviceName);
            Assert.Same(firmware, Assert.IsType<DeviceInfo>(device.CachedDeviceInfo).FirmwareVersion);
        }
        finally
        {
            releaseFormatting.Set();
            // Both setters must drain before their fake formatting gate is disposed, even on cancellation.
            _ = await Record.ExceptionAsync(() => Task.WhenAll(slow, fast ?? Task.CompletedTask)
                .WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None));
        }
    }

    private sealed class GatedNamingFirmware(TaskCompletionSource entered, ManualResetEventSlim release, CancellationToken token)
        : FirmwareVersion(0, 0, 1)
    {
        public override string ToString()
        {
            entered.TrySetResult();
            // A dedicated caller thread models a synchronous formatting callback, never test-thread blocking.
            if (!release.Wait(TimeSpan.FromSeconds(10), token))
                throw new TimeoutException("The naming-formatting test gate was not released.");
            return "0.0.1";
        }
    }

    [Fact]
    public void FlatSlots_ExposeCombinedConnectionsAndSortedInterfaceIds()
    {
        var device = FullKey(out var smartCard, out var fido, out var otp);

        Assert.Equal(
            ConnectionType.SmartCard | ConnectionType.HidFido | ConnectionType.HidOtp,
            device.AvailableConnections);
        Assert.Equal(
            new[] { smartCard.InterfaceId, fido.InterfaceId, otp.InterfaceId }.Order(StringComparer.Ordinal),
            device.InterfaceIds);
    }
    [Fact]
    public void Constructor_WithNoSlots_RejectsUnopenablePublishedDevice()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            new YubiKeyDevice("ykphysical:empty", null, null, null, deviceInfo: null));

        Assert.Contains("at least one connection slot", exception.Message, StringComparison.Ordinal);
        Assert.Null(exception.ParamName);
    }

    [Fact]
    public void Constructor_WithWrongSlotShape_RejectsMismatchedConnection()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            new YubiKeyDevice(
                "ykphysical:wrong-slot",
                smartCard: null,
                hidFido: new RecordingSlot(ConnectionType.SmartCard | ConnectionType.HidFido),
                hidOtp: null,
                deviceInfo: null));

        Assert.Contains("HidFido slot", exception.Message, StringComparison.Ordinal);
        Assert.Equal("hidFido", exception.ParamName);
    }

    [Fact]
    public async Task SmartCardRouting_NormalDiscoveryAndRegistrySelectTheSameSlot()
    {
        var device = FullKey(out var smartCard, out var fido, out var otp);

        Assert.Equal(smartCard.InterfaceId, DeviceConnectionRegistry.ResolveInterfaceId(device, ConnectionType.SmartCard));

        await using (var connection = await device.ConnectAsync<ISmartCardConnection>(Ct))
            Assert.Equal(ConnectionType.SmartCard, connection.Type);

        await using (var connection = await ((IDiscoveryConnectionProvider)device)
                         .ConnectForDiscoveryAsync(ConnectionType.SmartCard, Ct))
            Assert.Equal(ConnectionType.SmartCard, connection.Type);

        Assert.Equal(2, smartCard.ConnectCalls);
        Assert.Equal(0, fido.ConnectCalls);
        Assert.Equal(0, otp.ConnectCalls);
    }

    [Fact]
    public async Task FidoRouting_NormalDiscoveryAndRegistrySelectTheSameSlot()
    {
        var device = FullKey(out var smartCard, out var fido, out var otp);

        Assert.Equal(fido.InterfaceId, DeviceConnectionRegistry.ResolveInterfaceId(device, ConnectionType.HidFido));

        await using (var connection = await device.ConnectAsync<IFidoHidConnection>(Ct))
            Assert.Equal(ConnectionType.HidFido, connection.Type);

        await using (var connection = await ((IDiscoveryConnectionProvider)device)
                         .ConnectForDiscoveryAsync(ConnectionType.HidFido, Ct))
            Assert.Equal(ConnectionType.HidFido, connection.Type);

        Assert.Equal(0, smartCard.ConnectCalls);
        Assert.Equal(2, fido.ConnectCalls);
        Assert.Equal(0, otp.ConnectCalls);
    }

    [Fact]
    public async Task OtpRouting_NormalDiscoveryAndRegistrySelectTheSameSlot()
    {
        var device = FullKey(out var smartCard, out var fido, out var otp);

        Assert.Equal(otp.InterfaceId, DeviceConnectionRegistry.ResolveInterfaceId(device, ConnectionType.HidOtp));

        await using (var connection = await device.ConnectAsync<IOtpHidConnection>(Ct))
            Assert.Equal(ConnectionType.HidOtp, connection.Type);

        await using (var connection = await ((IDiscoveryConnectionProvider)device)
                         .ConnectForDiscoveryAsync(ConnectionType.HidOtp, Ct))
            Assert.Equal(ConnectionType.HidOtp, connection.Type);

        Assert.Equal(0, smartCard.ConnectCalls);
        Assert.Equal(0, fido.ConnectCalls);
        Assert.Equal(2, otp.ConnectCalls);
    }

    [Fact]
    public void HidGroupRouting_RegistrySelectsFidoBeforeOtp()
    {
        var device = FullKey(out _, out var fido, out _);

        Assert.Equal(fido.InterfaceId, DeviceConnectionRegistry.ResolveInterfaceId(device, ConnectionType.Hid));
    }

    [Fact]
    public void PhysicalIdentityKeyFor_ThirdPartyImplementationFallsBackToDeviceId()
    {
        IYubiKey thirdParty = new ThirdPartyYubiKey("third-party:1");

        Assert.Equal("13:third-party:1", YubiKeyDevice.PhysicalIdentityKeyFor(thirdParty));
    }

    [Fact]
    public async Task ConnectAsync_UnsupportedGenericConnection_ThrowsNotSupported()
    {
        var exception = await Assert.ThrowsAsync<NotSupportedException>(() =>
            FullKey(out _, out _, out _).ConnectAsync<IConnection>(Ct));

        Assert.Contains(nameof(IConnection), exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConnectAsync_RequestedConnectionAbsent_ThrowsNotSupported()
    {
        var device = new YubiKeyDevice(
            "ykphysical:smart-card-only",
            new RecordingSlot(ConnectionType.SmartCard),
            hidFido: null,
            hidOtp: null,
            deviceInfo: null);

        var exception = await Assert.ThrowsAsync<NotSupportedException>(() =>
            device.ConnectAsync<IOtpHidConnection>(Ct));

        Assert.Contains(nameof(ConnectionType.HidOtp), exception.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(ConnectionType.SmartCard), exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConnectAsync_SlotCannotRawOpen_PropagatesOrdinaryNotSupported()
    {
        var expected = new NotSupportedException("The slot cannot open a raw connection.");
        var device = new YubiKeyDevice(
            "ykphysical:unsupported-raw",
            new UnsupportedRawSlot(expected),
            hidFido: null,
            hidOtp: null,
            deviceInfo: null);

        var actual = await Assert.ThrowsAsync<NotSupportedException>(() =>
            device.ConnectAsync<ISmartCardConnection>(Ct));

        Assert.Same(expected, actual);
    }

    [Fact]
    public async Task DiscoveryConnectAsync_GenuineRawOpenNotSupported_PropagatesUnchanged()
    {
        var expected = new NotSupportedException("The native smart-card connection rejected this raw open.");
        var device = new YubiKeyDevice(
            "ykphysical:genuine-unsupported-raw",
            new UnsupportedRawSlot(expected),
            hidFido: null,
            hidOtp: null,
            deviceInfo: null);

        var actual = await Assert.ThrowsAsync<NotSupportedException>(() =>
            ((IDiscoveryConnectionProvider)device)
            .ConnectForDiscoveryAsync(ConnectionType.SmartCard, Ct));

        Assert.Same(expected, actual);
    }

    [Fact]
    public async Task DefaultConnectAsync_MultiSlotDevice_ThrowsAmbiguous()
    {
        IYubiKey device = FullKey(out _, out _, out _);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => device.ConnectAsync(Ct));

        Assert.Contains("ambiguous", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CachedDeviceInfo_CustomImplementationWithoutOverride_ReturnsNull()
    {
        IYubiKey device = new ThirdPartyYubiKey("third-party:metadata");

        Assert.Null(device.CachedDeviceInfo);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CachedDeviceInfo_ReadingSnapshot_DoesNotOpenAnyConnection(bool metadataAvailable)
    {
        DeviceInfo? metadata = metadataAvailable
            ? default(DeviceInfo) with { SerialNumber = 103, FirmwareVersion = new FirmwareVersion(5, 7, 2) }
            : null;
        IYubiKey device = FullKey(out var smartCard, out var fido, out var otp, metadata);

        Assert.Equal(metadata, device.CachedDeviceInfo);
        Assert.Equal(metadata, device.CachedDeviceInfo);

        Assert.Equal(0, smartCard.ConnectCalls);
        Assert.Equal(0, fido.ConnectCalls);
        Assert.Equal(0, otp.ConnectCalls);
    }

    [Fact]
    public void CachedDeviceInfo_MetadataChanges_TracksSnapshotWithoutRegressingSerialNumber()
    {
        var initial = default(DeviceInfo) with
        {
            SerialNumber = 103,
            FirmwareVersion = new FirmwareVersion(5, 7, 2),
            UsbEnabled = DeviceCapabilities.Piv
        };
        var local = FullKey(out _, out _, out _, initial);
        IYubiKey device = local;
        var retainedSnapshot = device.CachedDeviceInfo;
        Assert.Equal(initial, retainedSnapshot);

        var updated = initial with { SerialNumber = null, UsbEnabled = DeviceCapabilities.Fido2, IsLocked = true };
        local.DeviceInfo = updated;

        Assert.Equal(updated, device.CachedDeviceInfo);
        Assert.Null(device.CachedDeviceInfo?.SerialNumber);
        Assert.Equal(103, device.SerialNumber);
        Assert.Equal(initial, retainedSnapshot);

        local.DeviceInfo = null;

        Assert.Equal(updated, device.CachedDeviceInfo);
        Assert.Equal(103, device.SerialNumber);
    }

    [Fact]
    public void DeviceInfo_NullUpdate_DoesNotClearSuccessfulSnapshot()
    {
        var device = FullKey(out _, out _, out _);
        var metadata = default(DeviceInfo) with
        {
            FirmwareVersion = new FirmwareVersion(5, 7, 2),
            SerialNumber = 103
        };

        device.DeviceInfo = metadata;
        device.DeviceInfo = null;

        Assert.Equal(metadata, device.DeviceInfo);
    }

    /// <summary>
    ///     A published device is a snapshot handle, not a resource owner: it holds no disposable state,
    ///     and disposing a connection obtained through it must not tear down the slot that opened it.
    /// </summary>
    [Fact]
    public async Task YubiKeyDevice_OwnsNoDisposableState()
    {
        Assert.False(
            typeof(IDisposable).IsAssignableFrom(typeof(YubiKeyDevice)),
            "YubiKeyDevice must not be IDisposable: devices are repository-retained snapshots, not resource owners.");
        Assert.False(
            typeof(IAsyncDisposable).IsAssignableFrom(typeof(YubiKeyDevice)),
            "YubiKeyDevice must not be IAsyncDisposable: devices are repository-retained snapshots, not resource owners.");

        var slot = new DisposalRecordingSlot();
        var device = new YubiKeyDevice(slot.InterfaceId, slot, hidFido: null, hidOtp: null, deviceInfo: null);

        var connection = await device.ConnectAsync<ISmartCardConnection>(Ct);
        await connection.DisposeAsync();

        Assert.Equal(1, slot.ConnectCalls);
        Assert.Equal(0, slot.DisposeCalls);
    }

    private static YubiKeyDevice FullKey(
        out RecordingSlot smartCard,
        out RecordingSlot fido,
        out RecordingSlot otp,
        DeviceInfo? deviceInfo = null)
    {
        smartCard = new RecordingSlot(ConnectionType.SmartCard);
        fido = new RecordingSlot(ConnectionType.HidFido);
        otp = new RecordingSlot(ConnectionType.HidOtp);
        return new YubiKeyDevice("ykphysical:103", smartCard, fido, otp, deviceInfo);
    }

    private sealed class RecordingSlot(ConnectionType connection) : IYubiKeyConnectionSlot
    {
        private readonly string _deviceId = $"member:{connection}:{Guid.NewGuid():N}";

        public int ConnectCalls { get; private set; }

        public string InterfaceId => _deviceId;

        public ConnectionType ConnectionType => connection;

        public Task<IConnection> OpenRawConnectionAsync(
            ConnectionType requested,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ConnectCalls++;
            IConnection result = requested switch
            {
                ConnectionType.SmartCard when connection == ConnectionType.SmartCard => new FakeSmartCardConnection(),
                ConnectionType.HidFido when connection == ConnectionType.HidFido => new FakeFidoConnection(),
                ConnectionType.HidOtp when connection == ConnectionType.HidOtp => new FakeOtpConnection(),
                _ => throw new NotSupportedException()
            };
            return Task.FromResult(result);
        }
    }

    /// <summary>
    ///     A slot that could observe teardown if the device (wrongly) owned it: connection disposal must
    ///     never reach the slot.
    /// </summary>
    private sealed class DisposalRecordingSlot : IYubiKeyConnectionSlot, IDisposable, IAsyncDisposable
    {
        public int ConnectCalls { get; private set; }

        public int DisposeCalls { get; private set; }

        public string InterfaceId { get; } = $"member:disposal-recording:{Guid.NewGuid():N}";

        public ConnectionType ConnectionType => ConnectionType.SmartCard;

        public Task<IConnection> OpenRawConnectionAsync(
            ConnectionType connection,
            CancellationToken cancellationToken = default)
        {
            ConnectCalls++;
            return Task.FromResult<IConnection>(new FakeSmartCardConnection());
        }

        public void Dispose() => DisposeCalls++;

        public ValueTask DisposeAsync()
        {
            DisposeCalls++;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class ThirdPartyYubiKey(string deviceId) : IYubiKey
    {
        public string DeviceId => deviceId;

        public ConnectionType AvailableConnections => ConnectionType.SmartCard;

        public Task<TConnection> ConnectAsync<TConnection>(CancellationToken cancellationToken = default)
            where TConnection : class, IConnection => throw new NotSupportedException();
    }

    private sealed class UnsupportedRawSlot(NotSupportedException exception) : IYubiKeyConnectionSlot
    {
        public string InterfaceId => "member:unsupported-raw";

        public ConnectionType ConnectionType => ConnectionType.SmartCard;

        public Task<IConnection> OpenRawConnectionAsync(
            ConnectionType connection,
            CancellationToken cancellationToken = default) =>
            Task.FromException<IConnection>(exception);
    }

    private sealed class FakeSmartCardConnection : ISmartCardConnection
    {
        public ConnectionType Type => ConnectionType.SmartCard;

        public Transport Transport => Transport.Usb;

        public Task<ReadOnlyMemory<byte>> TransmitAndReceiveAsync(
            ReadOnlyMemory<byte> command,
            CancellationToken cancellationToken = default) => Task.FromResult(ReadOnlyMemory<byte>.Empty);

        public IDisposable BeginTransaction(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public bool SupportsExtendedApdu() => true;

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeFidoConnection : IFidoHidConnection
    {
        public ConnectionType Type => ConnectionType.HidFido;

        public int PacketSize => 64;

        public Task SendAsync(ReadOnlyMemory<byte> packet, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<ReadOnlyMemory<byte>> ReceiveAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ReadOnlyMemory<byte>.Empty);

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeOtpConnection : IOtpHidConnection
    {
        public ConnectionType Type => ConnectionType.HidOtp;

        public int FeatureReportSize => 8;

        public Task SendAsync(ReadOnlyMemory<byte> report, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<ReadOnlyMemory<byte>> ReceiveAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ReadOnlyMemory<byte>.Empty);

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}