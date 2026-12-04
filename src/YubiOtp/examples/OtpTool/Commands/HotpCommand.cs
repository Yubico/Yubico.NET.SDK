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
    public static async Task<int> RunAsync(CliOptions options, CancellationToken ct)
    {
        var slot = options.Slot
                   ?? throw new ArgumentException("SLOT argument is required. Usage: OtpTool hotp <1|2>");

        byte[] hmacKey;

        if (options.GenerateHmacKey)
        {
            hmacKey = RandomNumberGenerator.GetBytes(20);
        }
        else
        {
            hmacKey = OutputHelper.RequireHex(options.Key, "key");
        }

        byte[] accessCode = OutputHelper.ParseHex(options.AccessCode, "access-code") ?? [];

        try
        {
            OutputHelper.ValidateAccessCode(accessCode);
            using var config = new HotpSlotConfiguration(hmacKey, options.Imf ?? 0);
            if (options.GenerateHmacKey && !options.UseJson)
            {
                OutputHelper.WriteHex("Generated HMAC key", hmacKey);
            }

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

            await using var session = await DeviceHelper.CreateSessionAsync(ct);

            if (options.Digits == 8)
            {
                config.Use8Digits();
            }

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
            CryptographicOperations.ZeroMemory(hmacKey);
            CryptographicOperations.ZeroMemory(accessCode);
        }
    }

    private static string FormatSlot(Slot slot) =>
        slot == Slot.One ? "1" : "2";
}