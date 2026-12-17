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
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Yubico.YubiKit.Cli.Commands.Otp;
using Yubico.YubiKit.Core.Transports.Hid.Keyboard;
using Yubico.YubiKit.Core.Utilities;

namespace Yubico.YubiKit.YubiOtp.Examples.OtpTool.Commands;

/// <summary>
/// Programs a static password on a slot (ykman otp static SLOT).
/// </summary>
/// <remarks>
/// The selected layout translates text to HID scan codes. Generated passwords are displayed only in human mode.
/// </remarks>
public static class StaticCommand
{
    public static async Task<int> RunAsync(CliOptions options, CancellationToken ct)
    {
        var slot = options.Slot
                   ?? throw new ArgumentException("SLOT argument is required. Usage: OtpTool static <1|2>");

        string layoutName = options.KeyboardLayout ?? nameof(KeyboardLayout.ModHex);
        if (!Enum.TryParse<KeyboardLayout>(layoutName, ignoreCase: true, out var layout) || !Enum.IsDefined(layout))
        {
            throw new ArgumentException($"Unsupported keyboard layout: {layoutName}.");
        }

        using var config = options.GenerateHmacKey
            ? CreateGeneratedConfiguration(options.Length ?? OtpHelpers.MaxStaticPasswordLength, layout, options.UseJson)
            : new StaticPasswordSlotConfiguration(options.Password ?? throw new ArgumentException(
                "--password or --generate is required for static command."), layout);
        byte[] accessCode = OutputHelper.ParseHex(options.AccessCode, "access-code") ?? [];

        try
        {
            if (!options.Force && !options.UseJson)
            {
                if (!AnsiConsole.Confirm(
                        $"Program slot {FormatSlot(slot)} with static password?",
                        defaultValue: false))
                {
                    OutputHelper.WriteError("Aborted.");
                    return 1;
                }
            }

            await using var session = await DeviceHelper.CreateSessionAsync(ct);

            await session.PutConfigurationAsync(slot, config, options.DeleteAccessCode ? default : accessCode,
                accessCode, ct);

            if (options.UseJson)
            {
                OutputHelper.WriteJson(new
                {
                    status = "ok",
                    slot = FormatSlot(slot),
                    type = "static"
                });
            }
            else
            {
                OutputHelper.WriteSuccess($"Slot {FormatSlot(slot)} programmed with static password.");
            }

            return 0;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(accessCode);
        }
    }

    private static StaticPasswordSlotConfiguration CreateGeneratedConfiguration(int length, KeyboardLayout layout, bool useJson)
    {
        Span<char> password = stackalloc char[OtpHelpers.MaxStaticPasswordLength];
        Span<byte> scanCodes = stackalloc byte[OtpHelpers.MaxStaticPasswordLength];
        try
        {
            GenerateStaticPassword(password[..length]);
            var translator = HidCodeTranslator.GetInstance(layout);
            for (int i = 0; i < length; i++)
            {
                scanCodes[i] = translator[password[i]];
            }

            if (!useJson)
            {
                Console.Write("  Generated password: ");
                Console.Out.WriteLine(password[..length]);
            }

            return new StaticPasswordSlotConfiguration(scanCodes[..length]);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(password));
            CryptographicOperations.ZeroMemory(scanCodes);
        }
    }

    public static void GenerateStaticPassword(Span<char> password)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(password.Length, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(password.Length, OtpHelpers.MaxStaticPasswordLength);
        Span<byte> random = stackalloc byte[(password.Length + 1) / 2];
        Span<char> encoded = stackalloc char[ModHex.GetEncodedLength(random.Length)];
        try
        {
            RandomNumberGenerator.Fill(random);
            ModHex.Encode(random, encoded);
            encoded[..password.Length].CopyTo(password);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(random);
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(encoded));
        }
    }

    private static string FormatSlot(Slot slot) =>
        slot == Slot.One ? "1" : "2";
}