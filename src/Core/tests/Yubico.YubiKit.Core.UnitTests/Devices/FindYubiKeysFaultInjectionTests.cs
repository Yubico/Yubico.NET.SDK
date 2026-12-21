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

using System.Buffers.Binary;
using System.Collections.Concurrent;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Transports.Hid;
using Yubico.YubiKit.Core.Transports.SmartCard;
using Yubico.YubiKit.Core.UnitTests.Infrastructure;
using Yubico.YubiKit.Core.UnitTests.Protocols.SmartCard.Apdu.Fakes;

namespace Yubico.YubiKit.Core.UnitTests.Devices;

// Scripted connections supply complete Management responses or hold native work across a scan boundary.
[Collection(DiscoveryWorkerAdmissionCollection.Name)]
public class FindYubiKeysFaultInjectionTests
{
    private const ConnectionType Triple =
        ConnectionType.SmartCard | ConnectionType.HidFido | ConnectionType.HidOtp;

    private const ConnectionType Dual = ConnectionType.SmartCard | ConnectionType.HidOtp;

    private const string ReaderA = "Yubico YubiKey OTP+CCID";
    private const string ReaderB = "Yubico YubiKey OTP+CCID 01";
    private const string ReaderARenamed = "Yubico YubiKey OTP+CCID 02";
    private const string OtpA = "hidA-otp";
    private const string OtpB = "hidB-otp";

    private const string TripleReaderA = "Yubico YubiKey OTP+FIDO+CCID";
    private const string TripleReaderB = "Yubico YubiKey OTP+FIDO+CCID 01";
    private const string TripleFidoA = "hidA-fido";
    private const string TripleOtpA = "hidA-otp3";
    private const string TripleFidoB = "hidB-fido";
    private const string TripleOtpB = "hidB-otp3";

    [Fact]
    public async Task Discovery_ReaderNameReused_RejectsWrongSerialOnBorrowedOpenAndReleases()
    {
        var token = TestContext.Current.CancellationToken;
        var f = new ScriptedIdentityFactory();
        var pcsc = new MutableFindPcscDevices { Devices = [new FakePcscDevice(TripleReaderA)] };
        var finder = new FindYubiKeys(pcsc, null, f.Create, ConnectionType.SmartCard);
        f.SucceedReads(TripleReaderA, 111);
        var chosen = Assert.Single(await finder.FindAllAsync(ConnectionType.All, token));
        f.SucceedReads(TripleReaderA, 222);
        await Assert.ThrowsAsync<IOException>(() => chosen.ConnectAsync<ISmartCardConnection>(token));
        f.SucceedReads(TripleReaderA, 111);
        await using var connected = await chosen.ConnectAsync<ISmartCardConnection>(token);
        Assert.Equal(3, f.TotalConnectCalls);
    }

    [Fact]
    public async Task Discovery_UnavailableIsNotAnArrivalOrRemovalButEmptyIsRemoval()
    {
        var token = TestContext.Current.CancellationToken;
        var f = new ScriptedIdentityFactory();
        var pcsc = new MutableFindPcscDevices { Devices = [new FakePcscDevice(TripleReaderA)] };
        IMonitoredDiscovery monitor = new FindYubiKeys(pcsc, null, f.Create, ConnectionType.SmartCard);
        f.SucceedReads(TripleReaderA, 111);
        var first = SnapshotDiff.Apply([], await monitor.ScanAsync(new SequentialDiscovery(), token), 1);
        var chosen = Assert.Single(first.Next.Values);
        f.ConnectionFactory = _ => throw new Yubico.YubiKit.Core.Native.Desktop.SCard.SCardException("temporary", 0x80100017);
        var unavailable = await monitor.ScanAsync(new SequentialDiscovery(), token);
        Assert.Empty(SnapshotDiff.Apply([], unavailable, 1).Next);
        var held = SnapshotDiff.Apply(first.Next, unavailable, 2);
        Assert.Empty(held.Changes);
        await Assert.ThrowsAsync<ConnectionInUseException>(() => chosen.ConnectAsync<ISmartCardConnection>(token));
        f.ConnectionFactory = null;
        var recovered = SnapshotDiff.Apply(held.Next, await monitor.ScanAsync(new SequentialDiscovery(), token), 3);
        Assert.Empty(recovered.Changes);
        await using (var open = await chosen.ConnectAsync<ISmartCardConnection>(token)) { }
        pcsc.Devices = [];
        var empty = SnapshotDiff.Apply(recovered.Next, await monitor.ScanAsync(new SequentialDiscovery(), token), 4);
        Assert.Same(chosen, Assert.IsType<DeviceRemoved>(Assert.Single(empty.Changes)).Device);
    }

    [Fact]
    public async Task Monitor_ConflictingParentsWithSameSerial_SuspendsSelectionUntilEvidenceAgrees()
    {
        var token = TestContext.Current.CancellationToken;
        var readerParent = "A";
        var rig = new FindYubiKeysScopeTests.ScopeRig
        {
            Container = name => name == FindYubiKeysScopeTests.ScopeRig.Reader ? readerParent : "A"
        };
        var finder = rig.CreateFinder(ConnectionType.All);
        var feed = new DeviceChangeFeed();
        await AcceptedAsync(finder, feed);
        var selected = Assert.Single(await DeviceChangeWatcher.ReadSnapshotAsync(feed.Subscribe, token));
        var serial = selected.SerialNumber;
        Assert.NotNull(serial);

        readerParent = "B";
        Assert.Empty(await AcceptedAsync(finder, feed));
        Assert.Same(selected, Assert.Single(await DeviceChangeWatcher.ReadSnapshotAsync(feed.Subscribe, token)));
        Assert.Equal(serial, selected.SerialNumber);
        await Assert.ThrowsAsync<ConnectionInUseException>(() => selected.ConnectAsync<ISmartCardConnection>(token));

        readerParent = "A";
        await AcceptedAsync(finder, feed);
        Assert.Same(selected, Assert.Single(await DeviceChangeWatcher.ReadSnapshotAsync(feed.Subscribe, token)));
        await using (var open = await selected.ConnectAsync<ISmartCardConnection>(token)) { }
        feed.Complete();
    }

    [Fact]
    public async Task Monitor_BusyReaderInSameContainer_KeepsIdentifiedHidVisibleThroughRecovery()
    {
        var token = TestContext.Current.CancellationToken;
        var rig = new FindYubiKeysScopeTests.ScopeRig { Container = _ => "A" };
        var busy = true;
        rig.OpenConnection = name => busy && name == FindYubiKeysScopeTests.ScopeRig.Reader
            ? throw new ConnectionInUseException("Reader held by another application")
            : Task.FromResult<IConnection>(rig.CreateIdentityConnection(111));
        var finder = rig.CreateFinder(ConnectionType.All);
        var feed = new DeviceChangeFeed();

        async Task<YubiKeyDevice> PublishAsync()
        {
            await AcceptedAsync(finder, feed);
            var snapshot = await DeviceChangeWatcher.ReadSnapshotAsync(feed.Subscribe, token);
            var key = Assert.IsType<YubiKeyDevice>(Assert.Single(snapshot));
            Assert.Equal(111, key.SerialNumber);
            Assert.Equal(Triple, key.AvailableConnections);
            Assert.False(key.IsAwaitingConfirmation);
            return key;
        }

        var selected = await PublishAsync();
        Assert.Same(selected, await PublishAsync());
        Assert.Equal(1, rig.OpenCalls["fido"]);
        busy = false;
        Assert.Same(selected, await PublishAsync());
        Assert.Equal(3, rig.OpenCalls[FindYubiKeysScopeTests.ScopeRig.Reader]);
        feed.Invalidate();
        busy = true;
        Assert.Same(selected, await PublishAsync());
        Assert.Equal(2, rig.OpenCalls["fido"]);
        Assert.DoesNotContain("otp", rig.OpenCalls.Keys);
        feed.Complete();
    }

    [Fact]
    public async Task Monitor_ReaderReturnsInSameContainer_RechecksReaderDespiteCachedSeriallessHid()
    {
        var token = TestContext.Current.CancellationToken;
        var rig = new FindYubiKeysScopeTests.ScopeRig { Container = _ => "A" };
        var unavailable = true;
        rig.OpenConnection = name => name == FindYubiKeysScopeTests.ScopeRig.Reader && unavailable
            ? throw new Yubico.YubiKit.Core.Native.Desktop.SCard.SCardException("temporary", 0x80100017)
            : Task.FromResult<IConnection>(CreateFirmwareOnlyConnection());
        var finder = rig.CreateFinder(ConnectionType.All);
        var feed = new DeviceChangeFeed();
        for (var i = 0; i < 3; i++)
        {
            var (generation, scan) = feed.BeginScan();
            var rows = await finder.ScanAsync(scan, token);
            Assert.True(feed.TryPublish(generation, scan, rows, token));
            if (!unavailable)
            {
                var key = Assert.IsType<YubiKeyDevice>(Assert.Single(rows));
                Assert.False(key.IsUnconfirmedReader);
                Assert.Equal(ConnectionTypeExtensions.ConcreteConnections, key.AvailableConnections);
            }
            unavailable = false;
        }
        Assert.Equal(2, rig.OpenCalls[FindYubiKeysScopeTests.ScopeRig.Reader]);
        Assert.Equal(1, rig.OpenCalls["fido"]);
        feed.Complete();
    }

