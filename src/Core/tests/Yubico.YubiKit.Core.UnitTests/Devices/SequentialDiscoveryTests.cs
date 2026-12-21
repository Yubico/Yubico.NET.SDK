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

namespace Yubico.YubiKit.Core.UnitTests.Devices;

[Collection(DiscoveryWorkerAdmissionCollection.Name)]
public class SequentialDiscoveryTests
{
    [Fact]
    public async Task ScanAsync_MixedReaderMappings_PreservesBothKeysInAllSixInterfaceOrders()
    {
        var rig = new FindYubiKeysScopeTests.ScopeRig();
        var cardA = new Slot("cardA", ConnectionType.SmartCard, 111, rig);
        var cardB = new Slot("cardB", ConnectionType.SmartCard, 222, rig);
        var fidoA = new Slot("fidoA", ConnectionType.HidFido, 111, rig);
        var fidoB = new Slot("fidoB", ConnectionType.HidFido, 222, rig);
        var otpA = new Slot("otpA", ConnectionType.HidOtp, 111, rig);
        var otpB = new Slot("otpB", ConnectionType.HidOtp, 222, rig);
        FindYubiKeys.InterfaceCandidate[] paths = [cardA.Path("A"), cardB.Path(), fidoA.Path("A"),
            fidoB.Path("B"), otpA.Path("A"), otpB.Path("B")];
        var count = 0;
        await CheckOrdersAsync(0);
        Assert.Equal(720, count);

        async Task CheckOrdersAsync(int index)
        {
            if (index < paths.Length)
            {
                for (var i = index; i < paths.Length; i++)
                {
                    (paths[index], paths[i]) = (paths[i], paths[index]);
                    await CheckOrdersAsync(index + 1);
                    (paths[index], paths[i]) = (paths[i], paths[index]);
                }
                return;
            }
            var rows = await new SequentialDiscovery().ScanAsync(paths, TestContext.Current.CancellationToken);
            Assert.Equal(2, rows.Count);
            var a = Assert.Single(rows, d => d.SerialNumber == 111);
            var b = Assert.Single(rows, d => d.SerialNumber == 222);
            Assert.Equal("ykphysical:111", a.DeviceId);
            Assert.Equal("ykphysical:222", b.DeviceId);
            Assert.Equal(["cardA", "fidoA", "otpA"], a.InterfaceIds);
            Assert.Equal(["cardB", "fidoB", "otpB"], b.InterfaceIds);
            count++;
            Assert.Equal(count, cardA.Opens);
            Assert.Equal(count, cardB.Opens);
            Assert.Equal(count, fidoB.Opens);
            Assert.Equal(0, fidoA.Opens + otpA.Opens + otpB.Opens);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ScanAsync_SerialLinksReaderToHidParent_RegardlessOfEnumerationOrder(bool reverse)
    {
        var rig = new FindYubiKeysScopeTests.ScopeRig { IncludeSecondKey = true };
        var card = new Slot("card", ConnectionType.SmartCard, 111, rig);
        var fido = new Slot("fido", ConnectionType.HidFido, 111, rig);
        var otp = new Slot("otp", ConnectionType.HidOtp, 111, rig);
        var other = new Slot("other", ConnectionType.HidOtp, 222, rig);
        var nfc = new Slot("nfc", ConnectionType.SmartCard, 111, rig);
        FindYubiKeys.InterfaceCandidate[] paths = [card.Path(), fido.Path("A"), otp.Path("A"),
            other.Path("B"), new(nfc, nfc.ConnectionType, false, null)];
        if (reverse) Array.Reverse(paths);

        var rows = await new SequentialDiscovery().ScanAsync(paths, TestContext.Current.CancellationToken);

        Assert.Equal(3, rows.Count);
        Assert.Equal(3, rows.Select(d => d.DeviceId).Distinct().Count());
        var first = Assert.Single(rows, d => d.AvailableConnections == ConnectionTypeExtensions.ConcreteConnections);
        Assert.Equal(["card", "fido", "otp"], first.InterfaceIds);
        Assert.Equal(111, first.SerialNumber);
        Assert.Contains(rows, d => d.DeviceId == "other" && d.SerialNumber == 222);
        Assert.Contains(rows, d => d.DeviceId == "nfc" && d.SerialNumber == 111);
        Assert.Equal(0, otp.Opens);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task ScanAsync_DuplicateTypeOrContradictoryPid_DisputesOnlyConnectedMembers(bool duplicate, bool differentPid)
    {
        var rig = new FindYubiKeysScopeTests.ScopeRig();
        var first = new Slot("first", ConnectionType.HidFido, 111, rig);
        var second = new Slot("second", duplicate ? ConnectionType.HidFido : ConnectionType.HidOtp, 111, rig);
        var healthy = new Slot("healthy", ConnectionType.HidOtp, 222, rig);
        var scan = new SequentialDiscovery();
        var rows = await scan.ScanAsync([first.Path("A"), second.Path("A", differentPid ? (ushort)0x0405 : (ushort)0x0407),
            healthy.Path("B")], TestContext.Current.CancellationToken);
        Assert.Equal(222, Assert.Single(rows, d => d.DeviceId == "healthy").SerialNumber);
        if (duplicate || differentPid)
        {
            Assert.Single(rows);
            Assert.True(scan.Disputed.SetEquals(["first", "second"]));
            Assert.Equal(0, first.Opens + second.Opens);
        }
        else
        {
            Assert.Equal(2, rows.Count);
            Assert.Empty(scan.Disputed);
            Assert.Equal(1, first.Opens + second.Opens);
        }
    }

    private sealed class Slot(string name, ConnectionType type, int serial, FindYubiKeysScopeTests.ScopeRig rig)
        : IYubiKeyConnectionSlot
    {
        public string InterfaceId => name;
        public ConnectionType ConnectionType => type;
        internal int Opens { get; private set; }
        internal FindYubiKeys.InterfaceCandidate Path(string? parent = null, ushort pid = 0x0407) =>
            new(this, type, true, pid, parent);
        public Task<IConnection> OpenRawConnectionAsync(ConnectionType connection, CancellationToken cancellationToken)
        {
            Opens++;
            return Task.FromResult<IConnection>(rig.CreateIdentityConnection(serial));
        }
    }

    /// <summary>
    ///     A discovery identity read against a scripted connection open held past its wait budget returns
    ///     <c>null</c> ("serial unknown"), instead of stalling the discovery scan indefinitely while it holds
    ///     the scan lock.
    /// </summary>
    [Fact]
    public async Task ScanAsync_ConnectNeverCompletes_ReturnsUnknownWithinBoundedTime()
    {
        var device = new HangingConnectYubiKey();

        try
        {
            var rows = await DiscoveryScan.ReadAsync(device).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            Assert.Null(Assert.Single(rows).CachedDeviceInfo);
        }
        finally
        {
            device.FailConnect();
            await device.ConnectFinished.Task.WaitAsync(TestContext.Current.CancellationToken);
            await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        }
    }

    /// <summary>
    ///     Holds the open independently of the caller's token until FailConnect releases it. This models
    ///     work that outlives a bounded caller wait; the test checks null within ten seconds and drains the
    ///     fake afterward. It establishes no native cancellation or PC/SC release behavior.
    /// </summary>
    private sealed class HangingConnectYubiKey : IYubiKeyConnectionSlot
    {
        private readonly TaskCompletionSource<IConnection> _connect =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string InterfaceId => "test:hanging-connect";

        public ConnectionType ConnectionType => ConnectionType.SmartCard;

        public TaskCompletionSource ConnectFinished { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<IConnection> OpenRawConnectionAsync(
            ConnectionType connection,
            CancellationToken cancellationToken = default)
        {
            try
            {
                return await _connect.Task;
            }
            finally
            {
                ConnectFinished.TrySetResult();
            }
        }


        public void FailConnect() =>
            _connect.TrySetException(new InvalidOperationException("Released after timeout assertion."));
    }
}

internal static class DiscoveryScan
{
    internal static Task<List<YubiKeyDevice>> ReadAsync(params IYubiKeyConnectionSlot[] slots) =>
        new SequentialDiscovery().ScanAsync(slots.Select(slot => new FindYubiKeys.InterfaceCandidate(
            slot, slot.ConnectionType, true, null, "one-parent")), TestContext.Current.CancellationToken);
}