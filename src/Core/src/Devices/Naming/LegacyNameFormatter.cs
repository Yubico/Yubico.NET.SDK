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

namespace Yubico.YubiKit.Core.Devices.Naming;

/// <summary>Names keys on firmware below 5.1.</summary>
internal static class LegacyNameFormatter
{
    // For example "YubiKey (0.3.2)", "YubiKey NEO", "YubiKey Edge", "YubiKey FIPS (4 Series)" or "YubiKey 4".
    internal static string Format(DeviceInfo info, FirmwareVersion version) =>
        info.IsSecurityKey(version) ? FormatSecurityKey(info) : FormatYubiKey(info, version);

    // "FIDO U2F Security Key" without FIDO2 over USB, "Security Key by Yubico" with it.
    private static string FormatSecurityKey(DeviceInfo info) =>
        (info.NamingUsbCapabilities & DeviceCapabilities.Fido2) == 0 ? "FIDO U2F Security Key" : "Security Key by Yubico";

    private static string FormatYubiKey(DeviceInfo info, FirmwareVersion version) =>
        version switch
        {
            { Major: 0 } => $"YubiKey ({version})",
            { Major: 3 } => "YubiKey NEO",
            { Major: 4 } when info.IsFips || version.Minor == 4 => "YubiKey FIPS (4 Series)",
            { Major: 4 } when info.NamingUsbCapabilities == (DeviceCapabilities.Otp | DeviceCapabilities.U2f) => "YubiKey Edge",
            { Major: 4 } => "YubiKey 4",
            { Major: 5 } => "YubiKey 5",
            _ => "YubiKey"
        };
}