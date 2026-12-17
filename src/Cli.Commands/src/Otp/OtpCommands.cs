// Copyright 2026 Yubico AB
// Licensed under the Apache License, Version 2.0.

using Spectre.Console;
using Spectre.Console.Cli;
using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using Yubico.YubiKit.Cli.Commands.Infrastructure;
using Yubico.YubiKit.Cli.Shared.Output;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Transports.Hid.Keyboard;
using Yubico.YubiKit.YubiOtp;

namespace Yubico.YubiKit.Cli.Commands.Otp;

// ── Settings ────────────────────────────────────────────────────────────────

public class OtpSlotSettings : GlobalSettings
{
    [CommandArgument(0, "<SLOT>")]
    [Description("Slot number (1 or 2).")]
    public int Slot { get; init; }

    [CommandOption("--access-code <HEX>")]
    [Description("6-byte access code for protected slot operations (hex).")]
    public string? AccessCode { get; set; }

    [CommandOption("-f|--force")]
    [Description("Skip confirmation prompts.")]
    public bool Force { get; init; }
}

public sealed class OtpSwapSettings : GlobalSettings
{
    [CommandOption("--access-code <HEX>")]
    [Description("6-byte access code for protected slot operations (hex).")]
    public string? AccessCode { get; set; }

    [CommandOption("-f|--force")]
    [Description("Skip confirmation prompts.")]
    public bool Force { get; init; }
}

public sealed class OtpChalRespSettings : OtpSlotSettings
{
    [CommandOption("--key <HEX>")]
    [Description("20-byte HMAC-SHA1 key (hex).")]
    public string? Key { get; set; }

    [CommandOption("--generate")]
    [Description("Generate a random HMAC key.")]
    public bool GenerateKey { get; init; }

    [CommandOption("--require-touch")]
    [Description("Require physical touch for challenge-response.")]
    public bool RequireTouch { get; init; }

    [CommandOption("--totp")]
    [Description("TOTP mode (implies touch + short challenge).")]
    public bool UseTotp { get; init; }
}

public sealed class OtpHotpSettings : OtpSlotSettings
{
    [CommandOption("--key <HEX>")]
    [Description("20-byte HMAC key (hex).")]
    public string? Key { get; set; }

    [CommandOption("--key-base32 <BASE32>")]
    [Description("20-byte HOTP key in Base32 instead of --key or --generate.")]
    public string? KeyBase32 { get; init; }

    [CommandOption("--generate")]
    [Description("Generate a random HMAC key and display it in hex.")]
    public bool GenerateKey { get; init; }

    [CommandOption("--show-base32")]
    [Description("With --generate, also display the HOTP key in Base32.")]
    public bool ShowBase32 { get; init; }

    [CommandOption("--digits <DIGITS>")]
    [Description("OTP digit count: 6 or 8 (default: 6).")]
    public int? Digits { get; set; }

    [CommandOption("--imf <VALUE>")]
    [Description("Initial moving factor.")]
    public int? Imf { get; set; }

    public override ValidationResult Validate() =>
        OtpHelpers.GetHotpKeyError(Key, KeyBase32, GenerateKey, ShowBase32) is string error
            ? ValidationResult.Error(error)
            : ValidationResult.Success();
}

public sealed class OtpStaticSettings : OtpSlotSettings
{
    [CommandOption("--password <TEXT>")]
    [Description("Password text for static password.")]
    public string? Password { get; set; }

    [CommandOption("--generate")]
    [Description("Generate a random static password.")]
    public bool GeneratePassword { get; init; }

    [CommandOption("--length <N>")]
    [Description("Length of generated password (1-38).")]
    public int? Length { get; set; }

    [CommandOption("--keyboard-layout <LAYOUT>")]
    [Description("Keyboard layout used to translate the password to scan codes: " +
                 "ModHex, en_US, en_UK, de_DE, fr_FR, it_IT, es_US, sv_SE (default: ModHex, compatible with many keyboard layouts).")]
    public string? KeyboardLayout { get; set; }

