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
    /// <summary>Gets or initializes the product name captured for this selection, or null when unknown.</summary>
    /// <remarks>
    ///     The selector forwards the shared selection's captured name without reading the device again.
    ///     The value is not recalculated when metadata changes and does not establish the device's name.
    ///     It defaults to null; manually constructed selections must supply a captured name explicitly
    ///     or retain the UI placeholder. Reading performs no I/O. Escape the raw value at rendering.
    /// </remarks>
    public string? DeviceName { get; init; }

    /// <summary>Gets the device display name.</summary>
    public string DisplayName => SerialNumber.HasValue
        ? $"{DeviceName ?? "YubiKey"} - S/N: {SerialNumber}"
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