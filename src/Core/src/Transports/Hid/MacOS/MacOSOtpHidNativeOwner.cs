// Copyright 2026 Yubico AB
// Licensed under the Apache License, Version 2.0 (the "License").

using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Native;
using Yubico.YubiKit.Core.Native.MacOS.IOKitFramework;

namespace Yubico.YubiKit.Core.Transports.Hid.MacOS;

internal sealed class MacOSOtpHidNativeOwner
{
    internal const int FeatureReportLength = 8;

    private readonly long _entryId;
    private readonly IMacOSHidReportApi _reportApi;
    private readonly IDisposable? _physicalClaim;
    private readonly bool _readFeatureMetadata;
    private readonly Lock _sync = new();
    private readonly AutoResetEvent _signal = new(false);
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private GCHandle _root;
    private Thread? _worker;
    private Action? _work;
    private Action<Exception>? _pendingFailure;
    private nint _device;
    private bool _isOpen;
    private bool _isActive;
    private bool _isStopping;
    private int _workerId;

    internal int InputReportSize { get; private set; }
    internal int OutputReportSize { get; private set; }

    internal MacOSOtpHidNativeOwner(long entryId, IMacOSHidReportApi reportApi, IDisposable? physicalClaim, bool readFeatureMetadata)
    {
        _entryId = entryId;
        _reportApi = reportApi;
        _physicalClaim = physicalClaim;
        _readFeatureMetadata = readFeatureMetadata;
        _root = GCHandle.Alloc(this);
    }

    internal bool IsWorkerThread => Environment.CurrentManagedThreadId == Volatile.Read(ref _workerId);

    private void ScheduleLocked(Action action, Action<Exception>? onFailure = null)
    {
        _work = action;
        _pendingFailure = onFailure;
        if (_worker is null)
        {
            _worker = new Thread(WorkLoop) { IsBackground = true, Name = "YubiKit macOS OTP" };
            try { _worker.Start(); }
            catch (Exception startFailure)
            {
                _worker = null;
                _work = null;
                _pendingFailure = null;
                _isStopping = true;
                Exception? releaseFailure = null;
                try { _physicalClaim?.Dispose(); }
                catch (Exception ex) { releaseFailure = ex; }
                _root.Free();
                _signal.Dispose();
                var failure = releaseFailure is null ? startFailure : new AggregateException(startFailure, releaseFailure);
                _closed.TrySetException(failure);
                throw failure;
            }
        }
        _signal.Set();
    }

    private void WorkLoop()
    {
        Volatile.Write(ref _workerId, Environment.CurrentManagedThreadId);
        Action<Exception>? runningFailure = null;
        try
        {
            while (true)
            {
                _signal.WaitOne();
                var action = TakeWork(out runningFailure);
                action?.Invoke();
                runningFailure = null;
                if (HasMoreWork()) continue;
                Close();
                return;
            }
        }
        catch (Exception ex)
        {
            FailWorker(ex, runningFailure);
        }
        finally { _signal.Dispose(); }
    }

    private Action? TakeWork(out Action<Exception>? onFailure)
    {
        lock (_sync)
        {
            var action = _work;
            onFailure = _pendingFailure;
            _work = null;
            _pendingFailure = null;
            return action;
        }
    }

    private bool HasMoreWork()
    {
        lock (_sync) return !_isStopping || _work is not null;
    }

    private void FailWorker(Exception ex, Action<Exception>? runningFailure)
    {
        Action<Exception>? queuedFailure;
        lock (_sync)
        {
            _isStopping = true;
            queuedFailure = _pendingFailure;
            _pendingFailure = null;
            _work = null;
        }
        ex = NotifyFailure(runningFailure, ex);
        ex = NotifyFailure(queuedFailure, ex);
        if (_device != 0) FailUnreleased(ex);
        else
        {
            try { _physicalClaim?.Dispose(); }
            catch (Exception releaseFailure) { ex = new AggregateException(ex, releaseFailure); }
            _root.Free();
            _closed.TrySetException(ex);
        }
    }

    private static Exception NotifyFailure(Action<Exception>? onFailure, Exception failure)
    {
        try { onFailure?.Invoke(failure); }
        catch (Exception completionFailure) { return new AggregateException(failure, completionFailure); }
        return failure;
    }

