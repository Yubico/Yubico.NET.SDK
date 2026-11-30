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
using System.Reflection;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Protocols.SmartCard.Apdu;
using Yubico.YubiKit.Core.Transports.Hid;
using Yubico.YubiKit.Core.Transports.SmartCard;
using Yubico.YubiKit.Core.UnitTests.Infrastructure;
using Yubico.YubiKit.Core.UnitTests.Protocols.SmartCard.Apdu.Fakes;
using Yubico.YubiKit.Core.Utilities;

namespace Yubico.YubiKit.Core.UnitTests.Devices;

/// <summary>
///     Fault-injection harness for <see cref="FindYubiKeys" /> (see
///     docs/architecture/device-discovery-guarantees.md): scripted identity-read outcomes per interface via
///     constructor fakes, exercising identity-cache convergence, eviction, reader renames, and worker
///     admission saturation. Scripted failures establish managed behavior rather than a historical native cause.
/// </summary>
/// <remarks>
///     <para>
///         All vectors here are PINs (expected-behavior contracts; they may pass against current code and
///         are never fix evidence). Successful identity reads are scripted by returning a
///         <see cref="FakeSmartCardConnection" /> preloaded with a SELECT response and a Management
///         device-info page carrying the scripted serial — <c>ProtocolDeviceInfo.ReadAsync</c> switches on
///         the CONNECTION object type, so HID interface fakes can use the same smart-card scripting seam.
///     </para>
///     <para>
///         The identity-cache pins use a two-key 0x0405 (OTP+CCID) rig — four potentially sibling reads
///         serialized by PID admission. Worker saturation is covered separately: identity
///         reads now WAIT for a worker slot, bounded by their read budget, instead of skipping (see
///         <see cref="FindAllAsync_SixIdentityReadsAgainstFourWorkerAdmission_WaitForSlotsInsteadOfSkipping" />
///         and the bound-preservation vector
///         <see cref="FindAllAsync_SaturatedWorkersBeyondBudget_IdentityDegradesToNull_BoundPreserved" />).
///     </para>
/// </remarks>
[Collection(DiscoveryWorkerAdmissionCollection.Name)]
public class FindYubiKeysFaultInjectionTests
{
    private const ConnectionType Triple =
        ConnectionType.SmartCard | ConnectionType.HidFido | ConnectionType.HidOtp;

    private const ConnectionType Dual = ConnectionType.SmartCard | ConnectionType.HidOtp;

    // Two-key 0x0405 rig (identity-cache pins; four potentially sibling identity reads).
    private const string ReaderA = "Yubico YubiKey OTP+CCID";
    private const string ReaderB = "Yubico YubiKey OTP+CCID 01";
    private const string ReaderARenamed = "Yubico YubiKey OTP+CCID 02";
    private const string OtpA = "hidA-otp";
    private const string OtpB = "hidB-otp";

