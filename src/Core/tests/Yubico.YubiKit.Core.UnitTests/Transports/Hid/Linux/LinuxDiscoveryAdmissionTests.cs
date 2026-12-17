// Copyright 2026 Yubico AB
// Licensed under the Apache License, Version 2.0 (the "License").

using System.Runtime.Versioning;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.UnitTests.Devices;
using Yubico.YubiKit.Core.UnitTests.Transports.SmartCard.Fakes;
using FidoApi = Yubico.YubiKit.Core.UnitTests.Transports.Hid.Linux.LinuxFidoHidConnectionTests.ReportApi;
using OtpApi = Yubico.YubiKit.Core.UnitTests.Transports.Hid.Linux.LinuxOtpHidConnectionTests.ReportApi;
using Reactor = Yubico.YubiKit.Core.UnitTests.Transports.Hid.Linux.LinuxFidoHidConnectionTests.Reactor;

namespace Yubico.YubiKit.Core.UnitTests.Transports.Hid.Linux;

[SupportedOSPlatform("linux")]
[Collection(DiscoveryWorkerAdmissionCollection.Name)]
public class LinuxDiscoveryAdmissionTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public Task FidoDirect_TimeoutKeepsPhysicalClaimThroughOpenAndClose() =>
        RunHeldOpenProbeAsync(false, false, false, 0, nameof(FidoDirect_TimeoutKeepsPhysicalClaimThroughOpenAndClose));

    [Fact]
    public Task FidoComposite_CanceledWaitKeepsPhysicalClaimUntilEintrClose() =>
        RunHeldOpenProbeAsync(false, true, true, 4, nameof(FidoComposite_CanceledWaitKeepsPhysicalClaimUntilEintrClose));

    [Fact]
    public Task OtpDirect_CanceledWaitKeepsPhysicalClaimUntilEioClose() =>
        RunHeldOpenProbeAsync(true, false, true, 5, nameof(OtpDirect_CanceledWaitKeepsPhysicalClaimUntilEioClose));

    [Fact]
    public Task OtpComposite_TimeoutKeepsPhysicalClaimThroughOpenAndClose() =>
        RunHeldOpenProbeAsync(true, true, false, 0, nameof(OtpComposite_TimeoutKeepsPhysicalClaimThroughOpenAndClose));

    private static Task RunHeldOpenProbeAsync(bool otp, bool composite, bool cancel, int closeError, string methodName) =>
        // A failed barrier watchdog must not quarantine a physical claim in the parent runner either.
        PcscIsolatedProbe.RunAsync($"linux-discovery-held-{otp}-{composite}", typeof(LinuxDiscoveryAdmissionTests), methodName,
            () => AssertHeldOpenAsync(otp, composite, cancel, closeError));

    private static async Task AssertHeldOpenAsync(
        bool otp, bool composite, bool cancel, int closeError)
    {
        using var openEntered = new ManualResetEventSlim();
        using var releaseOpen = new ManualResetEventSlim();
        using var closeEntered = new ManualResetEventSlim();
        using var releaseClose = new ManualResetEventSlim();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var fido = new FidoApi { MetadataError = new IOException("Metadata after open"), CloseError = closeError };
        var keyboard = new OtpApi { GetError = new IOException("Report after open"), CloseError = closeError };
        // These native-seam barriers outlive caller/runner cancellation until finally releases them.
        // The child-process watchdog isolates even a failed barrier or unproven fake close.
        void before(string operation)
        {
            if (operation == "open")
            {
                openEntered.Set();
                if (!releaseOpen.Wait(TimeSpan.FromSeconds(10), CancellationToken.None)) throw new TimeoutException("Open not released.");
            }
            else if (operation == "close")
            {
                closeEntered.Set();
                if (!releaseClose.Wait(TimeSpan.FromSeconds(10), CancellationToken.None)) throw new TimeoutException("Close not released.");
            }
        }
        fido.Before = keyboard.Before = before;
        var slot = LinuxHidRoutingTests.Slot(otp, otp ? keyboard : fido, new Reactor());
        var device = LinuxHidRoutingTests.Device(otp ? null : slot, otp ? slot : null);
        Task recovery = Task.CompletedTask;
        var read = composite
            ? DiscoveryProbe.ReadAsync(device, slot.ConnectionType,
                cancel ? TimeSpan.FromSeconds(5) : TimeSpan.FromMilliseconds(100), cancellation.Token, DiscoveryProbe.Broad)
            : DiscoveryProbe.ReadAsync(slot, slot.ConnectionType,
                cancel ? TimeSpan.FromSeconds(5) : TimeSpan.FromMilliseconds(100), cancellation.Token, DiscoveryProbe.Broad);
        try
        {
            Assert.True(openEntered.Wait(TimeSpan.FromSeconds(5), Token));
            DiscoveryProbe.AssertSiblingBusy();
            if (cancel)
            {
                await cancellation.CancelAsync();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
            }
            else
            {
                await Assert.ThrowsAsync<TimeoutException>(() => read);
            }

            recovery = DeviceConnectionRegistry.WaitForRecoveryForTest(slot.InterfaceId);
            Assert.False(recovery.IsCompleted);
            DiscoveryProbe.AssertSiblingQuarantined();
            releaseOpen.Set();
            Assert.True(closeEntered.Wait(TimeSpan.FromSeconds(5), Token));
            Assert.False(recovery.IsCompleted);
            DiscoveryProbe.AssertSiblingQuarantined();
            Assert.Throws<UnrecoveredConnectionException>(() => DeviceConnectionRegistry.TryAcquireDiscovery(slot.InterfaceId));

            releaseClose.Set();
            await recovery.WaitAsync(TimeSpan.FromSeconds(5), Token);
            DiscoveryProbe.AssertSiblingFree();
            Assert.False(DeviceConnectionRegistry.IsInUse(slot.InterfaceId));
            Assert.Equal(1, otp ? keyboard.Closes : fido.Closes);
        }
        finally
        {
            releaseOpen.Set();
            releaseClose.Set();
            await cancellation.CancelAsync();
            // Keep barriers alive until detached native cleanup has drained,
            // even after runner cancellation. Every cleanup wait has a finite watchdog.
            _ = await Record.ExceptionAsync(() => read.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None));
            await recovery.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
            await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(CancellationToken.None);
        }
    }

    [Fact]
    public Task FidoRead_FailedRemovalKeepsPhysicalClaimThroughActualQuiescenceAndClose() =>
        PcscIsolatedProbe.RunAsync("linux-discovery-held-quiescence", typeof(LinuxDiscoveryAdmissionTests),
            nameof(FidoRead_FailedRemovalKeepsPhysicalClaimThroughActualQuiescenceAndClose), AssertHeldQuiescenceAsync);

    private static async Task AssertHeldQuiescenceAsync()
    {
        using var closeEntered = new ManualResetEventSlim();
        using var releaseClose = new ManualResetEventSlim();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var api = new FidoApi { WriteError = new IOException("INIT write failed") };
        var reactor = new Reactor { HoldDrain = true, RemovalError = new IOException("Removal wake failed") };
        api.Before = operation =>
        {
            if (operation != "close") return;
            closeEntered.Set();
            // Native-seam teardown must wait for finally's release even after runner cancellation.
            if (!releaseClose.Wait(TimeSpan.FromSeconds(10), CancellationToken.None)) throw new TimeoutException("Close not released.");
        };
        var slot = LinuxHidRoutingTests.Slot(false, api, reactor);
        var read = DiscoveryProbe.ReadAsync(slot, slot.ConnectionType,
            TimeSpan.FromMilliseconds(100), cancellation.Token, DiscoveryProbe.Broad);
        try
        {
            await reactor.Removal.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
            await Assert.ThrowsAsync<TimeoutException>(() => read);
            DiscoveryProbe.AssertSiblingQuarantined();
            Assert.Equal(0, api.Closes);
            Assert.Equal(0, reactor.ReferenceReleases);
            reactor.Drain.TrySetResult();
            Assert.True(closeEntered.Wait(TimeSpan.FromSeconds(5), Token));
            Assert.Equal(1, reactor.ReferenceReleases);
            DiscoveryProbe.AssertSiblingQuarantined();
            Assert.Throws<UnrecoveredConnectionException>(() => DeviceConnectionRegistry.TryAcquireDiscovery(slot.InterfaceId));

            releaseClose.Set();
            await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(Token);
            DiscoveryProbe.AssertSiblingFree();
            Assert.False(DeviceConnectionRegistry.IsInUse(slot.InterfaceId));
            Assert.Equal(1, api.Closes);
        }
        finally
        {
            reactor.Drain.TrySetResult();
            releaseClose.Set();
            await cancellation.CancelAsync();
            // Actual drain and checked close must finish before the fake barriers are disposed,
            // including runner cancellation. Do not turn a watchdog into native release evidence.
            _ = await Record.ExceptionAsync(() => read.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None));
            await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(CancellationToken.None);
        }
    }

    [Fact]
    public Task FidoDirect_UnprovenCloseQuarantinesPhysicalClaim() =>
        RunQuarantineProbeAsync(false, false, nameof(FidoDirect_UnprovenCloseQuarantinesPhysicalClaim));

    [Fact]
    public Task FidoComposite_UnprovenCloseQuarantinesPhysicalClaim() =>
        RunQuarantineProbeAsync(false, true, nameof(FidoComposite_UnprovenCloseQuarantinesPhysicalClaim));

    [Fact]
    public Task OtpDirect_UnprovenCloseQuarantinesPhysicalClaim() =>
        RunQuarantineProbeAsync(true, false, nameof(OtpDirect_UnprovenCloseQuarantinesPhysicalClaim));

    [Fact]
    public Task OtpComposite_UnprovenCloseQuarantinesPhysicalClaim() =>
        RunQuarantineProbeAsync(true, true, nameof(OtpComposite_UnprovenCloseQuarantinesPhysicalClaim));

    private static Task RunQuarantineProbeAsync(bool otp, bool composite, string methodName) =>
        // Isolate unproven release from the rest of the test process.
        PcscIsolatedProbe.RunAsync($"linux-discovery-{otp}-{composite}", typeof(LinuxDiscoveryAdmissionTests), methodName,
            () => AssertQuarantineAsync(otp, composite));

    private static async Task AssertQuarantineAsync(bool otp, bool composite)
    {
        var fido = new FidoApi { MetadataError = new IOException("Metadata after open"), CloseError = 9 };
        var keyboard = new OtpApi { GetError = new IOException("Report after open"), CloseError = 9 };
        var slot = LinuxHidRoutingTests.Slot(otp, otp ? keyboard : fido, new Reactor());
        var device = LinuxHidRoutingTests.Device(otp ? null : slot, otp ? slot : null);
        var read = composite
            ? DiscoveryProbe.ReadAsync(device, slot.ConnectionType,
                TimeSpan.FromSeconds(5), Token, DiscoveryProbe.Broad)
            : DiscoveryProbe.ReadAsync(slot, slot.ConnectionType,
                TimeSpan.FromSeconds(5), Token, DiscoveryProbe.Broad);
        if (otp)
        {
            await Assert.ThrowsAsync<UnrecoveredConnectionException>(() => read);
        }
        else
        {
            var failure = await Assert.ThrowsAsync<AggregateException>(() => read);
            Assert.IsType<IOException>(failure.InnerExceptions[0]);
            Assert.IsType<UnrecoveredConnectionException>(failure.InnerExceptions[1]);
        }

        DiscoveryProbe.AssertSiblingQuarantined();
        Assert.Throws<UnrecoveredConnectionException>(() => DeviceConnectionRegistry.TryAcquireDiscovery(slot.InterfaceId));
        Assert.False(DeviceConnectionRegistry.WaitForRecoveryForTest(slot.InterfaceId).IsCompleted);
        Assert.Equal(1, otp ? keyboard.Closes : fido.Closes);
        using var unrelated = DeviceConnectionRegistry.TryAcquireDiscovery("nfc-reader");
        Assert.NotNull(unrelated);
    }
}