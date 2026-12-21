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

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Native.Desktop.SCard;
using Yubico.YubiKit.Core.Transports.Hid;
using Yubico.YubiKit.Core.Transports.SmartCard;
using Yubico.YubiKit.Core.UnitTests.Devices;
using Yubico.YubiKit.Core.UnitTests.Infrastructure;

namespace Yubico.YubiKit.Core.UnitTests.Transports.SmartCard;

[Collection(DiscoveryWorkerAdmissionCollection.Name)]
public class FindPcscDevicesTests
{
    // Reference the product constant rather than copying the string: a copy stops matching silently if the
    // wording changes, which would leave this test asserting nothing useful.
    private const string SaturatedMessage = FindPcscDevices.WorkerSaturationMessage;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Category", "RuntimeResilience")]
    public async Task Monitor_DiscardedScan_UsesPublishedReadersOnServiceFailure(bool hasPublishedReader)
    {
        var token = TestContext.Current.CancellationToken;
        var rig = new FindYubiKeysScopeTests.ScopeRig();
        var api = new StatusBlockingSCardApi("Yubico YubiKey OTP+FIDO+CCID");
        var finder = new FindYubiKeys(new FindPcscDevices(NullLogger<FindPcscDevices>.Instance, api), null,
            d => new MetadataSlot(rig, d.ReaderName), ConnectionType.SmartCard);
        var feed = new DeviceChangeFeed();
        async Task ScanAsync(bool hasReader, bool discard)
        {
            api.ListResult = hasReader ? ErrorCode.SCARD_S_SUCCESS : ErrorCode.SCARD_E_NO_READERS_AVAILABLE;
            var (generation, scan) = feed.BeginScan();
            var rows = await finder.ScanAsync(scan, token);
            Assert.Equal(hasReader ? 1 : 0, rows.Count);
            if (discard)
                feed.Invalidate();
            Assert.Equal(!discard, feed.TryPublish(generation, scan, rows, token));
        }

        await ScanAsync(hasPublishedReader, discard: false);
        await ScanAsync(!hasPublishedReader, discard: true);
        api.EstablishResult = ErrorCode.SCARD_E_NO_SERVICE;
        var candidate = feed.BeginScan().Scan;
        if (hasPublishedReader)
            await Assert.ThrowsAsync<SCardException>(() => finder.ScanAsync(candidate, token));
        else
            Assert.Empty(await finder.ScanAsync(candidate, token));
        feed.Complete();
    }

    [Fact]
    [Trait("Category", "RuntimeResilience")]
    public async Task LinuxCandidate_ReaderListFailureCannotBePublishedAsFinalRemoval()
    {
        var token = TestContext.Current.CancellationToken;
        var rig = new FindYubiKeysScopeTests.ScopeRig();
        var api = new StatusBlockingSCardApi("Yubico YubiKey OTP+FIDO+CCID");
        IMonitoredDiscovery monitored = new FindYubiKeys(
            new FindPcscDevices(NullLogger<FindPcscDevices>.Instance, api), null,
            d => new MetadataSlot(rig, d.ReaderName), ConnectionType.SmartCard);
        Assert.Single(await monitored.ScanAsync(new SequentialDiscovery(), token));
        api.ListResult = ErrorCode.SCARD_E_NO_SERVICE;
        await Assert.ThrowsAsync<SCardException>(() => monitored.ScanAsync(new SequentialDiscovery(), token));
        Assert.True(api.LastContext?.IsClosed);
        api.ListResult = ErrorCode.SCARD_E_NO_READERS_AVAILABLE;
        Assert.Empty(await monitored.ScanAsync(new SequentialDiscovery(), token));
        Assert.True(api.LastContext?.IsClosed);
    }

    [Fact]
    [Trait("Category", "RuntimeResilience")]
    public async Task FindAllAsync_SaturatedWorkerAdmission_ThrowsTransientFailureWithoutStartingNativeScan()
    {
        var api = new StatusBlockingSCardApi("Yubico YubiKey OTP+FIDO+CCID");
        var finder = new FindPcscDevices(NullLogger<FindPcscDevices>.Instance, api);
        using var saturation = await DiscoveryWorkerAdmissionCollection.SaturateAsync(
            TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            finder.FindAllAsync(TestContext.Current.CancellationToken));

        Assert.Equal(SaturatedMessage, exception.Message);
        Assert.Equal(0, api.EstablishContextCalls);
    }

