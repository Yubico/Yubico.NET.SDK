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
using Yubico.YubiKit.Core.UnitTests.Infrastructure;

namespace Yubico.YubiKit.Core.UnitTests.Devices;

[Collection(DiscoveryWorkerAdmissionCollection.Name)]
public class SnapshotDiffTests
{
    [Fact]
    public void Apply_RefreshThenSelectedSerialReplacement_PreservesNamesOnRetainedAndRemovedObjects()
    {
        var firstInfo = DeviceNameTests.Create("5.7.0") with { SerialNumber = 111, ReportedName = "Original" };
        var first = Published("first", "stable-members", firstInfo);
        var current = SnapshotDiff.Apply([], [first], 1).Next;
        var refreshedInfo = firstInfo with { ReportedName = "Refreshed" };
        var (refreshed, updates) = SnapshotDiff.Apply(current, [Published("next", "stable-members", refreshedInfo)], 2);

        Assert.Same(first, Assert.IsType<DeviceUpdated>(Assert.Single(updates)).Device);
        Assert.Equal(refreshedInfo, first.CachedDeviceInfo);
        Assert.Equal("Original", first.DeviceName);

        var successor = Published("successor", "stable-members", firstInfo with { SerialNumber = 222, ReportedName = "Successor" });
        var (next, changes) = SnapshotDiff.Apply(refreshed, [successor], 3);
        Assert.Collection(changes,
            change => Assert.Same(first, Assert.IsType<DeviceRemoved>(change).Device),
            change => Assert.Same(successor, Assert.IsType<DeviceAdded>(change).Device));
        Assert.Equal("Original", first.DeviceName);
        Assert.Equal("Successor", Assert.Single(next).Value.DeviceName);
        var freshUnknown = Published("fresh-one-shot", "stable-members", null);
        Assert.Null(freshUnknown.DeviceName);
    }

    [Fact]
    public void Apply_RemovalsAdditionsAndMetadataUpdates_AreGroupedInThatOrder()
    {
        var removed = new FakeYubiKey("removed");
        var replaced = new FakeYubiKey("replaced", ConnectionType.SmartCard);
        var retained = Published("old-tier", "retained", null);
        var current = SnapshotDiff.Apply([], [removed, replaced, retained], 1).Next;
        var replacement = new FakeYubiKey("replaced", ConnectionType.HidFido);
        var added = new FakeYubiKey("added");
        var metadata = default(DeviceInfo) with { SerialNumber = 103 };

        var (next, changes) = SnapshotDiff.Apply(current,
            [Published("new-tier", "retained", metadata), replacement, added], 2);

        Assert.Collection(changes,
            c => Assert.Same(removed, Assert.IsType<DeviceRemoved>(c).Device),
            c => Assert.Same(replaced, Assert.IsType<DeviceRemoved>(c).Device),
            c => Assert.Same(replacement, Assert.IsType<DeviceAdded>(c).Device),
            c => Assert.Same(added, Assert.IsType<DeviceAdded>(c).Device),
            c => Assert.Same(retained, Assert.IsType<DeviceUpdated>(c).Device));
        Assert.All(changes, c => Assert.Equal(2, c.Revision));
        Assert.Same(retained, next[retained.PhysicalIdentityKey]);
        Assert.Equal(metadata, retained.DeviceInfo);
        Assert.Equal(3, current.Count); // The input membership map was not changed.
        Assert.Same(replaced, current[YubiKeyDevice.PhysicalIdentityKeyFor(replaced)]);
    }

    [Fact]
    public void Apply_DuplicatePhysicalIdentity_UsesLastObservedObject()
    {
        var first = Published("first-tier", "a", default(DeviceInfo) with { SerialNumber = 103 });
        var last = Published("last-tier", "a", default(DeviceInfo) with { SerialNumber = 125 });

        var (next, changes) = SnapshotDiff.Apply([], [first, last], 1);

        var entry = Assert.Single(next);
        Assert.Equal(last.PhysicalIdentityKey, entry.Key);
        Assert.Same(last, entry.Value);
        var added = Assert.IsType<DeviceAdded>(Assert.Single(changes));
        Assert.Same(last, added.Device);
        Assert.Equal(1, added.Revision);
    }

    [Theory]
    [InlineData(null, 103)]
    [InlineData(103, null)]
    [InlineData(103, 103)]
    public void Apply_UncontradictedSerialAndSameInterfaces_RetainsOriginallyPublishedObject(int? oldSerial, int? newSerial)
    {
        var first = Published("serial-tier", "a", oldSerial is { } serial ? default(DeviceInfo) with { SerialNumber = serial } : null);
        var current = SnapshotDiff.Apply([], [first], 1).Next;
        var latest = Published("pid-tier", "a", newSerial is { } updated ? default(DeviceInfo) with { SerialNumber = updated } : null);

        var (next, changes) = SnapshotDiff.Apply(current, [latest], 2);

        Assert.Same(first, Assert.Single(next).Value);
        Assert.DoesNotContain(changes, c => c is DeviceAdded or DeviceRemoved);
        Assert.Equal(latest.DeviceInfo ?? first.DeviceInfo, first.DeviceInfo);
        var removal = Assert.Single(SnapshotDiff.Apply(next, [], 3).Changes);
        Assert.Same(first, Assert.IsType<DeviceRemoved>(removal).Device);
    }

