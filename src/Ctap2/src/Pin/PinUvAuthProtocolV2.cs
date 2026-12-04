// Copyright 2025 Yubico AB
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

namespace Yubico.YubiKit.Ctap2.Pin;

/// <summary>
/// PIN/UV authentication protocol version 2 implementation.
/// </summary>
/// <remarks>
/// <para>
/// V2 uses:
/// <list type="bullet">
///   <item><description>ECDH P-256 for key agreement</description></item>
///   <item><description>Two independent HKDF-SHA-256 derivations with info "CTAP2 HMAC key" and "CTAP2 AES key", each producing 32 bytes (64 bytes total)</description></item>
///   <item><description>AES-256-CBC with random IV and no AES padding</description></item>
///   <item><description>HMAC-SHA-256 for authentication (full 32-byte output)</description></item>
/// </list>
/// </para>
/// <para>
/// The shared secret structure for V2:
/// <code>
/// sharedSecret[0..31]  = HMAC key (32 bytes)
/// sharedSecret[32..63] = AES key (32 bytes)
/// </code>
/// </para>
/// <para>
/// CTAP 2.1 specifies a 32-zero-byte HKDF salt. The empty salt used here is HMAC-equivalent;
/// the two derivations are not a single 64-byte HKDF expansion. Select this protocol only when
/// the authenticator advertises support for version 2.
/// </para>
/// <para>
/// The instance retains no keys. Dispose marks it disposed: cryptographic operations then throw,
/// while Version and AuthenticationTagLength remain readable. Caller-owned outputs are not cleared
/// by disposal. Encapsulate clears its raw ECDH secret and Kdf clears partially derived output on
/// failure; AES clears its named temporary arrays, not every possible failed output or provider copy.
/// </para>
/// <para>
/// See: https://fidoalliance.org/specs/fido-v2.1-ps-20210615/fido-client-to-authenticator-protocol-v2.1-ps-errata-20220621.html#pinProto2
/// </para>
/// </remarks>
public sealed class PinUvAuthProtocolV2 : IPinUvAuthProtocol
{
    private const int AesKeyLength = 32;
    private const int AesBlockSize = 16;
    private const int HmacKeyLength = 32;
    private const int SharedSecretLength = HmacKeyLength + AesKeyLength;

    // Distinct CTAP 2.1 HKDF info values keep HMAC and AES derivations separate.
    private static ReadOnlySpan<byte> HkdfInfoHmacKey => "CTAP2 HMAC key"u8;
    private static ReadOnlySpan<byte> HkdfInfoAesKey => "CTAP2 AES key"u8;

    private bool _isDisposed;

    /// <inheritdoc />
    public int Version => 2;

    /// <inheritdoc />
    public int AuthenticationTagLength => 32;

