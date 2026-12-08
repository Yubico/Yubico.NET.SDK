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
using System.Text;
using Yubico.YubiKit.Cli.Shared.Device;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Cryptography;
using Yubico.YubiKit.Core.Devices;

namespace Yubico.YubiKit.Piv.Examples.PivTool.Cli.Commands;

/// <summary>
/// Shared helpers for non-interactive CLI command handlers.
/// </summary>
internal static class DeviceHelper
{
    /// <summary>
    /// Finds a YubiKey with SmartCard support. If <paramref name="serial"/> is provided,
    /// selects that specific device; otherwise auto-selects if only one is connected.
    /// Writes diagnostic messages to stderr so stdout stays clean for JSON output.
    /// </summary>
    internal static async Task<IYubiKey?> GetDeviceAsync(int? serial, CancellationToken ct = default) =>
        (await GetSelectionAsync(serial, ct))?.Device;

    /// <summary>
    /// Selects a YubiKey as <see cref="GetDeviceAsync"/> does, and returns the selection with the product name
    /// captured when it was selected.
    /// </summary>
    internal static async Task<DeviceSelection?> GetSelectionAsync(int? serial, CancellationToken ct = default)
    {
        var selector = new DeviceSelector([ConnectionType.SmartCard], NonInteractiveSelection.RequireChoice,
            serialNumber: serial,
            console: AnsiConsole.Create(new AnsiConsoleSettings { Out = new AnsiConsoleOutput(Console.Error) }));
        return await selector.SelectDeviceAsync(ct, allowInteraction: false);
    }

    /// <summary>
    /// Parses a required flag value as UTF-8 bytes (for PIN / PUK).
    /// Writes an error to stderr and returns null if the flag is missing.
    /// </summary>
    internal static byte[]? ParseCredentialBytes(string? value, string paramName)
    {
        if (value is null)
        {
            Console.Error.WriteLine($"Error: --{paramName} is required.");
            return null;
        }

        return Encoding.UTF8.GetBytes(value);
    }

    /// <summary>
    /// Parses a hex string (with optional space/colon/dash separators) into bytes.
    /// Used for management keys.
    /// </summary>
    internal static byte[]? ParseHex(string? hexString, string paramName)
    {
        if (hexString is null)
        {
            Console.Error.WriteLine($"Error: --{paramName} is required.");
            return null;
        }

        var clean = hexString
            .Replace(" ", string.Empty)
            .Replace(":", string.Empty)
            .Replace("-", string.Empty);

        if (clean.Length % 2 != 0)
        {
            Console.Error.WriteLine($"Error: --{paramName} has an odd number of hex digits.");
            return null;
        }

        try
        {
            return Convert.FromHexString(clean);
        }
        catch (FormatException)
        {
            Console.Error.WriteLine($"Error: --{paramName} contains invalid hex characters.");
            return null;
        }
    }

    /// <summary>
    /// Parses a slot string ("9a", "9c", "9d", "9e") into a <see cref="Slot"/>.
    /// </summary>
    internal static Slot? ParseSlot(string? value)
    {
        if (value is null)
        {
            Console.Error.WriteLine("Error: --slot is required. Valid values: 9a, 9c, 9d, 9e");
            return null;
        }

        var slot = value.ToUpperInvariant() switch
        {
            "9A" => (Slot?)Slot.Authentication,
            "9C" => Slot.Signature,
            "9D" => Slot.KeyManagement,
            "9E" => Slot.CardAuthentication,
            _ => null
        };

        if (slot is null)
        {
            Console.Error.WriteLine($"Error: Invalid --slot '{value}'. Valid: 9a, 9c, 9d, 9e");
        }

        return slot;
    }

    /// <summary>
    /// Parses a key type string into a <see cref="KeyType"/>.
    /// </summary>
    internal static KeyType? ParseKeyType(string? value)
    {
        if (value is null)
        {
            Console.Error.WriteLine(
                "Error: --key-type is required. Valid: rsa2048, rsa3072, rsa4096, eccp256, eccp384, ed25519, x25519");
            return null;
        }

        var keyType = value.ToLowerInvariant() switch
        {
            "rsa2048" => (KeyType?)KeyType.Rsa2048,
            "rsa3072" => KeyType.Rsa3072,
            "rsa4096" => KeyType.Rsa4096,
            "eccp256" => KeyType.P256,
            "eccp384" => KeyType.P384,
            "ed25519" => KeyType.Ed25519,
            "x25519" => KeyType.X25519,
            _ => null
        };

        if (keyType is null)
        {
            Console.Error.WriteLine(
                $"Error: Invalid --key-type '{value}'. Valid: rsa2048, rsa3072, rsa4096, eccp256, eccp384, ed25519, x25519");
        }

        return keyType;
    }

    /// <summary>
    /// Parses a PIN policy string.
    /// </summary>
    internal static PinPolicy ParsePinPolicy(string? value) =>
        value?.ToLowerInvariant() switch
        {
            "never" => PinPolicy.Never,
            "once" => PinPolicy.Once,
            "always" => PinPolicy.Always,
            _ => PinPolicy.Default
        };

    /// <summary>
    /// Parses a touch policy string.
    /// </summary>
    internal static TouchPolicy ParseTouchPolicy(string? value) =>
        value?.ToLowerInvariant() switch
        {
            "never" => TouchPolicy.Never,
            "always" => TouchPolicy.Always,
            "cached" => TouchPolicy.Cached,
            _ => TouchPolicy.Default
        };

    /// <summary>
    /// Parses a management key algorithm type string.
    /// </summary>
    internal static KeyType ParseMgmtKeyType(string? value) =>
        value?.ToLowerInvariant() switch
        {
            "aes128" => KeyType.Aes128,
            "aes192" => KeyType.Aes192,
            "aes256" => KeyType.Aes256,
            _ => KeyType.TripleDes
        };

    /// <summary>
    /// Parses a hash algorithm name.
    /// </summary>
    internal static System.Security.Cryptography.HashAlgorithmName ParseHashAlgorithm(string? value) =>
        value?.ToLowerInvariant() switch
        {
            "sha384" => System.Security.Cryptography.HashAlgorithmName.SHA384,
            "sha512" => System.Security.Cryptography.HashAlgorithmName.SHA512,
            _ => System.Security.Cryptography.HashAlgorithmName.SHA256
        };

    internal static bool TryParseSigningHash(Dictionary<string, string?> flags, out System.Security.Cryptography.HashAlgorithmName hash)
    {
        hash = default;
        if (!flags.TryGetValue("hash", out var value))
            return true;

        hash = value?.ToLowerInvariant() switch
        {
            "sha256" => System.Security.Cryptography.HashAlgorithmName.SHA256,
            "sha384" => System.Security.Cryptography.HashAlgorithmName.SHA384,
            "sha512" => System.Security.Cryptography.HashAlgorithmName.SHA512,
            _ => default
        };
        return hash.Name is not null;
    }

    /// <summary>
    /// Returns true if a flag is present (boolean switch) in the flags dictionary.
    /// </summary>
    internal static bool HasFlag(Dictionary<string, string?> flags, string name) =>
        flags.ContainsKey(name);

    /// <summary>
    /// Gets a flag value, or null if not present.
    /// </summary>
    internal static string? GetFlag(Dictionary<string, string?> flags, string name) =>
        flags.TryGetValue(name, out var v) ? v : null;
}