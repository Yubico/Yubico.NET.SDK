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

using System.Diagnostics;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;

namespace Yubico.YubiKit.Core.UnitTests.Devices;

[Collection(DiscoveryWorkerAdmissionCollection.Name)]
public class DiscoveryWorkerTests
{
    [Fact]
    [Trait("Category", "RuntimeResilience")]
    public async Task ReadBoundedAsync_SynchronousProviderBlock_StillInstallsCallerTimeoutPromptly()
    {
        using var device = new BlockingSlot();
        using var watchdogCancellation = new CancellationTokenSource();
        var watchdog = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(750), watchdogCancellation.Token);
                device.ReleaseSynchronousBlock();
            }
            catch (OperationCanceledException) when (watchdogCancellation.IsCancellationRequested)
            {
            }
        }, TestContext.Current.CancellationToken);

        var stopwatch = Stopwatch.StartNew();
        Exception? exception;
        TimeSpan elapsed;
        try
        {
            exception = await Record.ExceptionAsync(() => DiscoveryProbe.ReadAsync(
                device,
                ConnectionType.SmartCard,
                TimeSpan.FromMilliseconds(50),
                TestContext.Current.CancellationToken));
            elapsed = stopwatch.Elapsed;
        }
        finally
        {
            stopwatch.Stop();
            device.ReleaseSynchronousBlock();
            watchdogCancellation.Cancel();
            await watchdog;
            await device.ConnectReturned.Task.WaitAsync(
                TimeSpan.FromSeconds(5),
                TestContext.Current.CancellationToken);
            device.FailConnect();
            await device.ConnectFinished.Task.WaitAsync(
                TimeSpan.FromSeconds(5),
                TestContext.Current.CancellationToken);
        }
        Assert.IsType<TimeoutException>(exception);
        Assert.True(
            elapsed < TimeSpan.FromMilliseconds(300),
            $"Caller timeout was installed only after {elapsed}; synchronous provider work escaped the budget.");
        Assert.Equal(1, device.ConnectCalls);
    }

    [Fact]
    [Trait("Category", "RuntimeResilience")]
    public async Task ReadBoundedAsync_ManyUniqueBlockedProviders_AdmitsAtMostFourWorkersWithoutQueueing()
    {
        const int maximumWorkers = 4;
        await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);

        var devices = Enumerable.Range(0, maximumWorkers + 1)
            .Select(_ => new BlockingSlot())
            .ToArray();

        Exception?[] exceptions;
        try
        {
            var reads = devices.Select(device => Record.ExceptionAsync(() =>
                DiscoveryProbe.ReadAsync(
                    device,
                    ConnectionType.SmartCard,
                    TimeSpan.FromMilliseconds(500),
                    TestContext.Current.CancellationToken)).AsTask());
            exceptions = await Task.WhenAll(reads);
        }
        finally
        {
            foreach (var device in devices)
                device.ReleaseSynchronousBlock();

            foreach (var device in devices.Where(device => device.ConnectCalls > 0))
            {
                await device.ConnectReturned.Task.WaitAsync(
                    TimeSpan.FromSeconds(5),
                    TestContext.Current.CancellationToken);
                device.FailConnect();
                await device.ConnectFinished.Task.WaitAsync(
                    TimeSpan.FromSeconds(5),
                    TestContext.Current.CancellationToken);
            }

            foreach (var device in devices)
                device.Dispose();

            await DiscoveryWorkerAdmissionCollection.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        }

        Assert.Equal(maximumWorkers, devices.Sum(device => device.ConnectCalls));
        Assert.Equal(maximumWorkers, exceptions.Count(exception => exception is TimeoutException));
        Assert.Single(exceptions, exception => exception is null);
    }

    private sealed class BlockingSlot : IYubiKeyConnectionSlot, IDisposable
    {
        private readonly ManualResetEventSlim _releaseSynchronousBlock = new(false);
        private readonly TaskCompletionSource<IConnection> _connection =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _connectCalls;

        public TaskCompletionSource ConnectReturned { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource ConnectFinished { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int ConnectCalls => Volatile.Read(ref _connectCalls);

        public string InterfaceId { get; } = $"test:blocked-worker:{Guid.NewGuid():N}";

        public ConnectionType ConnectionType => ConnectionType.SmartCard;

        public async Task<IConnection> OpenRawConnectionAsync(
            ConnectionType connection,
            CancellationToken cancellationToken)
        {
            _ = Interlocked.Increment(ref _connectCalls);
            _releaseSynchronousBlock.Wait();
            ConnectReturned.TrySetResult();
            try
            {
                return await _connection.Task;
            }
            finally
            {
                ConnectFinished.TrySetResult();
            }
        }

        public void ReleaseSynchronousBlock() => _releaseSynchronousBlock.Set();

        public void FailConnect() =>
            _connection.TrySetException(new InvalidOperationException("Expected cleanup failure."));

        public void Dispose() => _releaseSynchronousBlock.Dispose();
    }

}