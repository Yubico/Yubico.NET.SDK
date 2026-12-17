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

using Yubico.YubiKit.Cli.Commands.Otp;

namespace Yubico.YubiKit.YubiOtp.Examples.OtpTool;

/// <summary>
/// Parsed options using a ykman-like command structure, not a compatibility guarantee.
/// Commands that take a slot use positional 1 or 2. See the module README for sample limitations.
/// </summary>
public sealed record CliOptions
{
    /// <summary>
    /// The command to execute (info, swap, delete, chalresp, hotp, static, yubiotp, calculate, ndef, settings).
    /// </summary>
    public required string Command { get; init; }

    /// <summary>
    /// The slot to operate on (1 or 2). Positional argument for commands that require it.
    /// </summary>
    public Slot? Slot { get; init; }

    /// <summary>
    /// Hex-encoded current 6-byte code for write authentication, not a new code setting.
    /// Programming/settings omit the new code and can remove protection; swap ignores this option.
    /// Global option: --access-code HEX.
    /// </summary>
    public string? AccessCode { get; init; }
    public bool DeleteAccessCode { get; init; }

    /// <summary>
    /// Whether to skip confirmation prompts (-f / --force).
    /// </summary>
    public bool Force { get; init; }

    /// <summary>
    /// Whether to output JSON (--json / -j). Also bypasses confirmation even without Force;
    /// generated-secret output differs from human mode.
    /// </summary>
    public bool UseJson { get; init; }

    // -- chalresp options --

    /// <summary>
    /// Generate a random HMAC key (--generate).
    /// </summary>
    public bool GenerateHmacKey { get; init; }

    /// <summary>
    /// Require physical touch for challenge-response (--require-touch).
    /// </summary>
    public bool RequireTouch { get; init; }

    /// <summary>
    /// Hex-encoded key material for programming operations (--key HEX).
    /// </summary>
    public string? Key { get; init; }

    // -- hotp options --

    public string? KeyBase32 { get; init; }
    public bool ShowBase32 { get; init; }

    /// <summary>
    /// Number of HOTP digits: 6 or 8 (--digits 6|8).
    /// </summary>
    public int? Digits { get; init; }

    /// <summary>
    /// Initial moving factor (--imf VALUE), in steps of 16 from 0 through 1,048,560.
    /// </summary>
    public int? Imf { get; init; }

    // -- static options --

    /// <summary>
    /// Password text for static password programming (--password TEXT).
    /// </summary>
    public string? Password { get; init; }

    /// <summary>
    /// Length of generated static password (--length N).
    /// </summary>
    public int? Length { get; init; }

    /// <summary>
    /// Keyboard layout for static-password translation (--keyboard-layout LAYOUT, default: ModHex).
    /// </summary>
    public string? KeyboardLayout { get; init; }

    // -- yubiotp options --

    /// <summary>
    /// Use device serial number as public ID prefix (--serial-public-id).
    /// </summary>
    public bool UseSerialPublicId { get; init; }

    /// <summary>
    /// Generate random private ID (--generate-private-id).
    /// </summary>
    public bool GeneratePrivateId { get; init; }

    /// <summary>
    /// Generate random AES key (--generate-key).
    /// </summary>
    public bool GenerateKey { get; init; }

    /// <summary>
    /// Hex-encoded public ID for Yubico OTP (--public-id HEX).
    /// </summary>
    public string? PublicId { get; init; }
    public string? PublicIdModHex { get; init; }

    /// <summary>
    /// Hex-encoded private ID for Yubico OTP (--private-id HEX).
    /// </summary>
    public string? PrivateId { get; init; }

    // -- calculate options --

    /// <summary>
    /// Required hex challenge (positional after SLOT); the current command has no stdin fallback.
    /// </summary>
    public string? Challenge { get; init; }

    // -- ndef options --

    /// <summary>
    /// URI prefix for NDEF configuration (--prefix URI_PREFIX).
    /// </summary>
    public string? Prefix { get; init; }

    /// <summary>
    /// NDEF record type: TEXT or URI (--ndef-type TEXT|URI).
    /// </summary>
    public string? NdefTypeValue { get; init; }

    // -- settings options --

    /// <summary>
    /// Pacing delay between keystrokes: 10 or 20 ms (--pacing 10|20).
    /// </summary>
    public int? Pacing { get; init; }

    /// <summary>
    /// Requests no carriage return (--no-enter). The fresh full-mask UpdateConfiguration already
    /// has AppendCr clear; this command does not preserve unspecified current slot flags.
    /// </summary>
    public bool SkipEnter { get; init; }