    public override ValidationResult Validate() =>
        Length is < 1 or > OtpHelpers.MaxStaticPasswordLength
            ? ValidationResult.Error($"--length must be between 1 and {OtpHelpers.MaxStaticPasswordLength}.")
            : ValidationResult.Success();
}

public sealed class OtpYubiOtpSettings : OtpSlotSettings
{
    [CommandOption("--public-id <HEX>")]
    [Description("Public ID (hex, 1-16 bytes).")]
    public string? PublicId { get; set; }

    [CommandOption("--public-id-modhex <MODHEX>")]
    [Description("Public ID (ModHex, 1-16 bytes) instead of --public-id or --serial-public-id.")]
    public string? PublicIdModHex { get; init; }

    [CommandOption("--serial-public-id")]
    [Description("Use device serial number as public ID prefix.")]
    public bool UseSerialPublicId { get; init; }

    [CommandOption("--private-id <HEX>")]
    [Description("Private ID (hex, 6 bytes).")]
    public string? PrivateId { get; set; }

    [CommandOption("--generate-private-id")]
    [Description("Generate random private ID.")]
    public bool GeneratePrivateId { get; init; }

    [CommandOption("--key <HEX>")]
    [Description("AES key (hex, 16 bytes).")]
    public string? Key { get; set; }

    [CommandOption("--generate-key")]
    [Description("Generate random AES key.")]
    public bool GenerateKey { get; init; }

    public override ValidationResult Validate() =>
        OtpHelpers.GetPublicIdError(PublicId, PublicIdModHex, UseSerialPublicId) is string error
            ? ValidationResult.Error(error)
            : ValidationResult.Success();
}

public sealed class OtpCalculateSettings : OtpSlotSettings
{
    [CommandArgument(1, "[CHALLENGE]")]
    [Description("Hex-encoded challenge for HMAC-SHA1 calculation.")]
    public string? Challenge { get; set; }
}

public sealed class OtpNdefSettings : OtpSlotSettings
{
    [CommandOption("--prefix <URI_PREFIX>")]
    [Description("URI prefix for NDEF configuration.")]
    public string? Prefix { get; set; }

    [CommandOption("--ndef-type <TYPE>")]
    [Description("NDEF record type: URI or TEXT (default: URI).")]
    public string? NdefType { get; set; }
}

public sealed class OtpSettingsSettings : OtpSlotSettings
{
    [CommandOption("--pacing <MS>")]
    [Description("Keystroke pacing delay: 10 or 20 ms.")]
    public int? Pacing { get; set; }

    [CommandOption("--no-enter")]
    [Description("Disable carriage return after output.")]
    public bool SkipEnter { get; init; }
}

// ── Helpers ─────────────────────────────────────────────────────────────────

public static partial class OtpHelpers
{
    public static Slot ParseSlot(int slot) =>
        slot switch
        {
            1 => Slot.One,
            2 => Slot.Two,
            _ => throw new ArgumentException($"Invalid slot: {slot}. Must be 1 or 2.")
        };

    public static string FormatSlot(Slot slot) =>
        slot == Slot.One ? "1" : "2";

    public static byte[]? ParseHex(string? hex, string name)
    {
        if (string.IsNullOrEmpty(hex))
        {
            return null;
        }

        try
        {
            return Convert.FromHexString(hex);
        }
        catch (FormatException)
        {
            throw new ArgumentException($"{name} must contain complete hexadecimal byte pairs.");
        }
    }

    public static byte[] RequireHex(string? hex, string name)
    {
        if (string.IsNullOrEmpty(hex))
        {
            throw new ArgumentException($"--{name} is required.");
        }

        return ParseHex(hex, name)!;
    }

    /// <summary>Static password capacity: the fixed, UID and key fields of a slot (16 + 6 + 16 bytes).</summary>
    public const int MaxStaticPasswordLength = 38;