    [Fact]
    [Trait("Category", "RuntimeResilience")]
    public async Task ListenerScan_SaturatedPcscAdmission_PreservesSnapshotWithoutRemovalEvent()
    {
        var rig = new FindYubiKeysScopeTests.ScopeRig();
        var api = new StatusBlockingSCardApi("Yubico YubiKey OTP+FIDO+CCID");
        var hidCalls = 0;
        var finder = new FindYubiKeys(
            new FindPcscDevices(NullLogger<FindPcscDevices>.Instance, api),
            new FindHidInterfaces(NullLogger<FindHidInterfaces>.Instance, () =>
            {
                Interlocked.Increment(ref hidCalls);
                return [];
            }),
            device => new MetadataSlot(rig, device.ReaderName), topologyResolver: rig);
        var hid = new OwnedMonitorFixture.FakeDeviceChangeListener();
        var smartCard = new OwnedMonitorFixture.FakeDeviceChangeListener();
        var clock = new ObservedTimeProvider();
        var interval = TimeSpan.FromHours(1);
        await using var monitor = await YubiKeyMonitor.CreateAsync(finder,
            [new(ConnectionType.Hid, () => hid), new(ConnectionType.SmartCard, () => smartCard)],
            interval, clock, TestContext.Current.CancellationToken);
        var existingDevice = Assert.Single(await DeviceChangeWatcher.ReadSnapshotAsync(monitor.WatchAsync, TestContext.Current.CancellationToken));
        Assert.Equal(111, existingDevice.SerialNumber);
        await using var watcher = await DeviceChangeWatcher.StartAsync(monitor.WatchAsync, TestContext.Current.CancellationToken);
        await watcher.WaitForCountAsync(1, "Initial replay missing", TestContext.Current.CancellationToken);
        var nativeCalls = api.EstablishContextCalls;
        Assert.True(nativeCalls > 0);
        Assert.Equal(1, hidCalls);

        using (await DiscoveryWorkerAdmissionCollection.SaturateAsync(TestContext.Current.CancellationToken))
        {
            smartCard.Raise();
            await clock.WaitForTimerAsync(interval);
            await clock.WaitForTimerAsync(RescanScheduler.QuietPeriod);
            clock.Advance(RescanScheduler.QuietPeriod);
            // Failed scans do not publish a revision. The next interval timer proves the attempt ended.
            await clock.WaitForTimerAsync(interval);
            await OwnedMonitorFixture.WaitForRevisionAsync(monitor, 1, TestContext.Current.CancellationToken);
            Assert.Same(existingDevice, Assert.Single(await DeviceChangeWatcher.ReadSnapshotAsync(monitor.WatchAsync, TestContext.Current.CancellationToken)));
            Assert.Equal(nativeCalls, api.EstablishContextCalls);
            Assert.Equal(1, hidCalls);
        }

        // The next real hint retries successfully once capacity returns, retaining the published object.
        smartCard.Raise();
        await clock.WaitForTimerAsync(RescanScheduler.QuietPeriod);
        clock.Advance(RescanScheduler.QuietPeriod);
        await OwnedMonitorFixture.WaitForRevisionAsync(monitor, 2, TestContext.Current.CancellationToken);
        Assert.True(api.EstablishContextCalls > nativeCalls);
        Assert.Equal(2, hidCalls);
        Assert.Same(existingDevice, Assert.Single(await DeviceChangeWatcher.ReadSnapshotAsync(monitor.WatchAsync, TestContext.Current.CancellationToken)));
        await monitor.DisposeAsync();
        await watcher.Completion.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.True(watcher.EndedNormally);
        Assert.All(watcher.Events.Skip(1), change =>
            Assert.Same(existingDevice, Assert.IsType<DeviceUpdated>(change).Device));
    }

    [Fact]
    [Trait("Category", "RuntimeResilience")]
    public async Task FindAllAsync_RecognizedUsbYubiKeyReaders_DoNotQueryCardStatus()
    {
        var api = new StatusBlockingSCardApi(
            "Yubico YubiKey OTP+FIDO+CCID",
            "Yubico YubiKey OTP+FIDO+CCID 01",
            "yubico yubikey neo otp+ccid 00 00",
            "Yubico YubiKey U2F+CCID 0",
            "Yubico YubiKey CCID");
        var finder = new FindPcscDevices(NullLogger<FindPcscDevices>.Instance, api);

        var devices = await finder.FindAllAsync(TestContext.Current.CancellationToken);

        Assert.Equal(5, devices.Count);
        Assert.Equal(0, api.StatusChangeCalls);
        Assert.All(devices, device =>
        {
            Assert.Null(device.Atr);
            Assert.Equal(PscsConnectionKind.Usb, device.Kind);
        });
    }