    /// <summary>
    /// Parses command-line arguments into a <see cref="CliOptions"/> instance.
    /// Uses positional SLOT where required. Parsed secret strings are immutable and cannot be zeroed.
    /// </summary>
    public static CliOptions? Parse(string[] args)
    {
        if (args.Length == 0)
        {
            PrintHelp();
            return null;
        }

        string command = args[0].ToLowerInvariant();

        if (command is "--help" or "-h" or "help")
        {
            PrintHelp();
            return null;
        }

        Slot? slot = null;
        string? accessCode = null;
        bool deleteAccessCode = false;
        bool force = false;
        bool useJson = false;
        bool generateHmacKey = false;
        bool requireTouch = false;
        string? key = null;
        string? keyBase32 = null;
        bool showBase32 = false;
        int? digits = null;
        int? imf = null;
        string? password = null;
        int? length = null;
        string? keyboardLayout = null;
        bool useSerialPublicId = false;
        bool generatePrivateId = false;
        bool generateKey = false;
        string? publicId = null;
        string? publicIdModHex = null;
        string? privateId = null;
        string? challenge = null;
        string? prefix = null;
        string? ndefTypeValue = null;
        int? pacing = null;
        bool skipEnter = false;

        // Parse positional SLOT argument (first non-flag arg after command)
        int startIndex = 1;
        if (CommandRequiresSlot(command) && args.Length > 1 && !args[1].StartsWith('-'))
        {
            if (int.TryParse(args[1], out int slotNum))
            {
                slot = slotNum switch
                {
                    1 => YubiOtp.Slot.One,
                    2 => YubiOtp.Slot.Two,
                    _ => throw new ArgumentException($"Invalid slot: {slotNum}. Must be 1 or 2.")
                };
                startIndex = 2;

                // For calculate, the next positional arg is the challenge
                if (command == "calculate" && args.Length > 2 && !args[2].StartsWith('-'))
                {
                    challenge = args[2];
                    startIndex = 3;
                }
            }
            else
            {
                throw new ArgumentException($"Invalid slot: {args[1]}. Must be 1 or 2.");
            }
        }

        for (int i = startIndex; i < args.Length; i++)
        {
            string arg = args[i];

            switch (arg)
            {
                case "--access-code":
                    accessCode = ConsumeValue(args, ref i, "access-code");
                    break;

                case "--delete-access-code":
                    deleteAccessCode = true;
                    break;

                case "--force" or "-f":
                    force = true;
                    break;

                case "--json" or "-j":
                    useJson = true;
                    break;

                case "--generate":
                    generateHmacKey = true;
                    break;

                case "--require-touch":
                    requireTouch = true;
                    break;

                case "--key":
                    key = ConsumeValue(args, ref i, "key");
                    break;

                case "--key-base32" when command == "hotp":
                    keyBase32 = ConsumeValue(args, ref i, "key-base32");
                    break;

                case "--show-base32" when command == "hotp":
                    showBase32 = true;
                    break;

                case "--digits":
                    string digitsStr = ConsumeValue(args, ref i, "digits");
                    if (!int.TryParse(digitsStr, out int d) || d is not (6 or 8))
                    {
                        throw new ArgumentException("--digits must be 6 or 8.");
                    }

                    digits = d;
                    break;

                case "--imf":
                    string imfStr = ConsumeValue(args, ref i, "imf");
                    if (!int.TryParse(imfStr, out int imfVal))
                    {
                        throw new ArgumentException("--imf must be an integer.");
                    }

                    imf = imfVal;
                    break;

                case "--password":
                    password = ConsumeValue(args, ref i, "password");
                    break;

                case "--length":
                    string lenStr = ConsumeValue(args, ref i, "length");
                    if (!int.TryParse(lenStr, out int lenVal) || lenVal < 1 || lenVal > 38)
                    {
                        throw new ArgumentException("--length must be between 1 and 38.");
                    }

                    length = lenVal;
                    break;

                case "--keyboard-layout":
                    keyboardLayout = ConsumeValue(args, ref i, "keyboard-layout");
                    break;

                case "--serial-public-id":
                    useSerialPublicId = true;
                    break;

                case "--generate-private-id":
                    generatePrivateId = true;
                    break;

                case "--generate-key":
                    generateKey = true;
                    break;

                case "--public-id":
                    publicId = ConsumeValue(args, ref i, "public-id");
                    break;

                case "--public-id-modhex" when command == "yubiotp":
                    publicIdModHex = ConsumeValue(args, ref i, "public-id-modhex");
                    break;

                case "--private-id":
                    privateId = ConsumeValue(args, ref i, "private-id");
                    break;

                case "--prefix":
                    prefix = ConsumeValue(args, ref i, "prefix");
                    break;

                case "--ndef-type":
                    ndefTypeValue = ConsumeValue(args, ref i, "ndef-type");
                    break;

                case "--pacing":
                    string pacingStr = ConsumeValue(args, ref i, "pacing");
                    if (!int.TryParse(pacingStr, out int pacingVal) || pacingVal is not (10 or 20))
                    {
                        throw new ArgumentException("--pacing must be 10 or 20.");
                    }

                    pacing = pacingVal;
                    break;

                case "--no-enter":
                    skipEnter = true;
                    break;

                case "--help" or "-h":
                    PrintCommandHelp(command);
                    return null;

                default:
                    throw new ArgumentException("Unknown option. Run the command with --help to list its options.");
            }
        }

        var options = new CliOptions
        {
            Command = command,
            Slot = slot,
            AccessCode = accessCode,
            DeleteAccessCode = deleteAccessCode,
            Force = force,
            UseJson = useJson,
            GenerateHmacKey = generateHmacKey,
            RequireTouch = requireTouch,
            Key = key,
            KeyBase32 = keyBase32,
            ShowBase32 = showBase32,
            Digits = digits,
            Imf = imf,
            Password = password,
            Length = length,
            KeyboardLayout = keyboardLayout,
            UseSerialPublicId = useSerialPublicId,
            GeneratePrivateId = generatePrivateId,
            GenerateKey = generateKey,
            PublicId = publicId,
            PublicIdModHex = publicIdModHex,
            PrivateId = privateId,
            Challenge = challenge,
            Prefix = prefix,
            NdefTypeValue = ndefTypeValue,
            Pacing = pacing,
            SkipEnter = skipEnter
        };
        options.Validate();
        return options;
    }

