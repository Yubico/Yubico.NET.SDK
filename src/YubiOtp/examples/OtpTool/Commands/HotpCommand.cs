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
using System.Security.Cryptography;
using Yubico.YubiKit.Cli.Commands.Otp;

namespace Yubico.YubiKit.YubiOtp.Examples.OtpTool.Commands;

/// <summary>
/// Programs HOTP (event-based OTP) on a slot (ykman otp hotp SLOT).
/// </summary>
/// <remarks>
/// Synchronize the preset counter with the verifier; successful programming is not proof of generated
/// digits. Human output intentionally displays generated keys. A supplied current code is retained unless
/// removal is explicitly requested.
/// </remarks>
public static class HotpCommand
{
    public static Task<int> RunAsync(CliOptions options, CancellationToken ct) =>
        RunAsync(options, ct, token => DeviceHelper.CreateSessionAsync(token));

    public static async Task<int> RunAsync(
        CliOptions options, CancellationToken ct, Func<CancellationToken, Task<YubiOtpSession>> openSession)
    {
        var slot = options.Slot
                   ?? throw new ArgumentException("SLOT argument is required. Usage: OtpTool hotp <1|2>");

        byte[] accessCode = OutputHelper.ParseHex(options.AccessCode, "access-code") ?? [];

        try
        {
            OutputHelper.ValidateAccessCode(accessCode);
            using var config = CreateConfiguration(options);

            if (!options.Force && !options.UseJson)
            {
                if (!AnsiConsole.Confirm(
                        $"Program slot {FormatSlot(slot)} with HOTP?",
                        defaultValue: false))
                {
                    OutputHelper.WriteError("Aborted.");
                    return 1;
                }
            }

            await using var session = await openSession(ct);

            await session.PutConfigurationAsync(slot, config, options.DeleteAccessCode ? default : accessCode,
                accessCode, ct);

            if (options.UseJson)
            {
                OutputHelper.WriteJson(new
                {
                    status = "ok",
                    slot = FormatSlot(slot),
                    type = "hotp",
                    digits = options.Digits ?? 6,
                    imf = options.Imf ?? 0
                });
            }
            else
            {
                OutputHelper.WriteSuccess($"Slot {FormatSlot(slot)} programmed for HOTP.");
            }

            return 0;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(accessCode);
        }
    }

    private static HotpSlotConfiguration CreateConfiguration(CliOptions options)
    {
        var config = OtpHelpers.CreateHotpConfiguration(options.Key, options.KeyBase32,
            options.GenerateHmacKey, options.ShowBase32, options.Imf ?? 0, options.UseJson ? null : Console.Out);
        if (options.Digits == 8) { config.Use8Digits(); }
        return config;
    }

    private static string FormatSlot(Slot slot) =>
        slot == Slot.One ? "1" : "2";
}