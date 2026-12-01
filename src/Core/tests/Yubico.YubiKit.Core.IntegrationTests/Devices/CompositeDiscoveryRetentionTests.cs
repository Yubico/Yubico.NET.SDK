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
using Xunit.Sdk;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Transports.Hid;
using Yubico.YubiKit.Core.Transports.SmartCard;
using Yubico.YubiKit.Core.Utilities;

namespace Yubico.YubiKit.Core.IntegrationTests.Devices;

/// <summary>Hardware-free checks of the monitor hardware test's actual retention expectation.</summary>
public class CompositeDiscoveryRetentionTests
{
    [Fact]
    public async Task MetadataExpectation_LaterSerialEvidenceRegroupsStandaloneMembers_RetainsOnlyUnchangedGroups()
    {
        using var finder = new RetentionFinder(103, 125);
        var stable = Published("stable", "hid:stable", ConnectionType.HidFido, 303);
        var first = SnapshotDiff.Apply([], [.. await finder.ScanAsync(), stable], 1).Next;
        var initial = first.Values.ToList();
        Assert.Equal(7, initial.Count);
        Assert.All(initial.Where(device => !ReferenceEquals(device, stable)), device =>
        {
            Assert.Single(Assert.IsType<YubiKeyDevice>(device).InterfaceIds);
            Assert.Null(device.CachedDeviceInfo);
        });

        finder.HasSerialEvidence = true;
        var observed = await finder.ScanAsync();
        Assert.All(observed, device => Assert.Null(Assert.IsType<YubiKeyDevice>(device).PendingDiscoveryEvidence.Info));
        var next = SnapshotDiff.Apply(first, [.. observed,
            Published("stable-new-evidence", "hid:stable", ConnectionType.HidFido, 303)], 2).Next;
        var current = next.Values.ToList();
        Assert.Equal(3, current.Count);
        Assert.All(current.Where(device => !ReferenceEquals(device, stable)), device =>
        {
            Assert.Equal(3, Assert.IsType<YubiKeyDevice>(device).InterfaceIds.Count);
            Assert.DoesNotContain(initial, previous => ReferenceEquals(previous, device));
        });
        Assert.Contains(current, device => ReferenceEquals(device, stable));

        CompositeDiscoveryIntegrationTests.AssertMetadataReadyAndStableGroupsRetained(initial, current);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(null, 103)]
    [InlineData(103, null)]
    [InlineData(103, 103)]
    public void MetadataExpectation_UnchangedMembersAndConnections_RejectsWrongReplacement(int? initialSerial, int? updatedSerial)
    {
        var previous = Published("old-evidence", "hid:a", ConnectionType.HidFido, initialSerial);
        var scan = Published("new-evidence", "hid:a", ConnectionType.HidFido, updatedSerial);
        var first = SnapshotDiff.Apply([], [previous], 1).Next;
        var initial = first.Values.ToList();
        var retained = SnapshotDiff.Apply(first, [scan], 2).Next.Values.ToList();

        Assert.NotEqual(previous.DeviceId, scan.DeviceId);
        Assert.Equal(YubiKeyDevice.PhysicalIdentityKeyFor(previous), YubiKeyDevice.PhysicalIdentityKeyFor(scan));
        Assert.Same(previous, Assert.Single(retained));
        CompositeDiscoveryIntegrationTests.AssertMetadataReadyAndStableGroupsRetained(initial, retained);

        // A fresh object with identical members/connection flags is not a legitimate regrouping.
        Assert.ThrowsAny<XunitException>(() =>
            CompositeDiscoveryIntegrationTests.AssertMetadataReadyAndStableGroupsRetained(initial, [scan]));
    }

    [Fact]
    public void MetadataExpectation_SameMembersWithChangedConnections_AllowsRepositoryReplacement()
    {
        var previous = Published("old", "hid:a", ConnectionType.HidFido, 103);
        var successor = Published("new", "hid:a", ConnectionType.HidOtp, 103);
        var first = SnapshotDiff.Apply([], [previous], 1).Next;
        var initial = first.Values.ToList();
        var current = SnapshotDiff.Apply(first, [successor], 2).Next.Values.ToList();

        Assert.Equal(YubiKeyDevice.PhysicalIdentityKeyFor(previous), YubiKeyDevice.PhysicalIdentityKeyFor(successor));
        Assert.NotEqual(previous.AvailableConnections, successor.AvailableConnections);
        Assert.Same(successor, Assert.Single(current));
        CompositeDiscoveryIntegrationTests.AssertMetadataReadyAndStableGroupsRetained(initial, current);
    }