    [Fact]
    public async Task FindAllAsync_DuplicatedReaderName_PublishesOneDeviceAndWarns()
    {
        var api = new StatusBlockingSCardApi(
            "Yubico YubiKey OTP+FIDO+CCID 00 00",
            "Yubico YubiKey OTP+FIDO+CCID 00 00");
        var logger = new RecordingLogger();
        var finder = new FindPcscDevices(logger, api);

        var devices = await finder.FindAllAsync(TestContext.Current.CancellationToken);

        Assert.Equal("Yubico YubiKey OTP+FIDO+CCID 00 00", Assert.Single(devices).ReaderName);
        var warning = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains("1 duplicate reader name", warning.Message);
    }

    [Fact]
    public async Task FindAllAsync_UnrecognizedReader_StillQueriesCardStatus()
    {
        var api = new StatusBlockingSCardApi("Generic NFC Reader");
        var finder = new FindPcscDevices(NullLogger<FindPcscDevices>.Instance, api);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            finder.FindAllAsync(TestContext.Current.CancellationToken));

        Assert.Equal(1, api.StatusChangeCalls);
    }

    [Theory]
    [InlineData("Yubico YubiKey OTP")]
    [InlineData("Yubico YubiKey FIDO 00 00")]
    [InlineData("Yubico YubiKey 00 00")]
    [InlineData("Generic CCID Reader")]
    public async Task FindAllAsync_ReaderWithoutBothMarkers_StillQueriesCardStatus(string reader)
    {
        var api = new StatusBlockingSCardApi(reader);
        var finder = new FindPcscDevices(NullLogger<FindPcscDevices>.Instance, api);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            finder.FindAllAsync(TestContext.Current.CancellationToken));

        Assert.Equal(1, api.StatusChangeCalls);
        Assert.Equal([reader], api.StatusReaderNames);
    }

    [Fact]
    public async Task FindAllAsync_MixedReaders_BypassesOnlySmartCardCapableIntegratedUsbReader()
    {
        var api = new StatusBlockingSCardApi(
            "Yubico YubiKey OTP+FIDO+CCID",
            "Yubico YubiKey OTP",
            "Generic NFC Reader");
        var finder = new FindPcscDevices(NullLogger<FindPcscDevices>.Instance, api);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            finder.FindAllAsync(TestContext.Current.CancellationToken));

        Assert.Equal(1, api.StatusChangeCalls);
        Assert.Equal(["Yubico YubiKey OTP", "Generic NFC Reader"], api.StatusReaderNames);
    }

    [Theory]
    [InlineData(ErrorCode.SCARD_E_NO_READERS_AVAILABLE)]
    [InlineData(ErrorCode.SCARD_S_SUCCESS)]
    [Trait("Category", "RuntimeResilience")]
    public async Task FindAllAsync_WithoutListedReaders_ReleasesContextAndReturnsEmpty(uint listResult)
    {
        using var context = new CountingSCardContext();
        var api = new StatusBlockingSCardApi { Context = context, ListResult = listResult };
        var finder = new FindPcscDevices(NullLogger<FindPcscDevices>.Instance, api);

        Assert.Empty(await finder.FindAllAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, api.StatusChangeCalls);
        Assert.Equal(1, context.ReleaseAttempts);
    }

    [Fact]
    [Trait("Category", "RuntimeResilience")]
    public async Task FindAllAsync_ListThrows_ReleasesContextAndPreservesException()
    {
        using var context = new CountingSCardContext();
        var failure = new InvalidOperationException("Injected reader-list failure.");
        var api = new StatusBlockingSCardApi { Context = context, OnList = () => throw failure };
        var finder = new FindPcscDevices(NullLogger<FindPcscDevices>.Instance, api);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => finder.FindAllAsync(TestContext.Current.CancellationToken));

        Assert.Same(failure, exception);
        Assert.Equal(1, context.ReleaseAttempts);
    }

    [Fact]
    [Trait("Category", "RuntimeResilience")]
    public async Task FindAllAsync_DuplicateWarningThrows_ReleasesContextAndPreservesException()
    {
        const string readerName = "Yubico YubiKey OTP+FIDO+CCID";
        using var context = new CountingSCardContext();
        var failure = new InvalidOperationException("Injected duplicate-reader warning failure.");
        var api = new StatusBlockingSCardApi(readerName, readerName) { Context = context };
        var finder = new FindPcscDevices(new RecordingLogger(failure), api);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => finder.FindAllAsync(TestContext.Current.CancellationToken));

        Assert.Same(failure, exception);
        Assert.Equal(1, context.ReleaseAttempts);
    }

    [Fact]
    [Trait("Category", "RuntimeResilience")]
    public async Task FindAllAsync_ListHeld_KeepsContextUntilEnumerationCompletes()
    {
        const string readerName = "Yubico YubiKey OTP+FIDO+CCID";
        using var context = new CountingSCardContext();
        var cancellationToken = TestContext.Current.CancellationToken;
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var releaseList = new ManualResetEventSlim();
        var api = new StatusBlockingSCardApi(readerName)
        {
            Context = context,
            OnList = () =>
            {
                entered.SetResult();
                if (!releaseList.Wait(TimeSpan.FromSeconds(10), cancellationToken))
                    throw new TimeoutException("The test did not release its reader-list call.");
                Assert.Equal(0, context.ReleaseAttempts);
            }
        };
        var finder = new FindPcscDevices(NullLogger<FindPcscDevices>.Instance, api);
        var scan = finder.FindAllAsync(caller.Token);
        IReadOnlyList<IPcscDevice> devices;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
            caller.Cancel();
            Assert.False(scan.IsCompleted);
            Assert.Equal(0, context.ReleaseAttempts);
        }
        finally
        {
            releaseList.Set();
            // Join the fake call before disposing its gate or context, even if an assertion fails.
            devices = await scan;
        }

        Assert.Equal(readerName, Assert.Single(devices).ReaderName);
        Assert.Equal(0, api.StatusChangeCalls);
        Assert.Equal(1, context.ReleaseAttempts);
    }

    private sealed class CountingSCardContext() : SCardContext(new IntPtr(1))
    {
        private int _releaseAttempts;

        public int ReleaseAttempts => Volatile.Read(ref _releaseAttempts);

        protected override bool ReleaseHandle()
        {
            Interlocked.Increment(ref _releaseAttempts);
            return true;
        }
    }

    private sealed class StatusBlockingSCardApi(params string[] readerNames) : ISCardApi
    {
        public SCardContext? Context { get; init; }

        public Action? OnList { get; init; }

        public uint ListResult { get; set; } = ErrorCode.SCARD_S_SUCCESS;
        public uint EstablishResult { get; set; } = ErrorCode.SCARD_S_SUCCESS;
        public SCardContext? LastContext { get; private set; }
        public int EstablishContextCalls { get; private set; }

        public int StatusChangeCalls { get; private set; }

        public IReadOnlyList<string> StatusReaderNames { get; private set; } = [];

        public uint SCardEstablishContext(SCARD_SCOPE scope, out SCardContext context)
        {
            EstablishContextCalls++;
            context = Context ?? new SCardContext();
            LastContext = context;
            return EstablishResult;
        }

        public uint SCardListReaders(SCardContext context, string[]? groups, out string[] names)
        {
            OnList?.Invoke();
            names = readerNames;
            return ListResult;
        }

        public uint SCardGetStatusChange(
            SCardContext context,
            int timeout,
            SCARD_READER_STATE[] readerStates,
            int readerStatesCount)
        {
            StatusChangeCalls++;
            StatusReaderNames = readerStates.Select(state => state.GetReaderName()).ToList();
            throw new InvalidOperationException("A recognized USB YubiKey reader must not query card status.");
        }

        public uint SCardCancel(SCardContext context) => ErrorCode.SCARD_S_SUCCESS;
    }

    private sealed class RecordingLogger(Exception? warningFailure = null) : ILogger<FindPcscDevices>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning && warningFailure is not null)
                throw warningFailure;

            Entries.Add((logLevel, formatter(state, exception)));
        }
    }

    private sealed class MetadataSlot(FindYubiKeysScopeTests.ScopeRig rig, string name)
        : IYubiKeyConnectionSlot
    {
        public string InterfaceId => rig.InterfaceId(name);
        public ConnectionType ConnectionType => ConnectionType.SmartCard;
        public Task<IConnection> OpenRawConnectionAsync(ConnectionType connectionType, CancellationToken cancellationToken) =>
            Task.FromResult<IConnection>(rig.CreateIdentityConnection(111));
    }
}