// Copyright 2026 Yubico AB
// Licensed under the Apache License, Version 2.0.

using System.Buffers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Yubico.YubiKit.Cli.Shared.Output;
using Yubico.YubiKit.Core.Utilities;
using Yubico.YubiKit.YubiOtp;

namespace Yubico.YubiKit.Cli.Commands.Otp;

public static partial class OtpHelpers
{
    private const int HotpKeyLength = 20;
    public const string HotpSourceError = "Choose exactly one HOTP key source: --key HEX, --key-base32 BASE32 or --generate.";
    public const string HotpDisplayError = "Use --show-base32 with --generate only.";
    public const string PublicIdError = "Choose exactly one public ID: --public-id HEX or --public-id-modhex MODHEX (1-16 bytes), or --serial-public-id.";

    public static string? GetPublicIdError(string? hex, string? modHex, bool useSerial) =>
        (hex, modHex, useSerial) switch
        {
            (null, null, true) => null,
            ({ Length: >= 2 and <= 32 }, null, false) => null,
            (null, { Length: >= 2 and <= 32 }, false) => null,
            _ => PublicIdError
        };

    /// <summary>Returns the public ID bytes, or null to read the serial number when the session opens.</summary>
    public static byte[]? ParsePublicId(string? hex, string? modHex, bool useSerial)
    {
        if (GetPublicIdError(hex, modHex, useSerial) is string error) { throw new ArgumentException(error); }
        if (modHex is null) { return ParseHex(hex, "public-id"); }

        byte[] id = new byte[ModHex.GetMaxDecodedLength(modHex.Length)];
        if (!ModHex.TryDecode(modHex, id, out _))
        {
            throw new ArgumentException("--public-id-modhex must contain complete ModHex pairs.");
        }

        return id;
    }

    public static void WritePublicId(ReadOnlySpan<byte> publicId)
    {
        OutputHelpers.WriteHex("Public ID (hex)", publicId);
        OutputHelpers.WriteKeyValue("Public ID (ModHex)", ModHex.Encode(publicId));
    }

    public static string? GetHotpKeyError(string? hex, string? base32, bool generate, bool showBase32) =>
        (hex, base32, generate) switch
        {
            (null, null, true) => null,
            (not null, null, false) or (null, not null, false) => showBase32 ? HotpDisplayError : null,
            _ => HotpSourceError
        };

    /// <summary>Creates a caller-owned configuration. Pass a null writer to suppress generated key output.</summary>
    public static HotpSlotConfiguration CreateHotpConfiguration(
        string? hex, string? base32, bool generate, bool showBase32, int imf, TextWriter? output)
    {
        if (GetHotpKeyError(hex, base32, generate, showBase32) is string error) { throw new ArgumentException(error); }

        Span<byte> key = stackalloc byte[HotpKeyLength];
        HotpSlotConfiguration? config = null;
        try
        {
            if (generate)
            {
                RandomNumberGenerator.Fill(key);
            }
            else
            {
                DecodeHotpKey(hex, base32, key);
            }

            config = new HotpSlotConfiguration(key, imf);
            if (generate && output is not null) { WriteGeneratedHotpKey(output, key, showBase32); }
            return config;
        }
        catch
        {
            config?.Dispose();
            throw;
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    private static void DecodeHotpKey(string? hex, string? base32, Span<byte> key)
    {
        if (base32 is not null)
        {
            if (!Base32.TryDecode(base32, key, out int written) || written != key.Length)
            {
                throw new ArgumentException("--key-base32 must encode exactly 20 bytes in Base32.");
            }
        }
        else if (Convert.FromHexString(hex.AsSpan(), key, out _, out int written) != OperationStatus.Done || written != key.Length)
        {
            throw new ArgumentException("--key must encode exactly 20 bytes in hexadecimal.");
        }
    }

    private static void WriteGeneratedHotpKey(TextWriter output, ReadOnlySpan<byte> key, bool showBase32)
    {
        Span<char> text = stackalloc char[HotpKeyLength * 2];
        try
        {
            Convert.TryToHexString(key, text, out int written);
            output.Write("  Generated HMAC key: ");
            output.WriteLine(text[..written]);
            if (showBase32)
            {
                written = Base32.Encode(key, text);
                output.Write("  Generated HMAC key (Base32): ");
                output.WriteLine(text[..written]);
            }
        }
        finally { CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(text)); }
    }
}