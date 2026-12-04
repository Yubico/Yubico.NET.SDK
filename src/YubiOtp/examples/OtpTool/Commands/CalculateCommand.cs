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

using System.Security.Cryptography;

namespace Yubico.YubiKit.YubiOtp.Examples.OtpTool.Commands;

/// <summary>
/// Demonstrates HMAC-SHA1 calculation with a required hex challenge, preferring OTP HID.
/// Prints secret-derived output. Response memory is not cleared
/// here; use the module README's caller-owned response cleanup pattern in application code.
/// </summary>
public static class CalculateCommand
{
    public static async Task<int> RunAsync(CliOptions options, CancellationToken ct)
    {
        var slot = options.Slot
                   ?? throw new ArgumentException("SLOT argument is required. Usage: OtpTool calculate <1|2> CHALLENGE");

        byte[] challenge = OutputHelper.RequireHex(
            options.Challenge, "CHALLENGE (positional argument after slot)");

        try
        {
            if (challenge.Length > 64)
            {
                throw new ArgumentException("CHALLENGE must be at most 64 bytes.");
            }

            await using var session = await DeviceHelper.CreateSessionAsync(ct, isCalculation: true);

            var response = await session.CalculateHmacSha1Async(slot, challenge, ct);

            if (options.UseJson)
            {
                OutputHelper.WriteJson(new
                {
                    slot = FormatSlot(slot),
                    challenge = Convert.ToHexString(challenge),
                    response = Convert.ToHexString(response.Span)
                });
            }
            else
            {
                OutputHelper.WriteHeader("HMAC-SHA1 Challenge-Response");
                OutputHelper.WriteKeyValue("Slot", FormatSlot(slot));
                OutputHelper.WriteHex("Challenge", challenge);
                OutputHelper.WriteHex("Response", response.Span);
            }

            return 0;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(challenge);
        }
    }

    private static string FormatSlot(Slot slot) =>
        slot == Slot.One ? "1" : "2";
}