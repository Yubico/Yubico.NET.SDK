// Copyright 2026 Yubico AB
// Licensed under the Apache License, Version 2.0.

using Yubico.YubiKit.Cli.Shared.Device;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;
using SharedSelector = Yubico.YubiKit.Cli.Shared.Device.DeviceSelector;

namespace Yubico.YubiKit.Piv.Examples.PivTool.Cli.Prompts;

/// <summary>PIV's banner shape omits the transport suffix used by the shared selection result.</summary>
public record DeviceSelection(IYubiKey Device, int? SerialNumber, FormFactor FormFactor, string FirmwareVersion)
{
    /// <summary>Gets or initializes the product name to display for the selected device, or null when no name is known.</summary>
    /// <remarks>
    ///     <see cref="DeviceSelector.SelectDeviceAsync"/> copies this from the shared selection: the device's
    ///     <see cref="IYubiKey.Name"/> or, when that is null, the name the device reports in the metadata read at
    ///     selection. It is the name captured when the device was selected and stays the same if the device's
    ///     metadata changes later.
    ///     A selection created with the constructor has a null name, and <see cref="DisplayName"/> then uses "YubiKey"
    ///     in its place; set this property to show a name. The value is not escaped; escape it for the output medium.
    /// </remarks>
    public string? DeviceName { get; init; }

    /// <summary>
    ///     Gets the device display name: the name and serial number separated by " · ", for example
    ///     "YubiKey 5 NFC - Enhanced PIN · S/N 125", or only the name when the serial number is unknown.
    /// </summary>
    public string DisplayName => SerialNumber is { } serial
        ? $"{DeviceName ?? "YubiKey"} · S/N {serial}"
        : DeviceName ?? "YubiKey";
}

/// <summary>SmartCard-only selection for the PIV menus.</summary>
public static class DeviceSelector
{
    private static readonly SharedSelector Selector = new(
        [ConnectionType.SmartCard], NonInteractiveSelection.RequireChoice);

    /// <summary>Finds an eligible YubiKey, requiring an explicit choice when multiple devices are present.</summary>
    public static async Task<DeviceSelection?> SelectDeviceAsync(CancellationToken cancellationToken = default)
    {
        var selection = await Selector.SelectDeviceAsync(cancellationToken);
        return selection is null ? null : new DeviceSelection(
            selection.Device, selection.SerialNumber, selection.FormFactor, selection.FirmwareVersion)
        {
            DeviceName = selection.DeviceName
        };
    }

}