// Copyright 2026 Yubico AB
// SPDX-License-Identifier: Apache-2.0

using Yubico.YubiKit.Core.Devices;

namespace Yubico.YubiKit.Core.UnitTests.Devices;

// Exercise the same read against an enumerated slot or the member selected by a published device.
internal static class DiscoveryProbe
{
    internal static readonly UsbBinding Broad = new(null, null, null, null);

    internal static Task<DeviceInfo?> ReadAsync(YubiKeyDevice device, ConnectionType type, TimeSpan timeout,
        CancellationToken token, UsbBinding? binding = null)
    {
        Assert.True(device.TryResolveSlot(type, out var slot));
        return ReadAsync(slot, type, timeout, token, binding);
    }

    internal static Task<DeviceInfo?> ReadAsync(IYubiKeyConnectionSlot slot, ConnectionType type, TimeSpan timeout,
        CancellationToken token, UsbBinding? binding = null)
    {
        Assert.Equal(type, slot.ConnectionType);
        return DiscoveryDeviceInfoReader.ReadAsync(slot, binding, new DiscoveryAttempt(timeout, null), token);
    }

    internal static void AssertSiblingBusy() => Assert.Null(DeviceConnectionRegistry.TryAcquireDiscovery("other-usb-path", Broad));

    internal static void AssertSiblingQuarantined() => Assert.Throws<UnrecoveredConnectionException>(() =>
        DeviceConnectionRegistry.TryAcquireDiscovery("other-usb-path", Broad));

    internal static void AssertSiblingFree()
    {
        using var next = DeviceConnectionRegistry.TryAcquireDiscovery("other-usb-path", Broad);
        Assert.NotNull(next);
    }
}