    [Fact]
    public void MetadataExpectation_DifferentKnownSerialOnStableSets_AllowsRepositoryReplacement()
    {
        var previous = Published("old", "hid:a", ConnectionType.HidFido, 103);
        var successor = Published("new", "hid:a", ConnectionType.HidFido, 125);
        var first = SnapshotDiff.Apply([], [previous], 1).Next;
        var initial = first.Values.ToList();
        var current = SnapshotDiff.Apply(first, [successor], 2).Next.Values.ToList();

        Assert.Equal(YubiKeyDevice.PhysicalIdentityKeyFor(previous), YubiKeyDevice.PhysicalIdentityKeyFor(successor));
        Assert.Equal(previous.AvailableConnections, successor.AvailableConnections);
        Assert.Same(successor, Assert.Single(current));
        Assert.Equal(103, previous.SerialNumber);
        CompositeDiscoveryIntegrationTests.AssertMetadataReadyAndStableGroupsRetained(initial, current);
    }

    [Fact]
    public void MetadataExpectation_DifferentMembersWithSameCounts_RejectsInterfaceLoss()
    {
        var first = SnapshotDiff.Apply([], [Published("old", "hid:a", ConnectionType.HidFido, 103)], 1).Next;
        var initial = first.Values.ToList();
        var current = SnapshotDiff.Apply(first, [Published("new", "hid:b", ConnectionType.HidFido, 103)], 2).Next.Values.ToList();

        Assert.ThrowsAny<XunitException>(() =>
            CompositeDiscoveryIntegrationTests.AssertMetadataReadyAndStableGroupsRetained(initial, current));
    }

    [Fact]
    public void MetadataExpectation_UnchangedGroupWithoutMetadata_StillFailsReadiness()
    {
        var unknown = new YubiKeyDevice("unknown", smartCard: null,
            new Slot("hid:a", ConnectionType.HidFido), hidOtp: null, deviceInfo: null);
        var first = SnapshotDiff.Apply([], [unknown], 1).Next;
        var initial = first.Values.ToList();
        var current = SnapshotDiff.Apply(first, [unknown], 2).Next.Values.ToList();

        Assert.Throws<AllException>(() =>
            CompositeDiscoveryIntegrationTests.AssertMetadataReadyAndStableGroupsRetained(initial, current));
    }

    private static DeviceInfo Metadata(int? serial) =>
        DeviceInfo.CreateFromTlvs([], new FirmwareVersion(5, 8, 0)) with { SerialNumber = serial };

    private static YubiKeyDevice Published(string evidenceId, string memberId, ConnectionType type, int? serial) =>
        new(evidenceId,
            type == ConnectionType.SmartCard ? new Slot(memberId, type) : null,
            type == ConnectionType.HidFido ? new Slot(memberId, type) : null,
            type == ConnectionType.HidOtp ? new Slot(memberId, type) : null,
            Metadata(serial));

    private sealed class Slot(string id, ConnectionType type) : IYubiKeyConnectionSlot
    {
        public string InterfaceId => id;
        public ConnectionType ConnectionType => type;
    }

    // Only enumeration and the wire connections are fake; merging, page reads, metadata assignment and
    // publication run production code. Use the finder's results, not CompositeDeviceMerger output, which has
    // no metadata assigned yet.
    private sealed class RetentionFinder : IFindPcscDevices, IFindHidInterfaces, IDisposable
    {
        private readonly string _prefix = $"retention:{Guid.NewGuid():N}:";
        private readonly FindYubiKeys _finder;
        private readonly int _firstSerial;
        private readonly int _secondSerial;

        internal RetentionFinder(int firstSerial, int secondSerial)
        {
            _firstSerial = firstSerial;
            _secondSerial = secondSerial;
            _finder = new FindYubiKeys(this, this, CreateSlot, topologyResolver: NullDeviceTopologyResolver.Instance);
        }

        internal bool HasSerialEvidence { get; set; }
        internal Task<IReadOnlyList<IYubiKey>> ScanAsync() => _finder.FindAllAsync();
        public void Dispose() => _finder.RetireReadScope();

