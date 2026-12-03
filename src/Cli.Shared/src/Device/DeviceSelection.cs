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

using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;

namespace Yubico.YubiKit.Cli.Shared.Device;

/// <summary>
/// Represents a selected YubiKey device with its identifying information.
/// Shared across all CLI tools.
/// </summary>
/// <param name="Device">The selected YubiKey device.</param>
/// <param name="SerialNumber">The device serial number, if available.</param>
/// <param name="FormFactor">The device form factor.</param>
/// <param name="FirmwareVersion">The firmware version string.</param>
/// <param name="ConnectionType">The available connection set displayed for this device.</param>
public record DeviceSelection(
    IYubiKey Device,
    int? SerialNumber,
    FormFactor FormFactor,
    string FirmwareVersion,
    ConnectionType ConnectionType)
{
    /// <summary>
    /// Last-known discovery metadata or this invocation's best-effort fallback result.
    /// Commands requiring current configuration must explicitly read live Management information.
    /// Current Core FIPS-mask decoding and flagged form-factor values need independent interpretation;
    /// establish application approval and product-family eligibility separately from display metadata.
    /// </summary>
    public DeviceInfo? Info { get; init; }

    /// <summary>Gets or initializes the product name to display for the selected device, or null when no name is known.</summary>
    /// <remarks>
    ///     <see cref="DeviceSelector"/> sets this once, when it creates the selection, from
    ///     <see cref="IYubiKey.Name"/> or, when that is null, from the name the device reports in <see cref="Info"/>.
    ///     The value stays the same if <see cref="Info"/> or the device's metadata changes later; select the device
    ///     again to pick up a name from newer metadata. A selection created with the constructor has a
    ///     null name, and <see cref="DisplayName"/> then uses "YubiKey" in its place; set this property to show a name.
    ///     The value is not escaped; escape it for the output medium.
    /// </remarks>
    public string? DeviceName { get; init; }

    /// <summary>
    /// Gets a display string for this device, for example
    /// "YubiKey 5 NFC - Enhanced PIN · S/N 125 · SmartCard, FIDO HID, OTP HID".
    /// </summary>
    /// <remarks>The name, serial number and connections, separated by " · "; a missing serial number is left out.</remarks>
    public string DisplayName => Join(
        DeviceName ?? "YubiKey",
        SerialNumber is { } serial ? $"S/N {serial}" : null,
        ConnectionTypeFormatter.Format(ConnectionType));

    // Joins the parts that are present with " · ", which stays readable next to names that contain " - ".
    internal static string Join(params string?[] parts) =>
        string.Join(" · ", parts.Where(part => !string.IsNullOrEmpty(part)));
}