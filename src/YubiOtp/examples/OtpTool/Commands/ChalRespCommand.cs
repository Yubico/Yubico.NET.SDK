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
/// Programs HMAC-SHA1 challenge-response on a slot (ykman otp chalresp SLOT).
/// </summary>
/// <remarks>
/// Generated keys are intentionally shown in human mode, not JSON mode. This is provisioning output,
/// not safe logging. The TOTP option sets touch/short mode only; time/counter/code generation is absent.
/// </remarks>
public static class ChalRespCommand
{
    public static async Task<int> RunAsync(CliOptions options, CancellationToken ct)
    {
        var slot = options.Slot
                   ?? throw new ArgumentException("SLOT argument is required. Usage: OtpTool chalresp <1|2>");

        byte[] hmacKey;

        if (options.GenerateHmacKey)
        {
            hmacKey = RandomNumberGenerator.GetBytes(20);

            if (!options.UseJson)
            {
                OutputHelper.WriteHex("Generated HMAC key", hmacKey);
            }
        }
        else
        {
            hmacKey = OutputHelper.RequireHex(options.Key, "key");
        }

        byte[] accessCode = OutputHelper.ParseHex(options.AccessCode, "access-code") ?? [];

        try
        {
            using var config = new HmacSha1SlotConfiguration(hmacKey);
            if (!options.Force && !options.UseJson)
            {
                if (!AnsiConsole.Confirm(
                        $"Program slot {FormatSlot(slot)} with HMAC-SHA1 challenge-response?",
                        defaultValue: false))
                {
                    OutputHelper.WriteError("Aborted.");
                    return 1;
                }
            }

            await using var session = await DeviceHelper.CreateSessionAsync(ct);

            if (options.RequireTouch)
            {
                config.RequireTouch();
            }

            await session.PutConfigurationAsync(slot, config, options.DeleteAccessCode ? default : accessCode,
                accessCode, ct);

            if (options.UseJson)
            {
                OutputHelper.WriteJson(new
                {
                    status = "ok",
                    slot = FormatSlot(slot),
                    type = "chalresp",
                    touch = options.RequireTouch
                });
            }
            else
            {
                OutputHelper.WriteSuccess(
                    $"Slot {FormatSlot(slot)} programmed for HMAC-SHA1 challenge-response.");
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