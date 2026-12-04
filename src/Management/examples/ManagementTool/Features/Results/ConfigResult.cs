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

namespace Yubico.YubiKit.Management.Examples.ManagementTool.Features.Results;

/// <summary>
/// Result of a device configuration operation.
/// </summary>
public sealed record ConfigResult
{
    /// <summary>
    /// Gets whether the configuration operation succeeded.
    /// </summary>
    public bool IsSuccess { get; init; }

    /// <summary>
    /// Gets the reboot request flag supplied by the configuration wrapper on success.
    /// This does not observe whether a reboot is pending, needed or completed.
    /// </summary>
    public bool IsRebootRequired { get; init; }

    /// <summary>
    /// Gets the error message when the operation failed.
    /// </summary>
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// Creates a successful configuration result.
    /// </summary>
    /// <param name="isRebootRequired">The wrapper's requested reboot flag, not an observed device requirement.</param>
    public static ConfigResult Succeeded(bool isRebootRequired = false) =>
        new() { IsSuccess = true, IsRebootRequired = isRebootRequired };

    /// <summary>
    /// Creates a failed configuration result.
    /// </summary>
    public static ConfigResult Failed(string error) =>
        new() { IsSuccess = false, ErrorMessage = error };
}