    /// <summary>
    ///     Parses a <c>--keyboard-layout</c> value by enum name, case-insensitively. Defaults to
    ///     <see cref="KeyboardLayout.ModHex" />. Its restricted letter scan codes are compatible with
    ///     many common host layouts, not a guarantee for every layout or input method.
    /// </summary>
    public static KeyboardLayout ParseKeyboardLayout(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? KeyboardLayout.ModHex
            : Enum.TryParse(text, ignoreCase: true, out KeyboardLayout layout) && Enum.IsDefined(layout)
                ? layout
                : throw new ArgumentException(
                    $"Unknown keyboard layout: {text}. Expected one of: {string.Join(", ", Enum.GetNames<KeyboardLayout>())}.");

    /// <summary>
    ///     Builds the slot configuration by translating <paramref name="password" /> to HID scan codes for
    ///     <paramref name="layout" />. Throws <see cref="ArgumentOutOfRangeException" /> for a character the
    ///     layout cannot type.
    /// </summary>
    public static StaticPasswordSlotConfiguration CreateStaticPasswordConfiguration(string password, KeyboardLayout layout) =>
        new(password, layout);

    /// <summary>
    ///     Generates a random password from the characters <paramref name="layout" /> can type, excluding
    ///     whitespace. The ModHex table exposes 32 case-sensitive characters: its 16 letters in
    ///     both lower and upper case. Upper-case entries include the shift modifier.
    /// </summary>
    public static string GenerateStaticPassword(int length, KeyboardLayout layout = KeyboardLayout.ModHex)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(length, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(length, MaxStaticPasswordLength);

        var alphabet = HidCodeTranslator.GetInstance(layout).SupportedCharacters
            .Where(c => !char.IsWhiteSpace(c))
            .ToArray();

        var sb = new StringBuilder(length);
        for (var i = 0; i < length; i++)
        {
            sb.Append(alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)]);
        }

        return sb.ToString();
    }

    /// <summary>
    ///     Builds a 6-byte Yubico OTP public ID from a serial number: <c>FF 00</c> followed by the serial
    ///     as 4 big-endian bytes, the same layout as <c>ykman otp yubiotp --serial-public-id</c>.
    /// </summary>
    public static byte[] EncodeSerialAsPublicId(int serial)
    {
        byte[] publicId = new byte[6];
        publicId[0] = 0xFF;
        publicId[2] = (byte)((serial >> 24) & 0xFF);
        publicId[3] = (byte)((serial >> 16) & 0xFF);
        publicId[4] = (byte)((serial >> 8) & 0xFF);
        publicId[5] = (byte)(serial & 0xFF);
        return publicId;
    }
}

// ── Commands ────────────────────────────────────────────────────────────────

public sealed class OtpInfoCommand : YkCommandBase<GlobalSettings>
{
    protected override ConnectionType[] AppletTransports =>
        [ConnectionType.SmartCard, ConnectionType.HidOtp];

    protected override async Task<int> ExecuteCommandAsync(
        CommandContext context, GlobalSettings settings, YkDeviceContext deviceContext)
    {
        await using var session = await deviceContext.Device.CreateYubiOtpSessionAsync(
            deviceContext.SessionOptions);

        var state = session.GetConfigState();

        OutputHelpers.WriteHeader("OTP Slot Status");
        OutputHelpers.WriteKeyValue("Firmware", state.FirmwareVersion.ToString());

        AnsiConsole.WriteLine();

        var table = OutputHelpers.CreateTable("Property", "Slot 1", "Slot 2");

        try
        {
            table.AddRow(
                "Configured",
                FormatBool(state.IsConfigured(Slot.One)),
                FormatBool(state.IsConfigured(Slot.Two)));
        }
        catch (InvalidOperationException)
        {
            table.AddRow("Configured", "[grey]N/A[/]", "[grey]N/A[/]");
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
            table.AddRow("Touch Triggered", "[grey]N/A[/]", "[grey]N/A[/]");
        }

        table.AddRow("LED Inverted", FormatBool(state.IsLedInverted()), "");

        AnsiConsole.Write(table);
        return ExitCode.Success;
    }

