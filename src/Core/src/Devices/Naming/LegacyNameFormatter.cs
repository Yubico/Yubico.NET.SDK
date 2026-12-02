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
    internal static string Format(DeviceInfo info, FirmwareVersion version)
    {
        var usbSupported = GetUsbCapabilities(info);
        return IsSecurityKey(info, usbSupported)
            ? FormatSecurityKey(usbSupported)
            : FormatYubiKey(info, version, usbSupported);
    }

    // Firmware 4.2.4 reports incorrect USB capabilities. The correction keys on the reported (or default) version,
    // before any qualifier applies.
    private static DeviceCapabilities GetUsbCapabilities(DeviceInfo info) =>
        (info.NamingBaseFirmwareVersion ?? info.FirmwareVersion) is { Major: 4, Minor: 2, Patch: 4 }
            ? (DeviceCapabilities)0x003F
            : (DeviceCapabilities)((int)info.UsbSupported & 0xFFFF);

    // Every version in this range is before 5.2.8, so a serial-less FIDO-only key is a Security Key.
    private static bool IsSecurityKey(DeviceInfo info, DeviceCapabilities usbSupported) =>
        info.IsSky || (info.SerialNumber is null or 0 && IsFidoOnly(usbSupported));

    private static bool IsFidoOnly(DeviceCapabilities supported)
    {
        const DeviceCapabilities nonFido = DeviceCapabilities.Otp | DeviceCapabilities.Oath | DeviceCapabilities.Piv |
            DeviceCapabilities.OpenPgp | DeviceCapabilities.HsmAuth;
        const DeviceCapabilities fido = DeviceCapabilities.U2f | DeviceCapabilities.Fido2;
        return (supported & nonFido) == 0 && (supported & fido) != 0;
    }

    private static string FormatSecurityKey(DeviceCapabilities usbSupported) =>
        (usbSupported & DeviceCapabilities.Fido2) == 0 ? "FIDO U2F Security Key" : "Security Key by Yubico";

    private static string FormatYubiKey(DeviceInfo info, FirmwareVersion version, DeviceCapabilities usbSupported) =>
        version switch
        {
            { Major: 0 } => $"YubiKey ({version})",
            { Major: 3 } => "YubiKey NEO",
            { Major: 4 } when info.IsFips || version.Minor == 4 => "YubiKey FIPS (4 Series)",
            { Major: 4 } when usbSupported == (DeviceCapabilities.Otp | DeviceCapabilities.U2f) => "YubiKey Edge",
            { Major: 4 } => "YubiKey 4",
            { Major: 5 } => "YubiKey 5",
            _ => "YubiKey"
        };
}