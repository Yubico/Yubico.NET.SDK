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
using Yubico.YubiKit.Core.Utilities;

namespace Yubico.YubiKit.YubiOtp.Examples.OtpTool.Commands;

/// <summary>
/// Programs Yubico OTP on a slot (ykman otp yubiotp SLOT).
/// </summary>
/// <remarks>
/// The key emits the public ID as ModHex. Generated key/private-ID
/// output in human mode is intentional provisioning output, not safe logging, and differs from JSON.
/// A supplied current code is retained unless removal is explicitly requested.
/// Parsed secret strings are immutable. The command's finally
/// clears its acquired AES-key, private-ID and access-code arrays, not those strings or captured output.
/// </remarks>
public static class YubiOtpCommand
{
    private const int PrivateIdLength = 6;
    private const int AesKeyLength = 16;

    public static async Task<int> RunAsync(CliOptions options, CancellationToken ct)
    {
        var slot = options.Slot
                   ?? throw new ArgumentException("SLOT argument is required. Usage: OtpTool yubiotp <1|2>");

        byte[]? publicId = OtpHelpers.ParsePublicId(options.PublicId, options.PublicIdModHex, options.UseSerialPublicId);
        byte[]? privateId = null;
        byte[]? aesKey = null;
        byte[] accessCode = OutputHelper.ParseHex(options.AccessCode, "access-code") ?? [];

        try
        {
            OutputHelper.ValidateAccessCode(accessCode);

            // Private ID
            if (options.GeneratePrivateId)
            {
                privateId = RandomNumberGenerator.GetBytes(PrivateIdLength);
            }
            else
            {
                privateId = OutputHelper.ParseHex(options.PrivateId, "private-id")
                            ?? throw new ArgumentException(
                                "--private-id or --generate-private-id is required for yubiotp command.");
                OutputHelper.RequireByteLength(privateId, "private-id", PrivateIdLength);
            }

            // AES Key
            if (options.GenerateKey)
            {
                aesKey = RandomNumberGenerator.GetBytes(AesKeyLength);
            }
            else
            {
                aesKey = OutputHelper.ParseHex(options.Key, "key")
                         ?? throw new ArgumentException(
                             "--key or --generate-key is required for yubiotp command.");
                OutputHelper.RequireByteLength(aesKey, "key", AesKeyLength);
            }

            if (options.GeneratePrivateId && !options.UseJson)
            {
                OutputHelper.WriteHex("Generated private ID", privateId);
            }

            if (options.GenerateKey && !options.UseJson)
            {
                OutputHelper.WriteHex("Generated AES key", aesKey);
            }

            if (!options.Force && !options.UseJson)
            {
                if (!AnsiConsole.Confirm(
                        $"Program slot {FormatSlot(slot)} with Yubico OTP?",
                        defaultValue: false))
                {
                    OutputHelper.WriteError("Aborted.");
                    return 1;
                }
            }

            await using var session = await DeviceHelper.CreateSessionAsync(ct);

            publicId ??= OtpHelpers.EncodeSerialAsPublicId(await session.GetSerialNumberAsync(ct));
            using var config = new YubiOtpSlotConfiguration(publicId, privateId, aesKey);

            await session.PutConfigurationAsync(slot, config, options.DeleteAccessCode ? default : accessCode,
                accessCode, ct);

            WriteSuccess(slot, publicId, options.UseJson);
            return 0;
        }
        finally
        {
            if (aesKey is not null) CryptographicOperations.ZeroMemory(aesKey);
            if (privateId is not null) CryptographicOperations.ZeroMemory(privateId);
            CryptographicOperations.ZeroMemory(accessCode);
        }
    }

    public static void WriteSuccess(Slot slot, ReadOnlySpan<byte> publicId, bool useJson)
    {
        if (useJson)
        {
            OutputHelper.WriteJson(new
            {
                status = "ok",
                slot = FormatSlot(slot),
                type = "yubiotp",
                publicId = Convert.ToHexString(publicId),
                publicIdModHex = ModHex.Encode(publicId)
            });
        }
        else
        {
            OutputHelper.WriteSuccess($"Slot {FormatSlot(slot)} programmed with Yubico OTP.");
            OtpHelpers.WritePublicId(publicId);
        }
    }

    private static string FormatSlot(Slot slot) =>
        slot == Slot.One ? "1" : "2";
}