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

using Spectre.Console;

namespace Yubico.YubiKit.YubiOtp.Examples.OtpTool.Commands;

/// <summary>
/// Displays the OTP slot configuration state (ykman otp info).
/// </summary>
public static class InfoCommand
{
    public static async Task<int> RunAsync(CliOptions options, CancellationToken ct)
    {
        await using var session = await DeviceHelper.CreateSessionAsync(ct);

        var state = session.GetConfigState();

        if (options.UseJson)
        {
            OutputHelper.WriteJson(BuildStatusResult(state));
            return 0;
        }

        DisplayStatus(state);
        return 0;
    }

    private static void DisplayStatus(ConfigState state)
    {
        OutputHelper.WriteHeader("OTP Slot Status");

        OutputHelper.WriteKeyValue("Firmware", state.FirmwareVersion.ToString());
        AnsiConsole.WriteLine();

        var table = new Table()
            .Border(TableBorder.Rounded)
            .BorderColor(Color.Grey)
            .AddColumn(new TableColumn("[green]Property[/]"))
            .AddColumn(new TableColumn("[green]Slot 1[/]"))
            .AddColumn(new TableColumn("[green]Slot 2[/]"));

        try
        {
            table.AddRow(
                "Configured",
                FormatBool(state.IsConfigured(Slot.One)),
                FormatBool(state.IsConfigured(Slot.Two)));
        }
        catch (InvalidOperationException)
        {
            table.AddRow("Configured", "[grey]N/A (fw < 2.1)[/]", "[grey]N/A (fw < 2.1)[/]");
        }

        try
        {
            table.AddRow(
                "Touch Triggered",
                FormatBool(state.IsTouchTriggered(Slot.One)),
                FormatBool(state.IsTouchTriggered(Slot.Two)));
        }
        catch (InvalidOperationException)
        {
            table.AddRow("Touch Triggered", "[grey]N/A (fw < 3.0)[/]", "[grey]N/A (fw < 3.0)[/]");
        }

        table.AddRow("LED Inverted", FormatBool(state.IsLedInverted()), "");

        AnsiConsole.Write(table);
    }

    private static object BuildStatusResult(ConfigState state)
    {
        bool? isSlot1Configured = null;
        bool? isSlot2Configured = null;
        bool? isSlot1TouchTriggered = null;
        bool? isSlot2TouchTriggered = null;

        try
        {
            isSlot1Configured = state.IsConfigured(Slot.One);
            isSlot2Configured = state.IsConfigured(Slot.Two);
        }
        catch (InvalidOperationException) { }

        try
        {
            isSlot1TouchTriggered = state.IsTouchTriggered(Slot.One);
            isSlot2TouchTriggered = state.IsTouchTriggered(Slot.Two);
        }
        catch (InvalidOperationException) { }

        return new
        {
            firmware = state.FirmwareVersion.ToString(),
            slot1 = new
            {
                configured = isSlot1Configured,
                touchTriggered = isSlot1TouchTriggered
            },
            slot2 = new
            {
                configured = isSlot2Configured,
                touchTriggered = isSlot2TouchTriggered
            },
            ledInverted = state.IsLedInverted()
        };
    }

    private static string FormatBool(bool value) =>
        value ? "[green]Yes[/]" : "[grey]No[/]";
}
