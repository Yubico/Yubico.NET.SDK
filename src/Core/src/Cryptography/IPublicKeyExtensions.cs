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
/// Extension methods for <see cref="IPublicKey"/>.
/// </summary>
public static class IPublicKeyExtensions
{
    /// <summary>
    /// Casts the given <see cref="IPublicKey"/> to the specified type.
    /// </summary>
    /// <param name="key">The public key to cast. It must not be <see langword="null"/>.</param>
    /// <typeparam name="T">The concrete key type to cast to, such as <see cref="ECPublicKey"/> or <see cref="RSAPublicKey"/>.</typeparam>
    /// <returns>The same <paramref name="key"/> instance, typed as <typeparamref name="T"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is null.</exception>
    /// <exception cref="InvalidCastException"><paramref name="key"/> is not a <typeparamref name="T"/>.</exception>
    public static T Cast<T>(this IPublicKey key) where T : class, IPublicKey
    {
        ArgumentNullException.ThrowIfNull(key);
        return key as T ?? throw new InvalidCastException($"Cannot cast {key.GetType()} to {typeof(T)}");
    }
}