    [Fact]
    public async Task InvalidateEvidence_AfterRetire_DoesNotReopenDiscoveryReads()
    {
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        var (find, factory, _, _) = CreateTwoDualKeyRig();

        var discovery = (IMonitoredDiscovery)find;
        discovery.Retire();
        discovery.InvalidateEvidence(ConnectionType.Hid);

        // Inspect the current scope without adding a production observation hook for this assertion.
        var evidenceField = typeof(FindYubiKeys).GetField("_evidence", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(evidenceField);
        var evidence = evidenceField.GetValue(find);
        Assert.NotNull(evidence);
        var scopeProperty = evidence.GetType().GetProperty("ReadScope", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(scopeProperty);
        var scope = Assert.IsType<DiscoveryReadScope>(scopeProperty.GetValue(evidence));
        Assert.False(scope.TryCaptureEpoch(out _));

        _ = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);

        Assert.Equal(0, factory.TotalConnectCalls);
    }

    // Two-key 0x0407 rig (admission-saturation reproduction; 6 concurrent identity reads).
    private const string TripleReaderA = "Yubico YubiKey OTP+FIDO+CCID";
    private const string TripleReaderB = "Yubico YubiKey OTP+FIDO+CCID 01";
    private const string TripleFidoA = "hidA-fido";
    private const string TripleOtpA = "hidA-otp3";
    private const string TripleFidoB = "hidB-fido";
    private const string TripleOtpB = "hidB-otp3";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FindAllAsync_CacheAndDescriptorSerialConflict_RejectsBeforeAssignmentAndEvictsCache(bool selectedOmitsSerial)
    {
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        var (find, factory, pcsc, hid) = CreateTwoDualKeyRig();
        SetVisibleDualKeys(pcsc, hid, includeSecond: false);
        var phase = 0;
        factory.ConnectionFactory = name => name is ReaderB or OtpB
            ? CreateNamedConnection(999, "Sibling")
            : CreateNamedConnection(phase == 0 ? 111 : phase == 1 ? selectedOmitsSerial && name == ReaderA ? null : 222 : 333,
                phase == 0 ? "Cached 111" : phase == 1 ? "Contradictory 222" : "Fresh 333");
        try
        {
            var first = Assert.Single(await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken));
            Assert.Equal("Cached 111", first.DeviceName);
            var current = SnapshotDiff.Apply([], [first], 1).Next;
            phase = 1;
            SetVisibleDualKeys(pcsc, hid, includeSecond: true);

            var conflicted = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);

            var rejected = Assert.Single(conflicted, device => HasReader(device, ReaderA));
            Assert.Null(rejected.CachedDeviceInfo);
            Assert.Null(rejected.DeviceName);
            Assert.Null(rejected.SerialNumber);
            Assert.Equal((null, null), Assert.IsType<YubiKeyDevice>(rejected).PendingDiscoveryEvidence);
            Assert.Equal(5, factory.TotalConnectCalls); // one original metadata read, then four identity reads only.
            var (retained, changes) = SnapshotDiff.Apply(current, conflicted, 2);
            Assert.Same(first, retained[YubiKeyDevice.PhysicalIdentityKeyFor(first)]);
            Assert.DoesNotContain(changes, change => change is DeviceUpdated updated && ReferenceEquals(updated.Device, first));
            Assert.Equal("Cached 111", first.DeviceName);
            Assert.Equal(111, first.CachedDeviceInfo?.SerialNumber);

            // Return to the PID-complete path: no descriptors supply metadata. A rejected cache entry
            // must have been evicted, so a new full read (not either conflicting value) supplies 333.
            phase = 2;
            SetVisibleDualKeys(pcsc, hid, includeSecond: false);
            var successor = Assert.Single(await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken));
            Assert.Equal(333, successor.SerialNumber);
            Assert.Equal("Fresh 333", successor.DeviceName);
            Assert.Equal(6, factory.TotalConnectCalls);
            var replacement = SnapshotDiff.Apply(retained, [successor], 3);
            Assert.Contains(replacement.Changes, change => change is DeviceRemoved removed && ReferenceEquals(removed.Device, first));
            Assert.Contains(replacement.Changes, change => change is DeviceAdded added && ReferenceEquals(added.Device, successor));
            Assert.Equal("Cached 111", first.DeviceName);
        }
        finally
        {
            find.RetireReadScope();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FindAllAsync_SameSerialDescriptorAlwaysPrecedesCache_RegardlessOfOptionalFields(bool cacheRicher)
    {
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        var (find, factory, pcsc, hid) = CreateTwoDualKeyRig();
        SetVisibleDualKeys(pcsc, hid, includeSecond: false);
        var descriptorPhase = false;
        factory.ConnectionFactory = name => name is ReaderB or OtpB
            ? CreateNamedConnection(999, "Sibling")
            : CreateNamedConnection(111, descriptorPhase ? cacheRicher ? null : "Descriptor name" : cacheRicher ? "Cache name" : null,
                nfc: descriptorPhase ? !cacheRicher : cacheRicher);
        try
        {
            var cached = Assert.Single(await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken));
            Assert.Equal(cacheRicher ? "Cache name" : "YubiKey 5A", cached.DeviceName);
            descriptorPhase = true;
            SetVisibleDualKeys(pcsc, hid, includeSecond: true);

            var result = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);

            var selected = Assert.Single(result, device => HasReader(device, ReaderA));
            var expected = cacheRicher ? "YubiKey 5A" : "Descriptor name";
            Assert.Equal(expected, selected.DeviceName);
            Assert.Equal(!cacheRicher, selected.CachedDeviceInfo?.NfcSupported != DeviceCapabilities.None);
            Assert.Equal(5, factory.TotalConnectCalls);
            Assert.Equal((null, null), Assert.IsType<YubiKeyDevice>(selected).PendingDiscoveryEvidence);

            SetVisibleDualKeys(pcsc, hid, includeSecond: false);
            var reused = Assert.Single(await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken));
            Assert.Equal(expected, reused.DeviceName); // cache now holds the selected whole descriptor result.
            Assert.Equal(5, factory.TotalConnectCalls);
        }
        finally
        {
            find.RetireReadScope();
        }
    }

    [Fact]
    public async Task FinalizeMetadataAsync_NewFullReadContradictsGroupingSerial_RejectsWithoutFallbackOrCacheWrite()
    {
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        var (find, factory, pcsc, hid) = CreateTwoDualKeyRig();
        SetVisibleDualKeys(pcsc, hid, includeSecond: false);
        factory.ConnectionFactory = _ => CreateNamedConnection(222, "Rejected");
        var staged = StageDualDevice(factory, info: null, agreedSerial: 111);
        try
        {
            await FinalizeStagedAsync(find, staged, TestContext.Current.CancellationToken);

            Assert.Null(staged.CachedDeviceInfo);
            Assert.Null(staged.DeviceName);
            Assert.Null(staged.SerialNumber);
            Assert.Equal((null, null), staged.PendingDiscoveryEvidence);
            Assert.Equal(1, factory.ConnectCalls(ReaderA));
            Assert.Equal(0, factory.ConnectCalls(OtpA)); // successful but contradictory read stops this attempt.

            factory.ConnectionFactory = _ => CreateNamedConnection(333, "Accepted");
            var accepted = Assert.Single(await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken));
            Assert.Equal(333, accepted.SerialNumber);
            Assert.Equal("Accepted", accepted.DeviceName);
            Assert.Equal(2, factory.ConnectCalls(ReaderA)); // rejected 222 was not cached.
        }
        finally
        {
            find.RetireReadScope();
        }
    }

    [Fact]
    public async Task FinalizeMetadataAsync_CanceledBeforeDescriptorCacheAssignment_PublishesNothingAndClearsStaging()
    {
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        var (find, factory, pcsc, hid) = CreateTwoDualKeyRig();
        SetVisibleDualKeys(pcsc, hid, includeSecond: false);
        factory.ConnectionFactory = _ => CreateNamedConnection(111, "Cached");
        try
        {
            _ = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);
            var staged = StageDualDevice(factory, DeviceNameTests.Create("5.7.0") with { SerialNumber = 111, ReportedName = "Descriptor" }, 111);
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            await cancellation.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => FinalizeStagedAsync(find, staged, cancellation.Token));

            Assert.Null(staged.CachedDeviceInfo);
            Assert.Null(staged.DeviceName);
            Assert.Equal((null, null), staged.PendingDiscoveryEvidence);
            var retained = Assert.Single(await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken));
            Assert.Equal("Cached", retained.DeviceName);
            Assert.Equal(1, factory.TotalConnectCalls);
        }
        finally
        {
            find.RetireReadScope();
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(111)]
    public async Task FinalizeMetadataAsync_UnknownOrAgreeingReadSerial_AcceptsOneWholeObservation(int? reportedSerial)
    {
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        var (find, factory, _, _) = CreateTwoDualKeyRig();
        factory.ConnectionFactory = _ => CreateNamedConnection(reportedSerial, "Whole observation");
        var staged = StageDualDevice(factory, info: null, agreedSerial: 111);
        try
        {
            await FinalizeStagedAsync(find, staged, TestContext.Current.CancellationToken);

            Assert.Equal("Whole observation", staged.DeviceName);
            Assert.Equal(reportedSerial, staged.CachedDeviceInfo?.SerialNumber); // No field splicing.
            Assert.Equal((null, null), staged.PendingDiscoveryEvidence);
            Assert.Equal(1, factory.ConnectCalls(ReaderA));
            Assert.Equal(0, factory.ConnectCalls(OtpA));
        }
        finally
        {
            find.RetireReadScope();
        }
    }

    [Fact]
    public async Task FindAllAsync_FullSparseSuccess_EstablishesBasicNameWithoutEnrichment()
    {
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        var (find, factory, pcsc, hid) = CreateTwoDualKeyRig();
        SetVisibleDualKeys(pcsc, hid, includeSecond: false);
        factory.ConnectionFactory = _ => CreateNamedConnection(null, null, minimal: true);
        try
        {
            var device = Assert.Single(await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken));
            Assert.Equal("YubiKey 5", device.DeviceName);
            Assert.Null(device.SerialNumber);
            Assert.NotNull(device.CachedDeviceInfo);
            Assert.Equal(1, factory.ConnectCalls(ReaderA));
            Assert.Equal(0, factory.ConnectCalls(OtpA));
            Assert.Equal((null, null), Assert.IsType<YubiKeyDevice>(device).PendingDiscoveryEvidence);
        }
        finally
        {
            find.RetireReadScope();
        }
    }

    private static void SetVisibleDualKeys(MutableFindPcscDevices pcsc, MutableFindHidInterfaces hid, bool includeSecond)
    {
        pcsc.Devices = includeSecond ? [new FakePcscDevice(ReaderA), new FakePcscDevice(ReaderB)] : [new FakePcscDevice(ReaderA)];
        hid.Devices = includeSecond
            ? [new FakeHidInterface(0x0405, HidInterfaceType.Otp, OtpA), new FakeHidInterface(0x0405, HidInterfaceType.Otp, OtpB)]
            : [new FakeHidInterface(0x0405, HidInterfaceType.Otp, OtpA)];
    }

    private static bool HasReader(IYubiKey device, string reader) =>
        Assert.IsType<YubiKeyDevice>(device).InterfaceIds.Any(id => id.EndsWith(reader, StringComparison.Ordinal));

    private static YubiKeyDevice StageDualDevice(ScriptedIdentityFactory factory, DeviceInfo? info, int? agreedSerial) =>
        Assert.Single(CompositeDeviceMerger.Merge([
            new(factory.Create(new FakePcscDevice(ReaderA)), ConnectionType.SmartCard, true, 0x0405, agreedSerial, info),
            new(factory.Create(new FakeHidInterface(0x0405, HidInterfaceType.Otp, OtpA)), ConnectionType.HidOtp, true, 0x0405, agreedSerial, null)
        ]));

    private static Task FinalizeStagedAsync(FindYubiKeys finder, YubiKeyDevice device, CancellationToken cancellationToken)
    {
        // Exercise the real captured-epoch finalizer for synthetic grouping-only evidence, without adding
        // a production injection hook or the separately deferred serial-to-identity handoff.
        var evidenceField = typeof(FindYubiKeys).GetField("_evidence", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(evidenceField);
        var finalizer = typeof(FindYubiKeys).GetMethod("FinalizeMetadataAsync", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(finalizer);
        return Assert.IsAssignableFrom<Task>(finalizer.Invoke(finder, [evidenceField.GetValue(finder), device, cancellationToken]));
    }

    private static FakeSmartCardConnection CreateNamedConnection(int? serial, string? name, bool nfc = false, bool minimal = false)
    {
        var fields = new List<Tlv> { new(0x05, [5, 7, 0]) };
        if (!minimal)
        {
            fields.Add(new Tlv(0x04, [1]));
            fields.Add(new Tlv(0x01, [0x02, 0x11]));
        }
        if (serial is { } number)
        {
            Span<byte> bytes = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(bytes, number);
            fields.Add(new Tlv(0x02, bytes));
        }
        if (name is not null)
            fields.Add(new Tlv(0x1B, System.Text.Encoding.UTF8.GetBytes(name)));
        if (nfc)
            fields.Add(new Tlv(0x0D, [1]));
        var encoded = TlvHelper.EncodeAndDisposeList([.. fields]);
        var connection = new FakeSmartCardConnection();
        connection.EnqueueResponse(new byte[] { 0x90, 0x00 });
        byte[] response = [(byte)encoded.Length, .. encoded.Span, 0x90, 0x00];
        connection.EnqueueResponse(response);
        return connection;
    }

    [Fact]
    public async Task FindAllAsync_LaterPageIdentityFailures_DoNotCacheOrPublishPrefixEvidence()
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
            Assert.Null(device.DeviceName);
        });
        Assert.Equal(12, factory.TotalConnectCalls);
        Assert.All(factory.PagedConnections, AssertAllPagesRequested);

        foreach (var name in interfaces)
            factory.PageReads(name, serial: name is ReaderA or OtpA ? 333 : 444, failFinalPage: false);

        var recovered = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);

        Assert.Equal(2, recovered.Count);
        Assert.Contains(recovered, device => device.SerialNumber == 333 && device.CachedDeviceInfo?.ReportedName == "Paged Key");
        Assert.Contains(recovered, device => device.SerialNumber == 444 && device.CachedDeviceInfo?.ReportedName == "Paged Key");
        Assert.All(interfaces, name => Assert.Equal(4, factory.ConnectCalls(name)));
        ((IMonitoredDiscovery)find).Retire();
    }

    [Fact]
    public async Task FindAllAsync_LaterPageMetadataFailure_DoesNotCacheOrPublishPrefixEvidence()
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
        Assert.Null(failed.DeviceName);
        Assert.Equal(1, factory.ConnectCalls(path));
        Assert.All(factory.PagedConnections, AssertAllPagesRequested);
        factory.PageReads(path, serial: 222, failFinalPage: false);

        var recovered = Assert.Single(await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken));

        Assert.Equal(222, recovered.SerialNumber);
        Assert.Equal("Paged Key", recovered.CachedDeviceInfo?.ReportedName);
        Assert.Equal("Paged Key", recovered.DeviceName);
        Assert.Equal(2, factory.ConnectCalls(path));
        ((IMonitoredDiscovery)find).Retire();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FindAllAsync_MetadataStopsAtFirstFullSuccess_WithoutSplicingFailedPrefix(bool failFirst)
    {
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        var factory = new ScriptedIdentityFactory();
        factory.PageReads(TripleReaderA, serial: 111, failFinalPage: failFirst);
        factory.PageReads(TripleOtpA, serial: 222, failFinalPage: false);
        factory.PageReads(TripleFidoA, serial: 333, failFinalPage: false);
        var find = new FindYubiKeys(
            new MutableFindPcscDevices { Devices = [new FakePcscDevice(TripleReaderA)] },
            new MutableFindHidInterfaces
            {
                Devices = [new FakeHidInterface(0x0407, HidInterfaceType.Otp, TripleOtpA),
                    new FakeHidInterface(0x0407, HidInterfaceType.Fido, TripleFidoA)]
            }, factory.Create);

        var device = Assert.Single(await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken));

        Assert.Equal(Triple, device.AvailableConnections);
        Assert.Equal(failFirst ? 222 : 111, device.SerialNumber);
        Assert.Equal("Paged Key", device.CachedDeviceInfo?.ReportedName);
        Assert.Equal("Paged Key", device.DeviceName);
        Assert.Equal(1, factory.ConnectCalls(TripleReaderA));
        Assert.Equal(failFirst ? 1 : 0, factory.ConnectCalls(TripleOtpA));
        Assert.Equal(0, factory.ConnectCalls(TripleFidoA));
        Assert.All(factory.PagedConnections, AssertAllPagesRequested);
        ((IMonitoredDiscovery)find).Retire();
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
                Assert.Null(device.DeviceName);
            }

            Assert.False(held.Disposed.Task.IsCompleted);
            Assert.Throws<UnrecoveredConnectionException>(() => DeviceConnectionRegistry.IsDiscoveryAvailable(interfaceId));
            var recovery = DeviceConnectionRegistry.WaitForRecoveryForTest(interfaceId);
            Assert.False(recovery.IsCompleted);
            Assert.Equal(new byte[] { 0, 1 }, held.RequestedPages);
            held.CompleteLaterPage.TrySetResult(new byte[] { 0, 0x90, 0x00 });
            await held.Disposed.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            await recovery.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
            Assert.True(DeviceConnectionRegistry.IsDiscoveryAvailable(interfaceId));

            // The abandoned operation eventually completed fully, but must not publish or seed a cache.
            factory.ConnectionFactory = null;
            factory.PageReads(path, serial: 222, failFinalPage: false);
            var recovered = Assert.Single(await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken));
            Assert.Equal(222, recovered.SerialNumber);
            Assert.Equal("Paged Key", recovered.CachedDeviceInfo?.ReportedName);
            Assert.Equal(2, factory.ConnectCalls(path));
        }
        finally
        {
            ((IMonitoredDiscovery)find).Retire();
            held.CompleteLaterPage.TrySetResult(new byte[] { 0, 0x90, 0x00 });
            // Drain the detached fake connection even after runner cancellation; never release its lease early.
            _ = await Record.ExceptionAsync(() => scan.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None));
            await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task FindAllAsync_ScriptedIdentityFailure_DeducedIntoAnchoredKey_AndRereadOnNextScan_Pin()
    {
        // Pigeonhole deduction attributes the failed-read interface on scan 1 because it uniquely fills
        // one serial-anchored key's missing slot. The cache contract remains independently observable:
        // failures are not cached, so the failed interface is re-read on the next scan (now with serial
        // evidence), while already-cached interfaces are not re-read.
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        var (find, factory, _, _) = CreateTwoDualKeyRig();
        factory.FailReads(OtpB);

        var scan1 = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);

        Assert.Equal(2, scan1.Count);
        Assert.All(scan1, d => Assert.Equal(Dual, d.AvailableConnections));
        var keyB1 = Assert.Single(scan1, d => d.DeviceId == "ykphysical:222");
        Assert.Contains(
            Assert.IsType<YubiKeyDevice>(keyB1).InterfaceIds,
            id => id.EndsWith(OtpB, StringComparison.Ordinal));

        var otpAConnectsAfterScan1 = factory.ConnectCalls(OtpA);
        var otpBConnectsAfterScan1 = factory.ConnectCalls(OtpB);
        factory.SucceedReads(OtpB, serial: 222);

        var scan2 = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);

        Assert.Equal(2, scan2.Count);
        Assert.All(scan2, d => Assert.Equal(Dual, d.AvailableConnections));
        Assert.Contains(scan2, d => d.DeviceId == "ykphysical:111");
        Assert.Contains(scan2, d => d.DeviceId == "ykphysical:222");

        // Cache behavior: the failed interface was re-read; a previously cached interface was not.
        Assert.True(
            factory.ConnectCalls(OtpB) > otpBConnectsAfterScan1,
            "The failed identity read must be retried on the next scan (failures are not cached).");
        Assert.Equal(otpAConnectsAfterScan1, factory.ConnectCalls(OtpA));
    }
    [Fact]
    public async Task FindAllAsync_InterfaceDisappearance_EvictsIdentityCacheEntries_Pin()
    {
        // Verified premise 2 (eviction PIN): identity-cache entries are evicted when their interface
        // disappears. Scan 3 proves it: key B returns with failing reads, and if its scan-1 identities
        // had survived the absence, key B would still group as ykphysical:222 — instead it splits.
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        var (find, factory, pcsc, hid) = CreateTwoDualKeyRig();

        var scan1 = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);
        Assert.Equal(2, scan1.Count);

        // Key B unplugged: only key A's interfaces remain (PID count drops to 1 → PID merge, no reads).
        pcsc.Devices = [new FakePcscDevice(ReaderA)];
        hid.Devices = [new FakeHidInterface(0x0405, HidInterfaceType.Otp, OtpA)];

        var scan2 = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);
        var lonely = Assert.Single(scan2);
        Assert.Equal(Dual, lonely.AvailableConnections);

        // Key B replugged, but every identity read on it now fails.
        pcsc.Devices = [new FakePcscDevice(ReaderA), new FakePcscDevice(ReaderB)];
        hid.Devices =
        [
            new FakeHidInterface(0x0405, HidInterfaceType.Otp, OtpA),
            new FakeHidInterface(0x0405, HidInterfaceType.Otp, OtpB)
        ];
        factory.FailReads(ReaderB);
        factory.FailReads(OtpB);
        var readerBConnectsBeforeScan3 = factory.ConnectCalls(ReaderB);

        var scan3 = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);

        Assert.Equal(3, scan3.Count);
        var keyA = Assert.Single(scan3, d => Assert.IsType<YubiKeyDevice>(d).InterfaceIds.Count > 1);
        Assert.Equal("ykphysical:111", keyA.DeviceId);
        Assert.Equal(Dual, keyA.AvailableConnections);
        Assert.DoesNotContain(scan3, d => d.DeviceId == "ykphysical:222");
        Assert.True(
            factory.ConnectCalls(ReaderB) > readerBConnectsBeforeScan3,
            "Key B's identity must be re-read after replug: its cache entries were evicted while absent.");
    }

    [Fact]
    public async Task FindAllAsync_PcscReaderRenameBetweenScans_OldEntryMissesAndSuccessfulRereadHeals_Pin()
    {
        // PC/SC reader-name suffixes can change as the reader set
        // changes. The identity cache is keyed by per-interface DeviceId (reader name), so a rename is a
        // cache MISS for the new name (the old entry self-evicts as absent). With a successful re-read
        // under the new name, grouping stays complete — rename costs one re-read, never correctness.
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        var (find, factory, pcsc, _) = CreateTwoDualKeyRig();

        var scan1 = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);
        Assert.Equal(2, scan1.Count);

        pcsc.Devices = [new FakePcscDevice(ReaderARenamed), new FakePcscDevice(ReaderB)];
        factory.SucceedReads(ReaderARenamed, serial: 111);

        var scan2 = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);

        Assert.Equal(2, scan2.Count);
        Assert.All(scan2, d => Assert.Equal(Dual, d.AvailableConnections));
        Assert.Contains(scan2, d => d.DeviceId == "ykphysical:111");
        Assert.Contains(scan2, d => d.DeviceId == "ykphysical:222");
        Assert.Equal(1, factory.ConnectCalls(ReaderARenamed));
    }

    [Fact]
    public async Task FindAllAsync_PcscReaderRenameWithFailingReread_RereadsAndDeducesWithoutStaleServe_Pin()
    {
        // When the re-read under the renamed reader fails, the scan-1 serial cached
        // under the OLD reader name must NOT be served for the new name: the rename is a cache MISS and
        // the re-read is attempted (proven by the connect-count assertion below). With the tier-4
        // deduction the null-serial renamed CCID then uniquely fills key A's only missing slot and is
        // attributed there — reached via deduction over the current scan's evidence, never via a stale
        // cache entry keyed to a vanished DeviceId.
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        var (find, factory, pcsc, _) = CreateTwoDualKeyRig();

        var scan1 = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);
        Assert.Equal(2, scan1.Count);

        pcsc.Devices = [new FakePcscDevice(ReaderARenamed), new FakePcscDevice(ReaderB)];
        factory.FailReads(ReaderARenamed);

        var scan2 = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);

        Assert.Equal(2, scan2.Count);
        Assert.All(scan2, d => Assert.Equal(Dual, d.AvailableConnections));
        var keyA = Assert.Single(scan2, d => d.DeviceId == "ykphysical:111");
        Assert.Contains(
            Assert.IsType<YubiKeyDevice>(keyA).InterfaceIds,
            id => id.EndsWith(ReaderARenamed, StringComparison.Ordinal));
        Assert.True(
            factory.ConnectCalls(ReaderARenamed) > 0,
            "The renamed reader must be re-read (cache keyed by DeviceId cannot carry identity across renames).");
    }

    /// <summary>
    ///     A same-slot swap between scans must not attribute the old key's cached serial to the new key.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The identity cache is keyed by per-interface DeviceId. Its scan-time eviction path runs when
    ///         that interface is observed absent. A swap that completes <em>between</em> scans — key B
    ///         unplugged, a same-model key plugged into the same slot — reuses the same PC/SC reader name
    ///         (slot-derived) and the same HID path, so the interface is never observed absent and
    ///         scan-time eviction never fires. Without hotplug-driven invalidation, the new key inherits
    ///         the old key's serial. The scripted swap below checks invalidation's effect on that cache path.
    ///     </para>
    ///     <para>
    ///         Platform removal and arrival notifications are therefore the invalidation signal when they
    ///         are delivered. <see cref="IMonitoredDiscovery.InvalidateEvidence" /> is what the device monitor
    ///         calls after coalescing transport hints, immediately before the hotplug-triggered scan.
    ///     </para>
    /// </remarks>
    [Fact]
    public async Task FindAllAsync_SameSlotSwapWithTransportActivity_RereadsInsteadOfServingTheOldKeysSerial()
    {
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        var (find, factory, _, _) = CreateTwoDualKeyRig();

        var scan1 = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);
        Assert.Equal(2, scan1.Count);
        Assert.Contains(scan1, d => d.DeviceId == "ykphysical:222");

        // Key B swapped for a same-model key C in the same slot: identical reader name, identical HID
        // path, different physical hardware. Only the firmware answers differently.
        factory.SucceedReads(ReaderB, serial: 333);
        factory.SucceedReads(OtpB, serial: 333);
        var readerBConnectsBeforeScan2 = factory.ConnectCalls(ReaderB);

        // Supply activity explicitly. Native notification delivery is outside this scripted test.
        ((IMonitoredDiscovery)find).InvalidateEvidence(ConnectionType.SmartCard);
        ((IMonitoredDiscovery)find).InvalidateEvidence(ConnectionType.Hid);

        var scan2 = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);

        Assert.Contains(scan2, d => d.DeviceId == "ykphysical:333");
        Assert.DoesNotContain(scan2, d => d.DeviceId == "ykphysical:222");
        Assert.True(
            factory.ConnectCalls(ReaderB) > readerBConnectsBeforeScan2,
            "Transport activity must invalidate cached identity: serving the old key's serial for the " +
            "swapped-in key is key substitution, not a stale cache entry.");
    }

    /// <summary>
    ///     An interface whose identity read fails persistently uses no more than three connect attempts
    ///     in each scan, with no growth across repeated scans.
    /// </summary>
    [Fact]
    public async Task FindAllAsync_PersistentIdentityFailureAcrossScans_PerScanAttemptsStayConstant()
    {
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        var (find, factory, _, _) = CreateTwoDualKeyRig();
        factory.FailReads(OtpB);

        var attemptsPerScan = new List<int>();
        var previous = 0;
        for (var scan = 0; scan < 4; scan++)
        {
            _ = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);
            var total = factory.ConnectCalls(OtpB);
            attemptsPerScan.Add(total - previous);
            previous = total;
        }

        Assert.All(attemptsPerScan, attempts => Assert.Equal(3, attempts));
        Assert.True(
            attemptsPerScan.Distinct().Count() == 1,
            "Per-scan attempt cost under persistent failure must be constant across scans - growth " +
            $"would be an unbounded retry hot loop. Observed: [{string.Join(", ", attemptsPerScan)}].");

        // The healthy sibling interface is read once and then served from cache - persistent failure
        // of one interface never amplifies reads of others.
        var healthyAfterScan1 = factory.ConnectCalls(OtpA);
        _ = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);
        Assert.Equal(healthyAfterScan1, factory.ConnectCalls(OtpA));
    }

    /// <summary>
    ///     The metadata cache is exposed to the same same-slot swap as the identity cache: it is keyed by
    ///     PhysicalIdentityKey (built from reusable interface ids), so without hotplug-driven invalidation
    ///     the swapped-in key would be published with the departed key's serial and capabilities.
    /// </summary>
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

        var scan1 = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);
        Assert.Equal(333, Assert.IsType<YubiKeyDevice>(Assert.Single(scan1)).DeviceInfo?.SerialNumber);
        var connectsAfterScan1 = factory.ConnectCalls(fidoPath);

        // Same-model key swapped into the same slot between scans: identical interface id, different
        // hardware. Only the firmware answers differently.
        factory.SucceedReads(fidoPath, serial: 999);
        ((IMonitoredDiscovery)find).InvalidateEvidence(ConnectionType.Hid);

        var scan2 = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);

        Assert.Equal(999, Assert.IsType<YubiKeyDevice>(Assert.Single(scan2)).DeviceInfo?.SerialNumber);
        Assert.True(
            factory.ConnectCalls(fidoPath) > connectsAfterScan1,
            "Transport activity must invalidate cached metadata: serving the old key's DeviceInfo for the " +
            "swapped-in key is key substitution, not a stale cache entry.");
    }

    /// <summary>
    ///     Invalidation is deliberately NOT scoped per transport: activity on one transport evicts all
    ///     cached evidence, including the other transport's.
    /// </summary>
    /// <remarks>
    ///     A composite key's swap surfaces removal/arrival events on multiple transports, and nothing
    ///     guarantees which arrives first. If eviction were scoped to the event's transport, the first
    ///     event would refresh that transport's evidence while the sibling transport still named the
    ///     departed key — splitting one replacement key into phantom devices built from two keys'
    ///     evidence. Re-reading budgeted identities on the next scan is the price of never mixing them.
    /// </remarks>
    [Fact]
    public async Task InvalidateEvidence_HidOnly_EvictsPcscIdentityEvidenceToo()
    {
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        var (find, factory, _, _) = CreateTwoDualKeyRig();

        var scan1 = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);
        Assert.Equal(2, scan1.Count);
        var readerAConnectsAfterScan1 = factory.ConnectCalls(ReaderA);
        var readerBConnectsAfterScan1 = factory.ConnectCalls(ReaderB);
        var otpAConnectsAfterScan1 = factory.ConnectCalls(OtpA);

        ((IMonitoredDiscovery)find).InvalidateEvidence(ConnectionType.Hid);

        var scan2 = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);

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
    }

    /// <summary>
    ///     A read that STARTED before hotplug activity and COMPLETED after it must not repopulate the
    ///     just-cleared identity cache: later scans would trust the departed key's serial indefinitely.
    /// </summary>
    [Fact]
    public async Task FindAllAsync_TransportActivityWhileIdentityReadsInFlight_DiscardsTheirCacheWrites()
    {
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        var (find, factory, _, _) = CreateTwoDualKeyRig();
        factory.GateReads(ReaderA, serial: 111);
        factory.GateReads(OtpA, serial: 111);
        factory.GateReads(ReaderB, serial: 222);
        factory.GateReads(OtpB, serial: 222);

        IReadOnlyList<IYubiKey> scan1;
        try
        {
            var scanTask = find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);
            Assert.True(
                await AsyncWait.TryWaitUntilAsync(() => factory.TotalConnectCalls >= 1),
                "The identity read never reached a connect; cannot stage the in-flight interleaving.");

            // Hotplug lands while a native identity read is in flight and its siblings await admission.
            ((IMonitoredDiscovery)find).InvalidateEvidence(ConnectionType.SmartCard);
            factory.ReleaseAllGatedReads();

            scan1 = await scanTask;
        }
        finally
        {
            factory.ReleaseAllGatedReads();
            await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        }

        // The admitted read can complete, but retired queued siblings cannot open against old evidence.
        Assert.Contains(scan1, device => device.SerialNumber == 111);
        var readerConnectsAfterScan1 = factory.ConnectCalls(ReaderA);
        foreach (var name in new[] { ReaderA, OtpA, ReaderB, OtpB })
            factory.SucceedReads(name, serial: name is ReaderA or OtpA ? 111 : 222);

        var scan2 = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);

        Assert.Equal(2, scan2.Count);
        Assert.True(
            factory.ConnectCalls(ReaderA) > readerConnectsAfterScan1,
            "Identity reads completing after transport activity must not repopulate the cache: scan 2 " +
            "served the departed hardware's cached identity instead of re-reading.");
    }

    /// <summary>
    ///     Same interleaving for the metadata cache: a best-effort metadata read completing after hotplug
    ///     activity must not repopulate the cache with the departed key's DeviceInfo.
    /// </summary>
    [Fact]
    public async Task FindAllAsync_TransportActivityWhileMetadataReadInFlight_DiscardsItsCacheWrite()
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

        try
        {
            var scanTask = find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);
            Assert.True(
                await AsyncWait.TryWaitUntilAsync(() => factory.TotalConnectCalls >= 1),
                "The metadata read never reached a connect; cannot stage the in-flight interleaving.");

            ((IMonitoredDiscovery)find).InvalidateEvidence(ConnectionType.Hid);
            factory.ReleaseAllGatedReads();

            _ = await scanTask;
        }
        finally
        {
            factory.ReleaseAllGatedReads();
            await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        }

        // The swapped-in hardware answers with a different serial; a retained stale cache entry would
        // publish 333 without re-reading.
        factory.SucceedReads(fidoPath, serial: 999);

        var scan2 = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);

        Assert.Equal(
            999,
            Assert.IsType<YubiKeyDevice>(Assert.Single(scan2)).DeviceInfo?.SerialNumber);
    }

    /// <summary>
    ///     A cached identity is valid only for the configuration it was read under: a PID change on the
    ///     same interface id is a cache miss, not a hit.
    /// </summary>
    /// <remarks>
    ///     On the supported platforms a reconfiguration normally changes the per-interface id too (PC/SC
    ///     reader names and HID paths embed the interface set), which self-evicts. This pins the invariant
    ///     for any id scheme where that does not hold: the PID is part of the evidence's validity, not
    ///     incidental metadata. Both OTP instances force identity reads here; this test does not exercise
    ///     PID validity of the separate best-effort metadata cache.
    /// </remarks>
    [Fact]
    public async Task FindAllAsync_PidChangeOnSameInterfaceId_IsACacheMissNotAHit()
    {
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        var (find, factory, _, hid) = CreateTwoDualKeyRig();

        var scan1 = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);
        Assert.Equal(2, scan1.Count);
        var otpAConnectsAfterScan1 = factory.ConnectCalls(OtpA);
        var otpBConnectsAfterScan1 = factory.ConnectCalls(OtpB);

        // Both keys reconfigured: the OTP interfaces re-enumerate under PID 0x0407 with unchanged ids.
        // Two 0x0407 OTP instances force the serial path, so the cache is consulted under the new PID.
        hid.Devices =
        [
            new FakeHidInterface(0x0407, HidInterfaceType.Otp, OtpA),
            new FakeHidInterface(0x0407, HidInterfaceType.Otp, OtpB)
        ];

        _ = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);

        Assert.True(
            factory.ConnectCalls(OtpA) > otpAConnectsAfterScan1,
            "An identity cached under PID 0x0405 must not be served for the same interface under 0x0407.");
        Assert.True(
            factory.ConnectCalls(OtpB) > otpBConnectsAfterScan1,
            "An identity cached under PID 0x0405 must not be served for the same interface under 0x0407.");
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
    public async Task FindAllAsync_ConsumedIdentityBudget_DoesNotAddMetadataOpenAndRetriesLater()
    {
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        var (find, factory, _, _) = CreateTwoDualKeyRig();
        foreach (var name in new[] { ReaderA, ReaderB, OtpA, OtpB })
            factory.FailReads(name);

        var scan1 = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);

        Assert.Equal(4, scan1.Count);
        Assert.Equal(12, factory.TotalConnectCalls); // three identity attempts per interface; no metadata open

        var scan2 = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);

        Assert.Equal(4, scan2.Count);
        Assert.Equal(24, factory.TotalConnectCalls);
    }

    [Fact]
    [Trait("Category", "RuntimeResilience")]
    public async Task FindAllAsync_SixIdentityReadsAgainstFourWorkerAdmission_WaitForSlotsInsteadOfSkipping()
    {
        // Saturate workers independently: potentially sibling same-PID reads now serialize before worker
        // admission. Identity must still wait (not skip) and eventually identify all six interfaces.
        using var saturation = await DiscoveryWorkerAdmissionCollection.SaturateAsync(TestContext.Current.CancellationToken);
        var (find, factory) = CreateTwoTripleKeyRig();
        factory.GateReads(TripleReaderA, serial: 111);
        factory.GateReads(TripleFidoA, serial: 111);
        factory.GateReads(TripleOtpA, serial: 111);
        factory.GateReads(TripleReaderB, serial: 222);
        factory.GateReads(TripleFidoB, serial: 222);
        factory.GateReads(TripleOtpB, serial: 222);

        IReadOnlyList<IYubiKey> result;
        bool allSixConnected;
        try
        {
            var scanTask = find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);

            Assert.Equal(0, factory.TotalConnectCalls);
            saturation.Dispose();
            Assert.True(await AsyncWait.TryWaitUntilAsync(() => factory.TotalConnectCalls >= 1, TimeSpan.FromSeconds(1)));
            factory.ReleaseAllGatedReads();

            allSixConnected = await AsyncWait.TryWaitUntilAsync(() => factory.TotalConnectCalls >= 6, TimeSpan.FromSeconds(3));
            factory.ReleaseAllGatedReads();

            result = await scanTask;
        }
        finally
        {
            saturation.Dispose();
            factory.ReleaseAllGatedReads();
            await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        }

        Assert.True(
            allSixConnected,
            $"Identity reads must WAIT for a worker slot, not skip: only {factory.TotalConnectCalls} of 6 " +
            "interfaces ever reached a connect (admission saturation skipped the rest).");
        Assert.Equal(2, result.Count);
        Assert.All(result, d => Assert.Equal(Triple, d.AvailableConnections));
        Assert.Contains(result, d => d.DeviceId == "ykphysical:111");
        Assert.Contains(result, d => d.DeviceId == "ykphysical:222");
    }

    [Fact]
    [Trait("Category", "RuntimeResilience")]
    public async Task FindAllAsync_SaturatedWorkersBeyondBudget_IdentityDegradesToNull_BoundPreserved()
    {
        // Hold all four admissions beyond the unchanged 2s identity budget. Neither cohort waiters nor
        // worker waiters may multiply workers; a live finder may finish queued reads after capacity returns.
        using var saturation = await DiscoveryWorkerAdmissionCollection.SaturateAsync(TestContext.Current.CancellationToken);
        var (find, factory) = CreateTwoTripleKeyRig();
        foreach (var name in new[] { TripleReaderA, TripleReaderB, TripleFidoA, TripleOtpA, TripleFidoB, TripleOtpB })
            factory.SucceedReads(name, serial: name is TripleReaderA or TripleFidoA or TripleOtpA ? 111 : 222);

        IReadOnlyList<IYubiKey> result;
        int connectsAtScanEnd;
        bool allSixEventuallyConnected;
        try
        {
            result = await find.FindAllAsync(ConnectionType.All, TestContext.Current.CancellationToken);
            connectsAtScanEnd = factory.TotalConnectCalls;
        }
        finally
        {
            saturation.Dispose();
            allSixEventuallyConnected = await AsyncWait.TryWaitUntilAsync(
                () => factory.TotalConnectCalls >= 6,
                TimeSpan.FromSeconds(5));
            await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        }

        Assert.Equal(6, result.Count);
        Assert.All(result, d => Assert.Single(Assert.IsType<YubiKeyDevice>(d).InterfaceIds));
        Assert.Equal(0, connectsAtScanEnd); // Saturated workers never multiply to serve queued reads.
        Assert.True(
            allSixEventuallyConnected,
            "The excess identity reads must wait for a slot (not skip): they never connected after workers freed.");
    }

    // ---------------------------------------------------------------------------------------------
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

        return (new FindYubiKeys(pcsc, hid, factory.Create), factory, pcsc, hid);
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

        return (new FindYubiKeys(pcsc, hid, factory.Create), factory);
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
                var fields = TlvHelper.EncodeAndDisposeList(new Tlv(0x05, [5, 7, 0]),
                    new Tlv(0x02, [0, 0, 0, 111]), new Tlv(0x1B, "Prefix"u8), new Tlv(0x10, [1]));
                byte[] response = [(byte)fields.Length, .. fields.Span, 0x90, 0x00];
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
    ///     scans within one finder-owned single-flight scope.
    /// </summary>
    private sealed class ScriptedIdentityFactory
    {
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
                var response = BuildDeviceInfoResponse(paged.Serial);
                var extra = TlvHelper.EncodeAndDisposeList(new Tlv(0x1B, "Paged Key"u8), new Tlv(0x10, [3]));
                byte[] firstPage = [(byte)(response[0] + extra.Length), .. response[1..^2], .. extra.Span, 0x90, 0x00];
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

        private static byte[] BuildDeviceInfoResponse(int serial)
        {
            var serialBytes = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(serialBytes, serial);

            // Required device-info TLV set (mirrors DeviceInfoReaderTests) with a parametrized serial (0x02).
            var encoded = TlvHelper.EncodeAndDisposeList(
            [
                new Tlv(0x0A, [0x00]),
                new Tlv(0x04, [(byte)FormFactor.UsbAKeychain]),
                new Tlv(0x18, [0x00]),
                new Tlv(0x03, [0x00, 0x01]),
                new Tlv(0x01, [0x00, 0x01]),
                new Tlv(0x0E, [0x00]),
                new Tlv(0x0D, [0x00]),
                new Tlv(0x14, [0x00]),
                new Tlv(0x15, [0x00]),
                new Tlv(0x06, [0x00, 0x00]),
                new Tlv(0x07, [0x2A]),
                new Tlv(0x08, [0x00]),
                new Tlv(0x05, [0x05, 0x07, 0x02]),
                new Tlv(0x02, serialBytes)
            ]);

            var response = new byte[encoded.Length + 3];
            response[0] = (byte)encoded.Length;
            encoded.Span.CopyTo(response.AsSpan(1));
            response[^2] = 0x90;
            response[^1] = 0x00;
            return response;
        }
    }

    private sealed class ScriptedYubiKey(
        string deviceId,
        string name,
        ConnectionType connection,
        ScriptedIdentityFactory owner) : IYubiKeyConnectionSlot, IDiscoveryConnectionProvider
    {
        public string InterfaceId { get; } = deviceId;

        public ConnectionType ConnectionType { get; } = connection;

        public Task<IConnection> OpenRawConnectionAsync(
            ConnectionType connectionType,
            CancellationToken cancellationToken) =>
            owner.ConnectFor(name);

        Task<IConnection> IDiscoveryConnectionProvider.ConnectForDiscoveryAsync(
            ConnectionType connectionType,
            CancellationToken cancellationToken) =>
            OpenRawConnectionAsync(connectionType, cancellationToken);
    }
}