        Task<IReadOnlyList<IPcscDevice>> IFindPcscDevices.FindAllAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<IPcscDevice>>([
                new PcscInput("Yubico YubiKey OTP+FIDO+CCID", "a"),
                new PcscInput("Yubico YubiKey OTP+FIDO+CCID 01", "b")]);

        Task<IReadOnlyList<IHidInterface>> IFindHidInterfaces.FindAllAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<IHidInterface>>([
                new HidInput("a", HidInterfaceType.Fido), new HidInput("a", HidInterfaceType.Otp),
                new HidInput("b", HidInterfaceType.Fido), new HidInput("b", HidInterfaceType.Otp)]);

        private IYubiKeyConnectionSlot CreateSlot(IDevice device)
        {
            var (tag, connection) = device switch
            {
                PcscInput pcsc => (pcsc.Tag, ConnectionType.SmartCard),
                HidInput hid => (hid.Tag, hid.InterfaceType == HidInterfaceType.Fido ? ConnectionType.HidFido : ConnectionType.HidOtp),
                _ => throw new InvalidOperationException("Only synthetic interfaces are permitted.")
            };
            return new ReadingSlot($"{_prefix}{connection}:{tag}", connection,
                () => HasSerialEvidence ? tag == "a" ? _firstSerial : _secondSerial : null);
        }
    }

    private sealed class PcscInput(string name, string tag) : IPcscDevice
    {
        internal string Tag => tag;
        public string ReaderName => name;
        public AnswerToReset? Atr => null;
        public PscsConnectionKind Kind => PscsConnectionKind.Usb;
    }

    private sealed class HidInput(string tag, HidInterfaceType type) : IHidInterface
    {
        internal string Tag => tag;
        public string ReaderName => $"{type}:{tag}";
        public HidDescriptorInfo DescriptorInfo { get; } = new() { VendorId = 0x1050, ProductId = 0x0407 };
        public HidInterfaceType InterfaceType => type;
        public IHidConnection ConnectToFeatureReports() => throw new InvalidOperationException("No native access in this fixture.");
        public IHidConnection ConnectToIOReports() => throw new InvalidOperationException("No native access in this fixture.");
    }

    private sealed class ReadingSlot(string id, ConnectionType type, Func<int?> readSerial)
        : IYubiKeyConnectionSlot, IDiscoveryConnectionProvider
    {
        public string InterfaceId => id;
        public ConnectionType ConnectionType => type;
        public Task<IConnection> OpenRawConnectionAsync(ConnectionType connectionType, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return readSerial() is { } serial
                ? Task.FromResult<IConnection>(new MetadataConnection(serial))
                : Task.FromException<IConnection>(new IOException("Scripted unavailable identity/metadata."));
        }
        public Task<IConnection> ConnectForDiscoveryAsync(ConnectionType connectionType, CancellationToken cancellationToken) =>
            OpenRawConnectionAsync(connectionType, cancellationToken);
    }

    // ProtocolDeviceInfo dispatches on the returned connection type: even the synthetic HID slots
    // use this SELECT + Management response, not real native HID or PC/SC connections.
    private sealed class MetadataConnection : ISmartCardConnection
    {
        private readonly byte[] _response;

        internal MetadataConnection(int serial)
        {
            Span<byte> bytes = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(bytes, serial);
            var encoded = TlvHelper.EncodeAndDisposeList(new Tlv(0x05, [5, 8, 0]), new Tlv(0x02, bytes));
            _response = [(byte)encoded.Length, .. encoded.Span, 0x90, 0];
        }

        public ConnectionType Type => ConnectionType.SmartCard;
        public Transport Transport => Transport.Usb;
        public bool SupportsExtendedApdu() => false;
        public IDisposable BeginTransaction(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ReadOnlyMemory<byte>> TransmitAndReceiveAsync(ReadOnlyMemory<byte> command, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (command.Span[1] == 0xA4)
                return Task.FromResult<ReadOnlyMemory<byte>>(new byte[] { 0x90, 0 });
            Assert.Equal(0x1D, command.Span[1]);
            Assert.Equal(0, command.Span[2]);
            return Task.FromResult<ReadOnlyMemory<byte>>(_response);
        }
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}