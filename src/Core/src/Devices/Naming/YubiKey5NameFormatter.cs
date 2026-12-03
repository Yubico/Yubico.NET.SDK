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
    internal static string Format(DeviceInfo info, FirmwareVersion version)
    {
        var securityKey = info.IsSecurityKey(version);
        string?[] parts =
        [
            GetSeries(info, securityKey),
            GetConnector(info.FormFactor),
            GetForm(info, HasNfc(info, version)),
            GetEdition(info, securityKey)
        ];

        return string.Join(' ', parts.OfType<string>())
            .Replace("5 C", "5C", StringComparison.Ordinal)
            .Replace("5 A", "5A", StringComparison.Ordinal);
    }

    // Nano and Ci keys never carry "NFC" in their name, nor do USB-C keychains before 5.2.4.
    private static bool HasNfc(DeviceInfo info, FirmwareVersion version) =>
        info.HasNfcSupportedTransport && (info.FormFactor switch
        {
            FormFactor.UsbANano or FormFactor.UsbCNano or FormFactor.UsbCLightning => false,
            FormFactor.UsbCKeychain => version is not ({ Major: 5, Minor: < 2 } or { Major: 5, Minor: 2, Patch: < 4 }),
            _ => true
        });

    private static string GetSeries(DeviceInfo info, bool securityKey) =>
        securityKey ? "Security Key" : info.IsBio ? "YubiKey" : "YubiKey 5";

    private static string? GetConnector(FormFactor form) =>
        form switch
        {
            FormFactor.UsbCKeychain or FormFactor.UsbCNano or FormFactor.UsbCBiometricKeychain => "C",
            FormFactor.UsbCLightning => "Ci",
            _ => null
        };

    private static string? GetForm(DeviceInfo info, bool nfc)
    {
        if (info.IsNano)
            return "Nano";
        if (nfc)
            return "NFC";
        if (info.FormFactor == FormFactor.UsbAKeychain)
            return "A";
        return info.IsBio ? "Bio" : null;
    }

    private static string? GetEdition(DeviceInfo info, bool securityKey)
    {
        if (info.IsFips)
            return "FIPS";
        if (info.IsBio)
            return info.IsFidoOnlyOverUsb ? "- FIDO Edition"
                : (info.NamingUsbCapabilities & DeviceCapabilities.Piv) != 0 ? "- Multi-protocol Edition" : null;
        if (securityKey && info.SerialNumber is not null and not 0)
            return "- Enterprise Edition";
        return info.HasPinComplexity && !securityKey ? "- Enhanced PIN" : null;
    }
}