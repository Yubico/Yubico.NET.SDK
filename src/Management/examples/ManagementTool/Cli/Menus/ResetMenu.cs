// Copyright 2026 Yubico AB
// Licensed under the Apache License, Version 2.0.

using Spectre.Console;
using Yubico.YubiKit.Management.Examples.ManagementTool.Cli.Output;
using Yubico.YubiKit.Management.Examples.ManagementTool.Cli.Prompts;
using Yubico.YubiKit.Management.Examples.ManagementTool.Features;
using ConsoleText = Yubico.YubiKit.Cli.Shared.Output.ConsoleText;

namespace Yubico.YubiKit.Management.Examples.ManagementTool.Cli.Menus;

/// <summary>
/// CLI menu for factory reset operation.
/// The firmware check does not establish Bio MPE applicability. The supported combined reset deletes
/// FIDO/PIV user data and the shared PIN, retaining F9; the broader display is not an erasure contract.
/// </summary>
public static class ResetMenu
{
    public static async Task RunAsync(CancellationToken cancellationToken = default)
    {
        OutputHelpers.WriteHeader("Factory Reset");

        var selection = await DeviceSelector.SelectDeviceAsync(cancellationToken);
        if (selection is null)
        {
            return;
        }

        OutputHelpers.WriteActiveDevice(selection.DisplayName);

        await using var session = await selection.Device.CreateManagementSessionAsync(cancellationToken: cancellationToken);

        var infoResult = await DeviceInfoQuery.GetDeviceInfoAsync(session, cancellationToken);
        if (!infoResult.Success || !infoResult.DeviceInfo.HasValue)
        {
            OutputHelpers.WriteError(infoResult.ErrorMessage ?? "Failed to get device info");
            return;
        }

        var info = infoResult.DeviceInfo.Value;

        // Check firmware version
        if (!DeviceReset.IsResetSupported(session.FirmwareVersion))
        {
            OutputHelpers.WriteError($"Factory reset requires firmware 5.6.0 or later.");
            OutputHelpers.WriteKeyValue("Current firmware", info.FirmwareVersion.ToString());
            OutputHelpers.WriteKeyValue("Required firmware", DeviceReset.MinimumResetVersion.ToString());
            return;
        }

        // Display device info; caller must establish Bio MPE support, not infer it from firmware alone.
        AnsiConsole.MarkupLine("[bold]Device to Reset[/]");
        OutputHelpers.WriteKeyValue("Device Name", ConsoleText.Sanitize(selection.DeviceName) ?? "YubiKey");
        OutputHelpers.WriteKeyValue("Serial Number", info.SerialNumber?.ToString());
        OutputHelpers.WriteKeyValue("Firmware Version", info.FirmwareVersion.ToString());
        OutputHelpers.WriteKeyValue("Form Factor", info.FormFactor.ToString());
        AnsiConsole.WriteLine();

        // Severe warning
        AnsiConsole.MarkupLine("[red bold]Bio MPE only: permanently erase FIDO credentials, fingerprints, PIV data and the shared PIN.[/]");
        AnsiConsole.MarkupLine("[red]Retains the F9 attestation slot. This does not recover the configuration lock code.[/]");
        AnsiConsole.WriteLine();

        // Double confirmation
        if (!OutputHelpers.ConfirmDestructive("reset the Bio MPE FIDO and PIV applications and shared PIN"))
        {
            OutputHelpers.WriteInfo("Factory reset cancelled");
            return;
        }

        // Execute reset
        AnsiConsole.WriteLine();
        OutputHelpers.WriteInfo("Performing factory reset...");

        var result = await DeviceReset.ResetDeviceAsync(session, info, cancellationToken);

        if (result.Success)
        {
            AnsiConsole.WriteLine();
            OutputHelpers.WriteSuccess("Bio MPE FIDO and PIV reset confirmed, including the shared PIN.");
            OutputHelpers.WriteInfo("This reset does not erase the F9 attestation slot.");
        }
        else
        {
            OutputHelpers.WriteError(result.ErrorMessage ?? "Failed to reset device");
        }
    }
}