    private void Validate()
    {
        if (Command == "swap" && AccessCode is not null)
        {
            throw new ArgumentException("swap does not accept --access-code.");
        }

        bool canDeleteCode = Command is "chalresp" or "hotp" or "static" or "yubiotp" or "settings";
        if (DeleteAccessCode && (AccessCode is null || !canDeleteCode))
        {
            throw new ArgumentException("--delete-access-code requires --access-code and a programming or settings command.");
        }

        if (UseJson && !Force && (canDeleteCode || Command is "swap" or "delete" or "ndef"))
        {
            throw new ArgumentException("JSON writes require explicit --force.");
        }

        string? error = Command switch
        {
            "hotp" => OtpHelpers.GetHotpKeyError(Key, KeyBase32, GenerateHmacKey, ShowBase32),
            "yubiotp" => OtpHelpers.GetPublicIdError(PublicId, PublicIdModHex, UseSerialPublicId),
            _ => null
        };
        if (error is not null) { throw new ArgumentException(error); }
    }

    /// <summary>
    /// Prints sample usage.
    /// </summary>
    public static void PrintHelp()
    {
        Console.WriteLine("""
            OtpTool - YubiKey OTP configuration demo (not for production)

            USAGE:
              OtpTool <command> [SLOT] [options]

            COMMANDS:
              info                        Display OTP slot status
              swap                        Swap slot 1 and slot 2 configurations
              delete SLOT [-f]            Delete a slot configuration
              chalresp SLOT [options]     Program HMAC-SHA1 challenge-response
              hotp SLOT [options]         Program HOTP (event-based OTP)
              static SLOT [options]       Program static password
              yubiotp SLOT [options]      Program Yubico OTP
              calculate SLOT CHALLENGE    Perform challenge-response calculation
              ndef SLOT [options]         Configure NDEF for NFC
              settings SLOT [options]     Update slot settings (flags only)

            GLOBAL OPTIONS:
              --access-code HEX           Current 6-byte code on protected writes
              --delete-access-code        Remove protection when programming/updating (default: keep it)
              --force, -f                 Skip confirmation prompts
              --json, -j                  Output in JSON format (writes require --force)
              --help, -h                  Show help

            EXAMPLES:
              OtpTool info
              OtpTool info --json
              OtpTool chalresp 2 --generate --require-touch
              OtpTool chalresp 2 --key 0102...1314 --require-touch
              OtpTool hotp 1 --key 0102...1314 --digits 8
              OtpTool hotp 1 --generate --show-base32
              OtpTool static 2 --generate --length 16
              OtpTool yubiotp 1 --generate-key --generate-private-id --serial-public-id
              OtpTool calculate 2 48656C6C6F
              OtpTool delete 2 -f
              OtpTool swap
              OtpTool ndef 1 --prefix https://example.com/
              OtpTool settings 2 --pacing 20 --no-enter
            """);
    }

