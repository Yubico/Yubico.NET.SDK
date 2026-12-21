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
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Transports.Hid;
using Yubico.YubiKit.Core.Transports.SmartCard;

namespace Yubico.YubiKit.Core.UnitTests.Devices;

[Trait("Category", "RuntimeResilience")]
public class FindYubiKeysEnumerationBudgetTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task FindAllAsync_HungTransport_ReturnsOtherTransportAndIgnoresLateCompletion(
        bool hangPcsc, bool faultLater)
    {
        var pcsc = new PcscEnumerator();
        var hid = new HidEnumerator();
        var pendingPcsc = new TaskCompletionSource<IReadOnlyList<IPcscDevice>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pendingHid = new TaskCompletionSource<IReadOnlyList<IHidInterface>>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (hangPcsc)
            pcsc.Pending = pendingPcsc.Task;
        else
            hid.Pending = pendingHid.Task;

        // Zero expires an incomplete enumeration deterministically, without waiting five seconds.
        var finder = new FindYubiKeys(pcsc, hid, CreateSlot, enumerationBudget: TimeSpan.Zero);
        try
        {
            var first = await finder.FindAllAsync(cancellationToken: TestContext.Current.CancellationToken)
                .WaitAsync(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
            Assert.Equal(hangPcsc ? ConnectionType.HidOtp : ConnectionType.SmartCard,
                Assert.Single(first).AvailableConnections);
            Assert.False(hangPcsc ? pendingPcsc.Task.IsCompleted : pendingHid.Task.IsCompleted);

            if (faultLater)
            {
                var failure = new InvalidOperationException("Late enumeration failure.");
                if (hangPcsc)
                    pendingPcsc.SetException(failure);
                else
                    pendingHid.SetException(failure);
            }
            else if (hangPcsc)
                pendingPcsc.SetResult([]);
            else
                pendingHid.SetResult([]);

            pcsc.Pending = null;
            hid.Pending = null;
            var second = await finder.FindAllAsync(cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(2, second.Count);
            Assert.Contains(second, key => key.AvailableConnections == ConnectionType.SmartCard);
            Assert.Contains(second, key => key.AvailableConnections == ConnectionType.HidOtp);
        }
        finally
        {
            pendingPcsc.TrySetResult([]);
            pendingHid.TrySetResult([]);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MonitoredFindAllAsync_HungTransport_ThrowsInsteadOfReturningPartialScan(bool hangPcsc)
    {
        var pcsc = new PcscEnumerator();
        var hid = new HidEnumerator();
        var pendingPcsc = new TaskCompletionSource<IReadOnlyList<IPcscDevice>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pendingHid = new TaskCompletionSource<IReadOnlyList<IHidInterface>>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (hangPcsc)
            pcsc.Pending = pendingPcsc.Task;
        else
            hid.Pending = pendingHid.Task;

        var finder = new FindYubiKeys(pcsc, hid, CreateSlot, enumerationBudget: TimeSpan.Zero);
        IMonitoredDiscovery monitored = finder;
        try
        {
            // A monitor diffs against its previous snapshot, so a partial scan would read as removals.
            // The watchdog sits outside the assertion so only discovery's own budget can satisfy it.
            var scan = monitored.ScanAsync(new SequentialDiscovery(), TestContext.Current.CancellationToken);
            var completed = await Task.WhenAny(scan, Task.Delay(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken));
            Assert.Same(scan, completed);
            var timeout = await Assert.ThrowsAsync<TimeoutException>(() => scan);
            Assert.Contains("not published", timeout.Message, StringComparison.Ordinal);

            pendingPcsc.SetResult([new PcscDevice()]);
            pendingHid.SetResult([new HidInterface()]);
            pcsc.Pending = null;
            hid.Pending = null;
            var recovered = await monitored.ScanAsync(new SequentialDiscovery(), TestContext.Current.CancellationToken);
            Assert.Equal(2, recovered.Count);
        }
        finally
        {
            pendingPcsc.TrySetResult([]);
            pendingHid.TrySetResult([]);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FindAllAsync_CancellationDuringHungEnumeration_ThrowsWithoutWaiting(bool hangPcsc)
    {
        var pcsc = new PcscEnumerator();
        var hid = new HidEnumerator();
        var pendingPcsc = new TaskCompletionSource<IReadOnlyList<IPcscDevice>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pendingHid = new TaskCompletionSource<IReadOnlyList<IHidInterface>>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (hangPcsc)
            pcsc.Pending = pendingPcsc.Task;
        else
            hid.Pending = pendingHid.Task;
        var finder = new FindYubiKeys(pcsc, hid, CreateSlot);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var scan = finder.FindAllAsync(cancellationToken: cancellation.Token);
        try
        {
            Assert.False(scan.IsCompleted);
            await cancellation.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                scan.WaitAsync(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken));
            Assert.False(hangPcsc ? pendingPcsc.Task.IsCompleted : pendingHid.Task.IsCompleted);
        }
        finally
        {
            pendingPcsc.TrySetResult([]);
            pendingHid.TrySetResult([]);
        }
    }

    [Fact]
    public async Task CanceledEnumeration_DrainsWithoutSupplyingTheNextScansEvidence()
    {
        var pending = new TaskCompletionSource<IReadOnlyList<IHidInterface>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var hid = new HidEnumerator { Pending = pending.Task };
        var finder = new FindYubiKeys(null, hid, CreateSlot, ConnectionType.Hid);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var initial = finder.FindAllAsync(cancellationToken: stop.Token);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => initial);
        hid.Pending = null;
        var next = finder.FindAllAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(1, hid.Calls);
        pending.SetResult([]);
        Assert.Single(await next);
        Assert.Equal(2, hid.Calls);
    }

    [Fact]
    public async Task FindAllAsync_RepeatedTimeouts_ReuseTheOutstandingEnumerationInsteadOfDispatchingAnother()
    {
        var pcsc = new PcscEnumerator();
        var hid = new HidEnumerator();
        var pending = new TaskCompletionSource<IReadOnlyList<IHidInterface>>(TaskCreationOptions.RunContinuationsAsynchronously);
        hid.Pending = pending.Task;
        var finder = new FindYubiKeys(pcsc, hid, CreateSlot, enumerationBudget: TimeSpan.Zero);
        try
        {
            // Three scans time out against the same hung enumeration: one native dispatch, not three.
            for (var i = 0; i < 3; i++)
            {
                var partial = await finder.FindAllAsync(cancellationToken: TestContext.Current.CancellationToken)
                    .WaitAsync(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
                Assert.Equal(ConnectionType.SmartCard, Assert.Single(partial).AvailableConnections);
            }
            Assert.Equal(1, hid.Calls);

            // Once the outstanding enumeration exits, the next scan dispatches afresh.
            pending.SetResult([new HidInterface()]);
            hid.Pending = null;
            var recovered = await finder.FindAllAsync(cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(2, recovered.Count);
            Assert.Equal(2, hid.Calls);
        }
        finally
        {
            pending.TrySetResult([]);
        }
    }

    private static IYubiKeyConnectionSlot CreateSlot(IDevice device) =>
        new UnavailableSlot($"enumeration-budget:{Guid.NewGuid():N}",
            device is IPcscDevice ? ConnectionType.SmartCard : ConnectionType.HidOtp);

    private sealed class UnavailableSlot(string interfaceId, ConnectionType connectionType) : IYubiKeyConnectionSlot
    {
        public string InterfaceId => interfaceId;
        public ConnectionType ConnectionType => connectionType;
        public Task<IConnection> OpenRawConnectionAsync(ConnectionType connectionType, CancellationToken cancellationToken) =>
            Task.FromException<IConnection>(new NotSupportedException("Metadata unavailable."));
    }

    private sealed class PcscEnumerator : IFindPcscDevices
    {
        internal Task<IReadOnlyList<IPcscDevice>>? Pending { get; set; }
        public Task<IReadOnlyList<IPcscDevice>> FindAllAsync(CancellationToken cancellationToken = default) =>
            Pending ?? Task.FromResult<IReadOnlyList<IPcscDevice>>([new PcscDevice()]);
    }

    private sealed class HidEnumerator : IFindHidInterfaces
    {
        private int _calls;
        internal Task<IReadOnlyList<IHidInterface>>? Pending { get; set; }
        internal int Calls => Volatile.Read(ref _calls);
        public Task<IReadOnlyList<IHidInterface>> FindAllAsync(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _calls);
            return Pending ?? Task.FromResult<IReadOnlyList<IHidInterface>>([new HidInterface()]);
        }
    }

    private sealed class PcscDevice : IPcscDevice
    {
        public string ReaderName => "NFC reader";
        public AnswerToReset? Atr => null;
        public PscsConnectionKind Kind => PscsConnectionKind.Nfc;
    }

    private sealed class HidInterface : IHidInterface
    {
        public string ReaderName => "OTP interface";
        public HidDescriptorInfo DescriptorInfo { get; } = new() { VendorId = 0x1050, ProductId = 0x0401 };
        public HidInterfaceType InterfaceType => HidInterfaceType.Otp;
        public IHidConnection ConnectToFeatureReports() => throw new NotSupportedException();
        public IHidConnection ConnectToIOReports() => throw new NotSupportedException();
    }
}