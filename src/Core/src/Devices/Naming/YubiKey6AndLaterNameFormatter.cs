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

/// <summary>Names keys on firmware 6.0 and later.</summary>
internal static class YubiKey6AndLaterNameFormatter
{
    // A reported name is returned as is ("Beta YubiKey PQC C NFC"). Otherwise a standard name such as
    // "YubiKey 6 (USB-C, NFC)", "Security Key 6 (USB-C)", or plain "YubiKey 6" when no detail applies.
    internal static string Format(DeviceInfo info, FirmwareVersion version)
    {
        if (!string.IsNullOrEmpty(info.Name))
            return info.Name;

        // A key that reports no name gets a standard name: family, major version, then the details that apply.
        var name = $"{GetFamily(info)} {version.Major}";
        var details = GetDetails(info);
        return details.Count == 0 ? name : $"{name} ({string.Join(", ", details)})";
    }

    private static string GetFamily(DeviceInfo info) => info.IsSky ? "Security Key" : "YubiKey";

    // Null for unknown form factors, which then show no connector.
    private static string? GetConnector(FormFactor form) =>
        form switch
        {
            FormFactor.UsbCKeychain or FormFactor.UsbCNano or FormFactor.UsbCBiometricKeychain => "USB-C",
            FormFactor.UsbCLightning => "USB-C and Lightning",
            FormFactor.UsbAKeychain or FormFactor.UsbANano or FormFactor.UsbABiometricKeychain => "USB-A",
            _ => null
        };

    // Always in this order: connector, Nano, Bio, NFC, FIPS. For example "USB-C, Bio, FIPS".
    private static List<string> GetDetails(DeviceInfo info)
    {
        var details = new List<string>(5);
        if (GetConnector(info.FormFactor) is { } connector)
            details.Add(connector);
        if (info.IsNano)
            details.Add("Nano");
        if (info.IsBio)
            details.Add("Bio");
        if (info.HasNfcSupportedTransport)
            details.Add("NFC");
        if (info.IsFips)
            details.Add("FIPS");
        return details;
    }
}