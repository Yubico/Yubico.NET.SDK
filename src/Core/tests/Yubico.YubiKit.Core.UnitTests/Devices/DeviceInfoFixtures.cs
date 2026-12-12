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

using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Utilities;

namespace Yubico.YubiKit.Core.UnitTests.Devices;

internal static class DeviceInfoFixtures
{
    internal const int MultiProtocol = (int)(DeviceCapabilities.Otp | DeviceCapabilities.Piv | DeviceCapabilities.Fido2);
    internal const int FidoOnly = (int)(DeviceCapabilities.U2f | DeviceCapabilities.Fido2);

    internal static DeviceInfo Create(string version, FormFactor form = FormFactor.UsbAKeychain)
    {
        var firmware = FirmwareVersion.FromString(version) ?? throw new ArgumentException("Fixture version is invalid.", nameof(version));
        return default(DeviceInfo) with
        {
            FirmwareVersion = firmware,
            VersionQualifier = new VersionQualifier(firmware, VersionQualifierType.Final, 0),
            FormFactor = form,
            SerialNumber = 123,
            UsbSupported = (DeviceCapabilities)MultiProtocol
        };
    }

    // Builds the metadata for one naming vector. NFC support is given as a nonzero NFC-supported mask.
    internal static DeviceInfo CreateVector(string version, FormFactor form, int? serial, int usb, bool nfc, bool sky,
        bool fips, bool pin) =>
        Create(version, form) with
        {
            SerialNumber = serial,
            UsbSupported = (DeviceCapabilities)usb,
            NfcSupported = nfc ? DeviceCapabilities.Otp : DeviceCapabilities.None,
            IsSky = sky,
            IsFips = fips,
            HasPinComplexity = pin
        };

    // Encodes the device-information fields of one naming vector, in the form DeviceInfo.Decode reads.
    internal static byte[] EncodedFields(byte[]? version, byte[]? qualifier = null, int type = 2,
        bool usbC = true, FormFactor? form = null, int usb = MultiProtocol, bool nfc = true)
    {
        List<(int Tag, byte[] Value)> fields =
        [
            (0x04, [(byte)(form ?? (usbC ? FormFactor.UsbCKeychain : FormFactor.UsbAKeychain))]),
            (0x02, [0, 0, 0, 123]),
            (0x01, [(byte)(usb >> 8), (byte)usb])
        ];
        if (version is not null)
            fields.Add((0x05, version));
        if (nfc)
            fields.Add((0x0D, [0]));
        if (qualifier is not null)
            fields.Add((0x19, [0x01, 3, .. qualifier, 0x02, 1, (byte)type, 0x03, 1, 3]));
        return Encode([.. fields]);
    }

    // Writes each field as one TLV element, in order.
    internal static byte[] Encode(params ReadOnlySpan<(int Tag, byte[] Value)> fields)
    {
        using var writer = new TlvWriter();
        foreach (var (tag, value) in fields)
            writer.Write(tag, value);
        return writer.Encode();
    }
}