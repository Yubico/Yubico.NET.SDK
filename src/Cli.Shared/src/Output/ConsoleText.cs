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

namespace Yubico.YubiKit.Cli.Shared.Output;

/// <summary>
/// Prepares untrusted text, such as a name a YubiKey reports about itself, for display on one console line.
/// </summary>
public static class ConsoleText
{
    private const char Replacement = '\uFFFD';

    /// <summary>
    /// Replaces every control character, and the Unicode line and paragraph separators (U+2028, U+2029), with U+FFFD.
    /// </summary>
    /// <remarks>
    /// The result cannot break a line or start a terminal escape sequence. It is not escaped for Spectre.Console
    /// markup; sanitize first, then escape it with <c>Markup.Escape</c> or a helper that escapes, such as
    /// <see cref="OutputHelpers.WriteKeyValue"/>.
    /// </remarks>
    /// <param name="text">The text to display, or null.</param>
    /// <returns>The sanitized text, or null when <paramref name="text"/> is null.</returns>
    public static string? Sanitize(string? text)
    {
        if (text is null || !text.Any(IsUnsafe))
        {
            return text;
        }

        return string.Create(text.Length, text, static (span, source) =>
        {
            for (var i = 0; i < source.Length; i++)
            {
                span[i] = IsUnsafe(source[i]) ? Replacement : source[i];
            }
        });
    }

    private static bool IsUnsafe(char c) => char.IsControl(c) || c is '\u2028' or '\u2029';
}