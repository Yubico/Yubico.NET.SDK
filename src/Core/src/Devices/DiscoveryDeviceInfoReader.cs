// Copyright 2026 Yubico AB
// SPDX-License-Identifier: Apache-2.0

namespace Yubico.YubiKit.Core.Devices;

/// <summary>One bounded caller wait. Only the worker or native owner can release the claim.</summary>
internal static class DiscoveryDeviceInfoReader
{
    internal static async Task<DeviceInfo?> ReadAsync(IYubiKeyConnectionSlot slot, UsbBinding? binding,
        DiscoveryAttempt attempt, CancellationToken caller)
    {
        caller.ThrowIfCancellationRequested();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(caller);
        var remaining = attempt.Remaining;
        if (remaining <= TimeSpan.Zero || stop.IsCancellationRequested)
            return null;
        stop.CancelAfter(remaining);

        // Reserve before dispatch so a busy path never starts a worker. The caller knows the exact
        // claim even if the wait expires before the worker first runs.
        var claim = DeviceConnectionRegistry.TryAcquireDiscovery(slot.InterfaceId, binding);
        if (claim is null)
            return null;
        var read = StartWorker(slot, claim, attempt, stop.Token);
        try
        {
            return await read.WaitAsync(stop.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            if (!read.IsCompleted)
                DeviceConnectionRegistry.MarkUnrecovered(claim, new InvalidOperationException(
                    $"Discovery on '{slot.InterfaceId}' was abandoned before native release."), provisional: true);
            _ = ObserveLateAsync(read);
            caller.ThrowIfCancellationRequested();
            throw new TimeoutException("Discovery read exceeded its deadline.");
        }
    }

    private static Task<DeviceInfo?> StartWorker(IYubiKeyConnectionSlot slot, IDisposable claim,
        DiscoveryAttempt attempt, CancellationToken stop)
    {
        if (!DiscoveryWorkerAdmission.TryAcquire(out var admission))
        {
            claim.Dispose();
            return Task.FromResult<DeviceInfo?>(null);
        }
        try
        {
            // An open can block before returning a Task. The delegate must run even after cancellation
            // so it can return the admission and any claim it has not handed to a native owner.
            return Task.Factory.StartNew(async () =>
            {
                using (admission)
                    return await ReadOwnedAsync(slot, claim, attempt, stop).ConfigureAwait(false);
            }, CancellationToken.None, TaskCreationOptions.DenyChildAttach | TaskCreationOptions.LongRunning,
                TaskScheduler.Default).Unwrap();
        }
        catch
        {
            admission.Dispose();
            claim.Dispose();
            throw;
        }
    }

    private static async Task<DeviceInfo?> ReadOwnedAsync(IYubiKeyConnectionSlot slot, IDisposable claim,
        DiscoveryAttempt attempt, CancellationToken stop)
    {
        var transferred = false;
        try
        {
            CheckRoute(slot, stop, attempt);
            transferred = YubiKeyDevice.TransfersOwnership(slot.ConnectionType, slot);
            var connection = await YubiKeyDevice.OpenSlotAsync(slot, slot.ConnectionType, claim, transferred,
                stop).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                CheckRoute(slot, stop, attempt);
                attempt.Opened = true;
                return await ProtocolDeviceInfo.ReadAsync(connection, stop, attempt).ConfigureAwait(false);
            }
        }
        finally
        {
            if (!transferred)
                claim.Dispose();
        }
    }

    private static void CheckRoute(IYubiKeyConnectionSlot slot, CancellationToken stop, DiscoveryAttempt attempt)
    {
        stop.ThrowIfCancellationRequested();
        if (slot is HidConnectionSlot hid)
            hid.CheckAttachment();
        attempt.CheckDeadline();
    }

    private static async Task ObserveLateAsync(Task read)
    {
        try { await read.ConfigureAwait(false); }
        catch (Exception) { /* The native owner reports release failures to the registry. */ }
    }
}