    [Fact]
    public async Task Monitor_UnavailableReader_DoesNotRepeatUnrelatedSeriallessRead()
    {
        var token = TestContext.Current.CancellationToken;
        var factory = new ScriptedIdentityFactory
        {
            ConnectionFactory = name => name == TripleReaderA ? CreateFirmwareOnlyConnection() :
                throw new Yubico.YubiKit.Core.Native.Desktop.SCard.SCardException("temporary", 0x80100017)
        };
        var pcsc = new MutableFindPcscDevices { Devices = [new FakePcscDevice(TripleReaderA), new FakePcscDevice(TripleReaderB)] };
        var finder = new FindYubiKeys(pcsc, null, factory.Create, ConnectionType.SmartCard);
        var feed = new DeviceChangeFeed();
        for (var i = 0; i < 3; i++)
        {
            var (generation, scan) = feed.BeginScan();
            var rows = await finder.ScanAsync(scan, token);
            Assert.True(feed.TryPublish(generation, scan, rows, token));
        }
        Assert.Equal(3, factory.ConnectCalls(TripleReaderB));
        Assert.Equal(1, factory.ConnectCalls(TripleReaderA));
        feed.Complete();
    }

    [Fact]
    public async Task Discovery_UnrelatedArrivalAndRemovalProgressWhileReaderEvidenceIsDeferred()
    {
        var token = TestContext.Current.CancellationToken;
        var f = new ScriptedIdentityFactory();
        var pcsc = new MutableFindPcscDevices { Devices = [new FakePcscDevice(TripleReaderA)] };
        var hid = new MutableFindHidInterfaces { Devices = [new FakeHidInterface(0x0407, HidInterfaceType.Fido, TripleFidoA)] };
        IMonitoredDiscovery monitor = new FindYubiKeys(pcsc, hid, f.Create, topologyResolver: f);
        f.Locations[TripleReaderA] = f.Locations[TripleFidoA] = 0x101;
        f.Locations[TripleFidoB] = 0x102;
        f.SucceedReads(TripleReaderA, 111);
        f.SucceedReads(TripleFidoB, 222);
        var state = SnapshotDiff.Apply([], await monitor.ScanAsync(new SequentialDiscovery(), token), 1);
        var a = Assert.Single(state.Next.Values);
        await using (var held = await a.ConnectAsync<ISmartCardConnection>(token))
        {
            pcsc.Devices = [.. pcsc.Devices, new FakePcscDevice(TripleReaderB)];
            hid.Devices = [.. hid.Devices, new FakeHidInterface(0x0407, HidInterfaceType.Fido, TripleFidoB)];
            state = SnapshotDiff.Apply(state.Next, await monitor.ScanAsync(new SequentialDiscovery(), token), 2);
            var added = Assert.IsType<DeviceAdded>(Assert.Single(state.Changes)).Device;
            Assert.Null(added.SerialNumber);
            Assert.Equal(0, f.ConnectCalls(TripleFidoB));
            Assert.Equal(ConnectionType.HidFido, added.AvailableConnections);
            // B's reader name outlives its HID path. A still owns the unknown reader conflict.
            hid.Devices = [hid.Devices[0]];
            state = SnapshotDiff.Apply(state.Next, await monitor.ScanAsync(new SequentialDiscovery(), token), 3);
            Assert.Same(added, Assert.IsType<DeviceRemoved>(Assert.Single(state.Changes)).Device);
            Assert.Same(a, Assert.Single(state.Next.Values));
            Assert.Equal(0, f.ConnectCalls(TripleReaderB));
            Assert.Equal(0, f.ConnectCalls(TripleFidoA));
        }
        pcsc.Devices = [pcsc.Devices[0]];
        state = SnapshotDiff.Apply(state.Next, await monitor.ScanAsync(new SequentialDiscovery(), token), 4);
        Assert.Empty(state.Changes);
        await using var reopened = await a.ConnectAsync<ISmartCardConnection>(token);
    }

    [Fact]
    public async Task Discovery_RefreshDuringSessionDoesNotSplitOrRetireEitherKey()
    {
        var token = TestContext.Current.CancellationToken;
        var (finder, f) = CreateTwoTripleKeyRig();
        foreach (var name in new[] { TripleReaderA, TripleFidoA, TripleOtpA, TripleReaderB, TripleFidoB, TripleOtpB })
        {
            var isFirst = name is TripleReaderA or TripleFidoA or TripleOtpA;
            f.SucceedReads(name, isFirst ? 111 : 222);
            f.Locations[name] = isFirst ? (ushort)0x101 : (ushort)0x102;
        }
        IMonitoredDiscovery monitor = finder;
        var state = SnapshotDiff.Apply([], await monitor.ScanAsync(new SequentialDiscovery(), token), 1);
        var chosen = state.Next.Values.Single(v => v.SerialNumber == 111);
        await using (var held = await chosen.ConnectAsync<ISmartCardConnection>(token))
        {
            state = SnapshotDiff.Apply(state.Next, await monitor.ScanAsync(new SequentialDiscovery(), token), 2);
            Assert.Empty(state.Changes);
            Assert.Equal(2, state.Next.Count);
            Assert.Equal(0, f.ConnectCalls(TripleFidoA));
            Assert.Equal(0, f.ConnectCalls(TripleFidoB));
        }
        state = SnapshotDiff.Apply(state.Next, await monitor.ScanAsync(new SequentialDiscovery(), token), 3);
        Assert.Empty(state.Changes);
        await using var reopened = await chosen.ConnectAsync<ISmartCardConnection>(token);
    }

    [Fact]
    public async Task Discovery_HidLocationRefinementStillDetectsSeriallessReplacement()
    {
        var token = TestContext.Current.CancellationToken;
        var factory = new ScriptedIdentityFactory { ConnectionFactory = _ => CreateFirmwareOnlyConnection() };
        var hid = new MutableFindHidInterfaces { Devices = [new FakeHidInterface(0x0407, HidInterfaceType.Fido, TripleFidoA)] };
        var finder = new FindYubiKeys(null, hid, factory.Create, ConnectionType.HidFido);
        var first = SnapshotDiff.Apply([], await finder.FindAllAsync(ConnectionType.All, token), 1);
        var selected = Assert.Single(first.Next.Values);
        Assert.Null(selected.SerialNumber);
        factory.Locations[TripleFidoA] = 0x101;
        var learned = SnapshotDiff.Apply(first.Next, await finder.FindAllAsync(ConnectionType.All, token), 2);
        Assert.Empty(learned.Changes);
        Assert.Same(selected, Assert.Single(learned.Next.Values));

        factory.Locations[TripleFidoA] = 0x102;
        var replaced = SnapshotDiff.Apply(learned.Next, await finder.FindAllAsync(ConnectionType.All, token), 3);
        Assert.Collection(replaced.Changes,
            c => Assert.Same(selected, Assert.IsType<DeviceRemoved>(c).Device),
            c => Assert.NotSame(selected, Assert.IsType<DeviceAdded>(c).Device));
    }

    [Fact]
    public async Task Discovery_NewHidCannotInheritAddressFromPreviouslyGroupedReader()
    {
        var token = TestContext.Current.CancellationToken;
        var f = new ScriptedIdentityFactory();
        var pcsc = new MutableFindPcscDevices { Devices = [new FakePcscDevice(TripleReaderA)] };
        var hid = new MutableFindHidInterfaces { Devices = [new FakeHidInterface(0x0407, HidInterfaceType.Fido, TripleFidoA)] };
        var finder = new FindYubiKeys(pcsc, hid, f.Create, topologyResolver: f);
        f.Locations[TripleReaderA] = f.Locations[TripleFidoA] = 0x101;
        f.SucceedReads(TripleReaderA, 111);
        var first = Assert.Single(await finder.FindAllAsync(ConnectionType.All, token));
        Assert.Equal(111, first.SerialNumber);
        Assert.True(first.SupportsConnection(ConnectionType.HidFido));
        hid.Devices = [];
        Assert.Equal(ConnectionType.SmartCard, Assert.Single(await finder.FindAllAsync(ConnectionType.All, token)).AvailableConnections);
        // The name persists across scans without a listener hint. The previous address now belongs to B.
        f.Locations[TripleReaderA] = 0x102;
        f.Locations[TripleFidoB] = 0x101;
        f.SucceedReads(TripleFidoB, 222);
        hid.Devices = [new FakeHidInterface(0x0407, HidInterfaceType.Fido, TripleFidoB)];
        var results = await finder.FindAllAsync(ConnectionType.All, token);
        Assert.Equal(2, results.Count);
        Assert.Contains(results, d => d.SerialNumber == 111 && d.AvailableConnections == ConnectionType.SmartCard);
        Assert.Contains(results, d => d.SerialNumber == 222 && d.AvailableConnections == ConnectionType.HidFido);
    }

