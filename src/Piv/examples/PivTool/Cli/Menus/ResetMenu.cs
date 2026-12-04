// Copyright 2026 Yubico AB
// Licensed under the Apache License, Version 2.0.

using Spectre.Console;
using Yubico.YubiKit.Piv.Examples.PivTool.Cli.Output;
using Yubico.YubiKit.Piv.Examples.PivTool.Cli.Prompts;
using Yubico.YubiKit.Piv.Examples.PivTool.PivExamples;

namespace Yubico.YubiKit.Piv.Examples.PivTool.Cli.Menus;

/// <summary>
/// CLI menu for PIV application reset.
/// </summary>
public static class ResetMenu
{
    public static async Task RunAsync(CancellationToken cancellationToken = default)
    {
        OutputHelpers.WriteHeader("Reset PIV Application");

        OutputHelpers.WriteError("WARNING: This deletes ordinary PIV keys, certificates, and data objects.");
        AnsiConsole.MarkupLine("  • The F9 attestation key and certificate are retained");
        AnsiConsole.MarkupLine("  • PIN, PUK, and management key will be reset to defaults");
        AnsiConsole.WriteLine();

        if (!await new ConfirmationPrompt("[red]Are you sure you want to proceed?[/]") { DefaultValue = false }
            .ShowAsync(AnsiConsole.Console, cancellationToken))
        {
            OutputHelpers.WriteInfo("Reset cancelled");
            return;
        }

        AnsiConsole.WriteLine();
        OutputHelpers.WriteInfo("To reset, you must first block the PIN and PUK.");
        OutputHelpers.WriteInfo("This requires entering wrong values 3+ times each.");
        AnsiConsole.WriteLine();

        if (!await new ConfirmationPrompt("Continue with reset process?") { DefaultValue = false }
            .ShowAsync(AnsiConsole.Console, cancellationToken))
        {
            OutputHelpers.WriteInfo("Reset cancelled");
            return;
        }

        var selection = await DeviceSelector.SelectDeviceAsync(cancellationToken);
        if (selection is null)
        {
            return;
        }

        OutputHelpers.WriteActiveDevice(selection.DisplayName);

        await using var session = await selection.Device.CreatePivSessionAsync(
            OutputHelpers.UserPresenceOptions,
            cancellationToken);

        await AnsiConsole.Status()
            .StartAsync("Resetting PIV application...", async ctx =>
            {
                var result = await Reset.ResetPivApplicationAsync(session, cancellationToken);

                if (result.IsSuccess)
                {
                    OutputHelpers.WriteSuccess("PIV application has been reset to factory defaults");
                    AnsiConsole.WriteLine();
                    OutputHelpers.WriteInfo("Default credentials:");
                    OutputHelpers.WriteKeyValue("PIN", "123456");
                    OutputHelpers.WriteKeyValue("PUK", "12345678");
                    OutputHelpers.WriteKeyValue("Management Key", "010203040506070801020304050607080102030405060708");
                }
                else
                {
                    OutputHelpers.WriteError(result.ErrorMessage ?? "Reset failed");
                }
            });
    }
}