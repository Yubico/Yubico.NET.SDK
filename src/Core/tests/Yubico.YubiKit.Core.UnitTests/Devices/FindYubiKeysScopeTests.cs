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

using System.Buffers.Binary;
using System.Collections.Concurrent;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Protocols.Fido.Hid;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Transports.Hid;
using Yubico.YubiKit.Core.Transports.Hid.MacOS;
using Yubico.YubiKit.Core.Transports.SmartCard;
using Yubico.YubiKit.Core.UnitTests.Protocols.SmartCard.Apdu.Fakes;

namespace Yubico.YubiKit.Core.UnitTests.Devices;

[Collection(DiscoveryWorkerAdmissionCollection.Name)]
public class FindYubiKeysScopeTests
{
    [Theory]
    [InlineData(ConnectionType.Unknown, ConnectionType.Unknown, 0, 0)]
    [InlineData(ConnectionType.SmartCard, ConnectionType.SmartCard, 1, 0)]
    [InlineData(ConnectionType.HidFido, ConnectionType.HidFido, 0, 1)]
    [InlineData(ConnectionType.HidOtp, ConnectionType.HidOtp, 0, 1)]
    [InlineData(ConnectionType.Hid, ConnectionType.HidFido | ConnectionType.HidOtp, 0, 1)]
    [InlineData(ConnectionType.SmartCard | ConnectionType.HidOtp, ConnectionType.SmartCard | ConnectionType.HidOtp, 1, 1)]
    [InlineData(ConnectionType.All, ConnectionType.HidFido | ConnectionType.HidOtp | ConnectionType.SmartCard, 1, 1)]
    [InlineData((ConnectionType)0x80, ConnectionType.Unknown, 0, 0)]
    [InlineData(ConnectionType.HidOtp | (ConnectionType)0x80, ConnectionType.HidOtp, 0, 1)]
    public async Task ScopedFinder_OnlyEnumeratesRequestedFamiliesAndBuildsRequestedSlots(
        ConnectionType scope, ConnectionType expected, int pcscCalls, int hidCalls)
    {
        var rig = new ScopeRig();
        var finder = rig.CreateFinder(scope);

        var devices = await finder.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);

