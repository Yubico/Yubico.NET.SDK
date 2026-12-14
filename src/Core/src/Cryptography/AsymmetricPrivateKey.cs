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

namespace Yubico.YubiKit.Core.Cryptography;

/// <summary>
/// Abstract base class for private key implementations.
/// </summary>
/// <remarks>
/// Disposal zeroes the key-owned private material and marks the wrapper disposed. Dispose keys explicitly;
/// this base class has no finalizer. Caller inputs, exported arrays, and runtime/provider copies have
/// separate lifetimes and are not cleared by disposing this wrapper.
/// <para>
/// Concrete implementations include <see cref="ECPrivateKey"/>, <see cref="RSAPrivateKey"/> and <see cref="Curve25519PrivateKey"/>,
/// each providing algorithm-specific key handling and cryptographic operations.
/// </para>
/// </remarks>
public abstract class AsymmetricPrivateKey : IPrivateKey, IDisposable
{
    /// <inheritdoc />
    public abstract KeyInfo KeyInfo { get; }

    private bool _isDisposed;

    // Only the SDK's concrete key types derive from this class.
    private protected AsymmetricPrivateKey()
    {
    }

    /// <inheritdoc /> 
    public abstract KeyType KeyType { get; }

    /// <summary>
    /// Creates a private key of the type that a PKCS#8 private key encodes.
    /// </summary>
    /// <param name="encodedKey">
    /// The borrowed DER-encoded PKCS#8 private key. This method copies the decoded key material and
    /// does not modify or clear the input.
    /// </param>
    /// <returns>
    /// A new <see cref="ECPrivateKey"/>, <see cref="RSAPrivateKey"/> or <see cref="Curve25519PrivateKey"/>
    /// that owns and clears its copied private-key material. The caller disposes it.
    /// </returns>
    /// <remarks>
    /// The algorithm identifier selects the type: rsaEncryption, id-ecPublicKey with a modeled named curve,
    /// X25519 or Ed25519. Each type then applies the same checks as its own <c>CreateFromPkcs8</c> factory,
    /// such as <see cref="ECPrivateKey.CreateFromPkcs8(ReadOnlyMemory{byte})"/>. Use that factory instead when
    /// your code accepts only one key type.
    /// </remarks>
    /// <exception cref="NotSupportedException">
    /// The algorithm identifier names an algorithm other than RSA, EC, X25519 or Ed25519, an EC key uses a
    /// curve the SDK does not model, or the RSA modulus length is not supported.
    /// </exception>
    /// <exception cref="System.Security.Cryptography.CryptographicException">
    /// The PKCS#8 version or private-key encoding is invalid, an EC private value does not have the length its
    /// curve requires, or the key components are inconsistent.
    /// </exception>
    /// <exception cref="PlatformNotSupportedException">
    /// The key is an EC key that includes its public point, and the host provider does not support the key's
    /// curve.
    /// </exception>
    /// <exception cref="System.Formats.Asn1.AsnContentException">The ASN.1 structure or algorithm parameters are malformed.</exception>
    public static IPrivateKey CreateFromPkcs8(ReadOnlyMemory<byte> encodedKey) =>
        AsnPrivateKeyDecoder.CreatePrivateKey(encodedKey);

    /// <inheritdoc />
    public abstract byte[] ExportPkcs8PrivateKey();

    /// <summary>
    /// Zeroes the key-owned private material. <see cref="Dispose"/> calls this once.
    /// </summary>
    /// <remarks>
    /// Read the backing storage directly: members guarded by <see cref="ThrowIfDisposed"/> are not used here.
    /// </remarks>
    private protected abstract void ClearKeyMaterial();

    /// <summary>
    /// Zeroes the private key data and disposes the object.
    /// </summary>
    /// <remarks>
    /// After disposal, members that expose or export private material throw <see cref="ObjectDisposedException"/>.
    /// </remarks>
    public void Dispose()
    {
        if (!_isDisposed)
        {
            ClearKeyMaterial();
            _isDisposed = true;
        }

        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Throws an <see cref="ObjectDisposedException"/> if this instance has been disposed.
    /// </summary>
    /// <exception cref="ObjectDisposedException">
    /// Thrown when this method is called after the object has been disposed.
    /// </exception>
    /// <remarks>
    /// This method should be called at the beginning of all public methods and properties
    /// in derived classes to prevent operations on disposed cryptographic key material.
    /// The exception message includes the concrete type name for debugging purposes.
    /// </remarks>
    private protected void ThrowIfDisposed()
    {
        if (_isDisposed)
        {
            throw new ObjectDisposedException(GetType().Name);
        }
    }
}