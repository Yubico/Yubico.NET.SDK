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

namespace Yubico.YubiKit.Piv.Examples.PivTool.PivExamples.Results;

/// <summary>
/// Result of a PIV RSA decryption operation.
/// </summary>
public sealed record DecryptionResult
{
    /// <summary>
    /// Gets whether the decryption operation succeeded.
    /// </summary>
    public bool IsSuccess { get; init; }

    /// <summary>
    /// Gets plaintext when successful. This sample's read-only view has no ordinary clearing API;
    /// prefer direct SDK DecryptAsync for caller-owned mutable Memory and clear its Span after use.
    /// </summary>
    public ReadOnlyMemory<byte> DecryptedData { get; init; }

    /// <summary>
    /// Gets the error message when the operation failed.
    /// </summary>
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// Gets the time taken for the operation in milliseconds.
    /// </summary>
    public long ElapsedMilliseconds { get; init; }

    /// <summary>
    /// Creates a successful decryption result.
    /// </summary>
    public static DecryptionResult Succeeded(ReadOnlyMemory<byte> data, long elapsedMs) =>
        new() { IsSuccess = true, DecryptedData = data, ElapsedMilliseconds = elapsedMs };

    /// <summary>
    /// Creates a failed decryption result.
    /// </summary>
    public static DecryptionResult Failed(string error) =>
        new() { IsSuccess = false, ErrorMessage = error };
}