    [Fact]
    public void Apply_EqualMetadata_DoesNotEmitUpdate()
    {
        var metadata = default(DeviceInfo) with { SerialNumber = 103, IsLocked = true };
        var first = Published("first", "a", metadata);
        var current = SnapshotDiff.Apply([], [first], 1).Next;

        var (next, changes) = SnapshotDiff.Apply(current, [Published("next", "a", metadata with { })], 2);

        Assert.Empty(changes);
        Assert.Same(first, Assert.Single(next).Value);
    }

    [Fact]
    public void Apply_EqualMetadataFromSeparateBuffers_DoesNotEmitUpdate()
    {
        var metadata = default(DeviceInfo) with { SerialNumber = 103, ChallengeResponseTimeout = new byte[] { 0x0F } };
        var reread = default(DeviceInfo) with { SerialNumber = 103, ChallengeResponseTimeout = new byte[] { 0x0F } };
        var first = Published("first", "a", metadata);
        var current = SnapshotDiff.Apply([], [first], 1).Next;

        var (next, changes) = SnapshotDiff.Apply(current, [Published("next", "a", reread)], 2);

        Assert.Empty(changes);
        Assert.Same(first, Assert.Single(next).Value);
    }

    [Fact]
    public void Apply_ChangedMetadata_UpdatesRetainedObjectAndEmitsUpdate()
    {
        var metadata = default(DeviceInfo) with { SerialNumber = 103 };
        var first = Published("first", "a", metadata);
        var current = SnapshotDiff.Apply([], [first], 1).Next;
        var changed = metadata with { IsLocked = true };

        var (next, changes) = SnapshotDiff.Apply(current, [Published("next", "a", changed)], 2);

        Assert.Same(first, Assert.IsType<DeviceUpdated>(Assert.Single(changes)).Device);
        Assert.Same(first, Assert.Single(next).Value);
        Assert.Equal(changed, first.DeviceInfo);
    }

    [Fact]
    public void Apply_MissingMetadata_PreservesLastSuccessfulMetadataWithoutUpdate()
    {
        var metadata = DeviceNameTests.Create("5.7.0") with { SerialNumber = 103, IsLocked = true, ReportedName = "Known name" };
        var first = Published("first", "a", metadata);
        var current = SnapshotDiff.Apply([], [first], 1).Next;

        var (next, changes) = SnapshotDiff.Apply(current, [Published("next", "a", null)], 2);

        Assert.Empty(changes);
        Assert.Same(first, Assert.Single(next).Value);
        Assert.Equal(metadata, first.DeviceInfo);
        Assert.Equal("Known name", first.DeviceName);
    }

    [Fact]
    public void Apply_DifferentKnownSerials_RepublishesWithoutMutatingPredecessor()
    {
        var oldMetadata = default(DeviceInfo) with { SerialNumber = 103 };
        var first = Published("first", "a", oldMetadata);
        var current = SnapshotDiff.Apply([], [first], 1).Next;
        var latest = Published("latest", "a", default(DeviceInfo) with { SerialNumber = 125 });

        var (next, changes) = SnapshotDiff.Apply(current, [latest], 2);

        Assert.Collection(changes,
            c => Assert.Same(first, Assert.IsType<DeviceRemoved>(c).Device),
            c => Assert.Same(latest, Assert.IsType<DeviceAdded>(c).Device));
        Assert.Same(latest, Assert.Single(next).Value);
        Assert.Equal(oldMetadata, first.DeviceInfo);
    }

    [Fact]
    public void Apply_SerialContradiction_DoesNotTrustCustomCorrelationOverride()
    {
        var first = new CorrelationOverridingYubiKey(103);
        var latest = new CorrelationOverridingYubiKey(125);
        var current = SnapshotDiff.Apply([], [first], 1).Next;

        var (next, changes) = SnapshotDiff.Apply(current, [latest], 2);

        Assert.Collection(changes,
            c => Assert.Same(first, Assert.IsType<DeviceRemoved>(c).Device),
            c => Assert.Same(latest, Assert.IsType<DeviceAdded>(c).Device));
        Assert.Same(latest, Assert.Single(next).Value);
    }

    [Fact]
    public void Apply_SameDeviceIdDifferentInterfaceSet_Republishes()
    {
        var first = Published("same-pid", "a", null);
        var latest = Published("same-pid", "b", null);
        var current = SnapshotDiff.Apply([], [first], 1).Next;

        var (next, changes) = SnapshotDiff.Apply(current, [latest], 2);

        Assert.Collection(changes,
            c => Assert.Same(first, Assert.IsType<DeviceRemoved>(c).Device),
            c => Assert.Same(latest, Assert.IsType<DeviceAdded>(c).Device));
        Assert.Same(latest, Assert.Single(next).Value);
    }

