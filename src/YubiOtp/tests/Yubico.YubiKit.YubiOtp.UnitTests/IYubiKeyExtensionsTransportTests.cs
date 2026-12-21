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

using NSubstitute;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Native.Desktop.SCard;
using Yubico.YubiKit.Core.Protocols.SmartCard.Scp;
using Yubico.YubiKit.Core.Sessions;
using Yubico.YubiKit.Core.Transports.Hid;
using Yubico.YubiKit.Core.Transports.SmartCard;

namespace Yubico.YubiKit.YubiOtp.UnitTests;

/// <summary>
///     YubiOTP transport selection: SmartCard-first default and explicit override, checked by a fake
///     probe recording the requested connection type. The probe does not initialize a device session.
/// </summary>
public class IYubiKeyExtensionsTransportTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CreateYubiOtpSessionAsync_ScpWithExplicitHid_RejectsBeforeOpen()
    {
        var device = new SelectionProbeYubiKey(ConnectionType.HidOtp | ConnectionType.SmartCard);
        using var scp = Scp03KeyParameters.Default;
        var options = new SessionCreationOptions { ScpKeyParameters = scp, PreferredConnectionType = ConnectionType.HidOtp };

        await Assert.ThrowsAsync<NotSupportedException>(() => device.CreateYubiOtpSessionAsync(options, Ct));
        Assert.Null(device.RequestedConnection);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CalculateAndDisposeAsync_DoesNotTransferBeforeTeardown(bool fail)
    {
        var session = Substitute.For<IYubiOtpSession>();
        byte[] backing = [0xA5, .. new byte[19]];
        session.CalculateHmacSha1Async(Slot.Two, ReadOnlyMemory<byte>.Empty, Ct)
            .Returns(Task.FromResult(backing.AsMemory()));
        var teardown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.DisposeAsync().Returns(_ =>
        {
            entered.SetResult();
            return new ValueTask(teardown.Task);
        });
        var failure = new InvalidOperationException("teardown failed");
        var calculation = IYubiKeyExtensions.CalculateAndDisposeAsync(session, Slot.Two, ReadOnlyMemory<byte>.Empty, Ct);

        try
        {
            await entered.Task.WaitAsync(Ct);
            Assert.False(calculation.IsCompleted);
            Assert.Equal(0xA5, backing[0]);
        }
        finally
        {
            if (fail)
            {
                teardown.SetException(failure);
                Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() => calculation));
            }
            else
            {
                teardown.SetResult();
                Assert.Equal(backing.AsMemory(), await calculation);
            }
        }

        Assert.Equal(fail ? 0 : 0xA5, backing[0]);
    }

    [Fact]
    public async Task CalculateAndDisposeAsync_CalculationFailureTakesPrecedenceOverTeardownFailure()
    {
        var session = Substitute.For<IYubiOtpSession>();
        var primary = new InvalidOperationException("calculation failed");
        session.CalculateHmacSha1Async(Slot.Two, ReadOnlyMemory<byte>.Empty, Ct)
            .Returns(Task.FromException<Memory<byte>>(primary));
        session.DisposeAsync().Returns(ValueTask.FromException(new InvalidOperationException("teardown failed")));

        Assert.Same(primary, await Assert.ThrowsAsync<InvalidOperationException>(() =>
            IYubiKeyExtensions.CalculateAndDisposeAsync(session, Slot.Two, ReadOnlyMemory<byte>.Empty, Ct)));
        await session.Received(1).DisposeAsync();
    }

    // (a) default top-choice: both transports present -> SmartCard.
    [Fact]
    public async Task CreateYubiOtpSessionAsync_DefaultBothTransports_PicksSmartCard()
    {
        var device = new SelectionProbeYubiKey(ConnectionType.SmartCard | ConnectionType.HidOtp);

        await Assert.ThrowsAsync<ConnectProbeException>(() => device.CreateYubiOtpSessionAsync(cancellationToken: Ct));

        Assert.Equal(typeof(ISmartCardConnection), device.RequestedConnection);
    }

    // (b) default fallback: first choice (SmartCard) absent -> HID OTP.
    [Fact]
    public async Task CreateYubiOtpSessionAsync_DefaultHidOtpOnly_FallsBackToHidOtp()
    {
        var device = new SelectionProbeYubiKey(ConnectionType.HidOtp);

        await Assert.ThrowsAsync<ConnectProbeException>(() => device.CreateYubiOtpSessionAsync(cancellationToken: Ct));

        Assert.Equal(typeof(IOtpHidConnection), device.RequestedConnection);
    }

    // (c) explicit non-default override on a multi-transport device beats the default order.
    [Fact]
    public async Task CreateYubiOtpSessionAsync_OverrideHidOtp_OnBothTransports_UsesHidOtp()
    {
        var device = new SelectionProbeYubiKey(ConnectionType.SmartCard | ConnectionType.HidOtp);

        await Assert.ThrowsAsync<ConnectProbeException>(
            () => device.CreateYubiOtpSessionAsync(
                new SessionCreationOptions { PreferredConnectionType = ConnectionType.HidOtp }, Ct));

        Assert.Equal(typeof(IOtpHidConnection), device.RequestedConnection);
    }

    // (d) device-unsupported applet-valid override -> NotSupportedException, no connect attempt.
    [Fact]
    public async Task CreateYubiOtpSessionAsync_OverrideSmartCard_NotOnDevice_ThrowsNotSupported()
    {
        var device = new SelectionProbeYubiKey(ConnectionType.HidOtp);

        await Assert.ThrowsAsync<NotSupportedException>(
            () => device.CreateYubiOtpSessionAsync(
                new SessionCreationOptions { PreferredConnectionType = ConnectionType.SmartCard }, Ct));

        Assert.Null(device.RequestedConnection);
    }

    // (e) non-concrete override values -> ArgumentException, no connect attempt.
    [Theory]
    [InlineData(ConnectionType.Hid)]
    [InlineData(ConnectionType.All)]
    [InlineData(ConnectionType.Unknown)]
    [InlineData(ConnectionType.SmartCard | ConnectionType.HidOtp)]
    public async Task CreateYubiOtpSessionAsync_NonConcreteOverride_ThrowsArgumentException(ConnectionType invalid)
    {
        var device = new SelectionProbeYubiKey(ConnectionType.SmartCard | ConnectionType.HidOtp);

        await Assert.ThrowsAsync<ArgumentException>(
            () => device.CreateYubiOtpSessionAsync(
                new SessionCreationOptions { PreferredConnectionType = invalid }, Ct));

        Assert.Null(device.RequestedConnection);
    }

    // (f) applet-invalid concrete override (HID FIDO) -> ArgumentException even when the device exposes it.
    [Fact]
    public async Task CreateYubiOtpSessionAsync_OverrideHidFido_AppletInvalid_ThrowsArgumentException()
    {
        var device = new SelectionProbeYubiKey(ConnectionType.SmartCard | ConnectionType.HidFido);

        await Assert.ThrowsAsync<ArgumentException>(
            () => device.CreateYubiOtpSessionAsync(
                new SessionCreationOptions { PreferredConnectionType = ConnectionType.HidFido }, Ct));

        Assert.Null(device.RequestedConnection);
    }

    // No usable transport (only HID FIDO, which YubiOTP cannot use) -> NotSupportedException, no connect attempt.
    [Fact]
    public async Task CreateYubiOtpSessionAsync_NoUsableTransport_ThrowsNotSupported()
    {
        var device = new SelectionProbeYubiKey(ConnectionType.HidFido);

        await Assert.ThrowsAsync<NotSupportedException>(() => device.CreateYubiOtpSessionAsync(cancellationToken: Ct));

        Assert.Null(device.RequestedConnection);
    }

    // A held default SmartCard transport propagates unchanged and no HID OTP connection is opened.
    [Fact]
    public async Task CreateYubiOtpSessionAsync_SmartCardHeld_PropagatesWithoutHidFallback()
    {
        var hid = new FailingOtpConnection();
        var device = new FallbackProbeYubiKey(ConnectionType.SmartCard | ConnectionType.HidOtp)
            .Throws(ConnectionType.SmartCard, HeldSmartCard())
            .Returns(ConnectionType.HidOtp, hid);

        var ex = await Assert.ThrowsAsync<SCardException>(
            () => device.CreateYubiOtpSessionAsync(cancellationToken: Ct));

        Assert.Equal(unchecked((int)0x8010000B), ex.HResult);
        Assert.False(hid.Disposed);
        Assert.Equal([ConnectionType.SmartCard], device.Attempts);
    }

    // A held explicit SmartCard override surfaces unchanged and makes no HID OTP attempt.
    [Fact]
    public async Task CreateYubiOtpSessionAsync_OverrideSmartCardHeld_DoesNotFallBack()
    {
        var device = new FallbackProbeYubiKey(ConnectionType.SmartCard | ConnectionType.HidOtp)
            .Throws(ConnectionType.SmartCard, HeldSmartCard())
            .Returns(ConnectionType.HidOtp, new FailingOtpConnection());

        await Assert.ThrowsAsync<SCardException>(() =>
            device.CreateYubiOtpSessionAsync(
                new SessionCreationOptions { PreferredConnectionType = ConnectionType.SmartCard }, Ct));

        Assert.Equal([ConnectionType.SmartCard], device.Attempts);
    }

    // SCARD_E_SHARING_VIOLATION (0x8010000B): SCardException stores it in HResult; the literal avoids needing
    // Core's internal ErrorCode constants from this test assembly.
    private static SCardException HeldSmartCard() => new("held by another process", 0x8010000BL);

    private sealed class SelectionProbeYubiKey(ConnectionType available) : IYubiKey
    {
        public string DeviceId => "probe";
        public ConnectionType AvailableConnections { get; } = available;
        public Type? RequestedConnection { get; private set; }

        public Task<TConnection> ConnectAsync<TConnection>(CancellationToken cancellationToken = default)
            where TConnection : class, IConnection
        {
            RequestedConnection = typeof(TConnection);
            throw new ConnectProbeException();
        }
    }

    private sealed class FallbackProbeYubiKey(ConnectionType available) : IYubiKey
    {
        private readonly Dictionary<ConnectionType, Func<IConnection>> _behaviors = new();

        public string DeviceId => "fallback-probe";
        public ConnectionType AvailableConnections { get; } = available;
        public List<ConnectionType> Attempts { get; } = [];

        public FallbackProbeYubiKey Returns(ConnectionType transport, IConnection connection)
        {
            _behaviors[transport] = () => connection;
            return this;
        }

        public FallbackProbeYubiKey Throws(ConnectionType transport, Exception exception)
        {
            _behaviors[transport] = () => throw exception;
            return this;
        }

        public Task<TConnection> ConnectAsync<TConnection>(CancellationToken cancellationToken = default)
            where TConnection : class, IConnection
        {
            var transport = typeof(TConnection) == typeof(ISmartCardConnection)
                ? ConnectionType.SmartCard
                : ConnectionType.HidOtp;
            Attempts.Add(transport);
            return Task.FromResult((TConnection)_behaviors[transport]());
        }
    }

    // A HID OTP connection valid enough to return from connect but that fails every protocol exchange, so
    // YubiOtpSession initialization cannot complete; records disposal for failed initialization cleanup.
    private sealed class FailingOtpConnection : IOtpHidConnection
    {
        public bool Disposed { get; private set; }
        public ConnectionType Type => ConnectionType.HidOtp;
        public int FeatureReportSize => 8;

        public void Dispose() => Disposed = true;

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }

        public Task SendAsync(ReadOnlyMemory<byte> report, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("session-init probe failure");

        public Task<byte[]> ReceiveAsync(CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("session-init probe failure");
    }

    private sealed class ConnectProbeException : Exception;
}