    /// <summary>
    /// Prints help for a specific command.
    /// </summary>
    public static void PrintCommandHelp(string command)
    {
        string help = command switch
        {
            "info" => """
                OtpTool info - Display OTP slot status

                USAGE: OtpTool info [--json]
                """,

            "swap" => """
                OtpTool swap - Swap slot 1 and slot 2 configurations

                USAGE: OtpTool swap [-f]
                """,

            "delete" => """
                OtpTool delete - Delete a slot configuration

                USAGE: OtpTool delete SLOT [-f] [--access-code HEX]
                """,

            "chalresp" => """
                OtpTool chalresp - Program HMAC-SHA1 challenge-response

                USAGE: OtpTool chalresp SLOT [options]

                OPTIONS:
                  --key HEX                 20-byte HMAC-SHA1 key (hex)
                  --generate                Generate random key
                  --require-touch           Require physical touch
                  --access-code HEX         Current access code
                """,

            "hotp" => """
                OtpTool hotp - Program HOTP (event-based OTP)

                USAGE: OtpTool hotp SLOT [options]

                OPTIONS:
                  --key HEX                 20-byte HMAC key (hex)
                  --key-base32 BASE32       20-byte HOTP key instead of --key or --generate
                  --generate                Generate a random key and display it in hex unless using --json
                  --show-base32             With --generate, also display Base32 unless using --json
                  --digits 6|8              OTP digit count (default: 6)
                  --imf VALUE               Initial moving factor: 0–1048560 in steps of 16 (default: 0)
                  --access-code HEX         Current access code
                """,

            "static" => """
                OtpTool static - Program static password

                USAGE: OtpTool static SLOT [options]

                OPTIONS:
                  --password TEXT            Password text
                  --generate                Generate a lowercase ModHex password
                  --length N                Length of generated password (1-38)
                  --keyboard-layout LAYOUT  Keyboard layout (default: ModHex)
                  --access-code HEX         Current access code
                """,

            "yubiotp" => """
                OtpTool yubiotp - Program Yubico OTP

                USAGE: OtpTool yubiotp SLOT [options]

                OPTIONS:
                  --public-id HEX           Public ID (hex, 1-16 bytes)
                  --public-id-modhex MODHEX Public ID (ModHex, 1-16 bytes) instead of hex or serial
                  --serial-public-id        Use device serial as public ID
                  --private-id HEX          Private ID (hex, 6 bytes)
                  --generate-private-id     Generate random private ID
                  --key HEX                 AES key (hex, 16 bytes)
                  --generate-key            Generate random AES key
                  --access-code HEX         Current access code
                """,

            "calculate" => """
                OtpTool calculate - Perform HMAC-SHA1 challenge-response

                USAGE: OtpTool calculate SLOT CHALLENGE

                CHALLENGE is a required hex-encoded value. Calculation prefers OTP HID when available.
                """,

            "ndef" => """
                OtpTool ndef - Configure NDEF for NFC

                USAGE: OtpTool ndef SLOT [options]

                OPTIONS:
                  --prefix URI_PREFIX       URI prefix for NDEF
                  --ndef-type TEXT|URI       NDEF record type (default: URI)
                  --access-code HEX         Current access code
                """,

            "settings" => """
                OtpTool settings - Update slot settings (flags only)

                USAGE: OtpTool settings SLOT [options]

                OPTIONS:
                  --pacing 10|20            Keystroke pacing delay (ms)
                  --no-enter                Disable carriage return after output
                  --access-code HEX         Current access code
                """,

            _ => $"Unknown command: {command}. Run 'OtpTool --help' for usage."
        };

        Console.WriteLine(help);
    }

    private static bool CommandRequiresSlot(string command) =>
        command is "delete" or "chalresp" or "hotp" or "static" or "yubiotp"
            or "calculate" or "ndef" or "settings";

    private static string ConsumeValue(string[] args, ref int index, string optionName)
    {
        if (index + 1 >= args.Length)
        {
            throw new ArgumentException($"--{optionName} requires a value.");
        }

        return args[++index];
    }
}