    [Theory]
    [InlineData(103)]
    [InlineData(125)]
    public void Apply_ConnectionSetChangedWithSameInterfaceSet_RepublishesOnce(int newSerial)
    {
        var first = new YubiKeyDevice("fido", null, new FakeSlot("a", ConnectionType.HidFido), null,
            default(DeviceInfo) with { SerialNumber = 103 });
        var latest = new YubiKeyDevice("otp", null, null, new FakeSlot("a", ConnectionType.HidOtp),
            default(DeviceInfo) with { SerialNumber = newSerial });
        var current = SnapshotDiff.Apply([], [first], 1).Next;

        var (next, changes) = SnapshotDiff.Apply(current, [latest], 2);

        Assert.Collection(changes,
            c => Assert.Same(first, Assert.IsType<DeviceRemoved>(c).Device),
            c => Assert.Same(latest, Assert.IsType<DeviceAdded>(c).Device));
        Assert.Same(latest, Assert.Single(next).Value);
    }

    [Fact]
    public async Task Apply_SiblingArrivalAndRemovalWithTierFlip_RetainsIncumbentAndCorrelatedRemoval()
    {
        var token = TestContext.Current.CancellationToken;
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(token);
        var rig = new FindYubiKeysScopeTests.ScopeRig { IncludeSecondKey = true };
        var finder = rig.CreateFinder(ConnectionType.All);
        var bothPcsc = rig.Pcsc.Devices;
        var bothHid = rig.Hid.Devices;
        var onlyPcsc = bothPcsc.Take(1).ToList();
        var onlyHid = bothHid.Take(2).ToList();
        rig.Pcsc.Devices = onlyPcsc;
        rig.Hid.Devices = onlyHid;
        try
        {
            var first = Assert.Single(await finder.FindAllAsync(ConnectionType.All, token));
            Assert.NotNull(first.CachedDeviceInfo);
            var current = SnapshotDiff.Apply([], [first], 1).Next;
            rig.Pcsc.Devices = bothPcsc;
            rig.Hid.Devices = bothHid;
            var observed = await finder.FindAllAsync(ConnectionType.All, token);
            Assert.All(observed, device => Assert.NotNull(device.CachedDeviceInfo));
            var (both, arrivals) = SnapshotDiff.Apply(current, observed, 2);
            var sibling = Assert.IsType<DeviceAdded>(Assert.Single(arrivals)).Device;
            Assert.Equal("ykphysical:222", sibling.DeviceId);
            rig.Pcsc.Devices = onlyPcsc;
            rig.Hid.Devices = onlyHid;
            var (alone, removals) = SnapshotDiff.Apply(both, await finder.FindAllAsync(ConnectionType.All, token), 3);
            Assert.Same(sibling, Assert.IsType<DeviceRemoved>(Assert.Single(removals)).Device);
            Assert.Same(first, Assert.Single(alone).Value);
            Assert.Same(first, Assert.IsType<DeviceRemoved>(Assert.Single(SnapshotDiff.Apply(alone, [], 4).Changes)).Device);
        }
        finally
        {
            finder.RetireReadScope();
        }
    }

    [Fact]
    public void Apply_ReinsertionAfterObservedAbsence_PublishesNewObject()
    {
        var first = Published("first", "a", default(DeviceInfo) with { IsLocked = true });
        var current = SnapshotDiff.Apply([], [first], 1).Next;
        var empty = SnapshotDiff.Apply(current, [], 2).Next;
        var latest = Published("first", "a", null);
        var (next, changes) = SnapshotDiff.Apply(empty, [latest], 3);
        Assert.Same(latest, Assert.IsType<DeviceAdded>(Assert.Single(changes)).Device);
        Assert.NotSame(first, Assert.Single(next).Value);
        Assert.Null(latest.DeviceInfo);
    }

    private static YubiKeyDevice Published(string id, string tag, DeviceInfo? metadata) =>
        new(id, new FakeSlot($"pcsc:{tag}", ConnectionType.SmartCard),
            new FakeSlot($"hid:{tag}", ConnectionType.HidFido), null, metadata);

    private sealed class FakeSlot(string id, ConnectionType type) : IYubiKeyConnectionSlot
    {
        public string InterfaceId => id;
        public ConnectionType ConnectionType => type;
    }

    private sealed class CorrelationOverridingYubiKey(int serial) : IYubiKey
    {
        public string DeviceId => "same-interface";
        public ConnectionType AvailableConnections => ConnectionType.SmartCard;
        public int? SerialNumber => serial;
        public DeviceCorrelation SameDeviceAs(IYubiKey other) => DeviceCorrelation.Same;
        public Task<TConnection> ConnectAsync<TConnection>(CancellationToken cancellationToken = default)
            where TConnection : class, IConnection => throw new NotSupportedException();
    }
}