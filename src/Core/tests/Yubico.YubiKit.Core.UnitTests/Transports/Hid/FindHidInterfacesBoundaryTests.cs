using Microsoft.Extensions.Logging.Abstractions;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Transports.Hid;
using Yubico.YubiKit.Core.UnitTests.Devices;

namespace Yubico.YubiKit.Core.UnitTests.Transports.Hid;

[Collection(DiscoveryWorkerAdmissionCollection.Name)]
public class FindHidInterfacesBoundaryTests
{
    [Fact]
    [Trait("Category", "RuntimeResilience")]
    public async Task FreshFinders_AbandonedHidEnumerations_HoldCapacityUntilNativeReturn()
    {
        var token = TestContext.Current.CancellationToken;
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(token);
        const int limit = DiscoveryWorkerAdmission.MaximumConcurrentWorkers;
        using var release = new ManualResetEventSlim();
        var calls = 0;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var discovery = new YubiKeyDiscovery(scope => new FindYubiKeys(null,
            new FindHidInterfaces(NullLogger<FindHidInterfaces>.Instance, () =>
            {
                var count = Interlocked.Increment(ref calls);
                entered.TrySetResult();
                if (count <= limit && !release.Wait(TimeSpan.FromSeconds(15)))
                    throw new TimeoutException("Enumeration gate was not released.");
                return [];
            }), _ => throw new InvalidOperationException(), scope));
        try
        {
            for (var i = 0; i < limit; i++)
            {
                entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
                using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
                var scan = discovery.FindAllAsync(ConnectionType.Hid, stop.Token);
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(3), token);
                stop.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scan);
            }
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                discovery.FindAllAsync(ConnectionType.Hid, token).WaitAsync(TimeSpan.FromSeconds(1), token));
        }
        finally
        {
            release.Set();
            await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(token);
        }
        Assert.Equal(limit, calls);
        Assert.Empty(await discovery.FindAllAsync(ConnectionType.Hid, token));
        Assert.Equal(limit + 1, calls);
    }

    [Fact]
    public async Task PreCancelledScanDoesNotSubmitEnumeration()
    {
        var calls = 0;
        var finder = new FindHidInterfaces(NullLogger<FindHidInterfaces>.Instance, () =>
        {
            Interlocked.Increment(ref calls);
            return [];
        });
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => finder.FindAllAsync(cancellation.Token));
        Assert.Equal(0, Volatile.Read(ref calls));
    }

    [Fact]
    public async Task WithheldScanReturnsPendingWithoutBlockingInvocationAndCancellationWaitsForEnumeration()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var calls = 0;
        var resourceHeld = 0;
        var finder = new FindHidInterfaces(NullLogger<FindHidInterfaces>.Instance, () =>
        {
            Interlocked.Increment(ref calls);
            Interlocked.Exchange(ref resourceHeld, 1);
            entered.Set();
            try
            {
                if (!release.Wait(TimeSpan.FromSeconds(10)))
                    throw new TimeoutException("Enumeration gate was not released.");
                return [];
            }
            finally
            {
                Interlocked.Exchange(ref resourceHeld, 0);
            }
        });
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        // Use a separate caller thread so a regression that blocks before returning a task is bounded.
        var invocation = Task.Factory.StartNew(() => finder.FindAllAsync(cancellation.Token),
            TestContext.Current.CancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
            var scan = await invocation.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.False(scan.IsCompleted);

            cancellation.Cancel();
            Assert.False(scan.IsCompleted);
            Assert.Equal(1, Volatile.Read(ref calls));
            Assert.Equal(1, Volatile.Read(ref resourceHeld));

            release.Set();
            Assert.Empty(await scan.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
            Assert.Equal(1, Volatile.Read(ref calls));
            Assert.Equal(0, Volatile.Read(ref resourceHeld));
        }
        finally
        {
            release.Set();
            // Drain the released worker before disposing its gates, even if the test was cancelled.
            var scan = await invocation.WaitAsync(TimeSpan.FromSeconds(15), CancellationToken.None);
            await scan.WaitAsync(TimeSpan.FromSeconds(15), CancellationToken.None);
        }
    }

    [Fact]
    public async Task EnumerationFailureIsPreservedWithoutReplay()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var calls = 0;
        var failure = new InvalidOperationException("enumeration failed");
        var finder = new FindHidInterfaces(NullLogger<FindHidInterfaces>.Instance, () =>
        {
            Interlocked.Increment(ref calls);
            entered.Set();
            if (!release.Wait(TimeSpan.FromSeconds(10)))
                throw new TimeoutException("Enumeration gate was not released.");
            throw failure;
        });
        var scan = finder.FindAllAsync(TestContext.Current.CancellationToken);

        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
            Assert.False(scan.IsCompleted);
            release.Set();
            Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(
                () => scan.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken)));
            Assert.Equal(1, Volatile.Read(ref calls));
        }
        finally
        {
            release.Set();
            try
            {
                // Drain the released worker before disposing its gates, even if the test was cancelled.
                await scan.WaitAsync(TimeSpan.FromSeconds(15), CancellationToken.None);
            }
            catch (InvalidOperationException ex) when (ReferenceEquals(ex, failure))
            {
                // The asserted enumeration failure has already been observed.
            }
        }
    }
}