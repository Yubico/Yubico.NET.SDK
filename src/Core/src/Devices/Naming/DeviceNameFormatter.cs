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

// Keeps names compatible with the Rust yubikit crate's get_name, including the device-info parser corrections
// and fixups it applies first, except that there is no preview designation. Corrections apply only to the
// values used for naming: never change the reported DeviceInfo fields or FirmwareVersion, which feature checks use.
internal static class DeviceNameFormatter
{
    internal static string? Format(DeviceInfo info)
    {
        if (!string.IsNullOrEmpty(info.Name))
            return info.Name;

        return GetNamingFirmwareVersion(info) switch
        {
            null => null,
            { Major: >= 6 } version => YubiKey5NameFormatter.Format(info, version),
            { Major: 5, Minor: >= 1 } version => YubiKey5NameFormatter.Format(info, version),
            { } version => LegacyNameFormatter.Format(info, version),
        };
    }

    // Alpha and beta firmware reports its real version only in the qualifier; tag 0x05 can hold a placeholder.
    private static FirmwareVersion? GetNamingFirmwareVersion(DeviceInfo info) =>
        info.VersionQualifier is { Type: VersionQualifierType.Alpha or VersionQualifierType.Beta } qualifier
            ? qualifier.FirmwareVersion
            : info.NamingBaseFirmwareVersion ?? info.FirmwareVersion;
}