    private static string FormatBool(bool value) =>
        value ? "[green]Yes[/]" : "[grey]No[/]";
}

public sealed class OtpSwapCommand : YkCommandBase<OtpSwapSettings>
{
    protected override ConnectionType[] AppletTransports =>
        [ConnectionType.SmartCard, ConnectionType.HidOtp];

    protected override async Task<int> ExecuteCommandAsync(
        CommandContext context, OtpSwapSettings settings, YkDeviceContext deviceContext)
    {
        if (!settings.Force)
        {
            if (!ConfirmationPrompts.ConfirmDangerous("swap slot 1 and slot 2 configurations"))
            {
                OutputHelpers.WriteInfo("Swap cancelled.");
                return ExitCode.UserCancelled;
            }
        }

        await using var session = await deviceContext.Device.CreateYubiOtpSessionAsync(
            deviceContext.SessionOptions);
        await session.SwapSlotsAsync();

        OutputHelpers.WriteSuccess("Slot 1 and slot 2 configurations swapped.");
        return ExitCode.Success;
    }
}

public sealed class OtpDeleteCommand : YkCommandBase<OtpSlotSettings>
{
    protected override ConnectionType[] AppletTransports =>
        [ConnectionType.SmartCard, ConnectionType.HidOtp];

    protected override async Task<int> ExecuteCommandAsync(
        CommandContext context, OtpSlotSettings settings, YkDeviceContext deviceContext)
    {
        var slot = OtpHelpers.ParseSlot(settings.Slot);
        byte[] accessCode = OtpHelpers.ParseHex(settings.AccessCode, "access-code") ?? [];

        try
        {
            if (!settings.Force)
            {
                if (!ConfirmationPrompts.ConfirmDangerous($"delete slot {OtpHelpers.FormatSlot(slot)} configuration"))
                {
                    OutputHelpers.WriteInfo("Delete cancelled.");
                    return ExitCode.UserCancelled;
                }
            }

            await using var session = await deviceContext.Device.CreateYubiOtpSessionAsync(
                deviceContext.SessionOptions);
            await session.DeleteSlotAsync(slot, accessCode);

            OutputHelpers.WriteSuccess($"Slot {OtpHelpers.FormatSlot(slot)} configuration deleted.");
            return ExitCode.Success;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(accessCode);
        }
    }
}

public sealed class OtpChalRespCommand : YkCommandBase<OtpChalRespSettings>
{
    protected override ConnectionType[] AppletTransports =>
        [ConnectionType.SmartCard, ConnectionType.HidOtp];

    protected override async Task<int> ExecuteCommandAsync(
        CommandContext context, OtpChalRespSettings settings, YkDeviceContext deviceContext)
    {
        var slot = OtpHelpers.ParseSlot(settings.Slot);
        byte[] hmacKey = settings.GenerateKey ? RandomNumberGenerator.GetBytes(20) : OtpHelpers.RequireHex(settings.Key, "key");
        byte[] accessCode = [];

        try
        {
            accessCode = OtpHelpers.ParseHex(settings.AccessCode, "access-code") ?? [];
            if (settings.GenerateKey)
            {
                OutputHelpers.WriteHex("Generated HMAC key", hmacKey);
            }

            if (!settings.Force)
            {
                if (!ConfirmationPrompts.ConfirmDangerous(
                        $"program slot {OtpHelpers.FormatSlot(slot)} with HMAC-SHA1 challenge-response"))
                {
                    OutputHelpers.WriteInfo("Operation cancelled.");
                    return ExitCode.UserCancelled;
                }
            }

            await using var session = await deviceContext.Device.CreateYubiOtpSessionAsync(
                deviceContext.SessionOptions);

            using var config = new HmacSha1SlotConfiguration(hmacKey);

            if (settings.RequireTouch || settings.UseTotp)
            {
                config.RequireTouch();
            }

            if (settings.UseTotp)
            {
                config.UseShortChallenge();
            }

            await session.PutConfigurationAsync(slot, config, currentAccessCode: accessCode);

            OutputHelpers.WriteSuccess(
                $"Slot {OtpHelpers.FormatSlot(slot)} programmed for HMAC-SHA1 challenge-response.");
            return ExitCode.Success;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(hmacKey);
            CryptographicOperations.ZeroMemory(accessCode);
        }
    }
}

