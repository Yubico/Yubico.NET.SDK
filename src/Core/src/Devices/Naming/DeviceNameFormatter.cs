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

// Picks the naming rules for the key's firmware era. Below firmware 6 the names match the Rust yubikit crate's
// get_name, except that there is no preview designation. Naming corrections apply only to the values used for
// naming: never change the reported DeviceInfo fields or FirmwareVersion, which feature checks use.
internal static class DeviceNameFormatter
{
    // Firmware 6 and later: reported or derived display name. Firmware 5.1 up to 6: "YubiKey 5C NFC - Enhanced PIN".
    // Below 5.1: "YubiKey NEO". Null when there is no firmware version.
    internal static string? Format(DeviceInfo info) =>
        GetNamingFirmwareVersion(info) switch
        {
            null => null,
            { Major: >= 6 } version => YubiKey6AndLaterNameFormatter.Format(info, version),
            { Major: 5, Minor: >= 1 } version => YubiKey5NameFormatter.Format(info, version),
            { } version => LegacyNameFormatter.Format(info, version),
        };

    // Alpha and beta firmware reports its real version only in the qualifier; tag 0x05 can hold a placeholder.
    // A beta key whose qualifier says 6.0.0 is named as firmware 6, whatever tag 0x05 holds (0.0.1 on one beta).
    private static FirmwareVersion? GetNamingFirmwareVersion(DeviceInfo info) =>
        info.VersionQualifier is { Type: VersionQualifierType.Alpha or VersionQualifierType.Beta } qualifier
            ? qualifier.FirmwareVersion
            : info.NamingBaseFirmwareVersion ?? info.FirmwareVersion;
}