        Assert.Equal(pcscCalls, rig.Pcsc.Calls);
        Assert.Equal(hidCalls, rig.Hid.Calls);
        Assert.Equal(expected, devices.Aggregate(ConnectionType.Unknown, (all, device) => all | device.AvailableConnections));
        var expectedNames = rig.NamesFor(expected).Order().ToList();
        Assert.Equal(expectedNames, rig.CreatedSlots.Order());
        Assert.Equal(expectedNames, rig.TopologyCalls.Order());
        Assert.All(rig.OpenCalls.Keys, name => Assert.Contains(name, expectedNames));
        Assert.Equal(expectedNames.Count, devices.Sum(device => Assert.IsType<YubiKeyDevice>(device).InterfaceIds.Count));
    }

    [Fact]
    public async Task FindAllAsync_ResultFilterDoesNotNarrowEnumerationOrCompositeSlots()
    {
        var rig = new ScopeRig();
        var finder = rig.CreateFinder(ConnectionType.All);

        var device = Assert.Single(await finder.FindAllAsync(ConnectionType.HidFido, TestContext.Current.CancellationToken));

        Assert.Equal(ConnectionTypeExtensions.ConcreteConnections, device.AvailableConnections);
        Assert.Equal(1, rig.Pcsc.Calls);
        Assert.Equal(1, rig.Hid.Calls);
        Assert.Equal(3, Assert.IsType<YubiKeyDevice>(device).InterfaceIds.Count);

        var again = Assert.Single(await finder.FindAllAsync(ConnectionType.SmartCard, TestContext.Current.CancellationToken));
        Assert.Equal(ConnectionTypeExtensions.ConcreteConnections, again.AvailableConnections);
        Assert.Equal(2, rig.Pcsc.Calls);
        Assert.Equal(2, rig.Hid.Calls);
        Assert.All(rig.NamesFor(ConnectionType.All), name => Assert.Equal(2, rig.OpenCalls[name]));
    }

    [Fact]
    public async Task ScopedFinder_PartialTriplePidWithoutIdentity_DoesNotTreatScopeAsPidCompleteness()
    {
        var rig = new ScopeRig { FailReads = true };
        var finder = rig.CreateFinder(ConnectionType.Hid);

        var devices = await finder.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);

        Assert.Equal(2, devices.Count);
        Assert.All(devices, device => Assert.Single(Assert.IsType<YubiKeyDevice>(device).InterfaceIds));
        Assert.DoesNotContain(devices, device => device.DeviceId.StartsWith("ykphysical:pid:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ScopedFinder_TwoSamePidKeysWithPartialObservations_UsesOnlyInScopeSerialEvidence()
    {
        var rig = new ScopeRig { IncludeSecondKey = true };
        var finder = rig.CreateFinder(ConnectionType.Hid);

        var devices = await finder.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);

        Assert.Equal(2, devices.Count);
        Assert.Equal(new int?[] { 111, 222 }, devices.Select(device => device.SerialNumber).Order());
        Assert.All(devices, device => Assert.Equal(ConnectionType.HidFido | ConnectionType.HidOtp, device.AvailableConnections));
        Assert.Equal(0, rig.Pcsc.Calls);
        Assert.Equal(4, rig.OpenCalls.Values.Sum());
        Assert.All(rig.Connections, connection => Assert.Equal(1, connection.DisposeCount));
    }

    [Fact]
    public async Task ScopedFinder_TwoSamePidKeysWithoutIdentity_DoesNotCollapsePartialViews()
    {
        var rig = new ScopeRig { IncludeSecondKey = true, FailReads = true };
        var devices = await rig.CreateFinder(ConnectionType.Hid)
            .FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);

        Assert.Equal(4, devices.Count);
        Assert.All(devices, device => Assert.Single(Assert.IsType<YubiKeyDevice>(device).InterfaceIds));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FindAllAsync_RepeatScansRereadMetadataAndIdentityRatherThanSharingEvidence(bool multipleKeys)
    {
        var rig = new ScopeRig { IncludeSecondKey = multipleKeys };
        var discovery = new YubiKeyDiscovery(rig.CreateFinder);
        var firstScan = await discovery.FindAllAsync(
            ConnectionType.SmartCard, TestContext.Current.CancellationToken);
        var first = Assert.Single(firstScan, key => key.SerialNumber == 111);
        rig.Serial = 333;
        var secondScan = await discovery.FindAllAsync(
            ConnectionType.SmartCard, TestContext.Current.CancellationToken);
        var second = Assert.Single(secondScan, key => key.SerialNumber == 333);

        Assert.NotSame(first, second);
        Assert.Equal(111, first.SerialNumber);
        Assert.Equal(333, second.SerialNumber);
        Assert.Equal(2, rig.Pcsc.Calls);
        Assert.Equal(multipleKeys ? 4 : 2, rig.OpenCalls.Values.Sum());
        Assert.All(rig.Connections, connection => Assert.Equal(1, connection.DisposeCount));
    }

    [Fact]
    public async Task FindAllAsync_ChangingScopeNeverImportsSiblingSlotsFromPriorScan()
    {
        var rig = new ScopeRig();
        var discovery = new YubiKeyDiscovery(rig.CreateFinder);
        var all = await discovery.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);
        var hid = await discovery.FindAllAsync(ConnectionType.Hid, TestContext.Current.CancellationToken);
        var ccid = await discovery.FindAllAsync(ConnectionType.SmartCard, TestContext.Current.CancellationToken);

        Assert.Equal(ConnectionTypeExtensions.ConcreteConnections, Assert.Single(all).AvailableConnections);
        Assert.All(hid, key => Assert.Equal(ConnectionType.Unknown, key.AvailableConnections & ConnectionType.SmartCard));
        Assert.Equal(2, hid.Sum(key => Assert.IsType<YubiKeyDevice>(key).InterfaceIds.Count));
        Assert.Equal(ConnectionType.SmartCard, Assert.Single(ccid).AvailableConnections);
    }

    [Theory]
    [InlineData(ConnectionType.SmartCard)]
    [InlineData(ConnectionType.All)]
    public async Task FindAllAsync_ReturnedViewCanConnectSequentiallyAfterDiscoveryEnds(ConnectionType scope)
    {
        var rig = new ScopeRig();
        var device = Assert.Single(await new YubiKeyDiscovery(rig.CreateFinder).FindAllAsync(scope, TestContext.Current.CancellationToken));
        var snapshot = device.CachedDeviceInfo;
        Assert.NotNull(snapshot);
        var discoveryOpens = rig.OpenCalls.Values.Sum();

        for (var attempt = 0; attempt < 2; attempt++)
        {
            await using var connection = await device.ConnectAsync<ISmartCardConnection>(TestContext.Current.CancellationToken);
            Assert.Equal(ConnectionType.SmartCard, connection.Type);
            Assert.Equal(snapshot, device.CachedDeviceInfo);
            await Assert.ThrowsAsync<ConnectionInUseException>(() => device.ConnectAsync<ISmartCardConnection>(TestContext.Current.CancellationToken));
        }

        Assert.Equal(discoveryOpens + 2, rig.OpenCalls.Values.Sum());
        Assert.All(rig.Connections, connection => Assert.Equal(1, connection.DisposeCount));
        Assert.Equal(snapshot, device.CachedDeviceInfo);
    }

    [Fact]
    public async Task FindAllAsync_ConcurrentCallsHaveIndependentReadScopesButShareInterfaceOwnership()
    {
        var rig = new ScopeRig { PendingOpen = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var discovery = new YubiKeyDiscovery(rig.CreateFinder);
        var first = discovery.FindAllAsync(ConnectionType.SmartCard, TestContext.Current.CancellationToken);
        try
        {
            await rig.OpenEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            // A second fresh finder must skip the leased interface, not join the first finder's blocked read.
            var second = Assert.Single(await discovery.FindAllAsync(
                ConnectionType.SmartCard, TestContext.Current.CancellationToken)
                .WaitAsync(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken));
            Assert.Null(second.CachedDeviceInfo);
            Assert.Equal(1, rig.OpenCalls.Values.Sum());

            rig.PendingOpen.SetResult(rig.CreateIdentityConnection(111));
            Assert.Equal(111, Assert.Single(await first).SerialNumber);
            Assert.Null(second.CachedDeviceInfo);
        }
        finally
        {
            rig.PendingOpen.TrySetException(new InvalidOperationException("Test cleanup"));
            // The read owns these fakes; release/drain it before the test can leave the collection.
            await first.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
        }
    }

    [Fact]
    public async Task ScopedViews_OverlappingAllAndScopedConnectionsExcludeEachOtherInBothDirections()
    {
        var rig = new ScopeRig();
        var all = Assert.Single(await rig.CreateFinder(ConnectionType.All)
            .FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken));
        var scoped = Assert.Single(await rig.CreateFinder(ConnectionType.SmartCard)
            .FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken));
        var repeated = Assert.Single(await rig.CreateFinder(ConnectionType.SmartCard)
            .FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken));

        await using (var held = await all.ConnectAsync<ISmartCardConnection>(TestContext.Current.CancellationToken))
        {
            await Assert.ThrowsAsync<ConnectionInUseException>(() => scoped.ConnectAsync<ISmartCardConnection>(TestContext.Current.CancellationToken));
        }

        await using (var held = await scoped.ConnectAsync<ISmartCardConnection>(TestContext.Current.CancellationToken))
        {
            await Assert.ThrowsAsync<ConnectionInUseException>(() => all.ConnectAsync<IFidoHidConnection>(TestContext.Current.CancellationToken));
            await Assert.ThrowsAsync<ConnectionInUseException>(() => repeated.ConnectAsync<ISmartCardConnection>(TestContext.Current.CancellationToken));
            var before = rig.OpenCalls.Values.Sum();
            var during = Assert.Single(await rig.CreateFinder(ConnectionType.SmartCard)
                .FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken));
            Assert.Null(during.CachedDeviceInfo);
            Assert.Equal(before, rig.OpenCalls.Values.Sum());
        }

        await using var reopened = await repeated.ConnectAsync<ISmartCardConnection>(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task MacHid_BusySamePidKeys_GroupOnlySiblingsWithAKnownUsbParent()
    {
        var token = TestContext.Current.CancellationToken;
        static MacOSHidInterface Interface(long id, ushort page, ushort usage, string? parent) =>
            new(id, new HidDescriptorInfo { VendorId = 0x1050, ProductId = 0x0407, UsagePage = page, Usage = usage })
            { UsbParent = parent };
        var hid = new HidFinder
        {
            Devices = [Interface(11, 1, 6, "usb:1"), Interface(22, 0xf1d0, 1, "usb:2"),
                Interface(12, 0xf1d0, 1, "usb:1"), Interface(21, 1, 6, null)]
        };
        using var held = await DeviceConnectionRegistry.AcquireConnectionAsync(["busy-reader"], token,
            new UsbBinding(null, null, null, null));
        var finder = new FindYubiKeys(null, hid, device => new HidConnectionSlot((IHidInterface)device),
            ConnectionType.Hid, NullDeviceTopologyResolver.Instance);
        var rows = await finder.FindAllAsync(ConnectionType.All, token);
        Assert.Equal(3, rows.Count);
        var paired = Assert.IsType<YubiKeyDevice>(Assert.Single(rows, d => d.AvailableConnections ==
            (ConnectionType.HidFido | ConnectionType.HidOtp)));
        Assert.Equal(["hid:11:0006", "hid:12:0001"], paired.InterfaceIds.Order());
        Assert.All(rows, d => Assert.Null(d.CachedDeviceInfo));
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    public async Task SequentialDiscovery_TwoContainers_OnlyReadsUnresolvedGroups(bool mapReaders, int reads)
    {
        var rig = new ScopeRig
        {
            IncludeSecondKey = true,
            Container = name => name switch
            {
                ScopeRig.Reader or ScopeRig.Reader + " 01" when !mapReaders => null,
                ScopeRig.Reader or "fido" or "otp" => "A",
                _ => "B"
            }
        };
        var finder = rig.CreateFinder(ConnectionType.All);
        var devices = await finder.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);
        Assert.Equal(new int?[] { 111, 222 }, devices.Select(d => d.SerialNumber).Order());
        Assert.All(devices, d => Assert.Equal(ConnectionTypeExtensions.ConcreteConnections, d.AvailableConnections));
        Assert.Equal(reads, rig.OpenCalls.Values.Sum());
        Assert.DoesNotContain(rig.OpenCalls.Keys, name => name.StartsWith("otp", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(0x80100009u)]
    [InlineData(0x80100017u)]
    public async Task SequentialDiscovery_ReaderDisappearsAfterContainerLookup_StillReturnsHealthyHid(uint error)
    {
        var rig = new ScopeRig { Container = _ => "A" };
        rig.OpenConnection = name => name == ScopeRig.Reader
            ? throw new Yubico.YubiKit.Core.Native.Desktop.SCard.SCardException("Reader unavailable", error)
            : Task.FromResult<IConnection>(rig.CreateIdentityConnection(111));
        var finder = rig.CreateFinder(ConnectionType.All);
        var key = Assert.Single(await finder.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken));
        Assert.Equal(ConnectionType.HidFido | ConnectionType.HidOtp, key.AvailableConnections);
        Assert.Equal(111, key.SerialNumber);
        Assert.Equal(2, rig.OpenCalls.Values.Sum());
    }

    [Fact]
    public async Task LinuxMonitor_HintBeforeCommit_DiscardsCandidateAndSuspendsOldViewUntilFreshScan()
    {
        var rig = new ScopeRig();
        var token = TestContext.Current.CancellationToken;
        var finder = rig.CreateFinder(ConnectionType.SmartCard);
        var feed = new DeviceChangeFeed();
        var first = feed.BeginScan();
        var devices = await finder.ScanAsync(first.Scan, token);
        var original = Assert.Single(devices);
        Assert.True(feed.TryPublish(first.Generation, first.Scan, devices, token));
        var late = feed.BeginScan();
        var reused = await finder.ScanAsync(late.Scan, token);
        Assert.Equal(1, rig.OpenCalls.Values.Sum());
        feed.Invalidate();
        Assert.False(feed.TryPublish(late.Generation, late.Scan, reused, token));
        await Assert.ThrowsAsync<ConnectionInUseException>(() => original.ConnectAsync<ISmartCardConnection>(token));
        rig.Serial = 222;
        var fresh = feed.BeginScan();
        var replacement = await finder.ScanAsync(fresh.Scan, token);
        Assert.True(feed.TryPublish(fresh.Generation, fresh.Scan, replacement, token));
        Assert.Equal(222, Assert.Single(replacement).SerialNumber);
        await Assert.ThrowsAsync<IOException>(() => original.ConnectAsync<ISmartCardConnection>(token));
        Assert.Equal(2, rig.OpenCalls.Values.Sum());
    }

    [Fact]
    public async Task LinuxOpen_UnverifiedHidParent_RefusesConflictingDiscoveryBeforeContact()
    {
        var token = TestContext.Current.CancellationToken;
        var rig = new ScopeRig { Parent = "B" };
        var finder = rig.CreateFinder(ConnectionType.HidFido);
        var selected = Assert.Single(await finder.FindAllAsync(ConnectionType.All, token));
        var before = rig.OpenCalls.Values.Sum();
        using var held = DeviceConnectionRegistry.TryAcquireDiscovery("other", binding: new UsbBinding(0x0407, "A", 0x101, null));
        Assert.NotNull(held);
        await Assert.ThrowsAsync<ConnectionInUseException>(() => selected.ConnectAsync<IFidoHidConnection>(token));
        Assert.Equal(before, rig.OpenCalls.Values.Sum());
    }

    [Fact]
    public async Task LinuxOpen_ReaderWithHistoricalParent_CannotProbeAnOccupiedDifferentParent()
    {
        var token = TestContext.Current.CancellationToken;
        var rig = new ScopeRig();
        var finder = rig.CreateFinder(ConnectionType.All);
        rig.Parent = "B";
        var selected = Assert.Single(await finder.FindAllAsync(ConnectionType.All, token));
        var before = rig.OpenCalls.Values.Sum();
        using var held = await DeviceConnectionRegistry.AcquireConnectionAsync(["other"], token,
            new UsbBinding(0x0407, "A", 0x101, 222));
        rig.Serial = 222;
        await Assert.ThrowsAsync<ConnectionInUseException>(() => selected.ConnectAsync<ISmartCardConnection>(token));
        Assert.Equal(before, rig.OpenCalls.Values.Sum());
    }

    [Fact]
    public async Task LinuxCandidate_LiveSmartCardConnectionExcludesFidoAcrossIndependentFinders()
    {
        var rig = new ScopeRig();
        var token = TestContext.Current.CancellationToken;
        async Task<IYubiKey> Discover(ConnectionType type)
        {
            var finder = rig.CreateFinder(type);
            return Assert.Single(await finder.FindAllAsync(ConnectionType.All, token));
        }

        var card = await Discover(ConnectionType.SmartCard);
        var fido = await Discover(ConnectionType.HidFido);
        Assert.Equal(111, fido.SerialNumber);
        await using (var held = await card.ConnectAsync<ISmartCardConnection>(token))
        {
            var before = rig.OpenCalls.Values.Sum();
            var observed = await Discover(ConnectionType.HidFido);
            Assert.Null(observed.CachedDeviceInfo);
            await Assert.ThrowsAsync<ConnectionInUseException>(() => fido.ConnectAsync<IFidoHidConnection>(token));
            Assert.Equal(before, rig.OpenCalls.Values.Sum());
        }
        Assert.Equal(111, (await Discover(ConnectionType.HidFido)).SerialNumber);
    }

    [Fact]
    [Trait("Category", "RuntimeResilience")]
    public async Task FindAllAsync_CancellationDuringEnumeration_AbandonsEnumerationAndSkipsSlotsAndProbes()
    {
        var rig = new ScopeRig();
        var enumeration = new TaskCompletionSource<IReadOnlyList<IPcscDevice>>(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Pcsc.PendingEnumeration = enumeration.Task;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var scan = new YubiKeyDiscovery(rig.CreateFinder).FindAllAsync(ConnectionType.SmartCard, cancellation.Token);
        try
        {
            Assert.Equal(1, rig.Pcsc.Calls); // Enumeration has entered and is held behind the gate.
            Assert.NotEmpty(rig.Pcsc.Devices);
            await cancellation.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                scan.WaitAsync(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken));
            Assert.False(enumeration.Task.IsCompleted);
        }
        finally
        {
            await cancellation.CancelAsync();
            enumeration.TrySetResult(rig.Pcsc.Devices);
            // Release and drain the fake even if the runner canceled; no task may outlive this test.
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                scan.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None));
        }

        Assert.Empty(rig.CreatedSlots);
        Assert.Empty(rig.TopologyCalls);
        Assert.Empty(rig.OpenCalls);
        Assert.Equal(0, rig.Hid.Calls);
    }

    [Fact]
    [Trait("Category", "RuntimeResilience")]
    public async Task FindAllAsync_CancellationRetainsOpenedReadOwnershipUntilBackgroundTeardown()
    {
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        var rig = new ScopeRig { PendingOpen = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var scan = new YubiKeyDiscovery(rig.CreateFinder).FindAllAsync(ConnectionType.SmartCard, cancellation.Token);
        try
        {
            await rig.OpenEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            await cancellation.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scan.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));

            var id = rig.InterfaceId(ScopeRig.Reader);
            Assert.Throws<UnrecoveredConnectionException>(() => DeviceConnectionRegistry.TryAcquireDiscovery(id));
            var recovery = DeviceConnectionRegistry.WaitForRecoveryForTest(id);
            Assert.False(recovery.IsCompleted);
            rig.PendingOpen.SetResult(rig.CreateIdentityConnection(111));
            await recovery.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            using var next = DeviceConnectionRegistry.TryAcquireDiscovery(id);
            Assert.NotNull(next);
            Assert.All(rig.Connections, connection => Assert.Equal(1, connection.DisposeCount));
        }
        finally
        {
            rig.PendingOpen.TrySetException(new InvalidOperationException("Test cleanup"));
            // The abandoned read owns these fakes; drain even when the runner has canceled the test.
            await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(CancellationToken.None);
        }
    }

    [Fact]
    [Trait("Category", "RuntimeResilience")]
    public async Task FindAllAsync_SaturatedWorkers_ReturnsUnenrichedViewsWithoutLateOpens()
    {
        var token = TestContext.Current.CancellationToken;
        var rig = new ScopeRig { IncludeSecondKey = true };
        using (await DiscoveryWorkerAdmissionCollection.SaturateAsync(token))
        {
            var rows = await new YubiKeyDiscovery(rig.CreateFinder).FindAllAsync(ConnectionType.SmartCard, token)
                .WaitAsync(TimeSpan.FromSeconds(1), token);
            Assert.Equal(2, rows.Count);
            Assert.All(rows, row => Assert.Null(row.CachedDeviceInfo));
            Assert.Empty(rig.OpenCalls);
        }
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(token);
        Assert.Empty(rig.OpenCalls);
    }

    internal sealed class ScopeRig : IDeviceTopologyResolver
    {
        internal const string Reader = "Yubico YubiKey OTP+FIDO+CCID";
        private readonly string _prefix = $"scope:{Guid.NewGuid():N}:";
        internal int Serial { get; set; } = 111;
        internal string? Parent { get; set; }
        internal Func<string, string?>? Container { get; init; }
        internal string PrimaryReader { get; init; } = Reader;
        internal short ProductId { get; init; } = 0x0407;
        internal bool IncludeSecondKey { get; init; }
        internal bool FailReads { get; init; }
        internal Func<string, Task<IConnection>>? OpenConnection { get; set; }
        internal TaskCompletionSource<IConnection>? PendingOpen { get; init; }
        internal TaskCompletionSource OpenEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal PcscFinder Pcsc { get; } = new();
        internal HidFinder Hid { get; } = new();
        internal List<string> CreatedSlots { get; } = [];
        internal List<string> TopologyCalls { get; } = [];
        internal ConcurrentDictionary<string, int> OpenCalls { get; } = new();
        internal ConcurrentBag<IdentityConnection> Connections { get; } = [];

        internal FindYubiKeys CreateFinder(ConnectionType scope)
        {
            Pcsc.Devices = IncludeSecondKey ? [new PcscInterface(PrimaryReader), new PcscInterface(PrimaryReader + " 01")] : [new PcscInterface(PrimaryReader)];
            Hid.Devices = IncludeSecondKey
                ? [new HidInterface("fido", HidInterfaceType.Fido, ProductId), new HidInterface("otp", HidInterfaceType.Otp, ProductId),
                    new HidInterface("fido2", HidInterfaceType.Fido, ProductId), new HidInterface("otp2", HidInterfaceType.Otp, ProductId)]
                : [new HidInterface("fido", HidInterfaceType.Fido, ProductId), new HidInterface("otp", HidInterfaceType.Otp, ProductId), new HidInterface("unsupported", HidInterfaceType.Unknown, ProductId)];
            return new FindYubiKeys(Pcsc, Hid, CreateSlot, scope, this);
        }

        internal IEnumerable<string> NamesFor(ConnectionType connections)
        {
            if (connections.SupportsConnection(ConnectionType.SmartCard)) yield return Reader;
            if (connections.SupportsConnection(ConnectionType.HidFido)) yield return "fido";
            if (connections.SupportsConnection(ConnectionType.HidOtp)) yield return "otp";
        }

        internal string InterfaceId(string name) => _prefix + name;

        private IYubiKeyConnectionSlot CreateSlot(IDevice device)
        {
            CreatedSlots.Add(device.ReaderName);
            var connection = device is IHidInterface hid ? ConnectionTypeMapper.ToConnectionType(hid.InterfaceType) : ConnectionType.SmartCard;
            return new Slot(this, device.ReaderName, connection);
        }

        public bool TryGetTopologyKey(IDevice device, ConnectionType connection, out string? topologyKey)
        {
            TopologyCalls.Add(device.ReaderName);
            topologyKey = Container?.Invoke(device.ReaderName) ?? (device is IHidInterface ? Parent : null);
            return topologyKey is not null;
        }

        private Task<IConnection> OpenAsync(string name)
        {
            OpenCalls.AddOrUpdate(name, 1, (_, calls) => calls + 1);
            OpenEntered.TrySetResult();
            if (OpenConnection is { } open) return open(name);
            if (PendingOpen is { } pending) return pending.Task;
            if (FailReads) return Task.FromException<IConnection>(new InvalidOperationException("Scripted unreadable identity"));
            return Task.FromResult<IConnection>(CreateIdentityConnection(name.EndsWith('2') || name.EndsWith(" 01", StringComparison.Ordinal) ? 222 : Serial));
        }

        internal IdentityConnection CreateIdentityConnection(int serial)
        {
            // ProtocolDeviceInfo dispatches on the returned connection type, so the same scripted
            // SELECT + GetDeviceInfo responses exercise identity/metadata reads for HID slots too.
            var inner = new FakeSmartCardConnection();
            inner.EnqueueResponse(new byte[] { 0x90, 0x00 });
            var serialBytes = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(serialBytes, serial);
            var encoded = DeviceInfoFixtures.Encode(
            [
                (0x0A, [0x00]), (0x04, [(byte)FormFactor.UsbAKeychain]),
                (0x18, [0x00]), (0x03, [0x00, 0x01]), (0x01, [0x00, 0x01]),
                (0x0E, [0x00]), (0x0D, [0x00]), (0x14, [0x00]), (0x15, [0x00]),
                (0x06, [0x00, 0x00]), (0x07, [0x2A]), (0x08, [0x00]),
                (0x05, [0x05, 0x07, 0x02]), (0x02, serialBytes)
            ]);
            var response = new byte[encoded.Length + 3];
            response[0] = (byte)encoded.Length;
            encoded.CopyTo(response.AsSpan(1));
            response[^2] = 0x90;
            inner.EnqueueResponse(response);
            var connection = new IdentityConnection(inner);
            Connections.Add(connection);
            return connection;
        }

        private sealed class Slot(ScopeRig rig, string name, ConnectionType connection) : IYubiKeyConnectionSlot
        {
            public string InterfaceId => rig.InterfaceId(name);
            public ConnectionType ConnectionType => connection;
            public Task<IConnection> OpenRawConnectionAsync(ConnectionType connectionType, CancellationToken cancellationToken) => rig.OpenAsync(name);
        }

        private sealed class PcscInterface(string name) : IPcscDevice
        {
            public string ReaderName => name;
            public AnswerToReset? Atr => null;
            public PscsConnectionKind Kind => PscsConnectionKind.Usb;
        }

        private sealed class HidInterface(string name, HidInterfaceType type, short productId) : IHidInterface
        {
            public string ReaderName => name;
            public HidDescriptorInfo DescriptorInfo { get; } = new() { VendorId = 0x1050, ProductId = productId };
            public HidInterfaceType InterfaceType => type;
            public IHidConnection ConnectToFeatureReports() => throw new InvalidOperationException("No native access in unit tests");
            public IHidConnection ConnectToIOReports() => throw new InvalidOperationException("No native access in unit tests");
        }
    }

    internal sealed class PcscFinder : IFindPcscDevices
    {
        internal int Calls { get; private set; }
        internal IReadOnlyList<IPcscDevice> Devices { get; set; } = [];
        internal Task<IReadOnlyList<IPcscDevice>>? PendingEnumeration { get; set; }
        public Task<IReadOnlyList<IPcscDevice>> FindAllAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            return PendingEnumeration ?? Task.FromResult(Devices);
        }
    }

    internal sealed class HidFinder : IFindHidInterfaces
    {
        internal int Calls { get; private set; }
        internal IReadOnlyList<IHidInterface> Devices { get; set; } = [];
        public Task<IReadOnlyList<IHidInterface>> FindAllAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(Devices);
        }
    }

    internal sealed class IdentityConnection(FakeSmartCardConnection inner) : ISmartCardConnection
    {
        internal int DisposeCount { get; private set; }
        internal TaskCompletionSource DisposalEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Task? PendingDisposal { get; set; }
        public ConnectionType Type => ConnectionType.SmartCard;
        public Transport Transport => Transport.Usb;
        public bool SupportsExtendedApdu() => true;
        public IDisposable BeginTransaction(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ReadOnlyMemory<byte>> TransmitAndReceiveAsync(ReadOnlyMemory<byte> command, CancellationToken cancellationToken = default) => inner.TransmitAndReceiveAsync(command, cancellationToken);
        public void Dispose() { DisposeCount++; inner.Dispose(); }
        public async ValueTask DisposeAsync()
        {
            DisposalEntered.TrySetResult();
            if (PendingDisposal is { } pending) await pending;
            Dispose();
        }
    }
}