public sealed class OtpHotpCommand : YkCommandBase<OtpHotpSettings>
{
    protected override ConnectionType[] AppletTransports =>
        [ConnectionType.SmartCard, ConnectionType.HidOtp];

    protected override async Task<int> ExecuteCommandAsync(
        CommandContext context, OtpHotpSettings settings, YkDeviceContext deviceContext)
    {
        var slot = OtpHelpers.ParseSlot(settings.Slot);
        byte[] accessCode = OtpHelpers.ParseHex(settings.AccessCode, "access-code") ?? [];

        try
        {
            using var config = OtpHelpers.CreateHotpConfiguration(settings.Key, settings.KeyBase32,
                settings.GenerateKey, settings.ShowBase32, settings.Imf ?? 0, Console.Out);

            if (!settings.Force)
            {
                if (!ConfirmationPrompts.ConfirmDangerous(
                        $"program slot {OtpHelpers.FormatSlot(slot)} with HOTP"))
                {
                    OutputHelpers.WriteInfo("Operation cancelled.");
                    return ExitCode.UserCancelled;
                }
            }

            await using var session = await deviceContext.Device.CreateYubiOtpSessionAsync(
                deviceContext.SessionOptions);

            if (settings.Digits == 8)
            {
                config.Use8Digits();
            }

            await session.PutConfigurationAsync(slot, config, currentAccessCode: accessCode);

            OutputHelpers.WriteSuccess($"Slot {OtpHelpers.FormatSlot(slot)} programmed for HOTP.");
            return ExitCode.Success;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(accessCode);
        }
    }
}

public sealed class OtpStaticCommand : YkCommandBase<OtpStaticSettings>
{
    protected override ConnectionType[] AppletTransports =>
        [ConnectionType.SmartCard, ConnectionType.HidOtp];

    protected override async Task<int> ExecuteCommandAsync(
        CommandContext context, OtpStaticSettings settings, YkDeviceContext deviceContext)
    {
        var slot = OtpHelpers.ParseSlot(settings.Slot);
        var layout = OtpHelpers.ParseKeyboardLayout(settings.KeyboardLayout);
        string password;

        if (settings.GeneratePassword)
        {
            int length = settings.Length ?? OtpHelpers.MaxStaticPasswordLength;
            password = OtpHelpers.GenerateStaticPassword(length, layout);
            OutputHelpers.WriteKeyValue("Generated password", password);
        }
        else
        {
            if (string.IsNullOrEmpty(settings.Password))
            {
                OutputHelpers.WriteError("--password or --generate is required.");
                return ExitCode.GenericError;
            }

            password = settings.Password;
        }

        // The YubiKey emits HID scan codes, not characters; translate for the host's layout up front so an
        // untypeable character is reported before any prompt or device access.
        StaticPasswordSlotConfiguration config;
        try
        {
            config = OtpHelpers.CreateStaticPasswordConfiguration(password, layout);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            OutputHelpers.WriteError($"Password contains a character the {layout} keyboard layout cannot type: {ex.Message}");
            return ExitCode.GenericError;
        }

        using var configuration = config;
        byte[] accessCode = OtpHelpers.ParseHex(settings.AccessCode, "access-code") ?? [];

        try
        {
            if (!settings.Force)
            {
                if (!ConfirmationPrompts.ConfirmDangerous(
                        $"program slot {OtpHelpers.FormatSlot(slot)} with static password"))
                {
                    OutputHelpers.WriteInfo("Operation cancelled.");
                    return ExitCode.UserCancelled;
                }
            }

            await using var session = await deviceContext.Device.CreateYubiOtpSessionAsync(
                deviceContext.SessionOptions);

            await session.PutConfigurationAsync(slot, config, currentAccessCode: accessCode);

            OutputHelpers.WriteSuccess(
                $"Slot {OtpHelpers.FormatSlot(slot)} programmed with static password.");
            return ExitCode.Success;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(accessCode);
        }
    }
}

