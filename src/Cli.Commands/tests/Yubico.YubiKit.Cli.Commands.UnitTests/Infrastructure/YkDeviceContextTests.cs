// Copyright 2026 Yubico AB
// Licensed under the Apache License, Version 2.0.

using Yubico.YubiKit.Cli.Commands.Infrastructure;
using Yubico.YubiKit.Cli.Shared.Device;
using Yubico.YubiKit.Cli.Shared.Output;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;

namespace Yubico.YubiKit.Cli.Commands.UnitTests.Infrastructure;

public sealed class YkDeviceContextTests
{
    [Fact]
    public void DisplayBanner_SelectionHasName_ShowsItInsteadOfPartNumberOrNewerMetadata()
    {
        var device = new FakeYubiKey();
        var info = DeviceInfo.CreateFromTlvs([], new FirmwareVersion(5, 7, 0)) with { PartNumber = "cached-part", ReportedName = "Observation" };
        var selection = new DeviceSelection(device, 222, FormFactor.UsbCKeychain, "5.7.0", ConnectionType.SmartCard | ConnectionType.HidFido)
        {
            DeviceName = "Security Key [blue]Ключ[/]", Info = info
        };
        var context = new YkDeviceContext { Device = device, Selection = selection, Info = info with { ReportedName = "Newer observation" } };

        Assert.Equal("Security Key [blue]Ключ[/] - S/N: 222 (SmartCard, FIDO HID)", context.DisplayBanner);
        Assert.Equal(selection.DisplayName, context.DisplayBanner);
        Assert.DoesNotContain("cached-part", context.DisplayBanner, StringComparison.Ordinal);
    }

    [Fact]
    public void DisplayBanner_SelectionWithoutName_ShowsPlaceholderNotPartNumber()
    {
        var device = new FakeYubiKey();
        var selection = new DeviceSelection(device, null, FormFactor.UsbCKeychain, "5.7.0", ConnectionType.SmartCard);
        var context = new YkDeviceContext { Device = device, Selection = selection,
            Info = DeviceInfo.CreateFromTlvs([], new FirmwareVersion(5, 7, 0)) with { PartNumber = "cached-part" } };

        Assert.Equal("YubiKey (SmartCard)", context.DisplayBanner);
    }

    [Fact]
    public void SessionOptions_ReturnsFreshOptionsWithPreferredConnection()
    {
        var context = new YkDeviceContext
        {
            Device = new FakeYubiKey(),
            Selection = new DeviceSelection(
                new FakeYubiKey(),
                SerialNumber: null,
                FormFactor.Unknown,
                string.Empty,
                ConnectionType.HidFido),
            PreferredConnection = ConnectionType.SmartCard
        };

        var first = context.SessionOptions;
        var second = context.SessionOptions;

        Assert.Equal(ConnectionType.SmartCard, first.PreferredConnectionType);
        Assert.Equal(ConnectionType.SmartCard, second.PreferredConnectionType);
        Assert.Same(ConsoleUserPresencePrompt.Instance, first.UserPresencePrompt);
        Assert.Same(ConsoleUserPresencePrompt.Instance, second.UserPresencePrompt);
        Assert.NotSame(first, second);
    }

    private sealed class FakeYubiKey : IYubiKey
    {
        public string DeviceId => "fake";

        public ConnectionType AvailableConnections => ConnectionType.HidFido | ConnectionType.SmartCard;

        public Task<TConnection> ConnectAsync<TConnection>(CancellationToken cancellationToken = default)
            where TConnection : class, IConnection =>
            throw new NotSupportedException();
    }
}