    /// <inheritdoc />
    public (Dictionary<int, object?> KeyAgreement, byte[] SharedSecret) Encapsulate(
        IReadOnlyDictionary<int, object?> peerCoseKey)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);

        var (keyAgreement, rawZ) = PinUvAuthHelpers.PerformEcdhKeyAgreement(peerCoseKey);
        try
        {
            var sharedSecret = Kdf(rawZ);
            return (keyAgreement, sharedSecret);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(rawZ);
        }
    }

    /// <inheritdoc />
    public byte[] Kdf(ReadOnlySpan<byte> z)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);

        if (z.IsEmpty)
        {
            throw new ArgumentException("Shared secret cannot be empty.", nameof(z));
        }

        // Derive HMAC key and AES key separately using HKDF
        var sharedSecret = new byte[SharedSecretLength];

        try
        {
            // Derive HMAC key: HKDF(z, salt=empty, info="CTAP2 HMAC key")
            HKDF.DeriveKey(
                HashAlgorithmName.SHA256,
                z,
                sharedSecret.AsSpan(0, HmacKeyLength),
                salt: [],
                info: HkdfInfoHmacKey);

            // Derive AES key: HKDF(z, salt=empty, info="CTAP2 AES key")
            HKDF.DeriveKey(
                HashAlgorithmName.SHA256,
                z,
                sharedSecret.AsSpan(HmacKeyLength, AesKeyLength),
                salt: [],
                info: HkdfInfoAesKey);

            return sharedSecret;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(sharedSecret);
            throw;
        }
    }

    /// <inheritdoc />
    public byte[] Encrypt(ReadOnlySpan<byte> key, ReadOnlySpan<byte> plaintext)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);

        if (key.Length != SharedSecretLength)
        {
            throw new ArgumentException(
                $"Key must be {SharedSecretLength} bytes (HMAC key + AES key).", nameof(key));
        }

        if (plaintext.Length == 0 || plaintext.Length % AesBlockSize != 0)
        {
            throw new ArgumentException(
                $"Plaintext must be a non-empty multiple of {AesBlockSize} bytes.", nameof(plaintext));
        }

        // Extract AES key from shared secret
        var aesKey = key.Slice(HmacKeyLength, AesKeyLength);

        using var aes = Aes.Create();
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.None;
        byte[]? keyArray = null;
        byte[]? inputArray = null;
        byte[]? iv = null;
        byte[]? ciphertext = null;
        try
        {
            keyArray = aesKey.ToArray();
            aes.Key = keyArray;

            // Generate random IV
            iv = RandomNumberGenerator.GetBytes(AesBlockSize);
            aes.IV = iv;

            // Encrypt
            ciphertext = new byte[plaintext.Length];

            inputArray = plaintext.ToArray();
            using (var encryptor = aes.CreateEncryptor())
            {
                encryptor.TransformBlock(inputArray, 0, inputArray.Length, ciphertext, 0);
            }

            // Return IV || ciphertext
            var result = new byte[AesBlockSize + ciphertext.Length];
            iv.CopyTo(result, 0);
            ciphertext.CopyTo(result, AesBlockSize);

            return result;
        }
        finally
        {
            if (keyArray is not null) CryptographicOperations.ZeroMemory(keyArray);
            if (inputArray is not null) CryptographicOperations.ZeroMemory(inputArray);
            if (iv is not null) CryptographicOperations.ZeroMemory(iv);
            if (ciphertext is not null) CryptographicOperations.ZeroMemory(ciphertext);
        }
    }

    /// <inheritdoc />
    public byte[] Decrypt(ReadOnlySpan<byte> key, ReadOnlySpan<byte> ciphertext)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);

        if (key.Length != SharedSecretLength)
        {
            throw new ArgumentException(
                $"Key must be {SharedSecretLength} bytes (HMAC key + AES key).", nameof(key));
        }

        // V2 ciphertext format: IV (16 bytes) || encrypted data
        if (ciphertext.Length < AesBlockSize * 2 || ciphertext.Length % AesBlockSize != 0)
        {
            throw new ArgumentException(
                $"Ciphertext must be at least {AesBlockSize * 2} bytes and a multiple of {AesBlockSize}.",
                nameof(ciphertext));
        }

        // Extract AES key from shared secret
        var aesKey = key.Slice(HmacKeyLength, AesKeyLength);
        var iv = ciphertext[..AesBlockSize];
        var encrypted = ciphertext[AesBlockSize..];

        using var aes = Aes.Create();
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.None;
        byte[]? keyArray = null;
        byte[]? ivArray = null;
        byte[]? inputArray = null;
        byte[]? plaintext = null;
        try
        {
            keyArray = aesKey.ToArray();
            ivArray = iv.ToArray();
            aes.Key = keyArray;
            aes.IV = ivArray;

            plaintext = new byte[encrypted.Length];

            inputArray = encrypted.ToArray();
            using (var decryptor = aes.CreateDecryptor())
            {
                decryptor.TransformBlock(inputArray, 0, inputArray.Length, plaintext, 0);
            }

            byte[] result = plaintext;
            plaintext = null;
            return result;
        }
        finally
        {
            if (plaintext is not null) CryptographicOperations.ZeroMemory(plaintext);
            if (keyArray is not null) CryptographicOperations.ZeroMemory(keyArray);
            if (ivArray is not null) CryptographicOperations.ZeroMemory(ivArray);
            if (inputArray is not null) CryptographicOperations.ZeroMemory(inputArray);
        }
    }

    /// <inheritdoc />
    public byte[] Authenticate(ReadOnlySpan<byte> key, ReadOnlySpan<byte> message)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);

        // Key can be either:
        // - 32-byte PIN token (used for pinUvAuthParam computation)
        // - 64-byte shared secret (HMAC key + AES key)
        // In both cases, we use the first 32 bytes as the HMAC key
        if (key.Length != HmacKeyLength && key.Length != SharedSecretLength)
        {
            throw new ArgumentException(
                $"Key must be {HmacKeyLength} bytes (PIN token) or {SharedSecretLength} bytes (shared secret).", nameof(key));
        }

        // Use first 32 bytes as HMAC key (works for both token and shared secret)
        var hmacKey = key[..HmacKeyLength];

        // Compute HMAC-SHA-256 (full 32 bytes for V2)
        var hash = new byte[AuthenticationTagLength];
        HMACSHA256.HashData(hmacKey, message, hash);

        return hash;
    }

    /// <inheritdoc />
    public bool Verify(ReadOnlySpan<byte> key, ReadOnlySpan<byte> message, ReadOnlySpan<byte> signature)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);

        if (signature.Length != AuthenticationTagLength)
        {
            return false;
        }

        var expected = Authenticate(key, message);
        try
        {
            return CryptographicOperations.FixedTimeEquals(expected, signature);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(expected);
        }
    }

    /// <summary>Marks this instance disposed without clearing caller-owned inputs or outputs.</summary>
    public void Dispose()
    {
        _isDisposed = true;
    }
}