public sealed class OtpYubiOtpCommand : YkCommandBase<OtpYubiOtpSettings>
{
    protected override ConnectionType[] AppletTransports =>
        [ConnectionType.SmartCard, ConnectionType.HidOtp];

    protected override async Task<int> ExecuteCommandAsync(
        CommandContext context, OtpYubiOtpSettings settings, YkDeviceContext deviceContext)
    {
        var slot = OtpHelpers.ParseSlot(settings.Slot);
        byte[]? publicId = OtpHelpers.ParsePublicId(settings.PublicId, settings.PublicIdModHex, settings.UseSerialPublicId);
        byte[]? privateId = null;
        byte[]? aesKey = null;
        byte[] accessCode = OtpHelpers.ParseHex(settings.AccessCode, "access-code") ?? [];

        try
        {
            // Private ID
            if (settings.GeneratePrivateId)
            {
                privateId = RandomNumberGenerator.GetBytes(6);
                OutputHelpers.WriteHex("Generated private ID", privateId);
            }
            else
            {
                privateId = OtpHelpers.ParseHex(settings.PrivateId, "private-id");
                if (privateId is null)
                {
                    OutputHelpers.WriteError("--private-id or --generate-private-id is required.");
                    return ExitCode.GenericError;
                }
            }

            // AES Key
            if (settings.GenerateKey)
            {
                aesKey = RandomNumberGenerator.GetBytes(16);
                OutputHelpers.WriteHex("Generated AES key", aesKey);
            }
            else
            {
                aesKey = OtpHelpers.ParseHex(settings.Key, "key");
                if (aesKey is null)
                {
                    OutputHelpers.WriteError("--key or --generate-key is required.");
                    return ExitCode.GenericError;
                }
            }

            if (!settings.Force)
            {
                if (!ConfirmationPrompts.ConfirmDangerous(
                        $"program slot {OtpHelpers.FormatSlot(slot)} with Yubico OTP"))
                {
                    OutputHelpers.WriteInfo("Operation cancelled.");
                    return ExitCode.UserCancelled;
                }
            }

            await using var session = await deviceContext.Device.CreateYubiOtpSessionAsync(
                deviceContext.SessionOptions);

            publicId ??= OtpHelpers.EncodeSerialAsPublicId(await session.GetSerialNumberAsync());
            using var config = new YubiOtpSlotConfiguration(publicId, privateId, aesKey);

            await session.PutConfigurationAsync(slot, config, currentAccessCode: accessCode);

            OutputHelpers.WriteSuccess(
                $"Slot {OtpHelpers.FormatSlot(slot)} programmed with Yubico OTP.");
            OtpHelpers.WritePublicId(publicId);
            return ExitCode.Success;
        }
        finally
        {
            if (aesKey is not null) CryptographicOperations.ZeroMemory(aesKey);
            if (privateId is not null) CryptographicOperations.ZeroMemory(privateId);
            CryptographicOperations.ZeroMemory(accessCode);
        }
    }
}

public sealed class OtpCalculateCommand : YkCommandBase<OtpCalculateSettings>
{
    protected override ConnectionType[] AppletTransports =>
        [ConnectionType.SmartCard, ConnectionType.HidOtp];