    [Fact]
    public async Task Discovery_RemovedReaderCannotReopenThroughOldMonitorReference()
    {
        var token = TestContext.Current.CancellationToken;
        var factory = new ScriptedIdentityFactory();
        factory.SucceedReads(TripleReaderA, 111);
        var reader = new FindYubiKeys(new MutableFindPcscDevices { Devices = [new FakePcscDevice(TripleReaderA)] },
            null, factory.Create, ConnectionType.SmartCard);
        var feed = new DeviceChangeFeed();
        var snapshot = await reader.FindAllAsync(ConnectionType.All, token);
        var selected = Assert.Single(snapshot);
        feed.Apply(snapshot);
        factory.ConnectionFactory = _ => throw new Yubico.YubiKit.Core.Native.Desktop.SCard.SCardException("gone", 0x80100017);
        var next = await reader.FindAllAsync(ConnectionType.All, token);
        Assert.Empty(next);
        feed.Apply(next);
        await Assert.ThrowsAsync<IOException>(() => selected.ConnectAsync<ISmartCardConnection>(token));
        Assert.Equal(2, factory.TotalConnectCalls);
    }

    [Fact]
    public async Task Discovery_CancelledOpenKeepsUnknownSiblingExcludedUntilClose()
    {
        var token = TestContext.Current.CancellationToken;
        var factory = new ScriptedIdentityFactory();
        factory.GateReads(TripleReaderA, 111);
        factory.SucceedReads(TripleOtpA, 222);
        var reader = new FindYubiKeys(new MutableFindPcscDevices { Devices = [new FakePcscDevice(TripleReaderA)] },
            null, factory.Create, ConnectionType.SmartCard);
        var otp = new FindYubiKeys(null, new MutableFindHidInterfaces
        {
            Devices = [new FakeHidInterface(0x0407, HidInterfaceType.Otp, TripleOtpA)]
        }, factory.Create, ConnectionType.HidOtp);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(token);
        try
        {
            var scan = reader.FindAllAsync(ConnectionType.All, cancel.Token);
            Assert.True(await AsyncWait.TryWaitUntilAsync(() => factory.ConnectCalls(TripleReaderA) == 1));
            await cancel.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scan);
            var blocked = Assert.Single(await otp.FindAllAsync(ConnectionType.All, token));
            Assert.Null(blocked.SerialNumber);
            Assert.Equal(0, factory.ConnectCalls(TripleOtpA));
        }
        finally
        {
            factory.ReleaseAllGatedReads();
            await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(token);
        }
        var recovered = Assert.Single(await otp.FindAllAsync(ConnectionType.All, token));
        Assert.Equal(222, recovered.SerialNumber);
    }

    [Fact]
    public async Task Discovery_DifferentUnrecognizedProducts_ContradictASharedParentBeforeOpening()
    {
        var factory = new ScriptedIdentityFactory();
        var hid = new MutableFindHidInterfaces
        {
            Devices = [new FakeHidInterface(0x1234, HidInterfaceType.Fido, TripleFidoA),
                new FakeHidInterface(unchecked((short)0x9234), HidInterfaceType.Otp, TripleOtpA)]
        };
        factory.Locations[TripleOtpA] = factory.Locations[TripleFidoA] = 0x101;
        var finder = new FindYubiKeys(null, hid, factory.Create, ConnectionType.Hid);
        Assert.Empty(await finder.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken));
        Assert.Equal(0, factory.TotalConnectCalls);
    }

    [Fact]
    public async Task Discovery_ChangedAttachmentInvalidatesMetadataAndContradictionsCannotBridgeParents()
    {
        var token = TestContext.Current.CancellationToken;
        var factory = new ScriptedIdentityFactory();
        var hid = new MutableFindHidInterfaces
        {
            Devices = [new FakeHidInterface(0x0407, HidInterfaceType.Otp, TripleOtpA)]
        };
        var find = new FindYubiKeys(null, hid, factory.Create, ConnectionType.Hid);
        factory.Locations[TripleOtpA] = 0x101;
        factory.SucceedReads(TripleOtpA, 111);
        Assert.Equal(111, Assert.Single(await find.FindAllAsync(ConnectionType.All, token)).SerialNumber);
        factory.Locations[TripleOtpA] = 0x102;
        factory.SucceedReads(TripleOtpA, 222);
        Assert.Equal(222, Assert.Single(await find.FindAllAsync(ConnectionType.All, token)).SerialNumber);
        hid.Devices = [.. hid.Devices, new FakeHidInterface(0x0407, HidInterfaceType.Fido, TripleFidoB)];
        factory.Locations[TripleFidoB] = 0x103;
        factory.SucceedReads(TripleFidoB, 222);
        Assert.Empty(await find.FindAllAsync(ConnectionType.All, token));
        factory.SucceedReads(TripleFidoB, 333);
        var recovered = await find.FindAllAsync(ConnectionType.All, token);
        Assert.Equal(2, recovered.Count);
        Assert.Contains(recovered, d => d.SerialNumber == 333);
        Assert.Contains(recovered, d => d.SerialNumber == 222);
    }

    [Theory]
    [InlineData(2, true, 2, 2)]
    [InlineData(1, true, 3, 2)]
    [InlineData(0, true, 4, 2)]
    [InlineData(-1, true, 6, 2)]
    [InlineData(2, false, 2, 2)]
    [InlineData(1, false, 3, 3)]
    [InlineData(0, false, 4, 4)]
    [InlineData(-1, false, 6, 6)]
    public async Task Discovery_UsesOnlyMissingEvidenceAndPreservesItAcrossRescans(
        int mappedReaders, bool hasSerial, int expectedReads, int expectedViews)
    {
        var (finder, factory) = CreateTwoTripleKeyRig();
        foreach (var name in new[] { TripleReaderA, TripleFidoA, TripleOtpA, TripleReaderB, TripleFidoB, TripleOtpB })
        {
            var isFirst = name is TripleReaderA or TripleFidoA or TripleOtpA;
            factory.SucceedReads(name, isFirst ? 111 : 222);
            if (name switch { TripleReaderA => mappedReaders >= 1, TripleReaderB => mappedReaders >= 2, _ => mappedReaders >= 0 })
                factory.Locations[name] = isFirst ? (ushort)0x101 : (ushort)0x102;
        }
        if (!hasSerial)
            factory.ConnectionFactory = _ => CreateFirmwareOnlyConnection();
        var feed = new DeviceChangeFeed();
        for (var i = 0; i < 2; i++)
        {
            var devices = await AcceptedAsync(finder, feed);
            Assert.Equal(expectedViews, devices.Count);
            Assert.Equal(expectedReads, factory.TotalConnectCalls);
            Assert.Equal(6, devices.Cast<YubiKeyDevice>().Sum(d => d.InterfaceIds.Count));
            foreach (var device in devices.Cast<YubiKeyDevice>())
            {
                var names = device.InterfaceIds.Select(id => id.Split(':')[^1]);
                Assert.Single(names.Select(name => name is TripleReaderA or TripleFidoA or TripleOtpA).Distinct());
            }
        }
        feed.Complete();
    }

    [Fact]
    public async Task UsbOpen_SeriallessReader_BlocksDifferentHidParentUntilRelease()
    {
        var token = TestContext.Current.CancellationToken;
        var factory = new ScriptedIdentityFactory { ConnectionFactory = _ => CreateFirmwareOnlyConnection() };
        factory.Locations[TripleReaderA] = factory.Locations[TripleFidoA] = 0x101;
        factory.Locations[TripleFidoB] = 0x102;
        var pcsc = new MutableFindPcscDevices { Devices = [new FakePcscDevice(TripleReaderA)] };
        var hid = new MutableFindHidInterfaces { Devices = [new FakeHidInterface(0x0407, HidInterfaceType.Fido, TripleFidoA)] };
        var finder = new FindYubiKeys(pcsc, hid, factory.Create, topologyResolver: factory);
        var first = Assert.Single(await finder.FindAllAsync(ConnectionType.All, token));
        Assert.Null(first.SerialNumber);
        hid.Devices = [new FakeHidInterface(0x0407, HidInterfaceType.Fido, TripleFidoB)];
        var other = new FindYubiKeys(null, hid, factory.Create, ConnectionType.HidFido);
        await using (var held = await first.ConnectAsync<ISmartCardConnection>(token))
        {
            Assert.Null(Assert.Single(await other.FindAllAsync(ConnectionType.All, token)).CachedDeviceInfo);
            Assert.Equal(0, factory.ConnectCalls(TripleFidoB));
        }
        Assert.NotNull(Assert.Single(await other.FindAllAsync(ConnectionType.All, token)).CachedDeviceInfo);
    }

    [Fact]
    public async Task Discovery_DisjointScopedSessionBlocksSiblingDiscoveryButNotAnotherParent()
    {
        var token = TestContext.Current.CancellationToken;
        var factory = new ScriptedIdentityFactory { ConnectionFactory = _ => CreateFirmwareOnlyConnection() };
        factory.Locations[TripleFidoA] = factory.Locations[TripleOtpA] = 0x101;
        factory.Locations[TripleOtpB] = 0x102;
        var hid = new MutableFindHidInterfaces
        {
            Devices = [
            new FakeHidInterface(0x0407, HidInterfaceType.Fido, TripleFidoA),
            new FakeHidInterface(0x0407, HidInterfaceType.Otp, TripleOtpA),
            new FakeHidInterface(0x0407, HidInterfaceType.Otp, TripleOtpB)]
        };
        FindYubiKeys Scoped(ConnectionType type) => new(null, hid, factory.Create, type);
        var fido = Scoped(ConnectionType.HidFido);
        var otp = Scoped(ConnectionType.HidOtp);
        var selected = Assert.IsType<YubiKeyDevice>(Assert.Single(await fido.FindAllAsync(ConnectionType.All, token)));
        using (await DeviceConnectionRegistry.AcquireConnectionAsync(selected.InterfaceIds, token, selected.UsbBinding))
        {
            var views = await otp.FindAllAsync(ConnectionType.All, token);
            Assert.Equal(2, views.Count);
            Assert.Equal(0, factory.ConnectCalls(TripleOtpA));
            Assert.Equal(1, factory.ConnectCalls(TripleOtpB));
            var sibling = views.Cast<YubiKeyDevice>().Single(v => v.CachedDeviceInfo is null);
            await Assert.ThrowsAsync<ConnectionInUseException>(() => DeviceConnectionRegistry
                .AcquireConnectionAsync(sibling.InterfaceIds, token, sibling.UsbBinding).AsTask());
        }
        _ = await otp.FindAllAsync(ConnectionType.All, token);
        Assert.Equal(1, factory.ConnectCalls(TripleOtpA));
        Assert.Equal(2, factory.ConnectCalls(TripleOtpB));
    }

    [Fact]
    public async Task FindAllAsync_CompleteReadWithOnlyFirmware_SetsBasicNameWithoutReadingAgain()
    {
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        var (find, factory, pcsc, hid) = CreateTwoDualKeyRig();
        pcsc.Devices = [new FakePcscDevice(ReaderA)];
        hid.Devices = [new FakeHidInterface(0x0405, HidInterfaceType.Otp, OtpA)];
        factory.Locations[ReaderA] = factory.Locations[OtpA] = 0x101;
        factory.ConnectionFactory = _ => CreateFirmwareOnlyConnection();
        var device = Assert.Single(await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken));
        Assert.Equal("YubiKey 5", device.Name);
        Assert.Null(device.SerialNumber);
        Assert.NotNull(device.CachedDeviceInfo);
        Assert.Equal(1, factory.ConnectCalls(ReaderA));
        Assert.Equal(0, factory.ConnectCalls(OtpA));
    }

    private static FakeSmartCardConnection CreateFirmwareOnlyConnection()
    {
        var encoded = DeviceInfoFixtures.Encode((0x05, [5, 7, 0]));
        var connection = new FakeSmartCardConnection();
        connection.EnqueueResponse(new byte[] { 0x90, 0x00 });
        byte[] response = [(byte)encoded.Length, .. encoded, 0x90, 0x00];
        connection.EnqueueResponse(response);
        return connection;
    }

    [Fact]
    public async Task FindAllAsync_LaterIdentityPageFails_CachesAndPublishesNothing()
    {
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        var (find, factory, _, _) = CreateTwoDualKeyRig();
        string[] interfaces = [ReaderA, OtpA, ReaderB, OtpB];
        foreach (var name in interfaces)
            factory.PageReads(name, serial: 111, failFinalPage: true);

        var failed = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);

        Assert.Equal(4, failed.Count);
        Assert.All(failed, device =>
        {
            Assert.Null(device.SerialNumber);
            Assert.Null(device.CachedDeviceInfo);
            Assert.Null(device.Name);
        });
        Assert.Equal(4, factory.TotalConnectCalls);
        Assert.All(factory.PagedConnections, AssertAllPagesRequested);

        foreach (var name in interfaces)
            factory.PageReads(name, serial: name is ReaderA or OtpA ? 333 : 444, failFinalPage: false);

        var recovered = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);

        Assert.Equal(2, recovered.Count);
        Assert.Contains(recovered, device => device.SerialNumber == 333 && device.CachedDeviceInfo?.Name == "Paged Key");
        Assert.Contains(recovered, device => device.SerialNumber == 444 && device.CachedDeviceInfo?.Name == "Paged Key");
        Assert.All(interfaces, name => Assert.Equal(2, factory.ConnectCalls(name)));
    }

    [Fact]
    public async Task FindAllAsync_LaterMetadataPageFails_CachesAndPublishesNothing()
    {
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        const string path = "paged-metadata-fido";
        var factory = new ScriptedIdentityFactory();
        factory.PageReads(path, serial: 111, failFinalPage: true);
        var find = new FindYubiKeys(new MutableFindPcscDevices(),
            new MutableFindHidInterfaces { Devices = [new FakeHidInterface(0x0120, HidInterfaceType.Fido, path)] },
            factory.Create);

        var failed = Assert.Single(await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken));

        Assert.Null(failed.SerialNumber);
        Assert.Null(failed.CachedDeviceInfo);
        Assert.Null(failed.Name);
        Assert.Equal(1, factory.ConnectCalls(path));
        Assert.All(factory.PagedConnections, AssertAllPagesRequested);
        factory.PageReads(path, serial: 222, failFinalPage: false);

        var recovered = Assert.Single(await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken));

        Assert.Equal(222, recovered.SerialNumber);
        Assert.Equal("Paged Key", recovered.CachedDeviceInfo?.Name);
        Assert.Equal("Paged Key", recovered.Name);
        Assert.Equal(2, factory.ConnectCalls(path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FindAllAsync_MetadataRead_UsesFirstCompleteReadAndStops(bool failFirst)
    {
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        var factory = new ScriptedIdentityFactory();
        var topology = new FindYubiKeysScopeTests.ScopeRig { Container = _ => "A" };
        factory.PageReads(TripleReaderA, serial: 111, failFinalPage: failFirst);
        factory.PageReads(TripleOtpA, serial: 222, failFinalPage: false);
        factory.PageReads(TripleFidoA, serial: 333, failFinalPage: false);
        var find = new FindYubiKeys(
            new MutableFindPcscDevices { Devices = [new FakePcscDevice(TripleReaderA)] },
            new MutableFindHidInterfaces
            {
                Devices = [new FakeHidInterface(0x0407, HidInterfaceType.Otp, TripleOtpA),
                    new FakeHidInterface(0x0407, HidInterfaceType.Fido, TripleFidoA)]
            }, factory.Create, topologyResolver: topology);

        var device = Assert.Single(await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken));

        Assert.Equal(Triple, device.AvailableConnections);
        Assert.Equal(failFirst ? 333 : 111, device.SerialNumber);
        Assert.Equal("Paged Key", device.CachedDeviceInfo?.Name);
        Assert.Equal("Paged Key", device.Name);
        Assert.Equal(1, factory.ConnectCalls(TripleReaderA));
        Assert.Equal(0, factory.ConnectCalls(TripleOtpA));
        Assert.Equal(failFirst ? 1 : 0, factory.ConnectCalls(TripleFidoA));
        Assert.All(factory.PagedConnections, AssertAllPagesRequested);
    }

    private static void AssertAllPagesRequested(FakeSmartCardConnection connection) =>
        Assert.Equal(new byte[] { 0, 1, 2, 3 },
            connection.TransmittedCommands.Where(command => command.Span[1] == 0x1D).Select(command => command.Span[2]));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FindAllAsync_LaterPageWaitEnds_KeepsOwnershipAndDoesNotCacheLateResult(bool cancel)
    {
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        const string path = "held-later-page";
        var held = new HeldLaterPageConnection();
        var factory = new ScriptedIdentityFactory { ConnectionFactory = _ => held };
        var hid = new FakeHidInterface(0x0120, HidInterfaceType.Fido, path);
        var interfaceId = factory.Create(hid).InterfaceId;
        var find = new FindYubiKeys(new MutableFindPcscDevices(),
            new MutableFindHidInterfaces { Devices = [hid] }, factory.Create);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var scan = find.FindAllAsync(ConnectionType.All, cancellation.Token);
        try
        {
            await held.LaterPageEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.False(scan.IsCompleted);
            if (cancel)
            {
                await cancellation.CancelAsync();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scan);
            }
            else
            {
                var device = Assert.Single(await scan.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
                Assert.Null(device.SerialNumber);
                Assert.Null(device.CachedDeviceInfo);
                Assert.Null(device.Name);
            }

            Assert.False(held.Disposed.Task.IsCompleted);
            Assert.Throws<UnrecoveredConnectionException>(() => DeviceConnectionRegistry.TryAcquireDiscovery(interfaceId));
            var recovery = DeviceConnectionRegistry.WaitForRecoveryForTest(interfaceId);
            Assert.False(recovery.IsCompleted);
            Assert.Equal(new byte[] { 0, 1 }, held.RequestedPages);
            held.CompleteLaterPage.TrySetResult(new byte[] { 0, 0x90, 0x00 });
            await held.Disposed.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            await recovery.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
            using (var retry = DeviceConnectionRegistry.TryAcquireDiscovery(interfaceId))
                Assert.NotNull(retry);

            // The abandoned operation eventually completed fully, but must not publish or seed a cache.
            factory.ConnectionFactory = null;
            factory.PageReads(path, serial: 222, failFinalPage: false);
            var recovered = Assert.Single(await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken));
            Assert.Equal(222, recovered.SerialNumber);
            Assert.Equal("Paged Key", recovered.CachedDeviceInfo?.Name);
            Assert.Equal(2, factory.ConnectCalls(path));
        }
        finally
        {
            held.CompleteLaterPage.TrySetResult(new byte[] { 0, 0x90, 0x00 });
            // Drain the detached fake connection even after runner cancellation; never release its lease early.
            _ = await Record.ExceptionAsync(() => scan.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None));
            await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Monitor_FailedOrphanStaysSeparateUntilItsOwnSerialMatches()
    {
        var (find, factory, _, _) = CreateTwoDualKeyRig();
        factory.FailReads(OtpB);
        var feed = new DeviceChangeFeed();
        var first = await AcceptedAsync(find, feed);
        Assert.Equal(3, first.Count);
        Assert.Contains(first, d => d.SerialNumber == 111 && d.AvailableConnections == Dual);
        Assert.Contains(first, d => d.SerialNumber == 222 && d.AvailableConnections == ConnectionType.SmartCard);
        Assert.Contains(first, d => d.SerialNumber is null && d.AvailableConnections == ConnectionType.HidOtp);
        factory.SucceedReads(OtpB, 222);
        var next = await AcceptedAsync(find, feed);
        Assert.Equal(2, next.Count);
        Assert.All(next, d => Assert.Equal(Dual, d.AvailableConnections));
        Assert.Equal(2, factory.ConnectCalls(OtpB));
        Assert.Equal(1, factory.ConnectCalls(OtpA));
        feed.Complete();
    }

    private static async Task<IReadOnlyList<IYubiKey>> AcceptedAsync(FindYubiKeys finder, DeviceChangeFeed feed)
    {
        var token = TestContext.Current.CancellationToken;
        var (generation, scan) = feed.BeginScan();
        var rows = await finder.ScanAsync(scan, token);
        Assert.True(feed.TryPublish(generation, scan, rows, token));
        return rows;
    }

    [Fact]
    public async Task Monitor_InterfaceDisappearance_DiscardsPreviousAnswers()
    {
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        var (find, factory, pcsc, hid) = CreateTwoDualKeyRig();

        var feed = new DeviceChangeFeed();
        var scan1 = await AcceptedAsync(find, feed);
        Assert.Equal(2, scan1.Count);

        pcsc.Devices = [new FakePcscDevice(ReaderA)];
        hid.Devices = [new FakeHidInterface(0x0405, HidInterfaceType.Otp, OtpA)];

        var scan2 = await AcceptedAsync(find, feed);
        var lonely = Assert.Single(scan2);
        Assert.Equal(Dual, lonely.AvailableConnections);

        pcsc.Devices = [new FakePcscDevice(ReaderA), new FakePcscDevice(ReaderB)];
        hid.Devices =
        [
            new FakeHidInterface(0x0405, HidInterfaceType.Otp, OtpA),
            new FakeHidInterface(0x0405, HidInterfaceType.Otp, OtpB)
        ];
        factory.FailReads(ReaderB);
        factory.FailReads(OtpB);
        var readerBConnectsBeforeScan3 = factory.ConnectCalls(ReaderB);

        var scan3 = await AcceptedAsync(find, feed);

        Assert.Equal(3, scan3.Count);
        var keyA = Assert.Single(scan3, d => Assert.IsType<YubiKeyDevice>(d).InterfaceIds.Count > 1);
        Assert.Equal("ykphysical:111", keyA.DeviceId);
        Assert.Equal(Dual, keyA.AvailableConnections);
        Assert.DoesNotContain(scan3, d => d.DeviceId == "ykphysical:222");
        Assert.True(
            factory.ConnectCalls(ReaderB) > readerBConnectsBeforeScan3,
            "Key B's identity must be re-read after replug: its cache entries were evicted while absent.");
        feed.Complete();
    }

    [Fact]
    public async Task Monitor_RenamedReader_RejoinsBySerial()
    {
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        var (find, factory, pcsc, _) = CreateTwoDualKeyRig();

        var feed = new DeviceChangeFeed();
        var scan1 = await AcceptedAsync(find, feed);
        Assert.Equal(2, scan1.Count);

        pcsc.Devices = [new FakePcscDevice(ReaderARenamed), new FakePcscDevice(ReaderB)];
        factory.SucceedReads(ReaderARenamed, serial: 111);

        var scan2 = await AcceptedAsync(find, feed);

        Assert.Equal(2, scan2.Count);
        Assert.All(scan2, d => Assert.Equal(Dual, d.AvailableConnections));
        Assert.Contains(scan2, d => d.DeviceId == "ykphysical:111");
        Assert.Contains(scan2, d => d.DeviceId == "ykphysical:222");
        Assert.Equal(1, factory.ConnectCalls(ReaderARenamed));
        feed.Complete();
    }

    [Fact]
    public async Task Monitor_RenamedUnreadableReader_CannotInheritMissingSlot()
    {
        var (find, factory, pcsc, _) = CreateTwoDualKeyRig();
        var feed = new DeviceChangeFeed();
        Assert.Equal(2, (await AcceptedAsync(find, feed)).Count);
        pcsc.Devices = [new FakePcscDevice(ReaderARenamed), new FakePcscDevice(ReaderB)];
        factory.FailReads(ReaderARenamed);
        var rows = await AcceptedAsync(find, feed);
        Assert.Equal(3, rows.Count);
        Assert.Contains(rows, row => row.SerialNumber == 111 && row.AvailableConnections == ConnectionType.HidOtp);
        Assert.Contains(rows, row => row.SerialNumber is null && row.AvailableConnections == ConnectionType.SmartCard);
        Assert.Equal(1, factory.ConnectCalls(ReaderARenamed));
        feed.Complete();
    }

    [Fact]
    public async Task FindAllAsync_SameSlotSwapWithTransportActivity_RereadsInsteadOfServingTheOldKeysSerial()
    {
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        var (find, factory, _, _) = CreateTwoDualKeyRig();

        var feed = new DeviceChangeFeed();
        var scan1 = await AcceptedAsync(find, feed);
        Assert.Equal(2, scan1.Count);
        Assert.Contains(scan1, d => d.DeviceId == "ykphysical:222");

        factory.SucceedReads(ReaderB, serial: 333);
        factory.SucceedReads(OtpB, serial: 333);
        var readerBConnectsBeforeScan2 = factory.ConnectCalls(ReaderB);

        feed.Invalidate();

        var scan2 = await AcceptedAsync(find, feed);

        Assert.Contains(scan2, d => d.DeviceId == "ykphysical:333");
        Assert.DoesNotContain(scan2, d => d.DeviceId == "ykphysical:222");
        Assert.True(
            factory.ConnectCalls(ReaderB) > readerBConnectsBeforeScan2,
            "Transport activity must invalidate cached identity: serving the old key's serial for the " +
            "swapped-in key is key substitution, not a stale cache entry.");
        feed.Complete();
    }

    [Fact]
    public async Task Monitor_PersistentFailure_RetriesOnlyFailedPathOncePerScan()
    {
        var (find, factory, _, _) = CreateTwoDualKeyRig();
        factory.FailReads(OtpB);
        var feed = new DeviceChangeFeed();
        for (int scan = 1; scan <= 4; scan++)
        {
            _ = await AcceptedAsync(find, feed);
            Assert.Equal(scan, factory.ConnectCalls(OtpB));
            Assert.Equal(1, factory.ConnectCalls(OtpA));
        }
        feed.Complete();
    }

    [Fact]
    public async Task FindAllAsync_SameSlotSwapWithTransportActivity_DoesNotServeStaleMetadata()
    {
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        const string fidoPath = "swap-slot-fido";
        var factory = new ScriptedIdentityFactory();
        factory.SucceedReads(fidoPath, serial: 333);
        var find = new FindYubiKeys(
            new MutableFindPcscDevices(),
            new MutableFindHidInterfaces
            {
                Devices = [new FakeHidInterface(0x0120, HidInterfaceType.Fido, fidoPath)]
            },
            factory.Create);

        var feed = new DeviceChangeFeed();
        var scan1 = await AcceptedAsync(find, feed);
        Assert.Equal(333, Assert.IsType<YubiKeyDevice>(Assert.Single(scan1)).DeviceInfo?.SerialNumber);
        var connectsAfterScan1 = factory.ConnectCalls(fidoPath);

        factory.SucceedReads(fidoPath, serial: 999);
        feed.Invalidate();

        var scan2 = await AcceptedAsync(find, feed);

        Assert.Equal(999, Assert.IsType<YubiKeyDevice>(Assert.Single(scan2)).DeviceInfo?.SerialNumber);
        Assert.True(
            factory.ConnectCalls(fidoPath) > connectsAfterScan1,
            "Transport activity must invalidate cached metadata: serving the old key's DeviceInfo for the " +
            "swapped-in key is key substitution, not a stale cache entry.");
        feed.Complete();
    }

    [Fact]
    public async Task Monitor_Hint_EvictsBothHidAndPcscEvidence()
    {
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        var (find, factory, _, _) = CreateTwoDualKeyRig();

        var feed = new DeviceChangeFeed();
        var scan1 = await AcceptedAsync(find, feed);
        Assert.Equal(2, scan1.Count);
        var readerAConnectsAfterScan1 = factory.ConnectCalls(ReaderA);
        var readerBConnectsAfterScan1 = factory.ConnectCalls(ReaderB);
        var otpAConnectsAfterScan1 = factory.ConnectCalls(OtpA);

        feed.Invalidate();

        var scan2 = await AcceptedAsync(find, feed);

        Assert.Equal(2, scan2.Count);
        Assert.True(
            factory.ConnectCalls(OtpA) > otpAConnectsAfterScan1,
            "HID activity must invalidate HID-read identity entries.");
        Assert.True(
            factory.ConnectCalls(ReaderA) > readerAConnectsAfterScan1,
            "HID activity must also invalidate PC/SC identity entries: a composite swap's events can " +
            "arrive on one transport first, and retained sibling evidence would mix two keys.");
        Assert.True(
            factory.ConnectCalls(ReaderB) > readerBConnectsAfterScan1,
            "HID activity must also invalidate PC/SC identity entries: a composite swap's events can " +
            "arrive on one transport first, and retained sibling evidence would mix two keys.");
        feed.Complete();
    }

    [Fact]
    public async Task Monitor_HintDuringReaderRead_DiscardsCandidateAndSkipsSiblings()
    {
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        var (find, factory, _, _) = CreateTwoDualKeyRig();
        factory.GateReads(ReaderA, serial: 111);
        factory.GateReads(OtpA, serial: 111);
        factory.GateReads(ReaderB, serial: 222);
        factory.GateReads(OtpB, serial: 222);
        var feed = new DeviceChangeFeed();
        var (generation, scan) = feed.BeginScan();

        try
        {
            var scanTask = find.ScanAsync(scan, TestContext.Current.CancellationToken);
            Assert.True(
                await AsyncWait.TryWaitUntilAsync(() => factory.TotalConnectCalls >= 1),
                "The identity read never reached a connect; cannot stage the in-flight interleaving.");

            // Hotplug lands while a native identity read is in flight and its siblings await admission.
            feed.Invalidate();
            factory.ReleaseAllGatedReads();

            Assert.False(feed.TryPublish(generation, scan, await scanTask, TestContext.Current.CancellationToken));
        }
        finally
        {
            factory.ReleaseAllGatedReads();
            await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        }

        // The admitted read can complete, but siblings cannot open against old evidence.
        Assert.Equal(1, factory.TotalConnectCalls);
        var readerConnectsAfterScan1 = factory.ConnectCalls(ReaderA);
        foreach (var name in new[] { ReaderA, OtpA, ReaderB, OtpB })
            factory.SucceedReads(name, serial: name is ReaderA or OtpA ? 111 : 222);

        var scan2 = await AcceptedAsync(find, feed);
        feed.Complete();

        Assert.Equal(2, scan2.Count);
        Assert.True(
            factory.ConnectCalls(ReaderA) > readerConnectsAfterScan1,
            "Identity reads completing after transport activity must not repopulate the cache: scan 2 " +
            "served the departed hardware's cached identity instead of re-reading.");
    }

    [Fact]
    public async Task Monitor_HintDuringHidRead_DiscardsStaleSerial()
    {
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        const string fidoPath = "race-slot-fido";
        var factory = new ScriptedIdentityFactory();
        factory.GateReads(fidoPath, serial: 333);
        var find = new FindYubiKeys(
            new MutableFindPcscDevices(),
            new MutableFindHidInterfaces
            {
                Devices = [new FakeHidInterface(0x0120, HidInterfaceType.Fido, fidoPath)]
            },
            factory.Create);

        var feed = new DeviceChangeFeed();
        var (generation, scan) = feed.BeginScan();
        try
        {
            var scanTask = find.ScanAsync(scan, TestContext.Current.CancellationToken);
            Assert.True(
                await AsyncWait.TryWaitUntilAsync(() => factory.TotalConnectCalls >= 1),
                "The metadata read never reached a connect; cannot stage the in-flight interleaving.");

            feed.Invalidate();
            factory.ReleaseAllGatedReads();

            Assert.False(feed.TryPublish(generation, scan, await scanTask, TestContext.Current.CancellationToken));
        }
        finally
        {
            factory.ReleaseAllGatedReads();
            await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        }

        // The swapped-in hardware answers with a different serial; a retained stale cache entry would
        // publish 333 without re-reading.
        factory.SucceedReads(fidoPath, serial: 999);

        var scan2 = await AcceptedAsync(find, feed);
        feed.Complete();

        Assert.Equal(
            999,
            Assert.IsType<YubiKeyDevice>(Assert.Single(scan2)).DeviceInfo?.SerialNumber);
    }

    [Fact]
    public async Task FindAllAsync_PidChangeOnSameInterfaceId_IsACacheMissNotAHit()
    {
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        var (find, factory, _, hid) = CreateTwoDualKeyRig();

        var feed = new DeviceChangeFeed();
        var scan1 = await AcceptedAsync(find, feed);
        Assert.Equal(2, scan1.Count);
        var otpAConnectsAfterScan1 = factory.ConnectCalls(OtpA);
        var otpBConnectsAfterScan1 = factory.ConnectCalls(OtpB);

        hid.Devices =
        [
            new FakeHidInterface(0x0407, HidInterfaceType.Otp, OtpA),
            new FakeHidInterface(0x0407, HidInterfaceType.Otp, OtpB)
        ];

        _ = await AcceptedAsync(find, feed);

        Assert.True(
            factory.ConnectCalls(OtpA) > otpAConnectsAfterScan1,
            "An identity cached under PID 0x0405 must not be served for the same interface under 0x0407.");
        Assert.True(
            factory.ConnectCalls(OtpB) > otpBConnectsAfterScan1,
            "An identity cached under PID 0x0405 must not be served for the same interface under 0x0407.");
        feed.Complete();
    }

    [Fact]
    public async Task FindAllAsync_OneSlotUsbDevice_PopulatesBestEffortMetadata()
    {
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        const string fidoPath = "single-slot-fido";
        var factory = new ScriptedIdentityFactory();
        factory.SucceedReads(fidoPath, serial: 333);
        var find = new FindYubiKeys(
            new MutableFindPcscDevices(),
            new MutableFindHidInterfaces
            {
                Devices = [new FakeHidInterface(0x0120, HidInterfaceType.Fido, fidoPath)]
            },
            factory.Create);

        var result = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);

        var published = Assert.Single(result);
        Assert.Equal(ConnectionType.HidFido, published.AvailableConnections);
        Assert.Equal(333, Assert.IsType<YubiKeyDevice>(published).DeviceInfo?.SerialNumber);
        Assert.Equal(1, factory.ConnectCalls(fidoPath));
    }

    [Fact]
    public async Task NfcOpen_CardChangedWhileWaiting_RejectsHandoffAndAllowsFreshSelection()
    {
        const string reader = "external-reader";
        var token = TestContext.Current.CancellationToken;
        var factory = new ScriptedIdentityFactory();
        factory.SucceedReads(reader, 111);
        var pcsc = new MutableFindPcscDevices { Devices = [new FakePcscDevice(reader, PscsConnectionKind.Nfc)] };
        var finder = new FindYubiKeys(pcsc, null, factory.Create, ConnectionType.SmartCard);
        var selected = Assert.IsType<YubiKeyDevice>(Assert.Single(await finder.FindAllAsync(ConnectionType.All, token)));
        Assert.Equal(111, selected.SerialNumber);
        Task<ISmartCardConnection> pending;
        using (var held = DeviceConnectionRegistry.TryAcquireDiscovery(Assert.Single(selected.InterfaceIds)))
        {
            Assert.NotNull(held);
            pending = selected.ConnectAsync<ISmartCardConnection>(token);
            Assert.False(pending.IsCompleted);
            factory.SucceedReads(reader, 222);
        }
        await Assert.ThrowsAsync<IOException>(() => pending);
        Assert.Equal(111, selected.SerialNumber);
        factory.ConnectionFactory = _ => CreateFirmwareOnlyConnection();
        await Assert.ThrowsAsync<IOException>(() => selected.ConnectAsync<ISmartCardConnection>(token));
        factory.ConnectionFactory = null;
        var replacement = Assert.Single(await finder.FindAllAsync(ConnectionType.All, token));
        Assert.Equal(222, replacement.SerialNumber);
        await using var connection = await replacement.ConnectAsync<ISmartCardConnection>(token);
        Assert.Equal(5, factory.TotalConnectCalls);
    }

    [Fact]
    public async Task NfcOpen_SeriallessCardRemovedWhileWaiting_DoesNotOpenReplacement()
    {
        var token = TestContext.Current.CancellationToken;
        var factory = new ScriptedIdentityFactory { ConnectionFactory = _ => CreateFirmwareOnlyConnection() };
        var pcsc = new MutableFindPcscDevices { Devices = [new FakePcscDevice("reader", PscsConnectionKind.Nfc)] };
        var finder = new FindYubiKeys(pcsc, null, factory.Create, ConnectionType.SmartCard);
        var feed = new DeviceChangeFeed();
        var selected = Assert.IsType<YubiKeyDevice>(Assert.Single(await AcceptedAsync(finder, feed)));
        Assert.Null(selected.SerialNumber);
        await using (var connection = await selected.ConnectAsync<ISmartCardConnection>(token)) { }
        Task<ISmartCardConnection> pending;
        using (var held = DeviceConnectionRegistry.TryAcquireDiscovery(Assert.Single(selected.InterfaceIds)))
        {
            Assert.NotNull(held);
            pending = selected.ConnectAsync<ISmartCardConnection>(token);
            Assert.False(pending.IsCompleted);
            pcsc.Devices = [];
            Assert.Empty(await AcceptedAsync(finder, feed));
        }
        await Assert.ThrowsAsync<IOException>(() => pending);
        Assert.Equal(2, factory.TotalConnectCalls);
        feed.Complete();
    }

    [Fact]
    public async Task FindAllAsync_NfcDevice_PopulatesBestEffortMetadata()
    {
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        const string readerName = "single-slot-nfc";
        var factory = new ScriptedIdentityFactory();
        factory.SucceedReads(readerName, serial: 444);
        var find = new FindYubiKeys(
            new MutableFindPcscDevices
            {
                Devices = [new FakePcscDevice(readerName, PscsConnectionKind.Nfc)]
            },
            new MutableFindHidInterfaces(),
            factory.Create);

        var result = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);

        var published = Assert.Single(result);
        Assert.Equal(ConnectionType.SmartCard, published.AvailableConnections);
        Assert.Equal(444, Assert.IsType<YubiKeyDevice>(published).DeviceInfo?.SerialNumber);
        Assert.Equal(1, factory.ConnectCalls(readerName));
    }

    [Fact]
    public async Task FindAllAsync_FailedReads_OneAttemptPerPathOnEachScan()
    {
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        var (find, factory, _, _) = CreateTwoDualKeyRig();
        foreach (var name in new[] { ReaderA, ReaderB, OtpA, OtpB })
            factory.FailReads(name);

        var scan1 = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);

        Assert.Equal(4, scan1.Count);
        Assert.Equal(4, factory.TotalConnectCalls);

        var scan2 = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);

        Assert.Equal(4, scan2.Count);
        Assert.Equal(8, factory.TotalConnectCalls);
    }

    [Fact]
    [Trait("Category", "RuntimeResilience")]
    public async Task FindAllAsync_SaturatedWorkers_NextScanCanReadAllSixPaths()
    {
        var token = TestContext.Current.CancellationToken;
        var (find, factory) = CreateTwoTripleKeyRig();
        foreach (var name in new[] { TripleReaderA, TripleReaderB, TripleFidoA, TripleOtpA, TripleFidoB, TripleOtpB })
            factory.SucceedReads(name, name is TripleReaderA or TripleFidoA or TripleOtpA ? 111 : 222);
        using (await DiscoveryWorkerAdmissionCollection.SaturateAsync(token))
        {
            var skipped = await find.FindAllAsync(ConnectionType.All, token);
            Assert.Equal(6, skipped.Count);
            Assert.All(skipped, row => Assert.Null(row.CachedDeviceInfo));
            Assert.Equal(0, factory.TotalConnectCalls);
        }
        var recovered = await find.FindAllAsync(ConnectionType.All, token);
        Assert.Equal(6, factory.TotalConnectCalls);
        Assert.Equal(2, recovered.Count);
        Assert.All(recovered, row => Assert.Equal(Triple, row.AvailableConnections));
    }

    // Rig construction
    // ---------------------------------------------------------------------------------------------

    private static (FindYubiKeys Find, ScriptedIdentityFactory Factory, MutableFindPcscDevices Pcsc, MutableFindHidInterfaces Hid)
        CreateTwoDualKeyRig()
    {
        var factory = new ScriptedIdentityFactory();
        factory.SucceedReads(ReaderA, serial: 111);
        factory.SucceedReads(OtpA, serial: 111);
        factory.SucceedReads(ReaderB, serial: 222);
        factory.SucceedReads(OtpB, serial: 222);

        var pcsc = new MutableFindPcscDevices
        {
            Devices = [new FakePcscDevice(ReaderA), new FakePcscDevice(ReaderB)]
        };
        var hid = new MutableFindHidInterfaces
        {
            Devices =
            [
                new FakeHidInterface(0x0405, HidInterfaceType.Otp, OtpA),
                new FakeHidInterface(0x0405, HidInterfaceType.Otp, OtpB)
            ]
        };

        return (new FindYubiKeys(pcsc, hid, factory.Create, topologyResolver: factory), factory, pcsc, hid);
    }

    private static (FindYubiKeys Find, ScriptedIdentityFactory Factory) CreateTwoTripleKeyRig()
    {
        var factory = new ScriptedIdentityFactory();
        var pcsc = new MutableFindPcscDevices
        {
            Devices = [new FakePcscDevice(TripleReaderA), new FakePcscDevice(TripleReaderB)]
        };
        var hid = new MutableFindHidInterfaces
        {
            Devices =
            [
                new FakeHidInterface(0x0407, HidInterfaceType.Fido, TripleFidoA),
                new FakeHidInterface(0x0407, HidInterfaceType.Otp, TripleOtpA),
                new FakeHidInterface(0x0407, HidInterfaceType.Fido, TripleFidoB),
                new FakeHidInterface(0x0407, HidInterfaceType.Otp, TripleOtpB)
            ]
        };

        return (new FindYubiKeys(pcsc, hid, factory.Create, topologyResolver: factory), factory);
    }

    // ---------------------------------------------------------------------------------------------
    // Fakes
    // ---------------------------------------------------------------------------------------------

    private sealed class MutableFindPcscDevices : IFindPcscDevices
    {
        public IReadOnlyList<IPcscDevice> Devices { get; set; } = [];

        public Task<IReadOnlyList<IPcscDevice>> FindAllAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Devices);
    }

    private sealed class MutableFindHidInterfaces : IFindHidInterfaces
    {
        public IReadOnlyList<IHidInterface> Devices { get; set; } = [];

        public Task<IReadOnlyList<IHidInterface>> FindAllAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Devices);
    }

    private sealed class FakePcscDevice(
        string readerName,
        PscsConnectionKind kind = PscsConnectionKind.Usb) : IPcscDevice
    {
        public string ReaderName { get; } = readerName;
        public AnswerToReset? Atr => null;
        public PscsConnectionKind Kind => kind;
    }

    private sealed class FakeHidInterface(short productId, HidInterfaceType interfaceType, string name) : IHidInterface
    {
        public string ReaderName { get; } = name;
        public HidDescriptorInfo DescriptorInfo { get; } = new() { VendorId = 0x1050, ProductId = productId };
        public HidInterfaceType InterfaceType { get; } = interfaceType;
        public IHidConnection ConnectToFeatureReports() => throw new NotSupportedException();
        public IHidConnection ConnectToIOReports() => throw new NotSupportedException();
    }

    private enum ReadOutcome
    {
        Succeed,
        Fail,
        Block,
        Gated
    }

    private sealed class HeldLaterPageConnection : ISmartCardConnection
    {
        public ConnectionType Type => ConnectionType.SmartCard;
        public Transport Transport => Transport.Usb;
        public List<byte> RequestedPages { get; } = [];
        public TaskCompletionSource LaterPageEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<ReadOnlyMemory<byte>> CompleteLaterPage { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Disposed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool SupportsExtendedApdu() => true;
        public IDisposable BeginTransaction(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ReadOnlyMemory<byte>> TransmitAndReceiveAsync(ReadOnlyMemory<byte> command, CancellationToken cancellationToken = default)
        {
            if (command.Span[1] == 0xA4)
                return Task.FromResult<ReadOnlyMemory<byte>>(new byte[] { 0x90, 0x00 });
            RequestedPages.Add(command.Span[2]);
            if (command.Span[2] == 0)
            {
                var fields = DeviceInfoFixtures.Encode((0x05, [5, 7, 0]),
                    (0x02, [0, 0, 0, 111]), (0x1B, "Prefix"u8.ToArray()), (0x10, [1]));
                byte[] response = [(byte)fields.Length, .. fields, 0x90, 0x00];
                return Task.FromResult<ReadOnlyMemory<byte>>(response);
            }
            LaterPageEntered.TrySetResult();
            // Model a dispatched native transmit: caller wait cancellation cannot finish or dispose it.
            return CompleteLaterPage.Task;
        }

        public void Dispose() => Disposed.TrySetResult();
        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    ///     Creates scripted per-interface slots whose discovery connects follow a
    ///     per-interface script keyed by the underlying device name. DeviceIds carry a per-factory prefix so
    ///     the process-wide connection registry never collides across tests, while staying stable across
    ///     scans of the same fixture.
    /// </summary>
    private sealed class ScriptedIdentityFactory : IDeviceTopologyResolver
    {
        internal Dictionary<string, ushort> Locations { get; } = [];
        public bool TryGetTopologyKey(IDevice device, ConnectionType connection, out string? topologyKey)
        {
            topologyKey = Locations.TryGetValue(device.ReaderName, out var location) ? $"usb-{location}" : null;
            return topologyKey is not null;
        }
        private readonly string _prefix = $"test-fi:{Guid.NewGuid():N}";
        private readonly ConcurrentDictionary<string, (ReadOutcome Outcome, int Serial)> _scripts = new();
        private readonly ConcurrentDictionary<string, int> _connectCalls = new();
        private readonly ConcurrentDictionary<string, (int Serial, bool FailFinalPage)> _pagedReads = new();
        public ConcurrentBag<FakeSmartCardConnection> PagedConnections { get; } = [];
        public Func<string, IConnection>? ConnectionFactory { get; set; }
        private readonly ConcurrentBag<TaskCompletionSource<IConnection>> _blocked = [];
        private readonly ConcurrentQueue<(int Serial, TaskCompletionSource<IConnection> Pending)> _gated = new();
        private volatile bool _failAllBlocked;
        private volatile bool _releaseAllGated;

        public int TotalConnectCalls => _connectCalls.Values.Sum();

        public int ConnectCalls(string name) => _connectCalls.GetValueOrDefault(name);

        public void PageReads(string name, int serial, bool failFinalPage) =>
            _pagedReads[name] = (serial, failFinalPage);

        public void SucceedReads(string name, int serial) => _scripts[name] = (ReadOutcome.Succeed, serial);

        public void FailReads(string name) => _scripts[name] = (ReadOutcome.Fail, 0);

        public void BlockReads(string name) => _scripts[name] = (ReadOutcome.Block, 0);

        public void GateReads(string name, int serial) => _scripts[name] = (ReadOutcome.Gated, serial);

        /// <summary>Releases current and later gated connects with their scripted identity connections.</summary>
        public void ReleaseAllGatedReads()
        {
            _releaseAllGated = true;
            while (_gated.TryDequeue(out var gated))
                gated.Pending.TrySetResult(CreateIdentityConnection(gated.Serial));
        }

        /// <summary>Fails all pending blocked connects; later blocked connects fail immediately (sticky).</summary>
        public void FailAllBlockedReads()
        {
            _failAllBlocked = true;
            foreach (var blocked in _blocked)
                blocked.TrySetException(new InvalidOperationException("Expected blocked-read cleanup failure."));
        }

        public IYubiKeyConnectionSlot Create(IDevice device) => device switch
        {
            IPcscDevice p => new ScriptedYubiKey($"{_prefix}:pcsc:{p.ReaderName}", p.ReaderName, ConnectionType.SmartCard, this),
            IHidInterface h => new ScriptedYubiKey(
                $"{_prefix}:hid:{h.ReaderName}",
                h.ReaderName,
                ConnectionTypeMapper.ToConnectionType(h.InterfaceType),
                this),
            _ => throw new NotSupportedException()
        };

        public Task<IConnection> ConnectFor(string name)
        {
            _ = _connectCalls.AddOrUpdate(name, 1, static (_, count) => count + 1);

            if (ConnectionFactory is { } create)
                return Task.FromResult(create(name));

            if (_pagedReads.TryGetValue(name, out var paged))
            {
                var connection = new FakeSmartCardConnection();
                connection.EnqueueResponse(new byte[] { 0x90, 0x00 });
                // Only firmware 6 and later reports a name.
                var response = BuildDeviceInfoResponse(paged.Serial, firmware: [6, 0, 0]);
                var extra = DeviceInfoFixtures.Encode((0x1B, "Paged Key"u8.ToArray()), (0x10, [3]));
                byte[] firstPage = [(byte)(response[0] + extra.Length), .. response[1..^2], .. extra, 0x90, 0x00];
                connection.EnqueueResponse(firstPage);
                connection.EnqueueResponse(new byte[] { 3, 0x70, 1, 0x01, 0x90, 0x00 });
                connection.EnqueueResponse(new byte[] { 3, 0x71, 1, 0x02, 0x90, 0x00 });
                connection.EnqueueResponse(paged.FailFinalPage
                    ? new byte[] { 2, 0x01, 0x90, 0x00 }
                    : new byte[] { 0, 0x90, 0x00 });
                PagedConnections.Add(connection);
                return Task.FromResult<IConnection>(connection);
            }

            if (!_scripts.TryGetValue(name, out var script))
                throw new InvalidOperationException($"No scripted identity-read outcome for '{name}'.");

            switch (script.Outcome)
            {
                case ReadOutcome.Succeed:
                    return Task.FromResult<IConnection>(CreateIdentityConnection(script.Serial));
                case ReadOutcome.Fail:
                    return Task.FromException<IConnection>(
                        new InvalidOperationException($"Scripted identity-read failure for '{name}'."));
                case ReadOutcome.Gated:
                    return CreateGatedConnection(script.Serial);
                default:
                    if (_failAllBlocked)
                    {
                        return Task.FromException<IConnection>(
                            new InvalidOperationException("Expected blocked-read cleanup failure."));
                    }

                    var blocked = new TaskCompletionSource<IConnection>(TaskCreationOptions.RunContinuationsAsynchronously);
                    _blocked.Add(blocked);
                    return blocked.Task;
            }
        }

        private Task<IConnection> CreateGatedConnection(int serial)
        {
            if (_releaseAllGated)
                return Task.FromResult<IConnection>(CreateIdentityConnection(serial));
            var pending = new TaskCompletionSource<IConnection>(TaskCreationOptions.RunContinuationsAsynchronously);
            _gated.Enqueue((serial, pending));
            if (_releaseAllGated)
                ReleaseAllGatedReads();
            return pending.Task;
        }

        // ProtocolDeviceInfo.ReadAsync dispatches on the connection object type, so the smart-card fake
        // scripts a successful device-info read for HID interfaces too: SELECT Management → 0x9000, then
        // one device-info page ([length][TLVs]) carrying the scripted serial → 0x9000.
        private static FakeSmartCardConnection CreateIdentityConnection(int serial)
        {
            var connection = new FakeSmartCardConnection();
            connection.EnqueueResponse(new byte[] { 0x90, 0x00 });
            connection.EnqueueResponse(BuildDeviceInfoResponse(serial));
            return connection;
        }

        private static byte[] BuildDeviceInfoResponse(int serial, byte[]? firmware = null)
        {
            var serialBytes = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(serialBytes, serial);

            // Required device-info TLV set (mirrors DeviceInfoReaderTests) with a parametrized serial (0x02).
            var encoded = DeviceInfoFixtures.Encode(
            [
                (0x0A, [0x00]),
                (0x04, [(byte)FormFactor.UsbAKeychain]),
                (0x18, [0x00]),
                (0x03, [0x00, 0x01]),
                (0x01, [0x00, 0x01]),
                (0x0E, [0x00]),
                (0x0D, [0x00]),
                (0x14, [0x00]),
                (0x15, [0x00]),
                (0x06, [0x00, 0x00]),
                (0x07, [0x2A]),
                (0x08, [0x00]),
                (0x05, firmware ?? [0x05, 0x07, 0x02]),
                (0x02, serialBytes)
            ]);

            var response = new byte[encoded.Length + 3];
            response[0] = (byte)encoded.Length;
            encoded.CopyTo(response.AsSpan(1));
            response[^2] = 0x90;
            response[^1] = 0x00;
            return response;
        }
    }

    private sealed class ScriptedYubiKey(
        string deviceId,
        string name,
        ConnectionType connection,
        ScriptedIdentityFactory owner) : IYubiKeyConnectionSlot, IUsbAttachment
    {
        public bool CanValidateParent => UsbParent is not null;
        public string? UsbParent => ConnectionType != ConnectionType.SmartCard && UsbLocation is { } location
            ? $"usb-{location}" : null;
        public ushort? UsbLocation { get; } = connection != ConnectionType.SmartCard && owner.Locations.TryGetValue(name, out var value)
            ? value : null;
        public string InterfaceId { get; } = deviceId;

        public ConnectionType ConnectionType { get; } = connection;

        public Task<IConnection> OpenRawConnectionAsync(
            ConnectionType connectionType,
            CancellationToken cancellationToken) =>
            owner.ConnectFor(name);

    }
}