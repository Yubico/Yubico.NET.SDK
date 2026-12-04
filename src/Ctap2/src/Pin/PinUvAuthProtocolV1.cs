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
/// PIN/UV authentication protocol version 1 implementation.
/// </summary>
/// <remarks>
/// <para>
/// V1 uses:
/// <list type="bullet">
///   <item><description>ECDH P-256 for key agreement</description></item>
///   <item><description>SHA-256 of raw ECDH output as shared secret (32 bytes)</description></item>
///   <item><description>AES-256-CBC with zero IV and no AES padding</description></item>
///   <item><description>HMAC-SHA-256 for authentication (truncated to 16 bytes)</description></item>
/// </list>
/// </para>
/// <para>
/// V1 uses the same 32-byte shared secret for AES and HMAC. V2 derives separate keys, prefixes
/// ciphertext with a random IV, and uses full 32-byte tags. Callers may prefer V2 when both sides
/// support it; constructing this object does not negotiate a protocol with the authenticator.
/// </para>
/// <para>
/// The instance retains no keys. Dispose marks it disposed: cryptographic operations then throw,
/// while Version and AuthenticationTagLength remain readable. Caller-owned outputs are not cleared
/// by disposal. Encapsulate clears its raw ECDH secret after derivation, and AES operations clear
/// their temporary key/input arrays; this is not an end-to-end or all-exception-path cleanup guarantee.
/// </para>
/// <para>
/// See: https://fidoalliance.org/specs/fido-v2.1-ps-20210615/fido-client-to-authenticator-protocol-v2.1-ps-errata-20220621.html#pinProto1
/// </para>
/// </remarks>
public sealed class PinUvAuthProtocolV1 : IPinUvAuthProtocol
{
    private const int AesKeyLength = 32;
    private const int AesBlockSize = 16;
    private const int SharedSecretLength = 32;
    private const int V1AuthTagLength = 16;

    private bool _isDisposed;

    /// <inheritdoc />
    public int Version => 1;

    /// <inheritdoc />
    public int AuthenticationTagLength => V1AuthTagLength;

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

        // V1 KDF: SHA-256(z)
        var sharedSecret = new byte[SharedSecretLength];
        SHA256.HashData(z, sharedSecret);
        return sharedSecret;
    }

    /// <inheritdoc />
    public byte[] Encrypt(ReadOnlySpan<byte> key, ReadOnlySpan<byte> plaintext)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);

        if (key.Length != SharedSecretLength)
        {
            throw new ArgumentException(
                $"Key must be {SharedSecretLength} bytes.", nameof(key));
        }

        if (plaintext.Length == 0 || plaintext.Length % AesBlockSize != 0)
        {
            throw new ArgumentException(
                $"Plaintext must be a non-empty multiple of {AesBlockSize} bytes.", nameof(plaintext));
        }

        using var aes = Aes.Create();
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.None;
        byte[]? keyArray = null;
        byte[]? inputArray = null;
        try
        {
            keyArray = key.ToArray();
            aes.Key = keyArray;
            aes.IV = new byte[AesBlockSize];

            var ciphertext = new byte[plaintext.Length];

            inputArray = plaintext.ToArray();
            using (var encryptor = aes.CreateEncryptor())
            {
                encryptor.TransformBlock(inputArray, 0, inputArray.Length, ciphertext, 0);
            }

            return ciphertext;
        }
        finally
        {
            if (keyArray is not null) CryptographicOperations.ZeroMemory(keyArray);
            if (inputArray is not null) CryptographicOperations.ZeroMemory(inputArray);
        }
    }

    /// <inheritdoc />
    public byte[] Decrypt(ReadOnlySpan<byte> key, ReadOnlySpan<byte> ciphertext)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);

        if (key.Length != SharedSecretLength)
        {
            throw new ArgumentException(
                $"Key must be {SharedSecretLength} bytes.", nameof(key));
        }

        // V1 ciphertext format: encrypted data only (no IV prefix)
        if (ciphertext.Length == 0 || ciphertext.Length % AesBlockSize != 0)
        {
            throw new ArgumentException(
                $"Ciphertext must be a non-empty multiple of {AesBlockSize}.",
                nameof(ciphertext));
        }

        using var aes = Aes.Create();
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.None;
        byte[]? keyArray = null;
        byte[]? inputArray = null;
        byte[]? plaintext = null;
        try
        {
            keyArray = key.ToArray();
            aes.Key = keyArray;
            aes.IV = new byte[AesBlockSize];

            plaintext = new byte[ciphertext.Length];

            inputArray = ciphertext.ToArray();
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
            if (inputArray is not null) CryptographicOperations.ZeroMemory(inputArray);
        }
    }

    /// <inheritdoc />
    public byte[] Authenticate(ReadOnlySpan<byte> key, ReadOnlySpan<byte> message)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);

        // V1 PIN token can be 16 or 32 bytes
        if (key.Length != 16 && key.Length != SharedSecretLength)
        {
            throw new ArgumentException(
                $"Key must be 16 or {SharedSecretLength} bytes.", nameof(key));
        }

        // Compute HMAC-SHA-256
        Span<byte> fullHash = stackalloc byte[32];
        try
        {
            HMACSHA256.HashData(key, message, fullHash);
            return fullHash[..V1AuthTagLength].ToArray();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(fullHash);
        }
    }

    /// <inheritdoc />
    public bool Verify(ReadOnlySpan<byte> key, ReadOnlySpan<byte> message, ReadOnlySpan<byte> signature)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);

        if (signature.Length != V1AuthTagLength)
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