    internal Task OpenAsync(CancellationToken cancellationToken)
    {
        var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_sync)
        {
            try
            {
                ScheduleLocked(() =>
            {
                if (cancellationToken.IsCancellationRequested) { result.TrySetCanceled(cancellationToken); return; }
                try
                {
                    _device = _reportApi.CreateDevice(_entryId);
                    if (_device == 0) throw new InvalidOperationException("IOHIDDeviceCreate returned null.");
                    var status = _reportApi.OpenDeviceResult(_device);
                    // Apple's IOHIDDeviceClass marks both success and exclusive-access as opened.
                    _isOpen = status == 0 || status == unchecked((int)0xE00002C5);
                    if (status != 0)
                        throw new PlatformApiException("IOHIDDeviceOpen", status, "Failed to open OTP HID device.");
                    if (_readFeatureMetadata)
                    {
                        InputReportSize = _reportApi.GetIntProperty(_device, IOKitHidConstants.MaxInputReportSize);
                        OutputReportSize = _reportApi.GetIntProperty(_device, IOKitHidConstants.MaxOutputReportSize);
                    }
                    result.TrySetResult();
                }
                catch (Exception ex) { result.TrySetException(ex); }
            }, ex => result.TrySetException(ex));
            }
            catch (Exception ex) { result.TrySetException(ex); }
        }
        return result.Task;
    }

    internal Task SendAsync(ReadOnlyMemory<byte> report, CancellationToken cancellationToken, bool useExpertMode = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!useExpertMode && report.Length != FeatureReportLength) throw new ArgumentException("OTP feature report must be exactly 8 bytes.", nameof(report));
        var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_sync)
        {
            Admit();
            byte[] copy = report.ToArray(); // The caller can mutate/zero its buffer after dispatch.
            _isActive = true;
            try
            {
                ScheduleLocked(() =>
                {
                    Exception? error = null;
                    bool wasCancelled = cancellationToken.IsCancellationRequested;
                    try
                    {
                        if (!wasCancelled)
                        {
                            var status = _reportApi.SetFeatureReport(_device, copy);
                            if (status != 0) throw new PlatformApiException("IOHIDDeviceSetReport", status, "Failed to set OTP feature report.");
                        }
                    }
                    catch (Exception ex) { error = ex; }
                    finally
                    {
                        CryptographicOperations.ZeroMemory(copy);
                        lock (_sync) _isActive = false;
                    }
                    if (wasCancelled) result.TrySetCanceled(cancellationToken);
                    else if (error is not null) result.TrySetException(error);
                    else result.TrySetResult();
                }, ex =>
                {
                    CryptographicOperations.ZeroMemory(copy);
                    result.TrySetException(ex);
                });
            }
            catch
            {
                CryptographicOperations.ZeroMemory(copy);
                _isActive = false;
                throw;
            }
        }
        return result.Task;
    }

    internal Task<ReadOnlyMemory<byte>> ReceiveAsync(CancellationToken cancellationToken, bool useExpertMode = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = new TaskCompletionSource<ReadOnlyMemory<byte>>(TaskCreationOptions.RunContinuationsAsynchronously);
        byte[]? report = null;
        lock (_sync)
        {
            Admit();
            _isActive = true;
            try
            {
                ScheduleLocked(() =>
            {
                Exception? error = null;
                bool wasCancelled = cancellationToken.IsCancellationRequested;
                try
                {
                    if (!wasCancelled)
                    {
                        report = new byte[FeatureReportLength];
                        long length = report.Length;
                        var status = _reportApi.GetFeatureReport(_device, report, ref length);
                        if (status != 0) throw new PlatformApiException("IOHIDDeviceGetReport", status, "Failed to get OTP feature report.");
                        ValidateReportLength(length, useExpertMode);
                    }
                }
                catch (Exception ex) { error = ex; }
                finally
                {
                    if (error is not null && report is not null)
                        CryptographicOperations.ZeroMemory(report);
                    lock (_sync) _isActive = false;
                }
                CompleteReceive(result, report, error, wasCancelled, cancellationToken);
            }, ex =>
            {
                if (report is not null) CryptographicOperations.ZeroMemory(report);
                result.TrySetException(ex);
            });
            }
            catch
            {
                _isActive = false;
                throw;
            }
        }
        return result.Task;
    }

    private static void ValidateReportLength(long length, bool useExpertMode)
    {
        if (useExpertMode ? length is < 0 or > FeatureReportLength : length != FeatureReportLength)
            throw new InvalidOperationException($"Expected 8-byte OTP feature report, got {length} bytes.");
    }

    private static void CompleteReceive(TaskCompletionSource<ReadOnlyMemory<byte>> result, byte[]? report,
        Exception? error, bool wasCancelled, CancellationToken cancellationToken)
    {
        if (wasCancelled) result.TrySetCanceled(cancellationToken);
        else if (error is not null) result.TrySetException(error);
        else if (report is null) result.TrySetException(new InvalidOperationException("Native GET returned no report."));
        else result.TrySetResult(report);
    }

    private void Admit()
    {
        if (_isStopping) throw new ObjectDisposedException(nameof(MacOSOtpHidConnection));
        if (_isActive) throw new InvalidOperationException("Another raw OTP operation is active.");
    }

    internal Task ShutdownAsync()
    {
        lock (_sync)
        {
            if (!_isStopping)
            {
                _isStopping = true;
                if (_worker is null) ScheduleLocked(static () => { });
                else _signal.Set();
            }
            return _closed.Task;
        }
    }

    private void Close()
    {
        try
        {
            if (_device != 0)
            {
                if (_isOpen && !_reportApi.CloseDeviceChecked(_device))
                    throw new InvalidOperationException("OTP native close was not proven.");
                _reportApi.ReleaseCFObject(_device);
                _device = 0;
            }
            Exception? releaseError = null;
            try { _physicalClaim?.Dispose(); }
            catch (Exception ex) { releaseError = ex; }
            _root.Free();
            if (releaseError is null) _closed.TrySetResult();
            else _closed.TrySetException(releaseError);
        }
        catch (Exception ex) { FailUnreleased(ex); }
    }

    private void FailUnreleased(Exception error)
    {
        var failure = new UnrecoveredConnectionException("macOS OTP native release was not proven", error);
        try
        {
            if (_physicalClaim is not null) DeviceConnectionRegistry.MarkUnrecovered(_physicalClaim, failure);
        }
        catch (Exception observerError)
        {
            failure = new UnrecoveredConnectionException("macOS OTP release observer failed",
                new AggregateException(error, observerError));
        }
        _closed.TrySetException(failure); // Keep the native owner and claim rooted; never retry uncertain close.
    }
}