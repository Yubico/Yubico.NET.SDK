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

/// <summary>Names keys on firmware 5.1 and later: the YubiKey 5, Security Key and Bio series.</summary>
internal static class YubiKey5NameFormatter
{
    internal static string Format(DeviceInfo info, FirmwareVersion version)
    {
        var usbSupported = GetUsbCapabilities(info);
        var securityKey = IsSecurityKey(info, version, usbSupported);
        var bio = IsBio(info.FormFactor);
        string?[] parts =
        [
            GetSeries(securityKey, bio),
            GetConnector(info.FormFactor),
            GetForm(info.FormFactor, HasNfc(info, version), bio),
            GetEdition(info, usbSupported, securityKey, bio)
        ];

        return string.Join(' ', parts.OfType<string>())
            .Replace("5 C", "5C", StringComparison.Ordinal)
            .Replace("5 A", "5A", StringComparison.Ordinal);
    }

    // The 4.2.4 correction keys on the reported (or default) version, so it also applies when an alpha or beta
    // qualifier supplies a 5.x naming version.
    private static DeviceCapabilities GetUsbCapabilities(DeviceInfo info) =>
        (info.NamingBaseFirmwareVersion ?? info.FirmwareVersion) is { Major: 4, Minor: 2, Patch: 4 }
            ? (DeviceCapabilities)0x003F
            : (DeviceCapabilities)((int)info.UsbSupported & 0xFFFF);

    // Serial-less FIDO-only keys before 5.2.8 are Security Keys even without the Security Key flag.
    private static bool IsSecurityKey(DeviceInfo info, FirmwareVersion version, DeviceCapabilities usbSupported) =>
        info.IsSky ||
        (info.SerialNumber is null or 0 &&
         version is ({ Major: 5, Minor: < 2 } or { Major: 5, Minor: 2, Patch: < 8 }) &&
         IsFidoOnly(usbSupported));

    private static bool IsFidoOnly(DeviceCapabilities supported)
    {
        const DeviceCapabilities nonFido = DeviceCapabilities.Otp | DeviceCapabilities.Oath | DeviceCapabilities.Piv |
            DeviceCapabilities.OpenPgp | DeviceCapabilities.HsmAuth;
        const DeviceCapabilities fido = DeviceCapabilities.U2f | DeviceCapabilities.Fido2;
        return (supported & nonFido) == 0 && (supported & fido) != 0;
    }

    private static bool IsBio(FormFactor form) => form is FormFactor.UsbABiometricKeychain or FormFactor.UsbCBiometricKeychain;

    // Nano and Ci keys never carry "NFC" in their name, nor do USB-C keychains before 5.2.4.
    private static bool HasNfc(DeviceInfo info, FirmwareVersion version) =>
        info.HasNfcSupportedTransport && (info.FormFactor switch
        {
            FormFactor.UsbANano or FormFactor.UsbCNano or FormFactor.UsbCLightning => false,
            FormFactor.UsbCKeychain => version is not ({ Major: 5, Minor: < 2 } or { Major: 5, Minor: 2, Patch: < 4 }),
            _ => true
        });

    private static string GetSeries(bool securityKey, bool bio) =>
        securityKey ? "Security Key" : bio ? "YubiKey" : "YubiKey 5";

    private static string? GetConnector(FormFactor form) =>
        form switch
        {
            FormFactor.UsbCKeychain or FormFactor.UsbCNano or FormFactor.UsbCBiometricKeychain => "C",
            FormFactor.UsbCLightning => "Ci",
            _ => null
        };

    private static string? GetForm(FormFactor form, bool nfc, bool bio)
    {
        if (form is FormFactor.UsbANano or FormFactor.UsbCNano)
            return "Nano";
        if (nfc)
            return "NFC";
        if (form == FormFactor.UsbAKeychain)
            return "A";
        return bio ? "Bio" : null;
    }

    private static string? GetEdition(DeviceInfo info, DeviceCapabilities usbSupported, bool securityKey, bool bio)
    {
        if (info.IsFips)
            return "FIPS";
        if (bio)
            return IsFidoOnly(usbSupported) ? "- FIDO Edition"
                : (usbSupported & DeviceCapabilities.Piv) != 0 ? "- Multi-protocol Edition" : null;
        if (securityKey && info.SerialNumber is not null and not 0)
            return "- Enterprise Edition";
        return info.HasPinComplexity && !securityKey ? "- Enhanced PIN" : null;
    }
}