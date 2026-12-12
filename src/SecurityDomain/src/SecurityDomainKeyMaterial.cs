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

using System.Buffers;
using System.Security.Cryptography;
using Yubico.YubiKit.Core.Protocols.SmartCard.Scp;
using Yubico.YubiKit.Core.Utilities;

namespace Yubico.YubiKit.SecurityDomain;

internal static class SecurityDomainKeyMaterial
{
    private const byte KeyTypeAes = 0x88;

    internal static void ValidateCheckSum(ReadOnlySpan<byte> expected, ReadOnlySpan<byte> actual)
    {
        if (!CryptographicOperations.FixedTimeEquals(expected, actual))
            throw new InvalidOperationException("Checksum validation failed");
    }

    internal static void EncodeKeyComponent(
        ReadOnlySpan<byte> key,
        DataEncryptor encryptor,
        TlvWriter writer)
    {
        Span<byte> kcv = stackalloc byte[3];
        CalculateKcv(key, kcv);

        byte[]? keyBuffer = null;
        byte[]? encrypted = null;
        try
        {
            keyBuffer = ArrayPool<byte>.Shared.Rent(key.Length);
            key.CopyTo(keyBuffer);
            encrypted = encryptor(keyBuffer.AsSpan(0, key.Length));

            writer.Write(KeyTypeAes, encrypted);

            // The check value is length-prefixed without a tag.
            writer.WriteRaw([(byte)kcv.Length]);
            writer.WriteRaw(kcv);
        }
        finally
        {
            if (keyBuffer is not null)
            {
                CryptographicOperations.ZeroMemory(keyBuffer.AsSpan(0, key.Length));
                ArrayPool<byte>.Shared.Return(keyBuffer);
            }

            if (encrypted is not null)
                CryptographicOperations.ZeroMemory(encrypted);
        }
    }

    internal static void ValidateKcv(StaticKeys staticKeys, byte expectedKvn, ReadOnlySpan<byte> response)
    {
        if (response.Length != 10)
            throw new InvalidOperationException("Expected the returned KVN and exactly three key check values.");

        if (response[0] != expectedKvn)
            throw new InvalidOperationException("Returned key version does not match the imported key version.");

        Span<byte> expectedKcvEnc = stackalloc byte[3];
        Span<byte> expectedKcvMac = stackalloc byte[3];
        Span<byte> expectedKcvDek = stackalloc byte[3];

        try
        {
            CalculateKcv(staticKeys.Enc, expectedKcvEnc);
            CalculateKcv(staticKeys.Mac, expectedKcvMac);
            CalculateKcv(staticKeys.Dek, expectedKcvDek);

            if (!CryptographicOperations.FixedTimeEquals(expectedKcvEnc, response.Slice(1, 3)))
                throw new InvalidOperationException("ENC key check value mismatch");

            if (!CryptographicOperations.FixedTimeEquals(expectedKcvMac, response.Slice(4, 3)))
                throw new InvalidOperationException("MAC key check value mismatch");

            if (!CryptographicOperations.FixedTimeEquals(expectedKcvDek, response.Slice(7, 3)))
                throw new InvalidOperationException("DEK key check value mismatch");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(expectedKcvEnc);
            CryptographicOperations.ZeroMemory(expectedKcvMac);
            CryptographicOperations.ZeroMemory(expectedKcvDek);
        }
    }

    private static void CalculateKcv(ReadOnlySpan<byte> key, Span<byte> output)
    {
        using var aes = Aes.Create();

        aes.SetKey(key);
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.None;

        Span<byte> kcvInput = stackalloc byte[16];
        kcvInput.Fill(0x01);

        Span<byte> iv = stackalloc byte[16];
        iv.Clear();

        Span<byte> encrypted = stackalloc byte[16];
        try
        {
            aes.EncryptCbc(kcvInput, iv, encrypted, PaddingMode.None);
            encrypted[..3].CopyTo(output);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(encrypted);
        }
    }
}