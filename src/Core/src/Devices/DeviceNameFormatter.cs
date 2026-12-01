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

namespace Yubico.YubiKit.Core.Devices;

// Keeps names compatible with the Rust yubikit crate's get_name, including the device-info parser corrections
// and fixups it applies first, except that there is no preview designation. Corrections apply only to the
// values used for naming: never change the reported DeviceInfo fields or FirmwareVersion, which feature checks use.
internal static class DeviceNameFormatter
{
    internal static string? Format(DeviceInfo info)
    {
        if (!string.IsNullOrEmpty(info.ReportedName))
            return info.ReportedName;

        var firmware = GetNamingFirmwareVersion(info);
        if (firmware is null)
            return null;

        var version = NumericVersion(firmware);
        var usbSupported = GetNamingUsbCapabilities(info);
        var securityKey = IsSecurityKey(info, version, usbSupported);
        var fips = info.IsFips || firmware is { Major: 4, Minor: 4 };

        if (securityKey && version < 0x050100)
            return (usbSupported & DeviceCapabilities.Fido2) == 0 ? "FIDO U2F Security Key" : "Security Key by Yubico";

        if (!securityKey && firmware.Major < 5)
            return FormatLegacy(firmware, usbSupported, fips);

        return version >= 0x050100
            ? BuildModernName(info, usbSupported, securityKey, fips, version)
            : "YubiKey 5";
    }

    internal static FirmwareVersion? GetNamingFirmwareVersion(DeviceInfo info) =>
        info.VersionQualifier is { Type: VersionQualifierType.Alpha or VersionQualifierType.Beta } qualifier
            ? qualifier.FirmwareVersion
            : info.NamingBaseFirmwareVersion ?? info.FirmwareVersion;

    private static int NumericVersion(FirmwareVersion version) =>
        (version.Major << 16) | (version.Minor << 8) | version.Patch;

    private static DeviceCapabilities GetNamingUsbCapabilities(DeviceInfo info) =>
        // As in Rust's parser, the 4.2.4 correction keys on the reported (or default) version, before any qualifier applies.
        (info.NamingBaseFirmwareVersion ?? info.FirmwareVersion) is { Major: 4, Minor: 2, Patch: 4 }
            ? (DeviceCapabilities)0x003F
            : (DeviceCapabilities)((int)info.UsbSupported & 0xFFFF);

    private static bool IsSecurityKey(DeviceInfo info, int version, DeviceCapabilities usbSupported) =>
        info.IsSky || (info.SerialNumber is null or 0 && version < 0x050208 && IsFidoOnly(usbSupported));

    private static bool IsFidoOnly(DeviceCapabilities supported)
    {
        const DeviceCapabilities nonFido = DeviceCapabilities.Otp | DeviceCapabilities.Oath | DeviceCapabilities.Piv |
            DeviceCapabilities.OpenPgp | DeviceCapabilities.HsmAuth;
        const DeviceCapabilities fido = DeviceCapabilities.U2f | DeviceCapabilities.Fido2;
        return (supported & nonFido) == 0 && (supported & fido) != 0;
    }

    private static string FormatLegacy(FirmwareVersion version, DeviceCapabilities usbSupported, bool fips) =>
        version.Major switch
        {
            0 => $"YubiKey ({version})",
            3 => "YubiKey NEO",
            4 when fips => "YubiKey FIPS (4 Series)",
            4 when usbSupported == (DeviceCapabilities.Otp | DeviceCapabilities.U2f) => "YubiKey Edge",
            4 => "YubiKey 4",
            _ => "YubiKey"
        };

    private static string BuildModernName(DeviceInfo info, DeviceCapabilities usbSupported, bool securityKey, bool fips, int version)
    {
        var bio = IsBio(info.FormFactor);
        var parts = new List<string>(5);
        if (securityKey)
            parts.Add("Security Key");
        else
        {
            parts.Add("YubiKey");
            if (!bio)
                parts.Add("5");
        }

        var connector = info.FormFactor switch
        {
            FormFactor.UsbCKeychain or FormFactor.UsbCNano or FormFactor.UsbCBiometricKeychain => "C",
            FormFactor.UsbCLightning => "Ci",
            _ => null
        };
        if (connector is not null)
            parts.Add(connector);

        var form = GetFormSuffix(info.FormFactor, HasNamingNfc(info, version), bio);
        if (form is not null)
            parts.Add(form);
        var edition = GetEditionSuffix(info, usbSupported, securityKey, fips, bio);
        if (edition is not null)
            parts.Add(edition);

        return string.Join(' ', parts).Replace("5 C", "5C", StringComparison.Ordinal).Replace("5 A", "5A", StringComparison.Ordinal);
    }

    private static bool IsBio(FormFactor form) => form is FormFactor.UsbABiometricKeychain or FormFactor.UsbCBiometricKeychain;

    private static bool HasNamingNfc(DeviceInfo info, int version) =>
        info.HasNfcSupportedTransport && (info.FormFactor switch
        {
            FormFactor.UsbANano or FormFactor.UsbCNano or FormFactor.UsbCLightning => false,
            FormFactor.UsbCKeychain when version < 0x050204 => false,
            _ => true
        });

    private static string? GetFormSuffix(FormFactor form, bool nfc, bool bio)
    {
        if (form is FormFactor.UsbANano or FormFactor.UsbCNano)
            return "Nano";
        if (nfc)
            return "NFC";
        if (form == FormFactor.UsbAKeychain)
            return "A";
        return bio ? "Bio" : null;
    }

    private static string? GetEditionSuffix(DeviceInfo info, DeviceCapabilities usbSupported, bool securityKey, bool fips, bool bio)
    {
        if (fips)
            return "FIPS";
        if (bio)
            return IsFidoOnly(usbSupported) ? "- FIDO Edition"
                : (usbSupported & DeviceCapabilities.Piv) != 0 ? "- Multi-protocol Edition" : null;
        if (securityKey && info.SerialNumber is not null and not 0)
            return "- Enterprise Edition";
        return info.HasPinComplexity && !securityKey ? "- Enhanced PIN" : null;
    }
}