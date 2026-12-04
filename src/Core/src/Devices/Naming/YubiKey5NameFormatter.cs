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

/// <summary>Names keys on firmware 5.1 up to 6.0: the YubiKey 5, Security Key and Bio series.</summary>
internal static class YubiKey5NameFormatter
{
    // Joins series, connector, form and edition with spaces, then closes up "5 C" and "5 A":
    // "YubiKey 5" + "C" + "NFC" + "- Enhanced PIN" -> "YubiKey 5 C NFC - Enhanced PIN"
    // -> "YubiKey 5C NFC - Enhanced PIN". Other examples: "Security Key C NFC - Enterprise Edition" and
    // "YubiKey C Bio - FIDO Edition".
    internal static string Format(DeviceInfo info, FirmwareVersion version)
    {
        var isSecurityKey = info.IsSecurityKey(version);
        string?[] parts =
        [
            GetSeries(info, isSecurityKey),
            GetConnector(info.FormFactor),
            GetForm(info, HasNfc(info, version)),
            GetEdition(info, isSecurityKey)
        ];

        return string.Join(' ', parts.OfType<string>())
            .Replace("5 C", "5C", StringComparison.Ordinal)
            .Replace("5 A", "5A", StringComparison.Ordinal);
    }

    // Nano and Ci keys never carry "NFC" in their name, nor do USB-C keychains before 5.2.4: a 5C Nano with NFC
    // support is "YubiKey 5C Nano", and a 5.2.3 USB-C keychain with NFC support is "YubiKey 5C".
    private static bool HasNfc(DeviceInfo info, FirmwareVersion version) =>
        info.HasNfcSupportedTransport && (info.FormFactor switch
        {
            FormFactor.UsbANano or FormFactor.UsbCNano or FormFactor.UsbCLightning => false,
            FormFactor.UsbCKeychain => version is not ({ Major: 5, Minor: < 2 } or { Major: 5, Minor: 2, Patch: < 4 }),
            _ => true
        });

    // Bio keys drop the "5": "YubiKey C Bio - FIDO Edition".
    private static string GetSeries(DeviceInfo info, bool isSecurityKey) =>
        isSecurityKey ? "Security Key" : info.IsBio ? "YubiKey" : "YubiKey 5";

    // Null for USB-A and unknown form factors, which add no connector word.
    private static string? GetConnector(FormFactor form) =>
        form switch
        {
            FormFactor.UsbCKeychain or FormFactor.UsbCNano or FormFactor.UsbCBiometricKeychain => "C",
            FormFactor.UsbCLightning => "Ci",
            _ => null
        };

    // "A" only for a USB-A keychain without NFC ("YubiKey 5A"); null for a USB-C keychain without NFC ("YubiKey 5C").
    private static string? GetForm(DeviceInfo info, bool hasNfc)
    {
        if (info.IsNano)
            return "Nano";
        if (hasNfc)
            return "NFC";
        if (info.FormFactor == FormFactor.UsbAKeychain)
            return "A";
        return info.IsBio ? "Bio" : null;
    }

    // At most one edition. FIPS wins ("YubiKey 5A FIPS"). A Bio key with neither FIDO-only nor PIV support, and a key
    // with none of these properties, gets none ("YubiKey Bio", "YubiKey 5C").
    private static string? GetEdition(DeviceInfo info, bool isSecurityKey)
    {
        if (info.IsFips)
            return "FIPS";
        if (info.IsBio)
            return info.IsFidoOnlyOverUsb ? "- FIDO Edition"
                : (info.NamingUsbCapabilities & DeviceCapabilities.Piv) != 0 ? "- Multi-protocol Edition" : null;
        if (isSecurityKey && info.SerialNumber is not null and not 0)
            return "- Enterprise Edition";
        return info.HasPinComplexity && !isSecurityKey ? "- Enhanced PIN" : null;
    }
}
