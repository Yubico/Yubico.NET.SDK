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

// Device facts that more than one naming era reads. Each era keeps its own naming words.
internal static class DeviceInfoNamingExtensions
{
    extension(DeviceInfo info)
    {
        // Firmware 4.2.4 reports incorrect USB capabilities. The correction keys on the reported (or default)
        // version, before any qualifier applies, so it also applies when an alpha or beta qualifier supplies a
        // later naming version. Naming reads the low 16 bits, including unnamed bits.
        public DeviceCapabilities NamingUsbCapabilities =>
            (info.NamingBaseFirmwareVersion ?? info.FirmwareVersion) is { Major: 4, Minor: 2, Patch: 4 }
                ? (DeviceCapabilities)0x003F
                : (DeviceCapabilities)((int)info.UsbSupported & 0xFFFF);

        // Uses the corrected capabilities above.
        public bool IsFidoOnlyOverUsb
        {
            get
            {
                const DeviceCapabilities nonFido = DeviceCapabilities.Otp | DeviceCapabilities.Oath |
                    DeviceCapabilities.Piv | DeviceCapabilities.OpenPgp | DeviceCapabilities.HsmAuth;
                const DeviceCapabilities fido = DeviceCapabilities.U2f | DeviceCapabilities.Fido2;
                var supported = info.NamingUsbCapabilities;
                return (supported & nonFido) == 0 && (supported & fido) != 0;
            }
        }

        public bool IsBio => info.FormFactor is FormFactor.UsbABiometricKeychain or FormFactor.UsbCBiometricKeychain;

        public bool IsNano => info.FormFactor is FormFactor.UsbANano or FormFactor.UsbCNano;

        // Serial-less FIDO-only keys from before the Security Key flag existed are Security Keys without it.
        public bool IsSecurityKey(FirmwareVersion namingVersion) =>
            info.IsSky ||
            (info.SerialNumber is null or 0 && IsBeforeSecurityKeyFlag(namingVersion) && info.IsFidoOnlyOverUsb);
    }

    // Before 5.2.8, including every major-zero version. Property patterns, because the FirmwareVersion operators
    // sort major-zero versions after every release.
    private static bool IsBeforeSecurityKeyFlag(FirmwareVersion version) =>
        version is { Major: < 5 } or { Major: 5, Minor: < 2 } or { Major: 5, Minor: 2, Patch: < 8 };
}