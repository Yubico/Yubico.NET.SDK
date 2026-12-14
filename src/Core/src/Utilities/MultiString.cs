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

using System.Text;

namespace Yubico.YubiKit.Core.Utilities;

/// <summary>
///     Utilities for working with multi null-terminated strings.
/// </summary>
public static class MultiString
{
    private static readonly char[] _separator = ['\0'];

    /// <summary>
    ///     Converts the byte array representing a multi-null-terminated string and return them as
    ///     .NET strings.
    /// </summary>
    /// <param name="value">Multi-string to convert.</param>
    /// <param name="encoding">Encoding to use for interpreting the strings.</param>
    /// <returns>Array of converted strings.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> or <paramref name="encoding"/> is null.</exception>
    public static string[] GetStrings(byte[] value, Encoding encoding)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(encoding);

        return encoding
            .GetString(value)
            .Split(_separator, StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>
    ///     Converts an array of strings to a multi-null-terminated string.
    /// </summary>
    /// <param name="value">Array of strings.</param>
    /// <param name="encoding">Encoding to apply to the multi-string.</param>
    /// <returns>Byte array containing multi-string.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> or <paramref name="encoding"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="value"/> contains a null element.</exception>
    public static byte[] GetBytes(string[] value, Encoding encoding)
    {
        ArgumentNullException.ThrowIfNull(value);

        ArgumentNullException.ThrowIfNull(encoding);

        if (value.Length == 0) return [];

        if (Array.Exists(value, static str => str is null))
        {
            throw new ArgumentException("The string array must not contain null elements.", nameof(value));
        }

        // Take a reasonable guess at the initial buffer size. Hopefully in the worst case, List
        // would only need to resize once. A multiplier of 2 is a reasonable buffer for unicode
        // length for both UTF-8 and UTF-16.
        var initialLength = value.Sum(str => str.Length) * 2;

        List<byte> multiString = new(initialLength);
        var nullBytes = encoding.GetBytes("\0");

        foreach (var str in value)
        {
            multiString.AddRange(encoding.GetBytes(str));
            multiString.AddRange(nullBytes);
        }

        multiString.AddRange(nullBytes);

        return multiString.ToArray();
    }
}