    protected override async Task<int> ExecuteCommandAsync(
        CommandContext context, OtpCalculateSettings settings, YkDeviceContext deviceContext)
    {
        var slot = OtpHelpers.ParseSlot(settings.Slot);

        if (string.IsNullOrEmpty(settings.Challenge))
        {
            OutputHelpers.WriteError("CHALLENGE argument is required (hex-encoded).");
            return ExitCode.GenericError;
        }

        byte[] challenge = OtpHelpers.RequireHex(settings.Challenge, "CHALLENGE");
        Memory<byte> response = default;

        try
        {
            await using var session = await deviceContext.Device.CreateYubiOtpSessionAsync(
                deviceContext.SessionOptions);

            response = await session.CalculateHmacSha1Async(slot, challenge);

            OutputHelpers.WriteHeader("HMAC-SHA1 Challenge-Response");
            OutputHelpers.WriteKeyValue("Slot", OtpHelpers.FormatSlot(slot));
            OutputHelpers.WriteHex("Challenge", challenge);
            OutputHelpers.WriteHex("Response", response.Span);

            return ExitCode.Success;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(challenge);
            CryptographicOperations.ZeroMemory(response.Span);
        }
    }
}

public sealed class OtpNdefCommand : YkCommandBase<OtpNdefSettings>
{
    protected override ConnectionType[] AppletTransports =>
        [ConnectionType.SmartCard, ConnectionType.HidOtp];

    protected override async Task<int> ExecuteCommandAsync(
        CommandContext context, OtpNdefSettings settings, YkDeviceContext deviceContext)
    {
        var slot = OtpHelpers.ParseSlot(settings.Slot);
        byte[] accessCode = OtpHelpers.ParseHex(settings.AccessCode, "access-code") ?? [];

        NdefType ndefType = settings.NdefType?.ToUpperInvariant() switch
        {
            null or "URI" => NdefType.Uri,
            "TEXT" => NdefType.Text,
            _ => throw new ArgumentException($"Invalid --ndef-type: {settings.NdefType}. Must be URI or TEXT.")
        };

        try
        {
            if (!settings.Force)
            {
                if (!ConfirmationPrompts.ConfirmDangerous(
                        $"configure NDEF on slot {OtpHelpers.FormatSlot(slot)}"))
                {
                    OutputHelpers.WriteInfo("Operation cancelled.");
                    return ExitCode.UserCancelled;
                }
            }

            await using var session = await deviceContext.Device.CreateYubiOtpSessionAsync(
                deviceContext.SessionOptions);

            if (settings.Prefix is { } content)
            {
                await session.SetNdefConfigurationAsync(slot, content, accessCode, ndefType);
            }
            else
            {
                await session.DisableNdefAsync(slot, accessCode);
            }

            OutputHelpers.WriteSuccess($"Slot {OtpHelpers.FormatSlot(slot)} NDEF configured.");
            return ExitCode.Success;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(accessCode);
        }
    }
}

public sealed class OtpSettingsCommand : YkCommandBase<OtpSettingsSettings>
{
    protected override ConnectionType[] AppletTransports =>
        [ConnectionType.SmartCard, ConnectionType.HidOtp];

    protected override async Task<int> ExecuteCommandAsync(
        CommandContext context, OtpSettingsSettings settings, YkDeviceContext deviceContext)
    {
        var slot = OtpHelpers.ParseSlot(settings.Slot);
        byte[] accessCode = OtpHelpers.ParseHex(settings.AccessCode, "access-code") ?? [];

        try
        {
            if (!settings.Force)
            {
                if (!ConfirmationPrompts.ConfirmDangerous(
                        $"update settings on slot {OtpHelpers.FormatSlot(slot)}"))
                {
                    OutputHelpers.WriteInfo("Operation cancelled.");
                    return ExitCode.UserCancelled;
                }
            }

            await using var session = await deviceContext.Device.CreateYubiOtpSessionAsync(
                deviceContext.SessionOptions);

            using var config = new UpdateConfiguration();

            if (settings.Pacing == 10)
            {
                config.PacingChar10();
            }
            else if (settings.Pacing == 20)
            {
                config.PacingChar20();
            }

            if (settings.SkipEnter)
            {
                config.AppendCr(false);
            }

            await session.UpdateConfigurationAsync(slot, config, currentAccessCode: accessCode);

            OutputHelpers.WriteSuccess($"Slot {OtpHelpers.FormatSlot(slot)} settings updated.");
            return ExitCode.Success;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(accessCode);
        }
    }
}
