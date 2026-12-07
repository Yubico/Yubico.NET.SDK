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

namespace Yubico.YubiKit.Core.Utilities;

/// <summary>
///     Refuses overlapping logical exchanges against a stateful sequential peer (a smart card or HID device).
///     Callers wrap a <em>complete</em> multi-step exchange so no foreign traffic can interleave it on the
///     shared underlying connection.
/// </summary>
/// <remarks>
///     <para>
///         This guard supports one logical exchange at a time, rather than leasing an entire public workflow.
///         An overlapping caller receives an
///         <see cref="InvalidOperationException" /> immediately rather than waiting. Once entered, the exchange
///         retains admission until its delegate terminates. The delegate receives
///         <see cref="CancellationToken.None" />, so entry cancellation does not interrupt constituent
///         transmits. Transport failures and protocol-level cancellation/recovery have separate behavior;
///         this token alone guarantees neither completion within a deadline nor reusable device state.
///     </para>
///     <para>
///         The guard must not be re-entered from within a running exchange. Keep the wrapped delegate confined
///         to transport/processor calls that never call back into guarded methods.
///     </para>
/// </remarks>
internal sealed class ExchangeGuard
{
    private readonly object _stateLock = new();
    private TaskCompletionSource? _drained;
    private bool _isActive;
    private bool _isClosing;

    /// <summary>
    ///     Runs <paramref name="exchange" /> exclusively; overlapping calls are refused immediately.
    ///     A pre-canceled <paramref name="cancellationToken" /> throws before the guard is claimed.
    ///     The delegate is invoked with <see cref="CancellationToken.None" /> and retains admission until terminal.
    /// </summary>
    public async Task<T> RunAsync<T>(
        Func<CancellationToken, Task<T>> exchange,
        CancellationToken cancellationToken = default)
    {
        Enter(cancellationToken);

        try
        {
            return await exchange(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            Exit();
        }
    }

    /// <summary>
    ///     Result-free overload of <see cref="RunAsync{T}" /> for exchanges whose only purpose is their side
    ///     effect (lazy initialization, for example).
    /// </summary>
    public Task RunAsync(
        Func<CancellationToken, Task> exchange,
        CancellationToken cancellationToken = default) =>
        RunAsync<object?>(
            async exchangeToken =>
            {
                await exchange(exchangeToken).ConfigureAwait(false);
                return null;
            },
            cancellationToken);

    /// <summary>Runs a synchronous state mutation under the same close-aware admission as an exchange.</summary>
    public void Run(Action action)
    {
        Enter(CancellationToken.None);
        try
        {
            action();
        }
        finally
        {
            Exit();
        }
    }

    /// <summary>Refuses future admissions and synchronously waits for an admitted exchange to finish.</summary>
    public void CloseAndDrain() => CloseAndDrainAsync().AsTask().GetAwaiter().GetResult();

    /// <summary>Refuses future admissions and asynchronously waits for an admitted exchange to finish.</summary>
    public ValueTask CloseAndDrainAsync()
    {
        lock (_stateLock)
        {
            _isClosing = true;
            if (!_isActive)
                return ValueTask.CompletedTask;

            _drained ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return new ValueTask(_drained.Task);
        }
    }

    private void Enter(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_stateLock)
        {
            ObjectDisposedException.ThrowIf(_isClosing, this);
            if (_isActive)
            {
                throw new InvalidOperationException(
                    "This session already has an exchange in flight. Sessions support one operation at a time; " +
                    "await each call before issuing the next.");
            }

            _isActive = true;
        }
    }

    private void Exit()
    {
        TaskCompletionSource? drained;
        lock (_stateLock)
        {
            _isActive = false;
            drained = _isClosing ? _drained : null;
        }

        drained?.TrySetResult();
    }
}